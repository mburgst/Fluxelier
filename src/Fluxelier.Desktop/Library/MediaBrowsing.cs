using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private static readonly DataFormat<MediaDrag> MediaDragFormat = DataFormat.CreateInProcessFormat<MediaDrag>("fluxelier-media");
    private sealed record MediaDrag(MixerProject Project, string[] Generators, string[] Files, long EditRevision);

    private const double NarrowInspector = 336, WideInspector = 820, SmallestMatrix = 700;
    private MediaPanel _browser = null!;
    private Grid _workspace = null!;
    private double _inspectorWidth = NarrowInspector;

    private MediaPanel BuildMediaPanel()
    {
        var strips = new FilmStrips(_media.FfmpegPath);
        Closed += (_, _) => strips.Dispose();
        _browser = new(_engine, _thumbnails, strips, _settings) { Commands = LibraryCommands };
        _browser.PostersNeeded += RefreshVisibleThumbnails;
        _browser.SettingsChanged += SaveSettings;
        _browser.ManageRequested += OpenLibrary;
        _browser.Previewed += tile => _ = PreviewSource(tile);
        _browser.Added += tiles => _ = AddFromBrowser(tiles);
        _browser.Dragged += (press, tiles) => _ = DragFromBrowser(press, tiles);
        return _browser;
    }

    private void OpenBrowser(MediaPanel.Place place)
    {
        ShowInspector(MediaTab);
        _browser.ShowPlace(place);
    }

    private IEnumerable<Control> LibraryCommands(MediaTile tile)
    {
        var id = tile.Resource!.Value;
        if (tile.Clip is not { } clip || clip.Kind.IsLiveInput()) yield break;
        yield return Ui.MenuAction("Details…", () => _ = InspectResource(id));
        if (clip.Kind.IsFileBacked()) yield return EditOnlyNow(Ui.MenuAction("Relink…", () => _ = RelinkResource(id)));
        var remove = EditOnlyNow(Ui.MenuAction("Remove from this set", () =>
        {
            var result = _engine.RemoveResources([id]);
            SetStatus(result.Success ? $"{tile.Name} removed from the set · the file stays where it is · Undo available" : result.Error!);
        }));
        remove.IsEnabled &= ResourceCatalog.EnumerateUses(_engine.Project).All(use => use.ResourceId != id);
        yield return remove;
    }

    private MenuItem EditOnlyNow(MenuItem item)
    {
        item.IsEnabled = !_engine.PerformanceLocked;
        return item;
    }

    private Task PreviewSource(MediaTile tile) => tile.Resource is { } id ? PreviewResource(id)
        : tile.Clip is { } clip && !GeneratorCatalog.IsAdjustment(clip) ? OpenAudition(ClipAudition.CaptureSource(_engine, clip)) : Task.CompletedTask;

    private MediaDrag PackMedia(IReadOnlyList<MediaTile> tiles) => new(_engine.Project,
        [.. tiles.Where(tile => tile.Clip is { Kind: SourceKind.Generator }).Select(tile => tile.Clip!.Source)],
        [.. tiles.Where(tile => tile.Folder is not null || tile.Clip?.Kind.IsFileBacked() == true).Select(tile => tile.Folder ?? tile.Clip!.Source)], _engine.PerformanceLockRevision);

    private async Task AddFromBrowser(IReadOnlyList<MediaTile> tiles)
    {
        if (tiles.Count == 0 || !CanEdit()) return;
        // Nobody knows how many files a folder has, so it goes behind the last clip.
        var slot = FreeSlot(tiles.Any(tile => tile.Folder is not null) ? int.MaxValue : tiles.Count);
        if (tiles[0].Resource is not null) InsertLibraryResources(new(_engine.Project, [.. tiles.Select(tile => tile.Resource!.Value)], _engine.PerformanceLockRevision), _selectedLayer, slot);
        else await PlaceMedia(PackMedia(tiles), _selectedLayer, slot);
        // The next double click or Enter continues in the browser.
        if (_inspector.SelectedIndex == MediaTab) _browser.Sources.Focus();
    }

    private async Task DragFromBrowser(PointerPressedEventArgs press, IReadOnlyList<MediaTile> tiles)
    {
        if (_dragInProgress || !CanEdit()) return;
        _dragInProgress = true;
        var data = new DataTransfer();
        data.Add(tiles[0].Resource is not null
            ? DataTransferItem.Create(ResourceTransfer.Format, new ResourceDrag(_engine.Project, [.. tiles.Select(tile => tile.Resource!.Value)], _engine.PerformanceLockRevision))
            : DataTransferItem.Create(MediaDragFormat, PackMedia(tiles)));
        SetStatus((tiles.Count == 1 ? tiles[0].Name : $"{tiles.Count} sources") + " · drop onto a slot · Esc cancels");
        try { if (await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Copy) == DragDropEffects.None) SetStatus("Nothing added"); }
        catch (Exception error) { ShowError(error); }
        finally { _dragInProgress = false; ClearDropHighlight(); }
    }

    private bool IsCurrent(MediaDrag media) => ReferenceEquals(media.Project, _engine.Project) && media.EditRevision == _engine.PerformanceLockRevision;

    private async Task PlaceMedia(MediaDrag media, Guid layerId, int slot)
    {
        if (!CanEdit(media.EditRevision) || !IsCurrent(media)) return;
        if (media.Generators.Length > 0)
        {
            var result = _engine.InsertClips(layerId, slot, [.. media.Generators.Select(GeneratorClip)]);
            if (!result.Success) { SetStatus(result.Error!); return; }
            SelectPlaced(layerId, slot, result.ClipIds);
            SetStatus($"Added {string.Join(", ", media.Generators.Take(3))} to {_engine.Find(layerId)!.Name}");
        }
        if (media.Files.Length > 0) await ImportPaths(media.Files, layerId, slot + media.Generators.Length);
    }

    /// <summary>A handle in the gap between the matrix and the column beside it.</summary>
    private Thumb BuildInspectorEdge(double gap)
    {
        var line = new Border { Width = 2, Height = 56, CornerRadius = new CornerRadius(1), Background = Ui.Brush(StudioColors.ControlBorder), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var edge = new Thumb
        {
            Width = gap, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-gap, 0, 0, 0), Cursor = new Cursor(StandardCursorType.SizeWestEast),
            Template = new FuncControlTemplate<Thumb>((_, _) => new Border { Background = Brushes.Transparent, Child = line })
        };
        edge.Bind(OpacityProperty, edge.GetObservable(IsPointerOverProperty, over => over ? 1d : .55));
        AutomationProperties.SetName(edge, "Width of the inspector");
        ToolTip.SetTip(edge, "Drag to give the inspector more or less room · double click for the narrow one");
        edge.DragDelta += (_, args) => SetInspectorWidth(_inspectorWidth - args.Vector.X);
        edge.DragCompleted += (_, _) => SaveInspectorWidth();
        edge.DoubleTapped += (_, _) => { SetInspectorWidth(NarrowInspector); SaveInspectorWidth(); };
        return edge;
    }

    private void SaveInspectorWidth()
    {
        _settings.InspectorWidth = _inspectorWidth <= NarrowInspector ? null : Math.Round(_inspectorWidth);
        SaveSettings();
    }

    private void SetInspectorWidth(double wanted)
    {
        _inspectorWidth = Math.Clamp(wanted, NarrowInspector, Math.Max(NarrowInspector, Math.Min(WideInspector, _workspace.Bounds.Width - SmallestMatrix)));
        _workspace.ColumnDefinitions[1].Width = new GridLength(_inspectorWidth);
    }
}
