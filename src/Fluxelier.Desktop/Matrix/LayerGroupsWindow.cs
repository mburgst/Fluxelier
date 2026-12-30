using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private readonly MenuItem _layerGroupsMenu = new() { Header = "Layer groups…" };
    private LayerGroupsWindow? _layerGroupsWindow;

    private void OpenLayerGroupEffects(Guid id)
    {
        if (IsPresentationSet || _engine.Project.LayerGroupFor(id) is null) return;
        ShowInspector(EffectsTab);
        _effectRack.SelectLayerGroup(id);
    }

    private void OpenLayerGroups()
    {
        if (IsPresentationSet) return;
        if (_layerGroupsWindow is { } existing) { existing.Activate(); return; }
        var window = _layerGroupsWindow = new LayerGroupsWindow(_engine, () => _selectedLayer, OpenLayerGroupEffects);
        window.Closed += (_, _) => _layerGroupsWindow = null;
        window.ShowTool(this, undo: true);
    }
}

/// <summary>A live mixer for group balances. Structural controls follow the main edit lock.</summary>
internal sealed class LayerGroupsWindow : Window
{
    private sealed record Choice(Guid? Id, string Name)
    {
        public override string ToString() => Name;
    }

    private readonly MixerEngine _engine;
    private readonly MixerProject _project;
    private readonly Func<Guid> _selectedLayer;
    private readonly Action<Guid> _openEffects;
    private readonly TextBox _name = new() { PlaceholderText = "New group name", MaxLength = 40, MinHeight = 40 };
    private readonly Button _create, _wrap;
    private readonly StackPanel _rows = Ui.Stack();
    private readonly TextBlock _count = Ui.Text("", 13, StudioColors.Muted);
    private readonly TextBlock _hint = Ui.Help("");
    private readonly HashSet<Guid> _collapsed = [];
    private readonly List<Action> _refresh = [];
    private Guid? _editing;
    private long _layoutRevision;
    private bool _sync;

