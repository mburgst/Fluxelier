using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed record MatrixClipHit(Guid ClipId, string ClipName, string LayerName, int Slot, string[] GroupNames,
    string TypeLabel, bool IsPatch, MediaResource[] Sources)
{
    internal bool Matches(string term)
    {
        bool Has(string value) => value.Contains(term, StringComparison.OrdinalIgnoreCase);
        if (Has(ClipName) || Has(LayerName) || Has(TypeLabel) || GroupNames.Any(Has)) return true;
        // File paths and generator names are already in the set. Keep device identifiers private.
        return Sources.Any(source => Has(source.Name) ||
            (source.Kind.IsFileBacked() || source.Kind == SourceKind.Generator) && Has(source.Source));
    }

    internal static string Describe(MediaResource source)
    {
        var original = source.Kind switch
        {
            SourceKind.Generator => source.Source,
            _ when source.Kind.IsFileBacked() => Path.GetFileName(source.Source),
            _ => null
        };
        return string.IsNullOrEmpty(original) || original == source.Name ? source.Name : $"{source.Name} ({original})";
    }
}

internal sealed class MatrixClipFinder : Window
{
    internal TextBox Query { get; } = new() { PlaceholderText = "Clip, layer, group, type, source or file path…", MinHeight = 44, MaxLength = 256 };
    internal ListBox Results { get; } = new();
    internal Button Reveal { get; }
    private readonly TextBlock _count = Ui.Help("");

    internal MatrixClipFinder(MatrixClipHit[] hits, string? scope = null)
    {
        var title = scope is null ? "Find clips" : "Find placements";
        Title = $"{Program.ProductName} · {title}";
        Width = 610; Height = 530; MinWidth = 440; MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetName(Query, "Filter placements by clip, layer, group, type, source or file path");
        AutomationProperties.SetName(Results, "Matching clip placements");
        Results.Background = Ui.Brush(StudioColors.Surface);
        Results.BorderBrush = Ui.Brush(StudioColors.Border);
        Results.BorderThickness = new Thickness(1);
        ScrollViewer.SetAllowAutoHide(Results, false);
        ScrollViewer.SetHorizontalScrollBarVisibility(Results, ScrollBarVisibility.Disabled);
        Results.ContainerPrepared += (_, e) =>
        {
            e.Container.MinHeight = 48;
            if (e.Container is ListBoxItem item) item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        };
        Results.ItemTemplate = new FuncDataTemplate<MatrixClipHit>((hit, _) =>
        {
            if (hit is null) return null;
            var location = $"{hit.LayerName} · Slot {hit.Slot + 1:00}";
            if (hit.GroupNames.Length > 0) location += " · " + string.Join(" / ", hit.GroupNames);
            var row = Ui.Stack(
                Ui.Columns("*,Auto", Ui.Text(hit.ClipName, 13, bold: true), Ui.Text(hit.TypeLabel, 11, StudioColors.Accent)),
                Ui.Text(location, 12, StudioColors.Muted));
            row.Spacing = 3;
            var tip = hit.ClipName + "\n" + location;
            if (hit.Sources.Length > 0)
            {
                var inputs = string.Join(" / ", hit.Sources.Select(MatrixClipHit.Describe));
                var label = hit.IsPatch ? "Patch input" + (hit.Sources.Length == 1 ? "" : "s") : "Source";
                row.Children.Add(Ui.Text($"{label} · {inputs}", 12, StudioColors.Muted));
                tip += "\n" + inputs;
                foreach (var source in hit.Sources)
                    if (source.Kind.IsFileBacked()) tip += "\n" + source.Source;
            }
            ToolTip.SetTip(row, tip);
            row.DoubleTapped += (_, args) => { args.Handled = true; Close(hit.ClipId); };
            return row;
        });

        void ShowSelected()
        {
            if (Results.SelectedItem is MatrixClipHit hit) Close(hit.ClipId);
        }
        Reveal = Ui.Button("Show in matrix", ShowSelected, "primary");
        ToolTip.SetTip(Reveal, "Select the placement without launching it.");
        Results.SelectionChanged += (_, _) => Reveal.IsEnabled = Results.SelectedItem is MatrixClipHit;
        Query.AddHandler(KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
        Results.AddHandler(KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
        var cancel = Ui.Button("Cancel", () => Close());
        cancel.IsCancel = true;
        var root = new Grid { Margin = new Thickness(22), RowDefinitions = new("Auto,Auto,Auto,*,Auto"), RowSpacing = 10 };
        Ui.Place(root, Ui.Columns("*,Auto", Ui.Text(title, 23, bold: true), Ui.Text("↑ ↓  Select   ·   Enter  Show", 12, StudioColors.Muted)), 0);
        Ui.Place(root, Query, 0, 1);
        var scopeLabel = Ui.Text(scope ?? "", 12, StudioColors.Accent);
        ToolTip.SetTip(scopeLabel, scope);
        Ui.Place(root, Ui.Columns("Auto,*", _count, scopeLabel), 0, 2);
        Ui.Place(root, Results, 0, 3);
        Ui.Place(root, Ui.DialogFooter(cancel, Reveal), 0, 4);
        Content = root;

        Query.TextChanging += (_, _) => Filter();
        Opened += (_, _) => Query.Focus();
        Filter();

        void Navigate(object? sender, KeyEventArgs args)
        {
            if (args.KeyModifiers != KeyModifiers.None) return;
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                ShowSelected();
                return;
            }
            if (sender != Query || args.Key is not (Key.Up or Key.Down)) return;
            args.Handled = true;
            if (Results.ItemCount == 0) return;
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (args.Key == Key.Down ? 1 : -1), 0, Results.ItemCount - 1);
            Results.ScrollIntoView(Results.SelectedIndex);
        }

        void Filter()
        {
            var terms = Query.Text?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];
            var matches = terms.Length == 0 ? hits : hits.Where(hit => terms.All(hit.Matches)).ToArray();
            var selected = Results.SelectedItem as MatrixClipHit;
            Results.ItemsSource = matches;
            Results.SelectedItem = selected is not null && matches.Contains(selected) ? selected : matches.FirstOrDefault();
            Reveal.IsEnabled = matches.Length > 0;
            _count.Text = hits.Length == 0 ? scope is null ? "No clips are placed in this set." : "No placements." :
                matches.Length == 0 ? "No matching clips." : $"{matches.Length} of {hits.Length} placements";
        }
    }
}

