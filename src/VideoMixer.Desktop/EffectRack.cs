using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

/// <summary>Edits the selected chain while the renderer evaluates the active chains.</summary>
internal sealed class EffectRack : Border
{
    private readonly MixerEngine _engine;
    private readonly Action<ControlTarget> _learn;
    private readonly ComboBox _scope = new() { ItemsSource = new[] { "Clip", "Layer", "Master", "Group A", "Group B" }, SelectedIndex = 0, Width = 86, MinHeight = 40 };
    private readonly ComboBox _catalog = new() { ItemsSource = EffectCatalog.All, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40 };
    private readonly TextBox _search = new() { PlaceholderText = "Find an effect…", MinHeight = 40 };
    private static readonly string[] Categories = ["All effects", "Favorites", "Recent", "Color & grading", "Blur & light", "Key & mask",
        "Motion & timing", "Distortion & geometry", "Texture & stylize", "Custom filters", "Model depth"];
    private readonly ComboBox _category = new() { ItemsSource = Categories, SelectedIndex = 0, MinHeight = 40,
        HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly HashSet<EffectKind> _favorites = [];
    private readonly List<EffectKind> _recent = [];
    private readonly Button _favorite;
    private bool _favoritesLoaded, _loadingFavorites;
    private ILookup<ControlTarget, MidiBinding>? _midiMappings;
    private readonly CheckBox _enabled = new() { Content = "Chain on", IsChecked = true, FontSize = 12 };
    private readonly StackPanel _rows = new() { Spacing = 6 };
    private readonly TextBlock _context = Ui.Text("", 11, StudioColors.Muted);
    private readonly TextBlock _empty = Ui.Help("No effects. Use + Add… to start the chain.");
    private readonly Flyout _catalogFlyout = new(), _chainFlyout = new();
    private readonly Button _add, _paste;
    private readonly ComboBox _presets = new() { ItemsSource = EffectPresetCatalog.All, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40 };
    private readonly Button _replacePreset, _appendPreset, _savePreset, _loadPreset;
    internal ScrollViewer ChainScroll { get; }
    internal Button CatalogButton { get; }
    internal Button ChainActionsButton { get; }
    public event Action<EffectAddress>? SavePresetRequested;
    public event Action<EffectAddress>? LoadPresetRequested;
    public event Action<EffectAddress>? BrowsePresetsRequested;
    public event Action<string>? Status;
    public event Action<Guid, EffectColorSlot>? ColorRequested;
    public event Action<EffectDefinition>? GeometryRequested;
    public event Action<EffectAddress, EffectDefinition>? MaskRequested;
    public event Action<EffectAddress, EffectDefinition>? DisplacementImageRequested;
    public event Action<EffectAddress, EffectDefinition>? LutRequested;
    public event Action<EffectAddress>? IsfRequested;
    public event Action<EffectAddress, EffectDefinition>? CustomPaletteRequested;
    public event Action? BrowseRetroPalettesRequested;
    public event Action<ControlTarget>? PerformanceRequested;
    public event Action<ControlTarget>? MidiMappingsRequested;
    public void RefreshPerformance() { var frame=_engine.SamplePerformance(); foreach(var view in _views.Values)view.RefreshDrivers(frame); }
    private readonly Dictionary<Guid, EffectRow> _views = [];
    private EffectAddress _address = new(EffectScope.Clip);
    private MixerProject? _project;
    private List<EffectDefinition>? _clipboard;
    private Guid _layerId;
    private Guid? _clipId;
    private string _signature = "";
    private bool _refreshing;

    public EffectRack(MixerEngine engine, Action<ControlTarget> learn)
    {
        _engine = engine; _learn = learn;
        Background = Ui.Brush(StudioColors.Surface); BorderBrush = Ui.Brush(StudioColors.Border); BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(6); Padding = new Thickness(8);
        AutomationProperties.SetName(_scope, "Effect chain scope");
        AutomationProperties.SetName(_search, "Find an effect");
        AutomationProperties.SetName(_catalog, "Effect to add");
        AutomationProperties.SetName(_category, "Effect category");
        AutomationProperties.SetName(_presets, "Effect chain preset");
        _scope.SelectionChanged += (_, _) => { if (!_refreshing) Refresh(_layerId, _clipId); };
        _enabled.IsCheckedChanged += (_, _) => { if (!_refreshing) _engine.SetChainEnabled(_address, _enabled.IsChecked == true); };
        _add = Ui.Button("+ Add", AddEffect, "primary");
        _add.MinHeight = 40;
        _favorite = Ui.Button("☆", () => _ = ToggleFavorite(), "small");
        _favorite.MinWidth = _favorite.MinHeight = 40;
        AutomationProperties.SetName(_favorite, "Toggle favorite effect");
        var catalogPanel = Ui.Stack(_search, _category, Ui.Columns("*,Auto,Auto", _catalog, _favorite, _add));
        catalogPanel.Width = 264;
        _catalogFlyout.Content = catalogPanel;
        _catalogFlyout.Opened += (_, _) => { _search.Focus(); _ = LoadFavorites(); };
        CatalogButton = FlyoutButton("+ Add…", "Add an effect", _catalogFlyout);
        _search.TextChanged += (_, _) => FilterCatalog();
        _category.SelectionChanged += (_, _) => FilterCatalog();
        _catalog.SelectionChanged += (_, _) => RefreshCatalogSelection();
        Button ChainAction(string label, Action action) => Ui.Button(label, () => { _chainFlyout.Hide(); action(); }, "small");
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
        var browse = ChainAction("Browse library…", () => BrowsePresetsRequested?.Invoke(_address));
        var browsePalettes = ChainAction("Retro palettes…", () => BrowseRetroPalettesRequested?.Invoke());
        foreach (var button in new[] { copy, _paste, _replacePreset, _appendPreset, _savePreset, _loadPreset, browse, browsePalettes })
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.MinHeight = 40;
        }
        var chainActions = Ui.Stack(Ui.Columns("*,*", copy, _paste), Ui.Text("Presets", 12, StudioColors.Muted, true),
            _presets, Ui.Columns("*,*", _replacePreset, _appendPreset), browse, Ui.Columns("*,*", _savePreset, _loadPreset), browsePalettes);
        chainActions.Width = 264;
        _chainFlyout.Content = chainActions;
        ChainActionsButton = FlyoutButton("•••", "Effect chain actions and presets", _chainFlyout);

        var toolbar = Ui.Columns("Auto,*,Auto,Auto", _scope, _enabled, CatalogButton, ChainActionsButton);
        toolbar.ColumnSpacing = 6;
        var header = Ui.Stack(toolbar, _context);
        header.Spacing = 4;
        ChainScroll = Ui.InspectorScroll(Ui.Stack(_empty, _rows));
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        Ui.Place(layout, header, 0);
        Ui.Place(layout, ChainScroll, 0, 1);
        Child = layout;
        AttachedToVisualTree += (_, _) =>
        {
            _engine.PerformanceLockChanged += RefreshLock;
            _engine.Changed += OnEngineChanged;
            IndexMappings();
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
        if (kind is ChangeKind.Mapping or ChangeKind.Structure or ChangeKind.Effects) IndexMappings();
    }

    private void IndexMappings() => _midiMappings = _engine.Project.MidiBindings
        .Where(binding => binding.Target.EffectId is not null || binding.Target.Action == ControlAction.EffectAmount)
        .ToLookup(binding => _engine.ResolveMidiTarget(binding.Target));

    private static int Category(EffectKind kind) => kind switch
    {
        EffectKind.Blur or EffectKind.Bloom or EffectKind.LightRays or EffectKind.ReliefLight or EffectKind.Halation
            or EffectKind.VintageGlass or EffectKind.AnamorphicStreaks or EffectKind.TiltShift or EffectKind.Vignette
            or EffectKind.LightLeak or EffectKind.DirectionalBlur or EffectKind.RadialBlur => 4,
        EffectKind.AlphaContour or EffectKind.LumaKey or EffectKind.ChromaKey or EffectKind.ShapeMask or EffectKind.ImageMask
            or EffectKind.HandCutout or EffectKind.FrameDifference => 5,
        EffectKind.BeatPulse or EffectKind.BeatMotion or EffectKind.Strobe or EffectKind.Trails or EffectKind.Echo
            or EffectKind.Feedback or EffectKind.BeatMultiEcho or EffectKind.SlitScan or EffectKind.Freeze or EffectKind.BeatStutter
            or EffectKind.MotionParticles => 6,
        EffectKind.Mirror or EffectKind.Zoom or EffectKind.Rotate or EffectKind.Kaleidoscope or EffectKind.Twirl
            or EffectKind.WaveDistortion or EffectKind.Transform or EffectKind.PrismaticShards or EffectKind.ImageParticles
            or EffectKind.FluidWarp or EffectKind.LumaMesh or EffectKind.Displacement => 7,
        EffectKind.Pixelate or EffectKind.Posterize or EffectKind.Threshold or EffectKind.EdgeDetect or EffectKind.Halftone
            or EffectKind.Scanlines or EffectKind.Crt or EffectKind.Vhs or EffectKind.VhsGlitch or EffectKind.Dither1Bit or EffectKind.FilmGrain
            or EffectKind.ContourLines or EffectKind.PixelSorting or EffectKind.RetroPalette => 8,
        EffectKind.IsfFilter => 9,
        _ when ModelDepthEffects.Supports(kind) => 10,
        _ => 3
    };

    private void FilterCatalog()
    {
        var selected = (_catalog.SelectedItem as EffectDescriptor)?.Kind;
        var query = (_search.Text ?? "").Trim();
        var options = _category.SelectedIndex switch
        {
            1 => EffectCatalog.All.Where(effect => _favorites.Contains(effect.Kind)),
            2 => _recent.Select(EffectCatalog.Get),
            > 2 => EffectCatalog.All.Where(effect => Category(effect.Kind) == _category.SelectedIndex),
            _ => EffectCatalog.All
        };
        var matches = options.Where(effect => (effect.Name+" "+effect.Description).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        _catalog.ItemsSource = matches;
        _catalog.SelectedItem = matches.FirstOrDefault(effect => effect.Kind == selected) ?? matches.FirstOrDefault();
        RefreshCatalogSelection();
    }

    private void RefreshCatalogSelection()
    {
        var item = _catalog.SelectedItem as EffectDescriptor;
        var favorite = item is not null && _favorites.Contains(item.Kind);
        _add.IsEnabled = CatalogButton?.IsEnabled == true && item is not null;
        _favorite.Content = favorite ? "★" : "☆";
        _favorite.IsEnabled = item is not null && _favoritesLoaded && !_loadingFavorites;
        ToolTip.SetTip(_favorite, favorite ? "Remove from favorites" : "Add to favorites");
    }

    private static string FavoritesPath => Path.Combine(Path.GetDirectoryName(AppLog.FilePath)!, "effect-favorites.json");

    private async Task LoadFavorites()
    {
        if (_favoritesLoaded || _loadingFavorites) return;
        _loadingFavorites = true;
        try
        {
            _favorites.UnionWith(await EffectCatalogPreferences.ReadFavoritesAsync(FavoritesPath));
            _favoritesLoaded = true;
        }
        catch (Exception error) { Status?.Invoke("Effect favorites · " + error.Message); }
        finally
        {
            _loadingFavorites = false;
            FilterCatalog();
        }
    }

    private async Task ToggleFavorite()
    {
        if (!_favoritesLoaded || _loadingFavorites || _catalog.SelectedItem is not EffectDescriptor item) return;
        var next = _favorites.ToHashSet();
        if (!next.Add(item.Kind)) next.Remove(item.Kind);
        _loadingFavorites = true;
        RefreshCatalogSelection();
        try
        {
            await EffectCatalogPreferences.SaveFavoritesAsync(FavoritesPath, next);
            _favorites.Clear();
            _favorites.UnionWith(next);
            FilterCatalog();
        }
        catch (Exception error) { Status?.Invoke("Effect favorites · " + error.Message); }
        finally { _loadingFavorites = false; RefreshCatalogSelection(); }
    }

    private static Button FlyoutButton(string label, string name, PopupFlyoutBase flyout)
    {
        flyout.Placement = PlacementMode.BottomEdgeAlignedRight;
        var button = new Button { Content = label, Flyout = flyout, MinHeight = 40, MinWidth = 40,
            Padding = new Thickness(8, 4), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        return button;
    }

    private void AddEffect()
    {
        if (_catalog.SelectedItem is not EffectDescriptor item) return;
        if (item.Kind == EffectKind.IsfFilter)
        {
            _catalogFlyout.Hide();
            IsfRequested?.Invoke(_address);
            return;
        }
        if (_engine.AddEffect(_address, item.Kind) is not { } effect) return;
        RememberAdded(effect);
    }

    internal void RememberAdded(EffectDefinition effect)
    {
        var item = EffectCatalog.Get(effect.Kind);
        _recent.Remove(item.Kind);
        _recent.Insert(0, item.Kind);
        if (_recent.Count > 12) _recent.RemoveAt(12);
        if (_category.SelectedIndex == 2) FilterCatalog();
        _catalogFlyout.Hide();
        var project = _engine.Project;
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(project, _engine.Project) && _views.TryGetValue(effect.Id, out var row) && row.IsEffectivelyVisible)
                row.FocusAmount();
        }, DispatcherPriority.Loaded);
    }

