using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    // A view choice on this desk only. Preserve child choices while their parent is closed.
    private readonly HashSet<Guid> _foldedGroups = [];
    private readonly Dictionary<Guid, FoldedRow> _groupSummaries = [];

    private sealed record FoldedRow(LayerGroup Group, Button Expand, TextBlock Details, TextBlock Activity)
    {
        public List<LayerState> Members { get; } = [];
    }

    private IEnumerable<LayerGroup> Ancestors(LayerState layer)
    {
        var project = _engine.Project;
        for (var group = project.LayerGroupFor(layer.LayerGroupId); group is not null; group = project.LayerGroupFor(group.ParentId))
            yield return group;
    }

    private void AddGroupFoldCommands(Action<string, Action, string> add)
    {
        var project = _engine.Project;
        const string terms = "matrix rows fold unfold show hide nested layers";
        foreach (var group in project.Layers.SelectMany(Ancestors).DistinctBy(g => g.Id))
        {
            var collapse = !_foldedGroups.Contains(group.Id);
            var label = collapse ? "Collapse" : "Expand";
            add($"{label} group · {group.Name}", () =>
            {
                if (ReferenceEquals(project, _engine.Project)) SetGroupFold(group.Id, collapse);
            }, terms);
        }
        if (_foldedGroups.Count > 0) add("Expand all layer groups", () =>
        {
            if (ReferenceEquals(project, _engine.Project)) ExpandAllGroups();
        }, terms);
    }

    private void SetGroupFold(Guid id, bool collapse)
    {
        var project = _engine.Project;
        if (IsPresentationSet || _directGroupKind is not null || project.LayerGroupFor(id) is not { } group) return;
        var first = project.Layers.FirstOrDefault(layer => Ancestors(layer).Contains(group));
        if (first is null) return;
        if (collapse) _foldedGroups.Add(id);
        else
        {
            // A search command may refer to a nested group under a folded parent.
            for (LayerGroup? current = group; current is not null; current = project.LayerGroupFor(current.ParentId))
                _foldedGroups.Remove(current.Id);
        }
        ArrangeGroupFolds();
        if (collapse)
        {
            _groupSummaries.Values.First(s => s.Members.Contains(first)).Expand.Focus();
            SetStatus($"{group.Name} collapsed · playback and column launches continue");
        }
        else
        {
            var member = _engine.Find(_selectedLayer) is { } selected && Ancestors(selected).Contains(group) ? selected : first;
            if (_rowViews[member.Id].Container.IsVisible) _rowViews[member.Id].Collapse.Focus();
            else _groupSummaries.Values.First(s => s.Members.Contains(member)).Expand.Focus();
            SetStatus($"{group.Name} expanded");
        }
    }

    private void ExpandAllGroups()
    {
        if (_foldedGroups.Count == 0) return;
        _foldedGroups.Clear();
        ArrangeGroupFolds();
    }

    private void RevealFoldedRow(Guid id)
    {
        if (_foldedGroups.Count == 0 || _engine.Find(id) is not { } layer) return;
        var changed = false;
        foreach (var group in Ancestors(layer)) changed |= _foldedGroups.Remove(group.Id);
        if (changed) ArrangeGroupFolds();
    }

    private void ArrangeGroupFolds()
    {
        if (_groupSummaries.Count == 0 && _foldedGroups.Count == 0) return;
        foreach (var summary in _groupSummaries.Values) _rows.Children.Remove(summary.Expand);
        _groupSummaries.Clear();
        var project = _engine.Project;
        if (IsPresentationSet) _foldedGroups.Clear();
        else _foldedGroups.IntersectWith(project.Layers.SelectMany(Ancestors).Select(g => g.Id));

        // Use the first matrix member as the anchor even if the group spans disjoint rows.
        foreach (var layer in project.Layers)
        {
            var row = _rowViews[layer.Id].Container;
            var outer = Ancestors(layer).LastOrDefault(g => _foldedGroups.Contains(g.Id));
            row.IsVisible = outer is null;
            if (outer is null) continue;
            if (!_groupSummaries.TryGetValue(outer.Id, out var summary))
            {
                summary = MakeGroupSummary(outer);
                _groupSummaries.Add(outer.Id, summary);
                _rows.Children.Insert(_rows.Children.IndexOf(row), summary.Expand);
            }
            summary.Members.Add(layer);
        }
        RefreshGroupSummaries();
        RefreshAreaOutlines();
    }

    private FoldedRow MakeGroupSummary(LayerGroup group)
    {
        var expand = Ui.Button("", () => SetGroupFold(group.Id, false));
        expand.MinHeight = 54;
        expand.Padding = new Thickness(12, 6);
        expand.HorizontalAlignment = expand.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var details = Ui.Text("", 11, StudioColors.Muted);
        var activity = Ui.Text("", 13, StudioColors.Live, true);
        var heading = Ui.Stack(Ui.Text(group.Name, 14, StudioColors.Text, true), details);
        heading.Spacing = 2;
        expand.Content = Ui.Columns("26,*,Auto,76", Ui.Text("▸", 17, StudioColors.Accent), heading, activity,
            Ui.Text("Expand", 13, StudioColors.Accent, true));
        return new(group, expand, details, activity);
    }

    private void RefreshGroupSummaries()
    {
        foreach (var row in _groupSummaries.Values)
        {
            var playing = 0;
            var paused = 0;
            var queued = 0;
            var hidden = 0;
            string? selected = null;
            foreach (var member in row.Members)
            {
                if (member.ActiveClip is not null)
                {
                    if (member.Paused) paused++;
                    else playing++;
                }
                if (_engine.QueuedFor(member.Id) is not null) queued++;
                if (_engine.Project.Hides(member)) hidden++;
                if (member.Id == _selectedLayer) selected = member.Name;
            }
            var details = row.Members.Count == 1 ? "1 layer" : $"{row.Members.Count} layers";
            if (hidden > 0) details += $"  ·  {hidden} hidden in mix";
            if (selected is not null) details += $"  ·  Selected · {selected}";
            var activity = $"{playing} playing";
            if (paused > 0) activity += $"    {paused} paused";
            if (queued > 0) activity += $"    {queued} queued";
            if (row.Details.Text == details && row.Activity.Text == activity) continue;
            row.Details.Text = details;
            row.Activity.Text = activity;
            row.Activity.Foreground = Ui.Brush(queued > 0 ? StudioColors.Pending : playing > 0 ? StudioColors.Live : StudioColors.Muted);
            row.Expand.BorderBrush = Ui.Brush(selected is null ? StudioColors.Border : StudioColors.Accent);
            AutomationProperties.SetName(row.Expand, $"Expand {row.Group.Name} · {details} · {activity}");
            ToolTip.SetTip(row.Expand, $"Expand {row.Group.Name} · column launches still apply\n" +
                string.Join("\n", row.Members.Select(member => member.Name)));
        }
    }
}
