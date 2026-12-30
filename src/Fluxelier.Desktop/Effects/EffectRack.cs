using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Edits the selected chain while the renderer evaluates the active chains.</summary>
internal sealed partial class EffectRack : Grid
{
    private sealed record EffectDrag(EffectAddress Address, Guid EffectId, MixerProject Project, long LockRevision);
    private static readonly DataFormat<EffectDrag> DragFormat = DataFormat.CreateInProcessFormat<EffectDrag>("fluxelier-effect");
    private static readonly IBrush CardBorder = Ui.Brush(StudioColors.Border), DropBorder = Ui.Brush(StudioColors.Accent);

    private readonly MixerEngine _engine;
    private readonly Action<ControlTarget> _learn;
    private readonly SegmentBar _scope = new("Clip", "Layer", "Master", "A", "B");
    private sealed record ChainChoice(int Index, Guid? Group, string Label)
    {
        public override string ToString() => Index switch
        {
            -1 => "Group · " + Label,
            3 => "A · " + Label,
            4 => "B · " + Label,
            _ => Label
        };
    }

    private readonly ComboBox _targets = new()
    {
        IsVisible = false, MinHeight = 38, MaxDropDownHeight = 340,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private Guid? _selectedGroup;
    private List<ChainChoice> _choices = [];
    private readonly CheckBox _enabled = new() { Content = "Chain on", IsChecked = true, FontSize = 12, MinHeight = 34 };
    private readonly StackPanel _rows = new() { Spacing = 6 };
    private readonly TextBlock _context = Ui.Text("", 12, StudioColors.Muted);
    private readonly TextBlock _empty = Ui.Help("No effects yet. “+ Effect” starts the chain; each effect works on the picture of the one above it.");
    private readonly Flyout _pickerFlyout = new(), _chainFlyout = new();
    private readonly Button _paste, _replacePreset, _appendPreset, _savePreset, _loadPreset;
    private readonly ComboBox _presets = new() { ItemsSource = EffectPresetCatalog.All, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40 };
    private readonly Dictionary<Guid, EffectCard> _cards = [];
    private EffectAddress _address = new(EffectScope.Clip);
    private MixerProject? _project;
    private List<EffectDefinition>? _clipboard;
    private Guid _layerId;
    private Guid? _clipId;
    private EffectDefinition[] _shown = [];
    private HashSet<ControlTarget> _driven = [];
    private ILookup<ControlTarget, MidiBinding>? _midiMappings;
    private bool _refreshing;
    private EffectCard? _dropCard;

    internal ScrollViewer ChainScroll { get; }
    internal EffectPicker Picker { get; } = new();
    internal Button CatalogButton { get; }
    internal Button ChainActionsButton { get; }

    public event Action<EffectAddress>? SavePresetRequested;
    public event Action<EffectAddress>? LoadPresetRequested;
    public event Action<EffectAddress>? BrowsePresetsRequested;
    public event Action<string>? Status;
    public event Action<Guid, EffectColorField>? ColorRequested;
    public event Action<EffectDefinition>? GeometryRequested;
    public event Action<EffectAddress, EffectDefinition>? MaskRequested;
    public event Action<EffectAddress, EffectDefinition>? DisplacementImageRequested;
    public event Action<EffectAddress, EffectDefinition>? LutRequested;
    public event Action<EffectAddress>? IsfRequested;
    public event Action<EffectAddress, EffectDefinition>? CustomPaletteRequested;
    public event Action? BrowseRetroPalettesRequested;
    public event Action<ControlTarget>? PerformanceRequested;
    public event Action<ControlTarget>? MidiMappingsRequested;
    public event Action? AudioRequested;

    public EffectRack(MixerEngine engine, Action<ControlTarget> learn)
    {
        (_engine, _learn) = (engine, learn);
        RowDefinitions = new RowDefinitions("Auto,Auto,*");
        RowSpacing = 6;
        Margin = new Thickness(0, 2, 0, 0);
        AutomationProperties.SetName(_scope, "Effect chain scope");
        AutomationProperties.SetName(_presets, "Effect chain preset");
        _scope.Chosen += _ => Refresh(_layerId, _clipId);
        AutomationProperties.SetName(_targets, "Effect chain target");
        ToolTip.SetTip(_targets, "Choose a clip, layer, group, crossfader bus or the complete program");
        _targets.SelectionChanged += (_, _) =>
        {
            if (_refreshing || _targets.SelectedItem is not ChainChoice choice) return;
            _selectedGroup = choice.Group;
            _scope.SelectedIndex = choice.Index;
            Refresh(_layerId, _clipId);
        };
        _enabled.IsCheckedChanged += (_, _) => { if (!_refreshing) _engine.SetChainEnabled(_address, _enabled.IsChecked == true); };

        _pickerFlyout.Content = Picker;
        _pickerFlyout.Opened += (_, _) => Picker.Open();
        _pickerFlyout.Closed += (_, _) => Picker.EndDemo();
        Picker.Chosen += AddEffect;
        Picker.Status += message => Status?.Invoke(message);
        _pickerFlyout.Placement = PlacementMode.LeftEdgeAlignedTop;
        CatalogButton = Ui.WithIcon(new Button { Content = "Effect", Flyout = _pickerFlyout, MinHeight = 38, Padding = new Thickness(10, 4), Classes = { "primary" } }, IconKind.Add, size: 13);
        AutomationProperties.SetName(CatalogButton, "Add an effect");

        Button ChainAction(string label, Action action)
        {
            var button = Ui.Button(label, () => { _chainFlyout.Hide(); action(); }, "small");
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.MinHeight = 40;
            return button;
        }
        var copy = ChainAction("Copy chain", Copy);
        _paste = ChainAction("Paste chain", () => { if (_clipboard is not null) _engine.ReplaceEffects(_address, _clipboard); });
        ToolTip.SetTip(_paste, "Replace this chain with independent copies of the copied effects");
        _replacePreset = ChainAction("Replace", () => ApplyPreset(false));
        _appendPreset = ChainAction("Append", () => ApplyPreset(true));
        _savePreset = ChainAction("Save…", () => SavePresetRequested?.Invoke(_address));
        _loadPreset = ChainAction("Load…", () => LoadPresetRequested?.Invoke(_address));
        ToolTip.SetTip(_replacePreset, "Replace this chain with the selected preset · Undo available");
        ToolTip.SetTip(_appendPreset, "Add preset effects after the current chain; preserve existing mappings and chain bypass");
        ToolTip.SetTip(_loadPreset, "Load a .vfx.json file and replace this chain · Undo available");
        var chainActions = Ui.Stack(Ui.Columns("*,*", copy, _paste), Ui.Text("Presets", 12, StudioColors.Muted, true),
            _presets, Ui.Columns("*,*", _replacePreset, _appendPreset), ChainAction("Browse library…", () => BrowsePresetsRequested?.Invoke(_address)),
            Ui.Columns("*,*", _savePreset, _loadPreset), ChainAction("Retro palettes…", () => BrowseRetroPalettesRequested?.Invoke()),
            Ui.Columns("*,*", ChainAction("Open all", () => ExpandAll(true)), ChainAction("Fold all", () => ExpandAll(false))));
        chainActions.Width = 264;
        _chainFlyout.Content = chainActions;
        _chainFlyout.Placement = PlacementMode.BottomEdgeAlignedRight;
        ChainActionsButton = Ui.WithIcon(new Button { Content = "Effect chain actions and presets", Flyout = _chainFlyout, Classes = { "quiet" } }, IconKind.More, IconRoom.IconOnly);
        ToolTip.SetTip(ChainActionsButton, "Copy, paste and presets of this chain");

        _scope.HorizontalAlignment = HorizontalAlignment.Left;
        var toolbar = Ui.Columns("*,Auto", new Grid { Children = { _scope, _targets } }, CatalogButton);
        toolbar.ColumnSpacing = 6;
        var state = Ui.Columns("*,Auto,Auto", _context, _enabled, ChainActionsButton);
        state.ColumnSpacing = 6;
        state.Margin = new Thickness(4, 0, 0, 0);
        ChainScroll = Ui.InspectorScroll(Ui.Stack(_empty, _rows));
        _empty.Margin = new Thickness(4, 6);
        Ui.Place(this, toolbar, 0);
        Ui.Place(this, state, 0, 1);
        Ui.Place(this, ChainScroll, 0, 2);
        AttachedToVisualTree += (_, _) =>
        {
            _engine.PerformanceLockChanged += RefreshLock;
            _engine.Changed += OnEngineChanged;
            Index();
            RefreshLock();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _engine.PerformanceLockChanged -= RefreshLock;
            _engine.Changed -= OnEngineChanged;
        };
    }

    private void OnEngineChanged(ChangeKind kind)
    {
        if (kind is ChangeKind.Mapping or ChangeKind.Structure or ChangeKind.Effects or ChangeKind.Performance) Index();
    }

    private void Index()
    {
        _midiMappings = _engine.Project.MidiBindings
            .Where(binding => binding.Target.EffectId is not null || binding.Target.Action == ControlAction.EffectAmount)
            .ToLookup(binding => _engine.ResolveMidiTarget(binding.Target));
        var performance = _engine.Project.Performance;
        _driven = [.. performance.Macros.SelectMany(macro => macro.Bindings).Select(binding => binding.Target), .. performance.Drivers.Select(driver => driver.Target)];
    }

    internal void TryClipEffects(Guid clipId)
    {
        var target = _address;
        var project = _engine.Project;
        Dispatcher.UIThread.Post(() =>
        {
            if (target.Scope != EffectScope.Clip || target.ClipId != clipId || target != _address ||
                !ReferenceEquals(project, _engine.Project) || !CatalogButton.IsEffectivelyVisible || !CatalogButton.IsEnabled) return;
            _pickerFlyout.ShowAt(CatalogButton);
            if (_pickerFlyout.IsOpen) Picker.BeginDemo();
        }, DispatcherPriority.Loaded);
    }

    private void AddEffect(EffectKind kind, bool stay)
    {
        if (kind == EffectKind.IsfFilter)
        {
            _pickerFlyout.Hide();
            IsfRequested?.Invoke(_address);
            return;
        }
        if (_engine.AddEffect(_address, kind) is not { } effect) return;
        RememberAdded(effect, stay);
    }

    internal void RememberAdded(EffectDefinition effect, bool stay = false)
    {
        Picker.Remember(effect.Kind);
        if (stay && CatalogButton.IsEnabled) return;
        _pickerFlyout.Hide();
        var project = _engine.Project;
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(project, _engine.Project) || !_cards.TryGetValue(effect.Id, out var card) || !card.IsEffectivelyVisible) return;
            card.Expanded = true;
            Dispatcher.UIThread.Post(card.FocusAmount, DispatcherPriority.Loaded);
        }, DispatcherPriority.Loaded);
    }

    private void RefreshLock() => Refresh(_layerId, _clipId);

    private void ApplyPreset(bool append)
    {
        if (_engine.PerformanceLocked || _presets.SelectedItem is not EffectPreset preset) return;
        Status?.Invoke(_engine.ApplyEffectPreset(_address, preset, append)
            ? (append ? "Appended " : "Applied ") + preset.Name + " · Undo available"
            : $"Preset did not fit: maximum {EffectCatalog.MaxPerChain} effects per chain. Nothing changed.");
    }

    private void Copy()
    {
        _clipboard = _engine.EffectsAt(_address)?.Select(e => e.Duplicate()).ToList();
        Refresh(_layerId, _clipId);
    }

    private void CopyEffect(EffectDefinition effect)
    {
        _clipboard = [effect.Duplicate()];
        Status?.Invoke(EffectCatalog.Get(effect.Kind).Name + " copied · Paste chain puts it into another chain");
        Refresh(_layerId, _clipId);
    }

    private void ExpandAll(bool expand)
    {
        foreach (var card in _cards.Values) card.Expanded = expand;
    }

    internal bool Expand(Guid effectId)
    {
        if (!_cards.TryGetValue(effectId, out var card)) return false;
        card.Expanded = true;
        return true;
    }

    internal bool IsExpanded(Guid effectId) => _cards.TryGetValue(effectId, out var card) && card.Expanded;

    /// <summary>Index 3 and 4 are the two groups of the crossfader.</summary>
    public void SelectScope(EffectScope scope, int offset = 0)
    {
        _selectedGroup = null;
        _scope.SelectedIndex = (int)scope + offset;
        Refresh(_layerId, _clipId);
    }

    internal void SelectLayerGroup(Guid id)
    {
        if (_engine.Project.LayerGroupFor(id) is null) return;
        _project = _engine.Project;
        _selectedGroup = id;
        _scope.SelectedIndex = -1;
        Refresh(_layerId, _clipId);
    }

    // A single selector leaves room for the catalog button on a narrow inspector.
    // Keep an open popup and its selection intact across live fader updates.
    private void RefreshTargets(bool buses)
    {
        var project = _engine.Project;
        var show = project.Show;
        var visible = project.Mode == SetMode.Vj && project.LayerGroups.Count != 0;
        _targets.IsVisible = visible;
        _scope.IsVisible = !visible;
        if (_scope.SelectedIndex == -1 && (!visible || !ReferenceEquals(_project, project) ||
            project.LayerGroupFor(_selectedGroup) is null))
        {
            _selectedGroup = null;
            _scope.SelectedIndex = (int)EffectScope.Clip;
        }
        if (!visible) return;
        var firstGroup = buses ? 5 : 3;
        var rebuild = _choices.Count != firstGroup + project.LayerGroups.Count ||
            buses && (_choices[3].Label != show.A.Name || _choices[4].Label != show.B.Name);
        for (var index = 0; !rebuild && index < project.LayerGroups.Count; ++index)
        {
            var choice = _choices[firstGroup + index];
            var group = project.LayerGroups[index];
            rebuild = choice.Group != group.Id || choice.Label != group.Name;
        }
        if (rebuild)
        {
            _choices = [new(0, null, "Clip"), new(1, null, "Layer"), new(2, null, "Master")];
            if (buses)
            {
                _choices.Add(new(3, null, show.A.Name));
                _choices.Add(new(4, null, show.B.Name));
            }
            foreach (var group in project.LayerGroups) _choices.Add(new(-1, group.Id, group.Name));
            _targets.ItemsSource = _choices;
        }
        _targets.SelectedIndex = _scope.SelectedIndex >= 0 ? _scope.SelectedIndex
            : _choices.FindIndex(choice => choice.Group == _selectedGroup);
    }

    public void Refresh(Guid layerId, Guid? clipId)
    {
        _refreshing = true;
        try
        {
            (_layerId, _clipId) = (layerId, clipId);
            var show = _engine.Project.Show;
            // The groups only mean something with the crossfader or when they already have effects.
            var groups = _engine.Project.Mode == SetMode.Vj && (show.CrossfadeEnabled || show.A.Effects.Count + show.B.Effects.Count > 0);
            _scope[3].IsVisible = _scope[4].IsVisible = groups;
            _scope[1].Content = _engine.Project.Mode == SetMode.Vj ? "Layer" : "Feed";
            ToolTip.SetTip(_scope[3], show.A.Name);
            ToolTip.SetTip(_scope[4], show.B.Name);
            if (!groups && _scope.SelectedIndex > 2) _scope.SelectedIndex = (int)EffectScope.Clip;
            RefreshTargets(groups);
            var nested = _scope.SelectedIndex == -1 ? _engine.Project.LayerGroupFor(_selectedGroup) : null;
            var group = _scope.SelectedIndex switch { 3 => show.A, 4 => show.B, _ => null };
            var address = _scope.SelectedIndex switch
            {
                (int)EffectScope.Master => new EffectAddress(EffectScope.Master),
                (int)EffectScope.Layer => new EffectAddress(EffectScope.Layer, layerId),
                _ when nested is not null => new EffectAddress(EffectScope.Group, GroupId: nested.Id),
                _ when group is not null => new EffectAddress(EffectScope.Group, GroupId: group.Id),
                _ => new EffectAddress(EffectScope.Clip, layerId, clipId)
            };
            var changedTarget = address != _address || !ReferenceEquals(_project, _engine.Project);
            if (changedTarget)
            {
                _address = address;
                _project = _engine.Project;
                _pickerFlyout.Hide();
                _chainFlyout.Hide();
                ChainScroll.Offset = default;
            }
            var layer = _engine.Find(layerId);
            var clip = layer?.Clips.FirstOrDefault(c => c?.Id == clipId);
            var effects = _engine.EffectsAt(_address);
            _context.Text = _address.Scope switch
            {
                EffectScope.Master => "The complete program",
                EffectScope.Layer => $"{(layer is null ? "" : _engine.Project.NameOf(layer))} · every clip",
                EffectScope.Group when nested is not null => "Before group blend",
                EffectScope.Group => group!.Name + " · before the crossfade",
                _ => clip?.Name ?? "Select a clip"
            };
            ToolTip.SetTip(_context, _address.Scope switch
            {
                EffectScope.Master => "Works on the complete program output",
                EffectScope.Layer => "Works on every clip of this layer",
                EffectScope.Group when nested is not null => $"Processes {nested.Name} and its children separately on each active route",
                EffectScope.Group => "Works on this group before the A/B crossfade",
                _ => clip is null ? "Clip effects belong to a clip" : $"{clip.Name} · starts together with this clip"
            });
            Picker.Destination.Text = _address.Scope switch
            {
                EffectScope.Master => "Master · Program",
                EffectScope.Group => "Group · " + (nested?.Name ?? group?.Name),
                EffectScope.Layer => _context.Text,
                _ => "Clip · " + clip?.Name
            };
            ToolTip.SetTip(Picker.Destination, Picker.Destination.Text);
            var editable = effects is not null && !_engine.PerformanceLocked;
            if (!editable || effects!.Count >= EffectCatalog.MaxPerChain) _pickerFlyout.Hide();
            _enabled.IsEnabled = editable;
            _enabled.IsChecked = _engine.ChainEnabled(_address);
            CatalogButton.IsEnabled = editable && effects!.Count < EffectCatalog.MaxPerChain;
            _paste.IsEnabled = editable && _clipboard is not null;
            _replacePreset.IsEnabled = _appendPreset.IsEnabled = _loadPreset.IsEnabled = editable;
            _savePreset.IsEnabled = effects is not null;
            _empty.IsVisible = effects?.Count is null or 0;
            if (changedTarget || !_shown.SequenceEqual(effects ?? [], ReferenceEqualityComparer.Instance))
            {
                var expanded = _cards.Values.Where(card => card.Expanded).Select(card => card.EffectId).ToHashSet();
                _shown = effects?.ToArray() ?? [];
                _cards.Clear();
                _rows.Children.Clear();
                for (var index = 0; index < _shown.Length; index++)
                {
                    var card = new EffectCard(this, _shown[index], index, _shown.Length, _address) { Expanded = expanded.Contains(_shown[index].Id) };
                    _cards.Add(card.EffectId, card);
                    _rows.Children.Add(card);
                }
            }
            foreach (var card in _cards.Values) card.Refresh(editable);
        }
        finally { _refreshing = false; }
    }

    public void RefreshPerformance()
    {
        if (!IsEffectivelyVisible || _cards.Count == 0) return;
        var frame = _engine.SamplePerformance();
        foreach (var card in _cards.Values) card.RefreshDrivers(frame);
    }

    private void RefreshDriver(Parameter parameter, PerformanceFrame frame)
    {
        var target = parameter.Canonical;
        var moved = _driven.Contains(target);
        var status = moved ? _engine.DriverStatus(target) : null;
        var held = moved && _engine.IsManual(target);
        var live = frame.Read(target, parameter.Bar.Value);
        parameter.Bar.ShowLive(moved && !held ? live : null);
        if (parameter.Status != status)
        {
            parameter.Status = status;
            parameter.Animate.Classes.Set("moving", moved && !held);
            parameter.Animate.Classes.Set("held", held);
            var description = status is null ? "Let a wave, a curve, sound, the clip or a macro move this value"
                : held ? status + " · click to give it back" : "Moved by " + status;
            ToolTip.SetTip(parameter.Animate, description);
            AutomationProperties.SetHelpText(parameter.Bar, status ?? "");
        }
        var mappings = _midiMappings?[target];
        var midi = mappings?.Count() switch
        {
            null or 0 => null,
            1 => MidiMappingsWindow.PickupLabel(_engine.MidiPickupState(mappings!.First(), live)),
            { } count => $"{count} MIDI mappings"
        };
        if (parameter.Midi == midi) return;
        parameter.Midi = midi;
        parameter.Mappings.IsVisible = midi is not null;
        ToolTip.SetTip(parameter.Mappings, midi + "\nClick to see the MIDI controls of this parameter");
    }

    private void OpenAnimation(Parameter parameter)
    {
        var panel = new AnimatePanel(_engine, parameter.Target, parameter.Name, parameter.Bar.Format, () => AudioRequested?.Invoke(), () => PerformanceRequested?.Invoke(parameter.Target));
        var flyout = new Flyout { Content = panel, Placement = PlacementMode.LeftEdgeAlignedTop };
        panel.CloseRequested += flyout.Hide;
        flyout.ShowAt(parameter.Animate);
    }

    /// <summary>All commands of one parameter. Opened with the right mouse button, a long press or Shift+F10.</summary>
    private MenuFlyout OpenParameterMenu(Parameter parameter, bool atPointer)
    {
        var menu = new MenuFlyout();
        void Add(string label, Action run, bool enabled = true)
        {
            var item = Ui.MenuAction(label, run);
            item.IsEnabled = enabled;
            menu.Items.Add(item);
        }
        Add("Type a value…", () => Dispatcher.UIThread.Post(parameter.Bar.OpenEntry));
        Add("Reset to " + parameter.Bar.Format(parameter.Bar.DefaultValue ?? 0), parameter.Bar.Reset);
        menu.Items.Add(new Separator());
        Add("Animate…", () => Dispatcher.UIThread.Post(() => OpenAnimation(parameter)));
        if (_engine.IsManual(parameter.Target)) Add("Let it move again", () => _engine.ResumeDriver(parameter.Target));
        if (_driven.Contains(parameter.Canonical)) Add("Stop animating", () => _engine.RemoveDriver(parameter.Target));
        menu.Items.Add(new Separator());
        Add("Learn MIDI or key", () => _learn(parameter.Target));
        if (parameter.Mappings.IsVisible) Add("MIDI mappings…", () => MidiMappingsRequested?.Invoke(parameter.Canonical));
        menu.ShowAt(parameter.Bar, atPointer);
        return menu;
    }

    private void OpenChoiceMenu(Control anchor, ControlTarget target)
    {
        var menu = new MenuFlyout { Items = { Ui.MenuAction("Learn MIDI or key", () => _learn(target)), Ui.MenuAction("MIDI mappings…", () => MidiMappingsRequested?.Invoke(PerformanceTargets.Canonical(target))) } };
        menu.ShowAt(anchor, true);
    }

    /// <summary>The menu of a parameter by the name of its bar.</summary>
    internal MenuFlyout? OpenParameterMenu(string name) =>
        _cards.Values.Select(card => card.Find(name)).FirstOrDefault(parameter => parameter is not null) is { } found ? OpenParameterMenu(found, false) : null;

    private void OpenColor(Control anchor, EffectDefinition effect, EffectColorField field)
    {
        var panel = new ColorPanel(field.Name, RgbColor.FromEffect(effect, field));
        panel.Changed += color => _engine.SetEffectColor(effect.Id, field, color, $"color:{effect.Id}:{field.Name}");
        panel.Finished += _engine.EndEditGroup;
        var flyout = new Flyout { Content = panel, Placement = PlacementMode.LeftEdgeAlignedTop };
        var sample = Ui.Button("Take it from the picture…", () => { flyout.Hide(); ColorRequested?.Invoke(effect.Id, field); }, "small");
        sample.MinHeight = 36;
        sample.HorizontalAlignment = HorizontalAlignment.Stretch;
        panel.Children.Add(sample);
        flyout.ShowAt(anchor);
    }

    /// <summary>Takes a color of the shown chain from the picture, by the name of its field.</summary>
    internal void PickFromPicture(string name)
    {
        foreach (var effect in _shown)
            if (EffectColors.For(effect).FirstOrDefault(field => field.Name == name) is { } field) { ColorRequested?.Invoke(effect.Id, field); return; }
    }

    // The name of an effect is also the handle that moves it.
    private void WireDrag(Control handle, EffectCard card, int index)
    {
        PointerPressedEventArgs? press = null;
        var origin = default(Point);
        handle.PointerPressed += (_, args) =>
        {
            press = args.Pointer.Type != PointerType.Touch && args.GetCurrentPoint(handle).Properties.IsLeftButtonPressed ? args : null;
            origin = args.GetPosition(handle);
        };
        handle.PointerMoved += (_, args) =>
        {
            if (press is not { } start || Math.Abs(args.GetPosition(handle).Y - origin.Y) < 8) return;
            press = null;
            args.Pointer.Capture(null);
            _ = Drag(start, card);
        };
        handle.PointerReleased += (_, _) => press = null;
        DragDrop.SetAllowDrop(card, true);
        card.AddHandler(DragDrop.DragOverEvent, (_, args) =>
        {
            var valid = args.DataTransfer.TryGetValue(DragFormat) is { } drag && CanDrop(drag);
            args.DragEffects = valid ? DragDropEffects.Move : DragDropEffects.None;
            ShowDrop(valid ? card : null, args.GetPosition(card).Y > card.Bounds.Height / 2);
            args.Handled = true;
        });
        card.AddHandler(DragDrop.DragLeaveEvent, (_, _) => ShowDrop(null, false));
        card.AddHandler(DragDrop.DropEvent, (_, args) =>
        {
            ShowDrop(null, false);
            args.Handled = true;
            if (args.DataTransfer.TryGetValue(DragFormat) is not { } drag || !CanDrop(drag)) return;
            var from = Array.FindIndex(_shown, effect => effect.Id == drag.EffectId);
            var place = index + (args.GetPosition(card).Y > card.Bounds.Height / 2 ? 1 : 0);
            _engine.MoveEffect(_address, drag.EffectId, (place > from ? place - 1 : place) - from);
        });
    }

    private bool CanDrop(EffectDrag drag) => drag.Address == _address && ReferenceEquals(drag.Project, _engine.Project) &&
        drag.LockRevision == _engine.PerformanceLockRevision && !_engine.PerformanceLocked;

    private async Task Drag(PointerPressedEventArgs press, EffectCard card)
    {
        if (_engine.PerformanceLocked || _shown.Length < 2) return;
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(DragFormat, new EffectDrag(_address, card.EffectId, _engine.Project, _engine.PerformanceLockRevision)));
        card.Opacity = .5;
        try { await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Move); }
        catch (Exception error) { Status?.Invoke(error.Message); }
        finally
        {
            card.Opacity = 1;
            ShowDrop(null, false);
        }
    }

    private void ShowDrop(EffectCard? card, bool below)
    {
        if (_dropCard is { } old && !ReferenceEquals(old, card)) (old.BorderBrush, old.BorderThickness) = (CardBorder, new Thickness(1));
        _dropCard = card;
        if (card is null) return;
        card.BorderBrush = DropBorder;
        card.BorderThickness = below ? new Thickness(1, 1, 1, 3) : new Thickness(1, 3, 1, 1);
    }
}
