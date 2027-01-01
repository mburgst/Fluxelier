using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;
using Fluxelier.Midi;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly MixerEngine _engine = new();
    private readonly MediaPool _media;
    private readonly MidiService _midi = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly MixerSurface _preview;
    private readonly ThumbnailCache _thumbnails;
    private DateTime _nextThumbnailRefresh;
    private readonly StackPanel _rows = new() { Spacing = 6 };
    private ScrollViewer _matrixScroll = null!;
    private readonly Dictionary<Guid, LayerRow> _rowViews = [];
    private const double NormalThumbnailOpacity = .95;
    private const double BoothThumbnailOpacity = .50;
    private readonly ToggleButton _boothButton = new() { Content = "Booth view" };
    private readonly Border _programDimmer = new() { Background = Brushes.Black, Opacity = .54, IsHitTestVisible = false, IsVisible = false };
    private readonly TextBlock _programHeading = Ui.Text("Program", 14, StudioColors.Text, true);
    private readonly TextBlock _status = Ui.Text("Ready", 12, StudioColors.Muted);
    private readonly TextBlock _midiStatus = Ui.Text("Connect controllers, then refresh", 11, StudioColors.Muted);
    private readonly TextBlock _fps = Ui.Text("GPU initializing", 11, StudioColors.Muted);
    private readonly TextBlock _selected = Ui.Text("Select a clip", 18, bold: true);
    private readonly TextBlock _source = Ui.Text("", 11, StudioColors.Muted);
    private readonly TextBlock _sessionName = Ui.Text("Untitled session", 22, bold: true);
    private readonly TextBlock _matrixClipContext = Ui.Text("", 12, StudioColors.Muted);
    private readonly TextBlock _learnStatus = Ui.Text("", 11, StudioColors.Muted);
    private readonly ValueBar _master = new("Master") { Value = 1, DefaultValue = 1, Height = 44, MinHeight = 44 };
    private readonly EffectRack _effectRack;
    private const int ClipTab = 0, EffectsTab = 1, MacrosTab = 2, MediaTab = 3, AudioTab = 4, MidiTab = 5, SetTab = 6;
    private readonly TabControl _inspector = new();
    // Header, padding and a 16:9 image over the full width of the 336-pixel side column.
    // The picture fills the width of its column at this height.
    private double ProgramCardHeight => 224 + (_inspectorWidth - NarrowInspector) * 9 / 16;
    private const double InspectorHeight = 490;
    private readonly ToggleButton _collapseInspector = new() { Content = "Hide inspector" };
    private readonly MenuItem _compactMatrix = new() { Header = "Compact tiles" };
    private readonly ComboBox _resolution = new()
    {
        ItemsSource = new[] { "360p · light", "720p · HD", "1080p · Full HD", "4K · source detail" }, SelectedIndex = 0, Width = 142
    };
    private readonly Button _pause;
    private readonly ComboBox _blend = new() { ItemsSource = BlendCatalog.All, MinHeight = 40, MaxDropDownHeight = 360, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _color = new() { ItemsSource = PadColors.Choices.Select(c => c.Name).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _blackout;
    private readonly Button _masterFx;
    private readonly DispatcherTimer _heartbeat;
    private Guid _selectedLayer;
    private int _selectedSlot;
    private ControlTarget? _learnTarget;
    private long _nextLookMorphRefresh;
    private bool _updating;
    private bool _closing;
    private Window? _outputWindow;
    private MixerSurface? _outputSurface;
    private string? _projectPath;
    private bool _dirty;
    private long _revision;
    private bool _confirmingClose;
    private bool _fileDialogOpen;
    private bool _boothMode;
    private string? _lastLiveError;

    public MainWindow()
    {
        _media = Program.SmokeReport is null ? new() : new(_testLiveCapture = new());
        _media.PreferHardwareDecoding = _settings.PreferHardwareDecoding;
        AppLog.Write("Building mixer window");
        Title = $"{Program.ProductName} {Program.Version} · Live visual instrument";
        Width = 1460; Height = 930; MinWidth = 1100; MinHeight = 720;
        WindowState = WindowState.Maximized;
        _engine.ReadClipPlace = layer => _media.PassTime(layer)?.Place;
        _engine.SeedDemo();
        try
        {
            if (DemoLibrary.FindDirectory() is { } demos) _engine.Load(DemoLibrary.CreateStarterProject(demos));
            else _status.Text = "Demo files missing · generators ready · run scripts/Generate-Demos.ps1 to add the media pack";
        }
        catch (Exception error) when (error is IOException or System.Text.Json.JsonException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        { AppLog.Write("Demo pack unavailable: "+error.Message); _status.Text = "Demo pack unavailable · generators ready · "+error.Message; }
        _selectedLayer = _engine.Project.Layers[0].Id;
        _preview = new MixerSurface(_engine, _media, _clock)
        {
            RenderPixelLimit = 960 * 540, OptimizeProgramPreview = true, OutputNeedsRenderTime = OutputNeedsRenderTime
        };
        _thumbnails = new(_preview, _media.FfmpegPath);
        _thumbnails.Changed += () => { foreach (var row in _rowViews.Values) row.RefreshThumbnails(); _browser.RefreshPosters(); _showWindow?.RefreshPosters(); _playlistsWindow?.RefreshPosters(); RefreshInspectorPreview(); };
        _blackout = Ui.Button("Blackout", () => _engine.Execute(new(ControlAction.Blackout)), "blackout");
        _blackout.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(_blackout, "Toggle blackout in the mixer (F12).");
        AutomationProperties.SetName(_boothButton, "Booth view");
        ToolTip.SetTip(_boothButton, "Dim the Program preview and clip thumbnails on this screen.");
        _boothButton.IsCheckedChanged += (_, _) => SetBoothView(_boothButton.IsChecked == true);
        AutomationProperties.SetName(_performanceLock, "Performance edit lock");
        ToolTip.SetTip(_performanceLock, "Protect the set from accidental edits during a show.");
        _performanceLock.IsCheckedChanged += (_, _) => _engine.SetPerformanceLocked(_performanceLock.IsChecked == true);
        _master.PropertyChanged += (_, args) => { if (!_updating && args.Property == Slider.ValueProperty) _engine.Execute(new(ControlAction.MasterOpacity), _master.Value); };
        _effectRack = new(_engine, Learn);
        _effectRack.SavePresetRequested += address => _ = SaveEffectPreset(address);
        _effectRack.LoadPresetRequested += address => _ = LoadEffectPreset(address);
        _effectRack.BrowsePresetsRequested += address => _ = BrowseEffectPresets(address);
        _effectRack.Status += SetStatus;
        _effectRack.ColorRequested += (id, field) => _ = EditEffectColor(id, field);
        _effectRack.GeometryRequested += effect => _ = PlaceEffect(effect);
        _effectRack.MaskRequested += (address, effect) => _ = ChooseEffectMask(address, effect);
        _effectRack.DisplacementImageRequested += (address, effect) => _ = ChooseDisplacementImage(address, effect);
        _effectRack.LutRequested += (address, effect) => _ = ChooseEffectLut(address, effect);
        _effectRack.IsfRequested += address => _ = ChooseEffectIsf(address);
        _effectRack.CustomPaletteRequested += (address, effect) => _ = EditRetroPalette(address, effect);
        _effectRack.BrowseRetroPalettesRequested += () => _ = OpenRetroPalettes();
        _effectRack.PerformanceRequested += target => OpenPerformance(target);
        _effectRack.MidiMappingsRequested += target => OpenMidiMappings(target);
        _effectRack.AudioRequested += () => ShowInspector(AudioTab);
        _masterFx = Ui.Button("FX", () => OpenEffectInspector(EffectScope.Master), "strip");
        AutomationProperties.SetName(_masterFx, "Master effects");
        ToolTip.SetTip(_masterFx, "Effects of the complete program");
        _pause = Ui.Button("Pause", () => _engine.Execute(new(ControlAction.PauseLayer, _selectedLayer)), "small");
        _resolution.SelectionChanged += (_, _) => { if (!_updating && _resolution.SelectedIndex >= 0) _engine.SetResolution((MediaResolution)_resolution.SelectedIndex); };
        _blend.SelectionChanged += (_, _) => { if (!_updating && _blend.SelectedItem is BlendDescriptor blend && SelectedClip is { } clip) _engine.SetClipBlend(_selectedLayer, clip.Id, blend.Mode); };
        _color.SelectionChanged += (_, _) => { if (!_updating && _color.SelectedIndex >= 0) _engine.SetClipColor(_selectedLayer, _selectedSlot, PadColors.Choices[_color.SelectedIndex].Midi); };
        Content = new Panel { Children = { BuildLayout(), BuildStopConfirmation(), BuildMappingLayer(), _commandSearch } };
        _engine.HistoryChanged += RefreshHistory;
        _engine.PerformanceLockChanged += RefreshPerformanceLock;
        RefreshHistory();
        _layerGroupsMenu.Click += (_, _) => OpenLayerGroups();
        _engine.Changed += OnChanged;
        _engine.CueReady=plan=>_media.IsReady(plan);
        _engine.ReadLoopPass = _media.CurrentLoopPass;
        _engine.CueCanPrepare=plan=>_media.CanPrepare(_engine.Project,plan.Clips);
        _engine.SelectedClipBeatLengthRequested = TryApplyMidiClipBeatLength;
        _engine.SelectedClipCuePointRequested = JumpToSelectedCuePoint;
        _midi.MessageReceived += message => Dispatcher.UIThread.Post(() => HandleMidi(message));
        _midi.ClockReceived += ReceiveMidiClock;
        _engine.BeatSynchronized += PlaceAudioBeat;
        _media.Synchronize(_engine.Project);
        RebuildRows();
        Refresh();
        RefreshLiveCues();
        _heartbeat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _heartbeat.Tick += (_, _) => Heartbeat();
        _heartbeat.Start();
        StartTransportTimer();
        Opened += (_, _) =>
        {
            if (Program.SmokeReport is not null) _ = RunSmokeTest(Program.SmokeReport);
            else { RefreshMidi(); if (Program.NodeOptions is { } options) StartNodeInstance(options); else { StartAudio(); ApplyLeds(save: false); }
                // A question about an old snapshot would stop the unattended start. The snapshots stay in Save ▾ → Recovery.
                var unattended = _settings.Unattended.Enabled && Program.NodeOptions is null;
                _ = InitializeRecovery(ask: !unattended);
                if (unattended) _ = BeginUnattendedStart(); }
        };
        Closing += (_, e) => { if (!_closing) { e.Cancel = true; if (!_confirmingClose && !_recoveryDialog) _ = ConfirmClose(); } };
        Closed += (_, _) => { _closing = true; CloseRecording(); StopAudio(); _ = StopRemote(); CloseLeds(); CloseVirtualCamera(); CloseSpout(); CloseMappedOutputs(); _auditionWindow?.Close(); _liveInputWindow?.Close(); _nodesWindow?.Close(); _ = StopNodeHost(); _importCancellation?.Cancel(); _heartbeat.Stop(); _transportTimer?.Stop(); _midiMappingsWindow?.Close(); _thumbnails.Dispose(); _outputWindow?.Close(); _midi.Dispose(); _media.Dispose(); AppLog.Write("Closed cleanly"); };
        Closed += (_,_) => _showCheck?.Close();
        Closed += (_, _) => _videoDecoding?.Close();
        FaultGuard.Kept += ShowFault;
        Closed += (_, _) => FaultGuard.Kept -= ShowFault;
        Closed += (_,_) => _performanceWindow?.Close();
        Closed += (_,_) => _showWindow?.Close();
        Closed += (_,_) => _oscWindow?.Close();
        Closed += (_, _) => { _remoteWindow?.Close(); _unattendedWindow?.Close(); _ledWindow?.Close(); };
        Screens.Changed += (_, _) => PlaceMissingOutputs();
        Closed += (_,_) => _beatLooper?.Close();
        Closed += (_,_) => _playlistsWindow?.Close();
        Closed += (_,_) => ReleaseGroupCapture();
        BindGroupPause();
        KeyDown += OnKeyDown;
        KeyUp += (_, args) => { _heldPatchKeys.Remove(args.Key); ReleaseKey(args); };
        Deactivated += (_, _) => { _heldPatchKeys.Clear(); ReleaseKeys(); (FocusManager?.GetFocusedElement() as ClipTile)?.Release(); };
        ShareKeys(this);
        AppLog.Write("Mixer window constructed");
    }

    private Control BuildLayout()
    {
        var root = new Grid { RowDefinitions = { new RowDefinition(TopBarHeight, GridUnitType.Pixel), new RowDefinition(GridLength.Star), new RowDefinition(44, GridUnitType.Pixel) } };
        Ui.Place(root, BuildTopBar(), 0);

        const double workspaceGap = 18;
        var workspace = _workspace = new Grid { ColumnDefinitions = new ColumnDefinitions($"*,{NarrowInspector}"), RowDefinitions = new RowDefinitions("0,*"),
            Margin = new Thickness(20, 6, 20, 6), ColumnSpacing = workspaceGap };
        var matrix = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto") };
        Ui.Place(matrix, BuildMatrixHeader(), 0);
        var captions = new Grid { ColumnDefinitions = new ColumnDefinitions(MatrixRowColumns), RowDefinitions = new RowDefinitions("Auto,44"),
            ColumnSpacing = 8, Margin = new Thickness(7,0,31,0) };
        BuildMatrixGroups(captions);
        _matrixRowsHeading = Ui.Text("Layers ↑", 12, StudioColors.Muted, true);
        Ui.Place(captions, BuildLayerHeading(), 0, 1);
        Ui.Place(matrix, captions, 0, 1);
        _matrixScroll = new ScrollViewer { Name = "MatrixScroll", Content = BuildMatrixBody(), AllowAutoHide = false,
            Padding = new Thickness(0,0,8,0), VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _matrixScroll.Classes.Add("matrixScroll");
        Ui.Place(matrix, _matrixScroll, 0, 2);
        BuildMatrixColumnControls(captions, matrix, _matrixScroll);
        var bottom = BuildMatrixToolbar();
        bottom.Margin = new Thickness(0, 4, 0, 0); Ui.Place(matrix, bottom, 0, 4);
        Ui.Place(workspace, matrix, 0, 1);

        // Keep the live controls above the inspector and share the remaining height with Program.
        var side = new Grid { RowDefinitions = new RowDefinitions("28*,Auto,72*"), RowSpacing = 6 };
        side.RowDefinitions[0].MaxHeight = ProgramCardHeight;
        var previewFrame = new Panel { Background = Brushes.Black, Children = { _preview, _programDimmer } };
        var program = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        _fps.TextAlignment = Avalonia.Media.TextAlignment.Right;
        Ui.BarToggle(_collapseInspector, IconKind.Panel, IconRoom.IconOnly);
        _collapseInspector.MinHeight = 28;
        AutomationProperties.SetName(_collapseInspector, "Collapse or expand the inspector");
        ToolTip.SetTip(_collapseInspector, "Hide the inspector and give its room to the matrix");
        _programHeading.MaxWidth = 128;
        ToolTip.SetTip(_programHeading, _programHeading.Text);
        var programHeader = Ui.Columns("Auto,*,Auto,Auto,Auto", _programHeading, _fps, BuildProgramActions(), BuildWorkspaceButton(), _collapseInspector);
        programHeader.ColumnSpacing = 3;
        Ui.Place(program, programHeader, 0);
        Ui.Place(program, previewFrame, 0, 1);
        var programCard = Ui.Card(program, 10);
        programCard.Padding = new Thickness(10, 6);
        Ui.Place(side, programCard, 0);
        var liveCard = BuildLiveCard();
        Ui.Place(side, liveCard, 0, 1);

        _inspector.Classes.Add("inspector");
        _inspector.ItemsSource = new[] {
            new TabItem { Header = "Clip", Content = BuildClipInspector() },
            new TabItem { Header = "Effects", Content = _effectRack },
            new TabItem { Header = "Macros", Content = BuildMacroPanel() },
            new TabItem { Header = "Media", Content = BuildMediaPanel() },
            new TabItem { Header = "Audio", Content = BuildAudioPanel() },
            new TabItem { Header = "MIDI", Content = BuildMidiPanel() },
            new TabItem { Header = "Set", Content = BuildSetInspector() }
        };
        _inspector.SelectedIndex = ClipTab;
        void UpdateMatrixClipContextVisibility() => _matrixClipContext.IsVisible = !_inspector.IsVisible || _inspector.SelectedIndex != ClipTab;
        _inspector.SelectionChanged += (_, e) =>
        {
            if (e.Source != _inspector) return;
            UpdateMatrixClipContextVisibility();
            if (_inspector.IsVisible) RefreshInspectorPage();
        };
        UpdateMatrixClipContextVisibility();
        Ui.Place(side, _inspector, 0, 2);
        void RefreshInspectorPage()
        {
            if (_inspector.SelectedIndex == AudioTab) _ = ListAudioSources();
            if (_inspector.SelectedIndex == MediaTab) _browser.Open();
        }
        // The inspector needs its share first. Height beyond that enlarges Program until the image fills the column.
        void ShareSpareHeight()
        {
            if (_collapseInspector.IsChecked == true) return;
            side.RowDefinitions[0].MaxHeight = ProgramCardHeight;
            side.RowDefinitions[0].MinHeight = Math.Clamp(side.Bounds.Height - liveCard.Bounds.Height - InspectorHeight, 0, ProgramCardHeight);
        }
        side.SizeChanged += (_, _) => ShareSpareHeight();
        liveCard.SizeChanged += (_, _) => ShareSpareHeight();
        Ui.Place(workspace, side, 1, 1);
        var edge = BuildInspectorEdge(workspaceGap);
        Ui.Place(workspace, edge, 1, 1);
        workspace.SizeChanged += (_, _) => SetInspectorWidth(_workspaceWidthOverride ?? _settings.InspectorWidth ?? NarrowInspector);
        _collapseInspector.IsCheckedChanged += (_, _) =>
        {
            var collapsed = _collapseInspector.IsChecked == true;
            ToolTip.SetTip(_collapseInspector, collapsed ? "Show the inspector" : "Hide the inspector and give its room to the matrix");
            _inspector.IsVisible = edge.IsVisible = !collapsed;
            if (!collapsed) RefreshInspectorPage();
            UpdateMatrixClipContextVisibility();
            workspace.RowDefinitions[0].Height = collapsed ? GridLength.Auto : new GridLength(0);
            workspace.RowSpacing = collapsed ? 6 : 0;
            Grid.SetColumnSpan(matrix, collapsed ? 2 : 1);
            Grid.SetRow(side, collapsed ? 0 : 1);
            Grid.SetColumn(side, collapsed ? 0 : 1);
            Grid.SetColumnSpan(side, collapsed ? 2 : 1);
            // Moving these layout cells keeps the Program surface in the same visual tree and GL context.
            side.RowDefinitions = new RowDefinitions(collapsed ? "168" : "28*,Auto,72*");
            side.RowDefinitions[0].MaxHeight = ProgramCardHeight;
            side.ColumnDefinitions = new ColumnDefinitions(collapsed ? "*,336" : "*");
            side.ColumnSpacing = collapsed ? workspaceGap : 0;
            Grid.SetColumn(liveCard, collapsed ? 1 : 0);
            Grid.SetRow(liveCard, collapsed ? 0 : 1);
            ShareSpareHeight();
        };
        Ui.Place(root, workspace, 0, 1);
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = workspaceGap, Margin = new Thickness(20, 0, 20, 2) };
        var status = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto"), ColumnSpacing = 8, Margin = new Thickness(2, 0) };
        _cancelImport = Ui.Button("Cancel operation", () => _importCancellation?.Cancel(), "small"); _cancelImport.IsVisible = false;
        var shortcuts = Ui.Text("Ctrl+K  Search   F1  Shortcuts   F12  Blackout", 12, StudioColors.Muted);
        status.SizeChanged += (_, _) => shortcuts.Text = status.Bounds.Width switch
        {
            >= 830 => "Ctrl+K  Search   F1  Shortcuts   F12  Blackout",
            >= 650 => "Ctrl+K  Search   F12  Blackout",
            _ => "F12  Blackout"
        };
        Ui.Place(status, _status, 0);
        Ui.Place(status, _cancelImport, 1);
        Ui.Place(status, BuildGroupPauseButton(), 2);
        Ui.Place(status, BuildReadinessButton(), 3);
        Ui.Place(status, shortcuts, 4);
        Ui.Place(footer, status, 0);
        Ui.Place(footer, BuildLiveClipTiming(), 1);
        Ui.Place(root, footer, 0, 2);
        return root;
    }

    /// <summary>What has to be in reach at any moment: master, blackout, the crossfader and the cues of a set that uses them.</summary>
    private Border BuildLiveCard()
    {
        AutomationProperties.SetName(_master, "Master opacity");
        ToolTip.SetTip(_master, "Brightness of the complete program");
        var stopAll = _stopAllButton = Ui.WithIcon(Ui.Button("Stop all", RequestStopAll, "strip"), IconKind.Stop, IconRoom.IconOnly, 13);
        ToolTip.SetTip(stopAll, "Stop every layer and cancel queued starts. With edits locked, confirm within five seconds.");
        foreach (var button in new[] { _masterFx, stopAll, _blackout }) button.MinHeight = 44;
        _master.Maps(new ControlTarget(ControlAction.MasterOpacity));
        stopAll.Maps(new ControlTarget(ControlAction.StopAll));
        _blackout.Maps(new ControlTarget(ControlAction.Blackout));
        _masterFx.MinWidth = stopAll.MinWidth = 42;
        _blackout.MinWidth = 88;
        var master = Ui.Columns("*,Auto,Auto,Auto", _master, _masterFx, stopAll, _blackout);
        master.ColumnSpacing = 6;
        var controls = Ui.Stack(master, BuildCrossfader(), BuildLiveCueSummary(), BuildLiveCueActions());
        controls.Spacing = 4;
        var card = Ui.Card(controls, 10);
        card.Padding = new Thickness(10, 5);
        return card;
    }

    private void ShowInspector(int tab)
    {
        _collapseInspector.IsChecked = false;
        _inspector.SelectedIndex = tab;
    }

    private void OpenEffectInspector(EffectScope scope)
    {
        ShowInspector(EffectsTab);
        _effectRack.SelectScope(scope);
    }

    private void OnChanged(ChangeKind kind)
    {
        if (_stopProject is not null && (!ReferenceEquals(_stopProject, _engine.Project) ||
            kind is ChangeKind.Playback or ChangeKind.PlaybackCompleted && _engine.Project.Layers.All(layer => layer.ActiveClip is null)))
            CancelStopConfirmation();
        _preview.ProgramSpoutOutput?.SetBlackout(_engine.Project.Blackout);
        _preview.ProgramVirtualCamera?.SetBlackout(_engine.Project.Blackout);
        if (kind == ChangeKind.Structure && !ReferenceEquals(_matrixProject, _engine.Project))
        {
            // A late display must never open the replacement set on the previous set's behalf.
            _missingOutputs.Clear();
            _mediaChecks.Match(_engine.Project);
            _preview.ProgramVirtualCamera?.Invalidate();
        }
        if (kind == ChangeKind.Structure) _matrixStructureRevision++;
        if (kind is ChangeKind.Structure or ChangeKind.MatrixGroups) CancelMatrixGrouping();
        if (kind is not (ChangeKind.Transport or ChangeKind.PlaybackCompleted or ChangeKind.Preparation or ChangeKind.PlaylistStatus)) { _dirty = true; _revision++; }
        if (kind == ChangeKind.LookMorphValues)
        {
            var now = _clock.ElapsedMilliseconds;
            if (now >= _nextLookMorphRefresh)
            {
                _nextLookMorphRefresh = now + 100;
                Refresh();
            }
            return;
        }
        if (kind == ChangeKind.MatrixGroups)
        {
            _sessionName.Text = _engine.Project.Name + "  •";
            RefreshMatrixGroups();
            foreach (var row in _rowViews.Values) row.RefreshSlots();
            return;
        }
        MaintainOutputWindows();
        // Output mapping and the screen of a feed decide between landscape and portrait pictures.
        if (kind is ChangeKind.Structure or ChangeKind.Playback or ChangeKind.ClipPlayback or ChangeKind.PlaybackCompleted
            or ChangeKind.PlaylistConfiguration or ChangeKind.OutputConfiguration) _media.Synchronize(_engine.Project);
        else if (kind == ChangeKind.Parameter) _media.SynchronizeClipTempo(_engine.Project);
        SynchronizeCuePreparation();
        if (kind is ChangeKind.ClipPlayback or ChangeKind.Presentation) RefreshVisibleThumbnails();
        if (_learnTarget?.EffectId is { } effectId && _engine.FindEffect(effectId) is null) { _learnTarget = null; _learnStatus.Text = "Target removed; MIDI learning cancelled."; }
        if (kind == ChangeKind.Structure && _learnTarget is { } learning && MixerEngine.IsSelectedClipBeatPreset(learning.Action) &&
            (IsPresentationSet || !ReferenceEquals(_matrixProject, _engine.Project))) CancelMidiLearn();
        if (kind == ChangeKind.Structure && _learnTarget?.Action is (ControlAction.LookMorph or ControlAction.StartLookMorph) &&
            !ReferenceEquals(_matrixProject, _engine.Project)) CancelMidiLearn();
        if (kind is ChangeKind.Structure or ChangeKind.Library) _browser.RefreshSet();
        if (kind == ChangeKind.Structure) RebuildRows();
        else if (kind == ChangeKind.ShowConfiguration) ArrangeGroupFolds();
        else if (kind == ChangeKind.Bank)
        {
            var retainFocus = FocusManager?.GetFocusedElement() is ClipTile;
            SelectApcBank();
            ScrollMatrixTo(BankOffset);
            if (retainFocus) FocusSelectedTile();
        }
        Refresh();
        if (kind is ChangeKind.Structure or ChangeKind.ShowConfiguration or ChangeKind.Preparation or ChangeKind.Transport or
            ChangeKind.Playback or ChangeKind.Performance or ChangeKind.ClipPlayback or ChangeKind.Effects)
            RefreshLiveCues();
        _midi.UpdateLeds(_engine.Project,_engine.QueuedLaunches);
    }

    private void RebuildRows()
    {
        var retainFocus = FocusManager?.GetFocusedElement() is ClipTile;
        var offset = _matrixOffset;
        if (!ReferenceEquals(_matrixProject, _engine.Project)) _foldedGroups.Clear();
        if (!ReferenceEquals(_matrixProject, _engine.Project) || _renderedBank != _engine.Project.SlotBank)
        {
            _matrixProject = _engine.Project;
            SelectApcBank();
            offset = BankOffset;
        }
        if (_engine.Find(_selectedLayer) is null) _selectedLayer = _engine.Project.Layers[0].Id;
        _selectedSlot = Math.Clamp(_selectedSlot, 0, _engine.SlotCount-1);
        _selection.Reconcile(_selection.LayerId is { } selectionLayer ? _engine.Find(selectionLayer) : null);
        _rows.Children.Clear(); _rowViews.Clear(); _groupSummaries.Clear();
        for (var i = 0; i < _engine.Project.Layers.Count; i++)
        {
            var layer = _engine.Project.Layers[i];
            var view = new LayerRow(this, layer, i);
            _rowViews.Add(layer.Id, view); _rows.Children.Add(view.Container);
        }
        ApplyMatrixOffset(offset);
        ArrangeGroupFolds();
        RefreshMatrixGroups();
        _matrixBody.InvalidateArrange();
        RefreshVisibleThumbnails();
        if (retainFocus) FocusSelectedTile(NavigationMethod.Directional);
    }

    private void SelectApcBank()
    {
        _selectedSlot = Math.Min(BankOffset + _selectedSlot % MixerProject.SlotsPerBank, _engine.SlotCount - 1);
        _renderedBank = _engine.Project.SlotBank;
    }

    private void Refresh()
    {
        _updating = true;
        try
        {
            _layerGroupsMenu.IsVisible = !IsPresentationSet;
            RefreshGroupPause();
            _master.Value = _engine.Project.MasterOpacity;
            _masterFx.Content = _engine.Project.MasterEffects.Count > 0 ? $"{_engine.Project.MasterEffects.Count} FX" : "FX";
            _masterFx.Foreground = Ui.Brush(_engine.Project.MasterEffectsEnabled && _engine.Project.MasterEffects.Any(e => e.Enabled && e.Mix > 0) ? StudioColors.Accent : StudioColors.Muted);
            var blackout = _engine.Project.Blackout;
            _blackout.Classes.Set("active", blackout);
            _blackout.Content = blackout ? "Blackout on" : "Blackout";
            _programHeading.Text = blackout ? "Program · Blackout" : "Program";
            _programHeading.Foreground = Ui.Brush(blackout ? StudioColors.Danger : StudioColors.Text);
            _addLayer.IsEnabled = !_engine.PerformanceLocked && _engine.Project.Layers.Count < _engine.Limits.MaxLayers;
            _sessionName.Text = _engine.Project.Name + (_dirty ? "  •" : "");
            RefreshMatrixToolbar();
            RefreshTransportPanel();
            RefreshCrossfader();
            RefreshMacroPanel();
            RefreshMidiFeedback();
            RefreshAudioChoices();
            _browser.SetDestination(_engine.Find(_selectedLayer)!.Name);
            foreach (var row in _rowViews.Values) row.Refresh();
            RefreshGroupSummaries();
            var layer = _engine.Find(_selectedLayer)!;
            var clip = layer.Clips[_selectedSlot];
            RefreshPresentationMode(layer);
            _selected.Text = clip?.Name ?? "Empty slot";
            _source.Text = $"{_engine.Project.NameOf(layer)} / slot {_selectedSlot + 1:00}";
            _matrixClipContext.Text = $"{_selected.Text} · slot {_selectedSlot + 1:00}";
            ToolTip.SetTip(_matrixClipContext, $"{_selected.Text}\n{_source.Text}");
            ToolTip.SetTip(_source, clip is { Kind: SourceKind.LiveCapture } ? clip.Name : clip?.Source ?? "Select Import media or Add generator.");
            _blend.SelectedItem = clip is null ? null : BlendCatalog.Get(clip.Blend);
            RefreshLiveClipTiming(clip);
            RefreshClipInspector(layer, clip);
            _pause.Content = layer.Paused ? "Resume" : "Pause";
            _pause.IsEnabled = clip is not null && ReferenceEquals(layer.ActiveClip, clip) && (IsPresentationSet || !_media.Ended(layer.Id));
            _resolution.SelectedIndex = (int)_engine.Project.Resolution;
            _effectRack.Refresh(_selectedLayer, clip?.Id);
            _color.IsEnabled = !_engine.PerformanceLocked && clip is not null;
            _color.SelectedIndex = clip is null ? -1 : PadColors.Choices.ToList().FindIndex(c => c.Midi == clip.PadColor);
        }
        finally { _updating = false; }
        RefreshPerformanceReadouts();
    }

    private void SetBoothView(bool enabled)
    {
        _boothMode = enabled;
        _programDimmer.IsVisible = enabled;
        foreach (var row in _rowViews.Values)
            row.SetThumbnailOpacity(enabled ? BoothThumbnailOpacity : NormalThumbnailOpacity);
    }

    private void Select(Guid layer, int slot, bool launch)
    {
        RevealFoldedRow(layer);
        _selectedLayer = layer; _selectedSlot = slot;
        if (_engine.Find(layer) is { } selectedLayer) _selection.Select(selectedLayer, slot, ClipSelectionMode.Replace);
        if (launch) LaunchSelected();
        Refresh();
    }
    private void LaunchSelected()
    {
        if (!IsPresentationSet) _engine.Execute(new(ControlAction.LaunchClip, _selectedLayer, _selectedSlot));
        else if (SelectedClip is { } clip && !_engine.StartPlaylist(_selectedLayer, clip.Id))
            SetStatus("Select an image, video, GIF or APNG in an available presentation feed.");
    }
    private void ClearSelected() => _engine.SetClip(_selectedLayer, _selectedSlot, null);
    private void RemoveLayer()
    {
        var layer = _engine.Find(_selectedLayer)!;
        if (layer.Clips.Any(c => c is not null)) { SetStatus("Clear the layer's clips before removing it."); return; }
        _engine.RemoveLayer(_selectedLayer);
    }
    private async Task ImportMedia(Guid? layer = null, int? slot = null, Window? owner = null)
    {
        if (_fileDialogOpen || !CanEdit()) return;
        _fileDialogOpen = true;
        var editRevision = _engine.PerformanceLockRevision;
        var targetLayer = layer ?? _selectedLayer;
        var targetSlot = slot ?? _selectedSlot;
        try
        {
            var files = await (owner?.StorageProvider ?? StorageProvider).OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import clips, images or a shader", AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Visual media") { Patterns = MediaImport.Extensions.Select(e => "*" + e).ToArray() }] });
            if (files.Count > 0 && CanEdit(editRevision)) await ImportPaths(files.Select(f => f.TryGetLocalPath()).Where(p => p is not null).Cast<string>().ToArray(), targetLayer, targetSlot);
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private void Learn(ControlTarget target)
    {
        if (!CanEdit()) return;
        var beatPreset = MixerEngine.IsSelectedClipBeatPreset(target.Action);
        if (beatPreset && IsPresentationSet) return;
        _learnTarget = target;
        _learnStatus.Text = target.Action switch
        {
            ControlAction.LookMorph => "Learn Look Morph · move a MIDI fader or knob.",
            ControlAction.StartLookMorph => "Learn Look Morph start · press a MIDI pad or button.",
            _ when beatPreset => $"Learn {_engine.DescribeMidiTarget(target)} · press a pad or button.",
            _ when MixerEngine.IsContinuousMidiAction(target.Action) => $"Learning {_engine.DescribeMidiTarget(target)}… Move a knob or fader.",
            _ => $"Learning {_engine.DescribeMidiTarget(target)}… Press a pad, button or key."
        };
        SetStatus(_learnStatus.Text);
    }

    private void HandleMidi(MidiMessage message)
    {
        if (_closing) return;
        if (message is { Kind: MidiMessageKind.Note, Value: 0 })
        {
            _engine.ApplyMappedMidi(message);
            return;
        }
        if (_learnTarget is { } target)
        {
            if (target.Action == ControlAction.LookMorph && message.Kind != MidiMessageKind.ControlChange) return;
            // A key has no position in between.
            if (message.Device == KeyboardControl.Device && MixerEngine.IsContinuousMidiAction(target.Action)) return;
            if ((target.Action == ControlAction.StartLookMorph || MixerEngine.IsSelectedClipBeatPreset(target.Action)) &&
                message is { Kind: MidiMessageKind.ControlChange, Value: < 64 }) return;
            if (!_engine.Bind(message,target)) { _learnTarget = null; _learnStatus.Text = "Target unavailable or mapping limit reached; select a target again."; SetStatus(_learnStatus.Text); return; }
            _learnTarget = null;
            _learnStatus.Text = $"Mapped {MidiMappingsWindow.InputLabel(MidiControlKey.From(message))} → {_engine.DescribeMidiTarget(target)}";
            SetStatus(_learnStatus.Text);
            _lastMapped = MidiControlKey.From(message);
            if (IsMapping) ShowMappingHint(_learnStatus.Text + ". Click the next control.");
            return;
        }
        // The knob that was just mapped may move its control. All others only show what they would do.
        if (IsMapping && _lastMapped != MidiControlKey.From(message))
        {
            ShowMappedControl(message);
            return;
        }
        _engine.ApplyMidi(message, ControllerProfile.ResolveAny(message, _engine.Project));
        RefreshMidiFeedback();
    }

    private void RefreshMidi() { _midi.Connect(); _engine.ResetMidiInput(); _midi.UpdateLeds(_engine.Project,_engine.QueuedLaunches); _midiStatus.Text = _midi.Status; RefreshMidiClockSources(); RefreshMidiFeedback(); }

    private async Task<bool> SaveProject(bool saveAs = false)
    {
        if (_fileDialogOpen) return false;
        _fileDialogOpen = true;
        try
        {
            var path = saveAs ? null : _projectPath;
            if (path is null)
            {
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save visual set", SuggestedFileName = Path.GetFileName(_projectPath ?? "My set.mix.json"),
                    DefaultExtension = "mix.json", FileTypeChoices = [new FilePickerFileType($"{Program.ProductName} session") { Patterns = ["*.mix.json"] }] });
                path = file?.TryGetLocalPath();
                if (path is null) return false;
            }
            if (!_engine.PerformanceLocked)
                _engine.Project.Name = Path.GetFileName(path).Replace(".mix.json", "", StringComparison.OrdinalIgnoreCase);
            var revision = _revision;
            if (!await SaveSessionWithPackageMedia(path)) return false;
            _projectPath = path; _dirty = _revision != revision; Refresh();
            RememberSet(path);
            if(!_dirty) await ClearRecovery();
            SetStatus("Saved " + Path.GetFileName(path) + (_dirty ? " · newer live changes are not yet saved" : "")); return !_dirty;
        }
        catch (Exception error) { ShowError(error); return false; }
        finally { _fileDialogOpen = false; }
    }

    private async Task LoadProject()
    {
        if (_fileDialogOpen || _confirmingClose || !CanEdit()) return;
        if (_importing) { SetStatus("Finish or cancel the current media operation before opening a session."); return; }
        var editRevision = _engine.PerformanceLockRevision;
        try
        {
            // Select/read the candidate first; ask about the latest live state just before replacing it.
            _fileDialogOpen = true;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open visual set",
                FileTypeFilter = [new FilePickerFileType($"{Program.ProductName} session or package") { Patterns = ["*.mix.json", "*.mixpack"] }] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path || !CanEdit(editRevision)) return;
            await OpenSessionPath(path, PackageCacheDirectory);
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; _confirmingClose = false; }
    }

    private async Task<bool> ConfirmDiscard()
    {
        var dialog = new UnsavedChangesWindow(_engine.Project.Name, _projectPath);
        var result = await dialog.ShowToolDialog<string?>(this);
        return result == "discard" || result == "save" && await SaveProject();
    }

    private async Task ConfirmClose()
    {
        _confirmingClose = true;
        try { if (!_dirty || await ConfirmDiscard()) { await ClearRecovery(); _recovery?.Dispose(); _closing = true; Close(); } }
        catch(Exception e) { ShowError(e); }
        finally { _confirmingClose = false; }
    }

    private void OpenOutput()
    {
        if (_outputWindow is not null) { _outputWindow.Activate(); return; }
        _outputSurface = CreateOutputSurface();
        var window = new Window { Title = $"{Program.ProductName} · Output · F11 fullscreen / Esc windowed", Width = 960, Height = 540, Background = Brushes.Black, Content = _outputSurface };
        _outputWindow = window;
        PrepareOutputWindow(window);
        window.Closed += (_, _) => { _outputWindow = null; _outputSurface = null; RefreshOutputButton(); };
        window.Show();
        RefreshOutputButton();
        // The picture belongs on the screen that does not show the controls.
        if (OutputScreen() is { } screen) FillScreen(window, screen);
        else SetStatus("Output open in a window · drag it to a display, then F11 for full screen");
    }

    /// <summary>The first display without the main window, preferably not the primary one.</summary>
    private Avalonia.Platform.Screen? OutputScreen()
    {
        var own = Screens.ScreenFromWindow(this);
        var others = Screens.All.Where(screen => own is null || screen.Bounds != own.Bounds).ToArray();
        return others.FirstOrDefault(screen => !screen.IsPrimary) ?? others.FirstOrDefault();
    }

    private void FillScreen(Window window, Avalonia.Platform.Screen screen)
    {
        window.WindowState = WindowState.Normal;
        window.Position = new PixelPoint(screen.WorkingArea.X + 40, screen.WorkingArea.Y + 40);
        window.WindowState = WindowState.FullScreen;
        SetStatus($"Output fills display {Screens.All.ToList().FindIndex(entry => entry.Bounds == screen.Bounds) + 1} · {screen.Bounds.Width} × {screen.Bounds.Height} · Esc there makes it a window");
    }

    private void RefreshOutputButton()
    {
        var open = OpenOutputs().Count();
        _openOutput.Content = open == 0 ? "Open output" : open == 1 ? "Output open" : $"{open} outputs";
        ToolTip.SetTip(_openOutput, open == 0 ? "Shows Program on the other display, or in a window if there is only one" : "Brings the output window to the front");
    }

    private void Heartbeat()
    {
        RefreshReadinessButton();
        _midiMappingsWindow?.RefreshPickup();
        _ = WatchMidiPorts();
        RecoveryHeartbeat();
        DisplayAwake.Set(OpenOutputs().Any(output => output.Window.IsVisible && output.Window.WindowState != WindowState.Minimized));
        if (DateTime.UtcNow >= _nextThumbnailRefresh)
        { _nextThumbnailRefresh = DateTime.UtcNow.AddSeconds(2); RefreshVisibleThumbnails(); _thumbnails.CheckFiles(); }
        var live = _engine.Project.Layers.Count(l => l.ActiveClip is not null && !_engine.Project.Hides(l));
        ToolTip.SetTip(_programHeading, _programHeading.Text);
        var fps = $"{_preview.FramesPerSecond:0} FPS · {live} live";
        _fps.Text = _fps.Bounds.Width < 77 ? $"{_preview.FramesPerSecond:0} FPS" : fps;
        var previewPacing = _preview.IsPreviewPaced ? "\nPreview target 30 FPS while output is under load" : "";
        ToolTip.SetTip(_fps, $"{fps} · {_preview.LastEffectPasses} FX passes\n{_preview.DeviceDescription}{previewPacing}");
        _midiStatus.Text = _midi.Status;
        RefreshMidiClockStatus();
        RefreshAudioStatus();
        RecordingHeartbeat();
        foreach (var layer in _engine.Project.Layers.Where(layer => layer.ActiveClip?.Kind.IsLiveInput() == true || layer.ActiveClip?.Kind == SourceKind.Patch))
            if (_rowViews.TryGetValue(layer.Id, out var view)) view.Refresh();
        if ((SelectedClip?.Kind.IsLiveInput() == true || SelectedClip?.Kind == SourceKind.Patch) && _engine.Find(_selectedLayer) is { } selectedLayer)
            RefreshClipInspector(selectedLayer, SelectedClip);
        var error = _engine.Project.Layers.Select(l => _media.ErrorFor(l.Id)).FirstOrDefault(e => e is not null) ??
            _preview.RenderError ?? _outputSurface?.RenderError ??
            (_preview.ProgramSpoutOutput is { Completion.IsCompleted: true } failedSpout ? failedSpout.Status : null) ??
            _media.Depth.Error ?? _preview.ModelDepthError ?? _outputSurface?.ModelDepthError;
        if (error is not null) SetStatus(error);
        else if (_lastLiveError is not null && _status.Text == _lastLiveError) SetStatus("Source recovered · rendering normally");
        _lastLiveError = error;
    }

    private void RefreshVisibleThumbnails() => _thumbnails.SetVisible(_engine.Project.Layers
        .SelectMany(l => l.Clips.Skip(_firstVisibleSlot).Take(VisibleSlotCount)).OfType<ClipDefinition>()
        .Concat(_browser.VisiblePosters)
        .Concat(_showWindow?.VisiblePosters ?? []).Concat(_playlistsWindow?.VisiblePosters ?? []));

    private void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape && _stopProject is not null) { CancelStopConfirmation(); args.Handled = true; return; }
        if (HandleMappingKey(args)) return;
        if (args.Key == Key.Escape && _learnTarget is not null && _directGroupKind is null) { CancelMidiLearn(); args.Handled = true; return; }
        if (args.Key == Key.Escape && _directGroupKind is not null)
        { CancelMatrixGrouping(); args.Handled = true; return; }
        if (FocusManager?.GetFocusedElement() is not TextBox && args.KeyModifiers.HasFlag(KeyModifiers.Control) && args.Key is Key.Z or Key.Y)
        { RestoreEdit(args.Key == Key.Y || args.KeyModifiers.HasFlag(KeyModifiers.Shift)); args.Handled = true; return; }
        if (TryLaunchPatchShortcut(args) || HandleMatrixKey(args)) return;
        if (PressKey(args)) return;
        // An existing learned key takes priority. Leave text and list shortcuts alone.
        if (args.Key == Key.F && args.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) &&
            !TakesText(FocusManager?.GetFocusedElement()) && _directGroupKind is null)
        { OpenMatrixOverview(); args.Handled = true; return; }
        if (args.KeyModifiers.HasFlag(KeyModifiers.Control) && args.Key == Key.S) { _ = SaveProject(); args.Handled = true; }
        if (args.KeyModifiers.HasFlag(KeyModifiers.Control) && args.Key == Key.O) { _ = LoadProject(); args.Handled = true; }
        if (args.KeyModifiers == KeyModifiers.Control && args.Key == Key.N) { _ = OpenNewSet(demo: false); args.Handled = true; }
        if (args.KeyModifiers == KeyModifiers.Control && args.Key == Key.I) { _ = ImportMedia(); args.Handled = true; }
        if (args.KeyModifiers == KeyModifiers.Control && args.Key == Key.K) { OpenCommandSearch(); args.Handled = true; }
        if (args.KeyModifiers == KeyModifiers.Control && args.Key == Key.M) { SetMapping(!IsMapping); args.Handled = true; }
        if (args.KeyModifiers != KeyModifiers.None) return;
        if (args.Key == Key.F1) { OpenShortcuts(); args.Handled = true; }
        if (args.Key == Key.F8) { _ = SaveStill(); args.Handled = true; }
        if (args.Key == Key.F9) { _ = ToggleRecording(); args.Handled = true; }
    }

    private void SetStatus(string text) { _status.Text = text; ToolTip.SetTip(_status, text); }

    private void ShowFault(Exception error)
    {
        SetStatus("Something went wrong there. The show goes on, and the log has the details.");
        ToolTip.SetTip(_status, error.Message);
    }
    private void ShowError(Exception error) { SetStatus(error.Message); AppLog.Write(error.ToString()); }
}