    private void RefreshLock() => Refresh(_layerId, _clipId);
    private void ApplyPreset(bool append)
    {
        if (_engine.PerformanceLocked) return;
        if (_presets.SelectedItem is not EffectPreset preset) return;
        Status?.Invoke(_engine.ApplyEffectPreset(_address, preset, append)
            ? (append ? "Appended " : "Applied ")+preset.Name+" · Undo available"
            : $"Preset did not fit: maximum {EffectCatalog.MaxPerChain} effects per chain. Nothing changed.");
    }
    private void Copy()
    {
        _clipboard = _engine.EffectsAt(_address)?.Select(e => e.Duplicate()).ToList();
        Refresh(_layerId, _clipId);
    }
    public void SelectScope(EffectScope scope) => _scope.SelectedIndex = (int)scope;
    public void Refresh(Guid layerId, Guid? clipId)
    {
        _refreshing = true;
        try
        {
            _layerId = layerId; _clipId = clipId;
            var show = _engine.Project.Show;
            var group = _scope.SelectedIndex switch
            {
                3 => show.A,
                4 => show.B,
                _ => null
            };
            var address = _scope.SelectedIndex switch
            {
                (int)EffectScope.Master => new EffectAddress(EffectScope.Master),
                (int)EffectScope.Layer => new EffectAddress(EffectScope.Layer, layerId),
                _ when group is not null => new EffectAddress(EffectScope.Group, GroupId: group.Id),
                _ => new EffectAddress(EffectScope.Clip, layerId, clipId)
            };
            var changedTarget = address != _address || !ReferenceEquals(_project, _engine.Project);
            if (changedTarget)
            {
                _address = address;
                _project = _engine.Project;
                _catalogFlyout.Hide();
                _chainFlyout.Hide();
                ChainScroll.Offset = default;
            }
            var layer = _engine.Find(layerId);
            var clip = layer?.Clips.FirstOrDefault(c => c?.Id == clipId);
            var effects = _engine.EffectsAt(_address);
            _context.Text = _address.Scope switch
            {
                EffectScope.Master => "Live on the complete program output",
                EffectScope.Layer => $"{layer?.Name} · applies to every clip",
                EffectScope.Group => $"{group!.Name} · {(_engine.Project.Mode == SetMode.Vj && show.CrossfadeEnabled ? "Before the A/B crossfade" : "Active with A/B mixing in VJ mode")}",
                _ => clip is null ? "Select a populated clip slot" : $"{clip.Name} · launches with this clip"
            };
            ToolTip.SetTip(_context, _context.Text);
            var editable = effects is not null && !_engine.PerformanceLocked;
            _enabled.IsEnabled = editable; _enabled.IsChecked = _engine.ChainEnabled(_address);
            CatalogButton.IsEnabled = editable && effects!.Count < EffectCatalog.MaxPerChain;
            RefreshCatalogSelection();
            _paste.IsEnabled = editable && _clipboard is not null;
            _replacePreset.IsEnabled = _appendPreset.IsEnabled = _loadPreset.IsEnabled = editable;
            _savePreset.IsEnabled = effects is not null;
            _empty.IsVisible = effects?.Count is null or 0;
            var signature = string.Join(',', effects?.Select(e => e.Id) ?? []);
            if (changedTarget || signature != _signature)
            {
                var expanded = _views.Where(v => v.Value.ParametersExpanded).Select(v => v.Key).ToHashSet();
                _signature = signature; _views.Clear(); _rows.Children.Clear();
                if (effects is not null)
                    for (var i = 0; i < effects.Count; i++)
                    {
                        var row = new EffectRow(this, effects[i], i, effects.Count, _address);
                        row.ParametersExpanded = expanded.Contains(effects[i].Id);
                        _views.Add(effects[i].Id, row); _rows.Children.Add(row);
                    }
            }
            foreach (var effect in effects ?? []) _views[effect.Id].Refresh(effect,editable);
        }
        finally { _refreshing = false; }
    }

