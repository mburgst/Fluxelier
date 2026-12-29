using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    /// <summary>Finds a command by the beginning of its label, also in a submenu.</summary>
    private static MenuItem SmokeCommand(IEnumerable<Control> commands, string label)
    {
        IEnumerable<MenuItem> All(IEnumerable<object?> items) => items.OfType<MenuItem>().SelectMany(item => All(item.Items).Prepend(item));
        return All(commands).First(item => item.Header is string text && text.StartsWith(label, StringComparison.Ordinal));
    }

    private static void SmokeClick(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    /// <summary>The sources of the set in the Media tab: collecting, finding, using and removing them.</summary>
    private async Task VerifyLibrary(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string name, object? detail = null)
        {
            if (!ok) throw new IOException($"Sources: {name} {detail} · {_status.Text}");
            checks[name] = true;
        }
        async Task WaitPosters()
        {
            for (var tries = 0; tries < 250; tries++)
            {
                if (!_browser.IsReading && _browser.VisiblePosters.Any() && _browser.VisiblePosters.All(clip => _thumbnails.Get(clip.Id) is not null)) return;
                await Task.Delay(40);
            }
            throw new IOException("Sources: their pictures did not come.");
        }
        async Task Search(string words)
        {
            _browser.SearchBox.Text = words;
            await Task.Delay(300);
            await WaitPosters();
        }

        var fixture = new MixerEngine();
        fixture.SeedDemo();
        _engine.Load(fixture.Project);
        OpenSetSources();
        var demos = DemoLibrary.Load(DemoLibrary.FindDirectory()!);
        var clips = _engine.Project.Layers.SelectMany(layer => layer.Clips).OfType<ClipDefinition>().ToArray();
        await ImportLibraryPaths([.. demos.Select(clip => clip.Source)]);
        Check(_engine.Project.Resources.Count == 8 + demos.Count && clips.SequenceEqual(_engine.Project.Layers.SelectMany(layer => layer.Clips).OfType<ClipDefinition>()),
            "Files join the set without becoming clips");
        Check(_browser.Current == MediaPanel.Place.Set && _browser.Selection.Count == demos.Count, "New sources are selected", _browser.Selection.Count);
        var original = _engine.Project.Layers[0].Clips[0]!;
        _browser.Select([original.ResourceId!.Value]);
        await WaitPosters();
        Check(_thumbnails.Get(original.Id) is { } poster && ReferenceEquals(poster, _thumbnails.Get(original.ResourceId.Value)), "A clip and its source share one picture");
        await Search("tunnel");
        Check(_browser.Sources.Tiles.Count == 2, "The search finds sources by name", _browser.Sources.Tiles.Count);
        await Search("");

        var selected = _engine.Project.Resources.Where(resource => resource.Kind is SourceKind.Video or SourceKind.Gif).Select(resource => resource.Id).ToArray();
        _browser.Select(selected);
        Check(_browser.Selection.Select(tile => tile.Resource!.Value).SequenceEqual(selected), "Several sources can be selected");
        var goal = _engine.Project.Layers[0];
        var target = _rowViews[goal.Id].Container.GetVisualDescendants().OfType<ClipTile>().First(tile => tile.Slot == 0);
        using (var transfer = new DataTransfer())
        {
            transfer.Add(DataTransferItem.Create(ResourceTransfer.Format, new ResourceDrag(_engine.Project, selected, _engine.PerformanceLockRevision)));
            var over = new DragEventArgs(DragDrop.DragOverEvent, transfer, target, new Point(10, 10), KeyModifiers.None);
            target.RaiseEvent(over);
            Check(over.DragEffects == DragDropEffects.Copy, "Sources can be dragged into the matrix");
            var drop = new DragEventArgs(DragDrop.DropEvent, transfer, target, new Point(10, 10), KeyModifiers.None);
            target.RaiseEvent(drop);
            Check(drop.DragEffects == DragDropEffects.Copy && goal.Clips.Take(selected.Length).Select(clip => clip!.ResourceId!.Value).SequenceEqual(selected), "They become clips in the same order");
        }
        Check(ReferenceEquals(original, goal.ActiveClip) && goal.ActiveSlot == selected.Length, "The running clip only moves aside");
        RestoreEdit(false);
        Check(ReferenceEquals(original, goal.Clips[0]) && _engine.Project.Resources.Count == 8 + demos.Count, "Undo takes the clips away and keeps the sources");

        var count = _engine.Project.Resources.Count;
        var cancelled = ImportLibraryPaths([.. Enumerable.Repeat(demos[0].Source, 1000)]);
        _importCancellation!.Cancel();
        await cancelled;
        Check(_engine.Project.Resources.Count == count && !_importing && _status.Text!.StartsWith("Import cancelled"), "A cancelled import changes nothing");
        using (var transfer = new DataTransfer())
        {
            transfer.Add(DataTransferItem.CreateFile(await StorageProvider.TryGetFileFromPathAsync(new Uri(demos[5].Source))));
            var drop = new DragEventArgs(DragDrop.DropEvent, transfer, _browser, new Point(30, 30), KeyModifiers.None);
            _browser.RaiseEvent(drop);
            for (var tries = 0; _importing && tries < 100; tries++) await Task.Delay(30);
            Check(!_importing && drop.DragEffects == DragDropEffects.Copy && _engine.Project.Resources.Count == count && _browser.Selection is [{ Clip: { } known }] && known.Source == demos[5].Source,
                "A file that the set already has is only selected");
        }

        var unused = UnusedSources();
        _browser.Filter = MediaPanel.SourceFilter.Unused;
        Check(_browser.Sources.Tiles.Select(tile => tile.Resource!.Value).ToHashSet().SetEquals(unused),
            "The Unused filter excludes sources placed in the matrix");
        _browser.Filter = MediaPanel.SourceFilter.Copies;
        Check(_browser.Sources.Tiles.Count == 0 && _browser.Notice == "No playback copies assigned.",
            "The Copies filter explains an empty result");
        _browser.Filter = MediaPanel.SourceFilter.All;
        Check(unused.Length == demos.Count && !SmokeCommand(SourceCommands([_browser.Sources.Tiles.First(tile => tile.Resource == original.ResourceId)]), "Remove from this set").IsEnabled,
            "A source in use cannot be removed", unused.Length);
        SmokeClick(SmokeCommand(SetCommands(), $"Select {unused.Length} unused"));
        Check(_browser.Selection.Select(tile => tile.Resource!.Value).ToHashSet().SetEquals(unused), "Unused sources can be found");
        SmokeClick(SmokeCommand(SetCommands(), $"Remove {unused.Length} unused"));
        Check(_engine.Project.Resources.Count == 8 && UnusedSources().Length == 0, "Unused sources leave the set in one step");
        RestoreEdit(false);
        Check(_engine.Project.Resources.Count == count, "Undo brings them back");

        await WaitPosters();
        Check(_thumbnails.CachedCount <= 192 && _preview.RenderError is null && await _preview.ProbeBrightnessAsync() > 1, "The pictures leave the program alone");
        var session = Path.Combine(directory, "library.mix.json");
        await ProjectStorage.SaveAsync(session, _engine.Project);
        _browser.Filter = MediaPanel.SourceFilter.Unused;
        _browser.Sources.Select(0);
        _engine.Load(await ProjectStorage.LoadAsync(session, _engine.Limits));
        await WaitPosters();
        Check(_engine.Project.Resources.Count == count && _browser.Sources.Tiles.Count == count && _browser.Selection.Count == 0 &&
            _browser.Filter == MediaPanel.SourceFilter.All, "A saved set brings its sources",
            new { count, set = _engine.Project.Resources.Count, shown = _browser.Sources.Tiles.Count, selected = _browser.Selection.Count });
        await SmokeCapture(this, Path.Combine(directory, "media-library.png"));
        checks["Media library screenshot"] = "media-library.png";
        await VerifyRelinking(checks, directory);
    }
}