public sealed partial class MainWindow
{
    private MatrixClipFinder? _matrixClipFinder;

    private async Task FindMatrixClip(HashSet<Guid>? sourceIds = null)
    {
        if (_matrixClipFinder is not null || _directGroupKind is not null) return;
        var project = _engine.Project;
        var sources = project.Resources.Where(source => sourceIds is null || sourceIds.Contains(source.Id))
            .ToDictionary(source => source.Id);
        var uses = ResourceCatalog.EnumerateUses(project).Where(use => sources.ContainsKey(use.ResourceId))
            .ToLookup(use => use.Clip.Id, use => sources[use.ResourceId]);
        var scope = sourceIds is null ? null : sources.Count == 1 ? sources.Values.First().Name : $"{sources.Count} selected sources";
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
                if (sourceIds is not null && !uses.Contains(clip.Id)) continue;
                var groups = new List<string>(3);
                if (columnGroups[slot] is { } columnName) groups.Add(columnName);
                if (_areaGroupsByCell.TryGetValue((row, slot), out var area)) groups.Add(area.Name);
                if (_clipGroupsById.TryGetValue(clip.Id, out var clipGroup)) groups.Add(clipGroup.Name);
                hits.Add(new(clip.Id, clip.Name, layer.Name, slot, groups.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    ClipPresentation.TypeLabel(clip), clip.Patch is not null, [.. uses[clip.Id]]));
            }
        }
        var window = _matrixClipFinder = new MatrixClipFinder(hits.ToArray(), scope);
        Guid? result;
        try { result = await window.ShowToolDialog<Guid?>(this); }
        finally { _matrixClipFinder = null; }
        if (result is not { } id) return;
        if (!ReferenceEquals(project, _engine.Project))
        {
            SetStatus("Search results belonged to the previous set. Find clips again to search this set.");
            return;
        }
        if (sourceIds is not null && !ResourceCatalog.EnumerateUses(project).Any(use =>
                use.Clip.Id == id && sourceIds.Contains(use.ResourceId)))
        {
            SetStatus("That placement no longer uses the selected sources. Find placements again.");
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