    internal LayerGroupsWindow(MixerEngine engine, Func<Guid> selectedLayer, Action<Guid> openEffects)
    {
        (_engine, _project, _selectedLayer) = (engine, engine.Project, selectedLayer);
        _openEffects = openEffects;
        Title = $"{Program.ProductName} · Layer groups";
        (Width, Height, MinWidth, MinHeight) = (860, 710, 680, 440);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Ui.Brush(StudioColors.Background);
        AutomationProperties.SetName(_name, "New group name");
        _create = Ui.Button("Create group", () => Create(false), "primary");
        _wrap = Ui.Button("Group selected layer", () => Create(true));
        ToolTip.SetTip(_wrap, "Put the layer selected in the matrix in a new group at its current depth.");
        _name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Create(false); } };
        var layout = new Grid { Margin = new Thickness(18), RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 12 };
        Ui.Place(layout, Ui.Columns("*,Auto", Ui.Text("Layer groups", 22, bold: true), _count), 0);
        Ui.Place(layout, Ui.Columns("*,Auto,Auto", _name, _create, _wrap), 0, 1);
        _rows.Spacing = 6;
        Ui.Place(layout, Ui.InspectorScroll(_rows), 0, 2);
        Ui.Place(layout, Ui.Columns("*,Auto", _hint, Ui.Button("Close", Close)), 0, 3);
        Content = layout;
        _engine.Changed += Changed;
        _engine.PerformanceLockChanged += Rebuild;
        Closed += (_, _) =>
        {
            _engine.Changed -= Changed;
            _engine.PerformanceLockChanged -= Rebuild;
        };
        Rebuild();
    }

    private void Create(bool includeLayer)
    {
        var layer = includeLayer ? _engine.Find(_selectedLayer()) : null;
        if (includeLayer && layer is null) { _hint.Text = "Select a layer in the matrix first."; return; }
        var name = _name.Text?.Trim() ?? "";
        if (!LayerGroup.ValidName(name)) { _hint.Text = "Enter a group name first."; _name.Focus(); return; }
        if (!_project.CanNest(null, layer?.LayerGroupId)) { _hint.Text = "This layer already has three parent groups."; return; }
        if (layer?.LayerGroupId is { } parent) _collapsed.Remove(parent);
        if (_engine.CreateLayerGroup(name, layer?.LayerGroupId, layer?.Id) is null)
        {
            _hint.Text = "Choose a unique name. A set can contain up to eight groups.";
            return;
        }
        _name.Text = "";
        _hint.Text = layer is null ? "Choose the new group beside each layer you want to add." : $"{layer.Name} is in {name}.";
    }

    private void Changed(ChangeKind change)
    {
        if (!ReferenceEquals(_engine.Project, _project) || _project.Mode != SetMode.Vj) { Close(); return; }
        if (change is ChangeKind.Structure or ChangeKind.ShowConfiguration) Rebuild();
        else if (change is ChangeKind.Parameter or ChangeKind.Effects) UpdateMix();
    }

    private void UpdateMix()
    {
        _sync = true;
        try { foreach (var refresh in _refresh) refresh(); }
        finally { _sync = false; }
    }

    private void Rebuild()
    {
        _layoutRevision++;
        var edit = !_engine.PerformanceLocked;
        if (!edit) _editing = null;
        _name.IsEnabled = _create.IsEnabled = _wrap.IsEnabled = edit && _project.LayerGroups.Count < LayerGroup.Limit;
        var mix = _project.Show.CrossfadeEnabled ? "A/B on" : "A/B off";
        _count.Text = $"{mix}   ·   {_project.LayerGroups.Count} / {LayerGroup.Limit} groups   ·   {_project.Layers.Count} layers";
        _hint.Text = !edit ? "Edits locked. Group opacity, mute and solo remain live."
            : _project.LayerGroups.Count == 0 ? "Create a group, then choose it beside each layer. Group selected layer includes the current matrix row."
            : "Edit a group to route its layers to A, B or Outside, change the blend or nest it in another group.";
        _rows.Children.Clear();
        _refresh.Clear();
        AddBranch(null, 0);
        UpdateMix();
    }

    private void AddBranch(Guid? parent, int depth)
    {
        var seen = new HashSet<Guid>();
        foreach (var layer in _project.Layers)
        {
            if (layer.LayerGroupId == parent) AddLayer(layer, depth);
            else if (_project.BranchOf(layer, parent) is { } group && seen.Add(group.Id)) AddGroup(group, depth);
        }
        foreach (var group in _project.LayerGroups)
            if (group.ParentId == parent && seen.Add(group.Id)) AddGroup(group, depth);
    }

    private ComboBox Membership(string name, Guid? current, Guid? child, Action<Guid?> assign)
    {
        var choices = new List<Choice> { new(null, child is null ? "No group" : "Top level") };
        foreach (var group in _project.LayerGroups)
            if (child is null || _project.CanNest(child, group.Id)) choices.Add(new(group.Id, group.Name));
        var box = new ComboBox
        {
            ItemsSource = choices, SelectedItem = choices.First(option => option.Id == current), MinHeight = 36,
            HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = !_engine.PerformanceLocked && choices.Count > 1
        };
        AutomationProperties.SetName(box, name);
        ToolTip.SetTip(box, name);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is not Choice choice || choice.Id == current) return;
            if (choice.Id is { } id) _collapsed.Remove(id);
            assign(choice.Id);
        };
        return box;
    }

    private void AddLayer(LayerState layer, int depth)
    {
        var number = _project.Layers.IndexOf(layer) + 1;
        var route = layer.GroupId == _project.Show.A.Id ? "A" : layer.GroupId == _project.Show.B.Id ? "B" : "Outside";
        var membership = Membership($"Group for {layer.Name}", layer.LayerGroupId, null, target => _engine.AssignLayerGroup(layer.Id, target));
        var row = Ui.Columns("30,*,80,210", Ui.Text($"{number:00}", 12, StudioColors.Muted), Ui.Text(layer.Name, 14),
            Ui.Text(route, 12, _project.Show.CrossfadeEnabled ? StudioColors.Text : StudioColors.Muted), membership);
        row.Margin = new Thickness(14 + depth * 20, 1, 10, 1);
        _rows.Children.Add(row);
    }

    private void AddGroup(LayerGroup group, int depth)
    {
        var id = group.Id;
        var collapsed = _collapsed.Contains(id);
        var expand = Ui.Button(collapsed ? "▸" : "▾", () =>
        {
            if (!_collapsed.Add(id)) _collapsed.Remove(id);
            Rebuild();
        }, "quiet");
        AutomationProperties.SetName(expand, (collapsed ? "Expand " : "Collapse ") + group.Name);
        var routes = _project.Layers.Where(layer => _project.BranchOf(layer, group.ParentId) == group)
            .Select(layer => layer.GroupId).ToArray();
        var members = routes.Length;
        var route = members == 0 ? "Empty" : routes.Any(bus => bus != routes[0]) ? "Mixed" :
            routes[0] == _project.Show.A.Id ? "A" : routes[0] == _project.Show.B.Id ? "B" : "Outside";
        var title = Ui.Text(group.Name, 15, StudioColors.Accent, true);
        ToolTip.SetTip(title, group.Name);
        var detail = Ui.Text($"{route} · {members} {(members == 1 ? "layer" : "layers")} · {BlendCatalog.Get(group.Blend).Name}", 11,
            route == "Mixed" ? StudioColors.Accent : StudioColors.Muted);
        AutomationProperties.SetName(detail, "Routing for " + group.Name);
        ToolTip.SetTip(detail, detail.Text);
        var caption = Ui.Stack(title, detail);
        caption.Spacing = 1;
        var mute = Ui.Button("M", () => _engine.MixLayerGroup(id, muted: !group.Muted), "strip");
        var solo = Ui.Button("S", () => _engine.MixLayerGroup(id, solo: !group.Solo), "strip");
        var edit = Ui.Button(_editing == id ? "Done" : "Edit", () => { _editing = _editing == id ? null : id; Rebuild(); }, "small");
        edit.IsEnabled = !_engine.PerformanceLocked;
        AutomationProperties.SetName(edit, (_editing == id ? "Done editing " : "Edit ") + group.Name);
        ToolTip.SetTip(edit, $"Route layers, rename, nest or change the blend of {group.Name}");
        var fx = Ui.Button("FX", () =>
        {
            if (_project.LayerGroupFor(id) != group) return;
            Close();
            _openEffects(id);
        }, "strip");
        AutomationProperties.SetName(fx, "Effects for " + group.Name);
        ToolTip.SetTip(fx, "Open this group's chain in the Effects inspector");
        foreach (var button in new[] { expand, mute, solo, fx, edit })
        {
            button.MinHeight = 40;
            button.MinWidth = 38;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        var bar = new ValueBar("Opacity") { Value = group.Opacity, DefaultValue = 1, MinHeight = 40 };
        AutomationProperties.SetName(bar, group.Name + " opacity");
        AutomationProperties.SetName(mute, "Mute " + group.Name);
        AutomationProperties.SetName(solo, "Solo " + group.Name);
        ToolTip.SetTip(mute, "Mute this group and its children");
        ToolTip.SetTip(solo, "Solo the whole branch");
        bar.PropertyChanged += (_, args) =>
        {
            if (!_sync && args.Property == Slider.ValueProperty) _engine.MixLayerGroup(id, opacity: bar.Value);
        };
        var shownEffects = -1;
        var shownEnabled = false;
        _refresh.Add(() =>
        {
            if (bar.Value != group.Opacity) bar.Value = group.Opacity;
            mute.Classes.Set("muted", group.Muted);
            solo.Classes.Set("solo", group.Solo);
            solo.IsEnabled = members > 0 || group.Solo;
            var count = group.Effects.Count;
            if (shownEffects == count && shownEnabled == group.EffectsEnabled) return;
            shownEffects = count;
            shownEnabled = group.EffectsEnabled;
            fx.Content = count == 0 ? "FX" : shownEnabled ? $"{count} FX" : "FX off";
            fx.Foreground = Ui.Brush(count > 0 && shownEnabled ? StudioColors.Accent : StudioColors.Muted);
        });
        var header = Ui.Columns("40,*,150,42,42,64,62", expand, caption, bar, mute, solo, fx, edit);
        var body = Ui.Stack(header);
        if (_editing == id)
        {
            body.Children.Add(RouteControls(group, routes));
            body.Children.Add(EditGroup(group));
        }
        var card = Ui.Card(body, 9);
        card.Margin = new Thickness(depth * 20, 0, 0, 0);
        _rows.Children.Add(card);
        if (!collapsed) AddBranch(group.Id, depth + 1);
    }

    private Control RouteControls(LayerGroup group, Guid?[] routes)
    {
        var revision = _layoutRevision;
        var show = _project.Show;
        Button Destination(string label, Guid? bus, string name)
        {
            var count = routes.Count(route => route == bus);
            var current = count > 0 && count == routes.Length;
            var button = Ui.Button($"{label} · {count}", () =>
            {
                if (revision != _layoutRevision || !IsVisible || !ReferenceEquals(_project, _engine.Project)) return;
                if (_engine.RouteLayerGroup(group.Id, bus))
                    _hint.Text = $"{group.Name} → {label} · Ctrl+Z restores the previous routes.";
            }, current ? "primary" : null);
            button.IsEnabled = !current && routes.Length > 0 && !_engine.PerformanceLocked;
            button.MinHeight = 40;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(button, $"Route {group.Name} to {label}");
            ToolTip.SetTip(button, $"{name} · {count} of {routes.Length} layers currently here");
            return button;
        }

        var description = routes.Length == 0 ? "Add a layer to this group to assign a route." :
            show.CrossfadeEnabled ? "Includes nested layers. The live mix changes immediately." :
            "Includes nested layers. Routing takes effect when you enable A/B in Show.";
        return Ui.Stack(Ui.Columns("*,74,74,114", Ui.Text("Route all layers", 13, bold: true),
            Destination("A", show.A.Id, show.A.Name), Destination("B", show.B.Id, show.B.Name),
            Destination("Outside", null, "After the crossfader")), Ui.Help(description));
    }

    private Control EditGroup(LayerGroup group)
    {
        var name = new TextBox { Text = group.Name, MaxLength = 40, MinHeight = 38 };
        AutomationProperties.SetName(name, "Group name");
        var rename = Ui.Button("Rename", () =>
        {
            if (!_engine.RenameLayerGroup(group.Id, name.Text ?? "")) _hint.Text = "Choose a different, non-empty name.";
        });
        var remove = Ui.Button("Dissolve", () => _engine.DissolveLayerGroup(group.Id));
        ToolTip.SetTip(remove, "Lift members one level and remove this group’s effects. Ctrl+Z restores the group.");
        var parent = Membership("Parent of " + group.Name, group.ParentId, group.Id, target => _engine.NestLayerGroup(group.Id, target));
        var blend = new ComboBox { ItemsSource = BlendCatalog.All, SelectedItem = BlendCatalog.Get(group.Blend),
            HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 38, MaxDropDownHeight = 320 };
        AutomationProperties.SetName(blend, "Group blend");
        blend.SelectionChanged += (_, _) =>
        {
            if (blend.SelectedItem is BlendDescriptor { Mode: var mode } && mode != group.Blend) _engine.SetLayerGroupBlend(group.Id, mode);
        };
        return Ui.Stack(Ui.Columns("*,Auto,Auto", name, rename, remove),
            Ui.Columns("Auto,*,Auto,*", Ui.Text("Parent"), parent, Ui.Text("Blend"), blend));
    }
}