    private sealed class EffectRow : Border
    {
        private readonly CheckBox _on;
        private readonly Slider _amount = new() { Minimum = 0, Maximum = 1 };
        private readonly Slider _mix = new() { Minimum = 0, Maximum = 1 };
        private readonly TextBlock _amountValue = Ui.Text("", 12, StudioColors.Text);
        private readonly TextBlock _mixValue = Ui.Text("", 12, StudioColors.Text);
        private readonly List<Action<EffectDefinition>> _parameterRefresh = [];
        private readonly List<Action<PerformanceFrame>> _driverRefresh=[];
        private readonly List<Control> _editingControls = [];
        private bool _editable = true;
        public void RefreshDrivers(PerformanceFrame frame) { foreach(var refresh in _driverRefresh)refresh(frame); }
        private readonly Expander _extras;
        private readonly StackPanel _mainParameters;
        public bool ParametersExpanded { get => _extras.IsExpanded; set => _extras.IsExpanded = value; }
        public void FocusAmount()
        {
            _mainParameters.BringIntoView();
            _amount.Focus(NavigationMethod.Tab);
        }
        public EffectRow(EffectRack rack, EffectDefinition effect, int index, int count, EffectAddress address)
        {
            Padding = new Thickness(8); CornerRadius = new CornerRadius(6); Background = Ui.Brush(StudioColors.Raised);
            var descriptor = EffectCatalog.Get(effect.Kind);
            if (effect.Isf is { } shader) descriptor = descriptor with { Name = shader.Name };
            var mixLabel = effect.Kind == EffectKind.HandCutout ? "Opacity" : "Wet / dry";
            Ui.ConfigureFader(_amount,descriptor.Name+" amount"); Ui.ConfigureFader(_mix,descriptor.Name+" "+mixLabel);
            _on = new CheckBox { Content = Ui.Text($"{index+1:00}  {descriptor.Name}",12), FontSize = 12 };
            AutomationProperties.SetName(_on, $"Enable {descriptor.Name}");
            ToolTip.SetTip(_on, descriptor.Name + "\n" + descriptor.Description);
            _on.IsCheckedChanged += (_, _) => { if (!rack._refreshing && _on.IsChecked != effect.Enabled) rack._engine.EditEffect(new(ControlAction.EffectEnabled, address.LayerId, EffectId: effect.Id)); };
            _amount.PropertyChanged += (_, e) => { if (!rack._refreshing && e.Property == Slider.ValueProperty) rack._engine.EditEffect(new(ControlAction.EffectParameter, address.LayerId, EffectId: effect.Id), _amount.Value); };
            _mix.PropertyChanged += (_, e) => { if (!rack._refreshing && e.Property == Slider.ValueProperty) rack._engine.EditEffect(new(ControlAction.EffectMix, address.LayerId, EffectId: effect.Id), _mix.Value); };
            foreach (var slider in new[] { _amount, _mix })
            {
                slider.AddHandler(InputElement.PointerReleasedEvent, (_, _) => rack._engine.EndEditGroup(), RoutingStrategies.Bubble, handledEventsToo: true);
                slider.AddHandler(InputElement.KeyUpEvent, (_, _) => rack._engine.EndEditGroup(), RoutingStrategies.Bubble, handledEventsToo: true);
            }
            var menu = new MenuFlyout();
            var up = Ui.MenuAction("Move up", () => rack._engine.MoveEffect(address, effect.Id, -1)); up.IsEnabled = index > 0;
            var down = Ui.MenuAction("Move down", () => rack._engine.MoveEffect(address, effect.Id, 1)); down.IsEnabled = index < count-1;
            var remove = Ui.MenuAction("Remove effect", () => rack._engine.RemoveEffect(address, effect.Id));
            _editingControls.AddRange([_on,remove]);
            if (up.IsEnabled) _editingControls.Add(up);
            if (down.IsEnabled) _editingControls.Add(down);
            var openActions = FlyoutButton("•••", descriptor.Name + " actions", menu);
            _editingControls.Add(openActions);
            var header = Ui.Columns("*,Auto", _on, openActions);

            static void SizeParameterButton(Button button)
            {
                button.MinWidth = 44;
                button.MinHeight = 40;
                button.Padding = new Thickness(6, 2);
                button.FontSize = 11;
            }
            Control Parameter(string name, Slider slider, TextBlock value, ControlAction action, string? key = null)
            {
                var label = Ui.Text(name, 11, StudioColors.Muted);
                var learn = Ui.Button("Learn", () => rack._learn(new(action, address.Scope == EffectScope.Master ? null : address.LayerId, EffectId: effect.Id, ParameterKey:key)), "small");
                _editingControls.AddRange([slider,learn]);
                slider.IsEnabled = learn.IsEnabled = _editable;
                slider.MinHeight = slider.Height = 40;
                SizeParameterButton(learn);
                ToolTip.SetTip(learn, "MIDI learn: " + descriptor.Name + " / " + name);
                AutomationProperties.SetName(learn, $"Learn MIDI for {descriptor.Name} / {name}");
                ToolTip.SetTip(slider,name); value.HorizontalAlignment = HorizontalAlignment.Right;
                var target=new ControlTarget(action,EffectId:effect.Id,ParameterKey:key);
                var drive=Ui.Button("Drive",()=>rack.PerformanceRequested?.Invoke(target),"small");
                SizeParameterButton(drive);
                ToolTip.SetTip(drive,"Assign a macro or LFO to this fixed parameter");
                AutomationProperties.SetName(drive, $"Assign a driver to {descriptor.Name} / {name}");
                var effective = Ui.Text("", 10, StudioColors.Accent);
                var openMappings = Ui.Button("MIDI…", () => rack.MidiMappingsRequested?.Invoke(target), "small");
                SizeParameterButton(openMappings);
                AutomationProperties.SetName(openMappings, $"Show MIDI mappings for {descriptor.Name} / {name}");
                ToolTip.SetTip(openMappings, "Inspect the learned MIDI controls for this parameter");
                openMappings.IsVisible = false;
                effective.IsVisible = false;
                _driverRefresh.Add(frame =>
                {
                    if (!slider.IsEffectivelyVisible || !slider.IsAttachedToVisualTree()) return;
                    var owner = rack._engine.DriverStatus(target);
                    var baseValue = action == ControlAction.EffectMix ? effect.Mix : EffectParameters.Read(effect, key);
                    var live = frame.Read(target, baseValue);
                    var mappings = rack._midiMappings?[target];
                    var count = mappings?.Count() ?? 0;
                    openMappings.IsVisible = count > 0;
                    effective.IsVisible = owner != "Manual" || openMappings.IsVisible;
                    if (!effective.IsVisible) return;
                    var formatted = key is not null ? EffectParameters.Get(effect, key)!.Format(live) : $"{live:P0}";
                    var midi = count switch
                    {
                        0 => "",
                        1 => " · " + MidiMappingsWindow.PickupLabel(rack._engine.MidiPickupState(mappings!.First(), live)),
                        _ => $" · {count} MIDI mappings"
                    };
                    var description = $"Live {formatted} · {owner}{midi}";
                    if (effective.Text == description) return;
                    effective.Text = description;
                    ToolTip.SetTip(effective, description);
                    AutomationProperties.SetHelpText(effective, description);
                });
                var controls = Ui.Columns("*,Auto,Auto", slider, learn, drive);
                controls.ColumnSpacing = 6;
                var block = Ui.Stack(Ui.Columns("*,Auto", label, value), Ui.Columns("*,Auto", effective, openMappings), controls);
                block.Spacing = 0;
                return block;
            }
            var clone = Ui.MenuAction("Clone", () => rack._engine.DuplicateEffect(address, effect.Id));
            clone.IsEnabled = count < EffectCatalog.MaxPerChain;
            if (clone.IsEnabled) _editingControls.Add(clone);
            var parameters = Ui.Stack();
            var chooseColor = Ui.Button("Choose color…",() => rack.ColorRequested?.Invoke(effect.Id, EffectColorSlot.Source),"small");
            _editingControls.Add(chooseColor);
            chooseColor.MinHeight = 40;
            chooseColor.IsVisible = effect.Kind == EffectKind.ChromaKey;
            chooseColor.HorizontalAlignment = HorizontalAlignment.Stretch;
            if (effect.Kind == EffectKind.ChromaKey)
            {
                var color = new Border { Width = 28,Height = 24,CornerRadius = new CornerRadius(4),BorderThickness = new Thickness(1),BorderBrush = Ui.Brush(StudioColors.Muted) };
                var colorCode = Ui.Text("",12,StudioColors.Muted);
                parameters.Children.Add(Ui.Columns("*,Auto",colorCode,color));
                _parameterRefresh.Add(e => {
                    var rgb = RgbColor.FromEffect(e);
                    colorCode.Text = "Key color · " + rgb.Hex;
                    color.Background = Ui.Brush(rgb.Hex);
                });
            }

            Control ColorButton(string label, EffectColorSlot slot)
            {
                var button = Ui.Button(label, () => rack.ColorRequested?.Invoke(effect.Id, slot), "small");
                button.MinHeight = 40;
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                var swatch = new Border { Width = 24, Height = 20, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1),
                    BorderBrush = Ui.Brush(StudioColors.Muted), VerticalAlignment = VerticalAlignment.Center };
                var code = Ui.Text("", 11, StudioColors.Muted);
                button.Content = Ui.Columns("Auto,*,Auto", swatch, Ui.Text(label, 12), code);
                AutomationProperties.SetName(button, label);
                ToolTip.SetTip(button, "Sample the effect input or enter a color.");
                _editingControls.Add(button);
                _parameterRefresh.Add(e =>
                {
                    var color = RgbColor.FromEffect(e, slot);
                    swatch.Background = Ui.Brush(color.Hex);
                    code.Text = color.Hex;
                });
                return button;
            }
            Control BuildParameter(EffectParameterDescriptor parameter)
            {
                var target = new ControlTarget(ControlAction.EffectParameter,address.Scope == EffectScope.Master ? null : address.LayerId,
                    EffectId:effect.Id,ParameterKey:parameter.Key);
                if (parameter.Type == EffectParameterType.Choice)
                {
                    var choice = new ComboBox { ItemsSource = parameter.Choices, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40 };
                    AutomationProperties.SetName(choice,descriptor.Name+" / "+parameter.Label);
                    choice.SelectionChanged += (_,_) => { if (!rack._refreshing && choice.SelectedIndex >= 0) {
                        rack._engine.EndEditGroup(); rack._engine.EditEffect(target,choice.SelectedIndex/(double)(parameter.Choices!.Length-1)); rack._engine.EndEditGroup(); } };
                    _parameterRefresh.Add(e => choice.SelectedIndex = (int)Math.Round(e.Parameter(parameter.Key)*(parameter.Choices!.Length-1)));
                    var learnChoice = Ui.Button("Learn",() => rack._learn(target),"small");
                    SizeParameterButton(learnChoice);
                    AutomationProperties.SetName(learnChoice, $"Learn MIDI for {descriptor.Name} / {parameter.Label}");
                    _editingControls.AddRange([choice,learnChoice]);
                    var field = Ui.Field(parameter.Label,Ui.Columns("*,Auto",choice,learnChoice));
                    if (effect.Kind == EffectKind.RetroPalette && parameter.Key == "palette")
                        _parameterRefresh.Add(e => field.IsVisible = e.CustomPalette is null);
                    return field;
                }

                var slider = new Slider { Minimum = 0, Maximum = 1, Value = effect.Parameter(parameter.Key) };
                var value = Ui.Text(parameter.Format(slider.Value),12,StudioColors.Text);
                Ui.ConfigureFader(slider,descriptor.Name+" / "+parameter.Label);
                slider.PropertyChanged += (_,args) => { if (!rack._refreshing && args.Property == Slider.ValueProperty) rack._engine.EditEffect(target,slider.Value); };
                slider.AddHandler(InputElement.PointerReleasedEvent,(_,_) => rack._engine.EndEditGroup(),RoutingStrategies.Bubble,handledEventsToo:true);
                slider.AddHandler(InputElement.KeyUpEvent,(_,_) => rack._engine.EndEditGroup(),RoutingStrategies.Bubble,handledEventsToo:true);
                _parameterRefresh.Add(e => { slider.Value = e.Parameter(parameter.Key); value.Text = parameter.Format(slider.Value); });
                return Parameter(parameter.Label,slider,value,ControlAction.EffectParameter,parameter.Key);
            }

