using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;

namespace VideoMixer.Desktop;

internal sealed record MatrixClipHit(Guid ClipId, string ClipName, string LayerName, int Slot, string[] GroupNames)
{
    internal bool Matches(string term) => ClipName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        LayerName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        GroupNames.Any(name => name.Contains(term, StringComparison.OrdinalIgnoreCase));
}

internal sealed class MatrixClipFinder : Window
{
    internal TextBox Query { get; } = new() { PlaceholderText = "Clip, layer or group name…", MinHeight = 44, MaxLength = 256 };
    internal ListBox Results { get; } = new();
    internal Button Reveal { get; }
    private readonly TextBlock _count = Ui.Help("");

    internal MatrixClipFinder(MatrixClipHit[] hits)
    {
        Title = $"{Program.ProductName} · Find clips";
        Width = 610; Height = 530; MinWidth = 440; MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetName(Query, "Filter matrix clips by clip, layer or group name");
        AutomationProperties.SetName(Results, "Matching clip placements");
        Results.Background = Ui.Brush(StudioColors.Surface);
        Results.BorderBrush = Ui.Brush(StudioColors.Border);
        Results.BorderThickness = new Thickness(1);
        ScrollViewer.SetAllowAutoHide(Results, false);
        ScrollViewer.SetHorizontalScrollBarVisibility(Results, ScrollBarVisibility.Disabled);
        Results.ContainerPrepared += (_, e) =>
        {
            e.Container.Classes.Add("studioSelection");
            e.Container.MinHeight = 48;
            if (e.Container is ListBoxItem item) item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        };
        Results.ItemTemplate = new FuncDataTemplate<MatrixClipHit>((hit, _) =>
        {
            if (hit is null) return null;
            var location = $"{hit.LayerName} · Slot {hit.Slot + 1:00}";
            if (hit.GroupNames.Length > 0) location += " · " + string.Join(" / ", hit.GroupNames);
            var row = Ui.Stack(Ui.Text(hit.ClipName, 13, bold: true), Ui.Text(location, 12, StudioColors.Muted));
            row.Spacing = 3;
            ToolTip.SetTip(row, hit.ClipName + "\n" + location);
            return row;
        });

        Reveal = Ui.Button("Show in matrix", () =>
        {
            if (Results.SelectedItem is MatrixClipHit hit) Close(hit.ClipId);
        }, "primary");
        Reveal.IsDefault = true;
        Results.SelectionChanged += (_, _) => Reveal.IsEnabled = Results.SelectedItem is MatrixClipHit;
        var cancel = Ui.Button("Cancel", () => Close());
        cancel.IsCancel = true;
        var root = new Grid { Margin = new Thickness(22), RowDefinitions = new("Auto,Auto,Auto,*,Auto"), RowSpacing = 10 };
        Ui.Place(root, Ui.Text("Find clips", 23, bold: true), 0);
        Ui.Place(root, Query, 0, 1);
        Ui.Place(root, _count, 0, 2);
        Ui.Place(root, Results, 0, 3);
        Ui.Place(root, Ui.DialogFooter(cancel, Reveal), 0, 4);
        Content = root;

        Query.TextChanging += (_, _) => Filter();
        Opened += (_, _) => Query.Focus();
        Filter();

        void Filter()
        {
            var terms = Query.Text?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];
            var matches = terms.Length == 0 ? hits : hits.Where(hit => terms.All(hit.Matches)).ToArray();
            var selected = Results.SelectedItem as MatrixClipHit;
            Results.ItemsSource = matches;
            Results.SelectedItem = selected is not null && matches.Contains(selected) ? selected : matches.FirstOrDefault();
            Reveal.IsEnabled = matches.Length > 0;
            _count.Text = hits.Length == 0 ? "No clips are placed in this set." :
                matches.Length == 0 ? "No matching clips." : $"{matches.Length} of {hits.Length} placements";
        }
    }
}

public sealed partial class MainWindow
{
    private MatrixClipFinder? _matrixClipFinder;

    private async Task FindMatrixClip()
    {
        if (_matrixClipFinder is not null || _directGroupKind is not null) return;
        var project = _engine.Project;
        var columnGroups = new string?[_engine.SlotCount];
        foreach (var group in project.MatrixGroups)
            for (var slot = group.FirstSlot; slot <= group.LastSlot; slot++) columnGroups[slot] = group.Name;
        var hits = new List<MatrixClipHit>();
        for (var row = 0; row < project.Layers.Count; row++)
        {
            var layer = project.Layers[row];
            for (var slot = 0; slot < layer.Clips.Count; slot++)
            {
                if (layer.Clips[slot] is not { } clip) continue;
                var groups = new List<string>(3);
                if (columnGroups[slot] is { } columnName) groups.Add(columnName);
                if (_areaGroupsByCell.TryGetValue((row, slot), out var area)) groups.Add(area.Name);
                if (_clipGroupsById.TryGetValue(clip.Id, out var clipGroup)) groups.Add(clipGroup.Name);
                hits.Add(new(clip.Id, clip.Name, layer.Name, slot, groups.Distinct(StringComparer.OrdinalIgnoreCase).ToArray()));
            }
        }
        var window = _matrixClipFinder = new MatrixClipFinder(hits.ToArray());
        AttachBlackoutShortcut(window);
        Guid? result;
        try { result = await window.ShowToolDialog<Guid?>(this); }
        finally { _matrixClipFinder = null; }
        if (result is not { } id) return;
        if (!ReferenceEquals(project, _engine.Project))
        {
            SetStatus("Search results belonged to the previous set. Find clips again to search this set.");
            return;
        }
        foreach (var layer in project.Layers)
        {
            var slot = layer.Clips.FindIndex(clip => clip?.Id == id);
            if (slot < 0) continue;
            RevealMatrixClip(layer.Id, slot);
            return;
        }
        SetStatus("That clip was removed after you opened the search.");
    }

    private void RevealMatrixClip(Guid layerId, int slot)
    {
        RevealMatrixSlot(slot);
        Select(layerId, slot, false);
        if (FindTile(layerId, slot) is { } tile)
        {
            tile.BringIntoView();
            tile.Focus();
        }
    }
}