            var parameterDescriptors = EffectParameters.For(effect);
            var parametersHeader = "Parameters · " + parameterDescriptors.Count;
            if (effect.Kind == EffectKind.ColorCurves)
            {
                var channel = new ComboBox { ItemsSource = ColorCurves.Channels, SelectedIndex = 0, MinHeight = 40,
                    HorizontalAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(channel, "Color curve channel");
                var graph = new CurveEditor();
                _editingControls.AddRange([channel, graph]);
                var current = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
                var editors = new Control?[ColorCurves.Channels.Count];
                void ShowChannel()
                {
                    if (channel.SelectedItem is not string selected || channel.SelectedIndex < 0) return;
                    var index = channel.SelectedIndex;
                    current.Content = editors[index] ??= Ui.Stack(Enumerable.Range(0, ColorCurves.PointCount)
                        .Select(point => BuildParameter(EffectParameters.Get(effect.Kind, ColorCurves.Key(selected, point))!)).ToArray());
                    graph.Refresh(selected, effect);
                }
                channel.SelectionChanged += (_, _) => ShowChannel();
                graph.Edited += (point, level) =>
                {
                    if (channel.SelectedItem is string selected)
                        rack._engine.EditEffect(new(ControlAction.EffectParameter, address.LayerId, EffectId: effect.Id,
                            ParameterKey: ColorCurves.Key(selected, point)), level);
                };
                graph.EditFinished += rack._engine.EndEditGroup;
                _parameterRefresh.Add(value =>
                {
                    if (channel.SelectedItem is string selected) graph.Refresh(selected, value);
                });
                ShowChannel();
                parameters.Children.Add(Ui.Field("Channel", channel));
                parameters.Children.Add(graph);
                parameters.Children.Add(current);
                foreach (var maskParameter in parameterDescriptors.Skip(ColorCurves.Parameters.Count))
                    parameters.Children.Add(BuildParameter(maskParameter));
                parametersHeader = "Edit curves";
            }
            else if (effect.Kind == EffectKind.HslColorMixer)
            {
                var bands = HslColorMixer.Bands;
                var range = new ComboBox { ItemsSource = bands, SelectedIndex = 0, MinHeight = 40,
                    HorizontalAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(range, "HSL Color Mixer / Color range");
                var editors = new Control?[bands.Length];
                var current = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
                void ShowRange()
                {
                    var index = range.SelectedIndex;
                    if (index >= 0)
                        current.Content = editors[index] ??= Ui.Stack(bands[index].Parameters.Select(BuildParameter).ToArray());
                }
                range.SelectionChanged += (_, _) => ShowRange();
                ShowRange();
                parameters.Children.Add(Ui.Field("Color range", range));
                parameters.Children.Add(current);
                parameters.Children.Add(BuildParameter(HslColorMixer.SkinProtection));
                parametersHeader = "Color ranges";
            }
            else if (effect.Kind == EffectKind.ColorReplace)
            {
                foreach (var parameter in parameterDescriptors.Where(parameter => parameter.Key != "softness"))
                    parameters.Children.Add(BuildParameter(parameter));
                parametersHeader = "RGB controls";
            }
            else
                foreach (var parameter in parameterDescriptors)
                    parameters.Children.Add(BuildParameter(parameter));
            _extras = new Expander { Header = parametersHeader, Content = parameters, IsExpanded = false,
                HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = parameters.Children.Count > 0 };
            var reset = Ui.MenuAction("Reset", () => rack._engine.ResetEffect(effect.Id));
            var learnOnOff = Ui.MenuAction("Learn on/off", () => rack._learn(new(ControlAction.EffectEnabled,
                address.Scope == EffectScope.Master ? null : address.LayerId, EffectId: effect.Id)));
            _editingControls.AddRange([reset,learnOnOff]);
            foreach (var item in new[] { up, down, clone, reset, learnOnOff, remove }) menu.Items.Add(item);
            _mainParameters = Ui.Stack(header,
                Parameter(descriptor.Parameter, _amount, _amountValue, ControlAction.EffectParameter),
                Parameter(mixLabel, _mix, _mixValue, ControlAction.EffectMix));
            _mainParameters.Spacing = 4;
            if (effect.Kind == EffectKind.ColorReplace)
            {
                _mainParameters.Children.Add(BuildParameter(EffectParameters.Get(effect, "softness")!));
                _mainParameters.Children.Add(ColorButton("Source color", EffectColorSlot.Source));
                _mainParameters.Children.Add(ColorButton("Replacement color", EffectColorSlot.Replacement));
            }
            if (EffectGeometry.Supports(effect.Kind))
            {
                var position = Ui.Button("Position on image…", () => rack.GeometryRequested?.Invoke(effect), "small");
                position.MinHeight = 40;
                _editingControls.Add(position);
                _mainParameters.Children.Add(position);
            }
            if (EffectParameters.SupportsImageMask(effect.Kind))
            {
                var name = Ui.Text("", 11, StudioColors.Muted);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var choose = Ui.Button("Choose PNG mask…", () => rack.MaskRequested?.Invoke(address, effect), "small");
                var clear = Ui.Button("Clear", () => rack._engine.SetEffectImageMask(address, effect, effect.ImageMask, null), "small");
                choose.MinHeight = clear.MinHeight = 40;
                AutomationProperties.SetName(clear, "Clear mask image");
                _editingControls.AddRange([choose, clear]);
                _parameterRefresh.Add(value =>
                {
                    name.Text = value.ImageMask?.Name ?? (effect.Kind == EffectKind.ImageMask ? "Choose a PNG to activate the mask" : "Optional grade mask");
                    ToolTip.SetTip(name, value.ImageMask?.Name);
                    clear.IsVisible = value.ImageMask is not null;
                });
                _mainParameters.Children.Add(Ui.Stack(name, Ui.Columns("*,Auto", choose, clear)));
            }
            if (effect.Kind == EffectKind.Displacement)
            {
                var generators = new ComboBox { ItemsSource = DisplacementMap.Generators, PlaceholderText = "Generator map…",
                    HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40 };
                AutomationProperties.SetName(generators, "Displacement generator");
                generators.SelectionChanged += (_, _) =>
                {
                    if (!rack._refreshing && generators.SelectedItem is string generator)
                        rack._engine.SetEffectDisplacementMap(address, effect, effect.DisplacementMap, new(null, generator));
                };
                var choose = Ui.Button("Choose map image…", () => rack.DisplacementImageRequested?.Invoke(address, effect), "small");
                var clear = Ui.Button("Clear", () => rack._engine.SetEffectDisplacementMap(address, effect, effect.DisplacementMap, null), "small");
                choose.MinHeight = clear.MinHeight = 40;
                AutomationProperties.SetName(clear, "Clear displacement map");
                var status = Ui.Text("", 11, StudioColors.Muted);
                status.TextTrimming = TextTrimming.CharacterEllipsis;
                _editingControls.AddRange([generators, choose, clear]);
                _parameterRefresh.Add(value =>
                {
                    var map = value.DisplacementMap;
                    generators.SelectedItem = map?.Generator;
                    status.Text = map?.Image is { } image ? $"Map · {image.Name}" : "Choose an image or generator as the map.";
                    status.IsVisible = map?.Generator is null;
                    ToolTip.SetTip(status, status.Text);
                    clear.IsVisible = map is not null;
                });
                _mainParameters.Children.Add(Ui.Stack(status, Ui.Columns("*,Auto", choose, clear), generators));
            }
            if (effect.Kind == EffectKind.RetroPalette)
            {
                var name = Ui.Text("", 11, StudioColors.Muted);
                var choose = Ui.Button("Custom palette…", () => rack.CustomPaletteRequested?.Invoke(address, effect), "small");
                var system = Ui.Button("Use system palette", () =>
                    rack._engine.SetEffectRetroPalette(address, effect, effect.CustomPalette, null), "small");
                choose.MinHeight = system.MinHeight = 40;
                _editingControls.AddRange([choose, system]);
                _parameterRefresh.Add(value =>
                {
                    name.IsVisible = system.IsVisible = value.CustomPalette is not null;
                    name.Text = value.CustomPalette?.Name;
                    ToolTip.SetTip(name, value.CustomPalette?.Name);
                });
                _mainParameters.Children.Add(Ui.Stack(name, Ui.Columns("*,Auto", choose, system)));
            }
            if (effect.Kind == EffectKind.CubeLut)
            {
                var name = Ui.Text("", 11, StudioColors.Muted);
                var choose = Ui.Button("Choose .cube…", () => rack.LutRequested?.Invoke(address, effect), "small");
                var clear = Ui.Button("Clear", () => rack._engine.SetEffectLut(address, effect, effect.Lut, null), "small");
                choose.MinHeight = clear.MinHeight = 40;
                AutomationProperties.SetName(clear, "Clear 3D LUT");
                _editingControls.AddRange([choose, clear]);
                _parameterRefresh.Add(value =>
                {
                    name.Text = value.Lut is { } lut ? $"{lut.Name} · {lut.Size}³" : "Choose a 3D .cube table";
                    ToolTip.SetTip(name, value.Lut?.Name);
                    clear.IsVisible = value.Lut is not null;
                });
                _mainParameters.Children.Add(Ui.Stack(name, Ui.Columns("*,Auto", choose, clear)));
            }
            Child = Ui.Stack(_mainParameters, chooseColor, _extras);
        }
        public void Refresh(EffectDefinition effect,bool editable)
        {
            if (_editable != editable)
            {
                _editable = editable;
                foreach (var control in _editingControls) control.IsEnabled = editable;
            }
            _on.IsChecked = effect.Enabled; _amount.Value = effect.Amount; _mix.Value = effect.Mix;
            _amountValue.Text = $"{effect.Amount:P0}"; _mixValue.Text = $"{effect.Mix:P0}";
            if (effect.Kind == EffectKind.Transform) _amountValue.Text = $"{Math.Pow(4,2*(effect.Amount-.5))*100:0.#}%";
            foreach (var refresh in _parameterRefresh) refresh(effect);
            Opacity = effect.Enabled ? 1 : .55;
        }
    }
}
