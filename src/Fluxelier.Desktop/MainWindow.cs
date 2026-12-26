using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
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
    private readonly ToggleButton _boothButton = new() { Content = "Booth view", Width = 115, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _programDimmer = new() { Background = Brushes.Black, Opacity = .54, IsHitTestVisible = false, IsVisible = false };
    private readonly TextBlock _programHeading = Ui.Text("Program", 14, StudioColors.Text, true);
    private readonly TextBlock _status = Ui.Text("Ready", 12, StudioColors.Muted);
    private readonly TextBlock _midiStatus = Ui.Text("Connect controllers, then refresh", 11, StudioColors.Muted);
    private readonly TextBlock _fps = Ui.Text("GPU initializing", 11, StudioColors.Muted);
    private readonly TextBlock _selected = Ui.Text("Select a clip", 18, bold: true);
    private readonly TextBlock _source = Ui.Text("", 11, StudioColors.Muted);
    private readonly TextBlock _sessionName = Ui.Text("Untitled session", 22, bold: true);
    private readonly TextBlock _matrixClipContext = Ui.Text("", 12, StudioColors.Muted);
    private readonly TextBlock _learnStatus = Ui.Text("Select a target below, then move a control.", 11, StudioColors.Muted);
    private readonly Slider _master = new() { Minimum = 0, Maximum = 1, Value = 1 };
    private readonly TextBlock _masterReadout = Ui.Text("100%", 14, StudioColors.Text, true);
    private readonly EffectRack _effectRack;
    private const int AudioTab = 3, SetTab = 4;
    private readonly TabControl _inspector = new();
    // Header, padding and a 16:9 image over the full width of the 336-pixel side column.
    private const double ProgramCardHeight = 224;
    private const double InspectorHeight = 490;
    private readonly ToggleButton _collapseInspector = new()
    {
        Content = "Hide inspector", Classes = { "booth" }, MinHeight = 28, Padding = new Thickness(7, 2), FontSize = 11, FontWeight = FontWeight.Normal
    };
    private readonly ToggleButton _compactMatrix = new() { Content = "Compact tiles", Classes = { "booth" }, MinHeight = 40, FontWeight = FontWeight.Normal };
    private readonly ComboBox _resolution = new()
    {
        ItemsSource = new[] { "360p · light", "720p · HD", "1080p · Full HD", "4K · source detail" }, SelectedIndex = 0, Width = 142
    };
    private readonly Button _pause;
    private readonly ComboBox _blend = new() { ItemsSource = BlendCatalog.All, MinHeight = 40, MaxDropDownHeight = 360, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _color = new() { ItemsSource = PadColors.Choices.Select(c => c.Name).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _generator = new() { ItemsSource = GeneratorCatalog.Names, SelectedIndex = 0, Width = 146 };
    private readonly Button _blackout;
    private readonly Button _masterFx;
    private readonly Button _addLayer;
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
        AppLog.Write("Building mixer window");
        Title = $"{Program.ProductName} {Program.Version} · Live visual instrument";
        Width = 1460; Height = 930; MinWidth = 1100; MinHeight = 720;
        WindowState = WindowState.Maximized;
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
        _thumbnails.FilesChanged += () => _libraryWindow?.RefreshAvailability();
        _thumbnails.Changed += () => { foreach (var row in _rowViews.Values) row.RefreshThumbnails(); _libraryWindow?.RefreshPosters(); _showWindow?.RefreshPosters(); RefreshInspectorPreview(); };
        _blackout = Ui.Button("Blackout", () => _engine.Execute(new(ControlAction.Blackout)), "blackout");
        _blackout.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(_blackout, "Toggle blackout in the mixer (F12).");
        _boothButton.Classes.Add("booth");
        AutomationProperties.SetName(_boothButton, "Booth view");
        ToolTip.SetTip(_boothButton, "Dim the Program preview and clip thumbnails on this screen.");
        _boothButton.IsCheckedChanged += (_, _) => SetBoothView(_boothButton.IsChecked == true);
        _performanceLock.Classes.Add("booth");
        AutomationProperties.SetName(_performanceLock, "Performance edit lock");
        ToolTip.SetTip(_performanceLock, "Protect the set from accidental edits during a show.");
        _performanceLock.IsCheckedChanged += (_, _) => _engine.SetPerformanceLocked(_performanceLock.IsChecked == true);
        _addLayer = Ui.Button("+ Layer", () => _engine.AddLayer(), "small");
        _master.PropertyChanged += (_, args) => { if (!_updating && args.Property == Slider.ValueProperty) _engine.Execute(new(ControlAction.MasterOpacity), _master.Value); };
        _effectRack = new(_engine, Learn);
        _effectRack.SavePresetRequested += address => _ = SaveEffectPreset(address);
        _effectRack.LoadPresetRequested += address => _ = LoadEffectPreset(address);
        _effectRack.BrowsePresetsRequested += address => _ = BrowseEffectPresets(address);
        _effectRack.Status += SetStatus;
        _effectRack.ColorRequested += (id, slot) => _ = EditEffectColor(id, slot);
        _effectRack.GeometryRequested += effect => _ = PlaceEffect(effect);
        _effectRack.MaskRequested += (address, effect) => _ = ChooseEffectMask(address, effect);
        _effectRack.DisplacementImageRequested += (address, effect) => _ = ChooseDisplacementImage(address, effect);
        _effectRack.LutRequested += (address, effect) => _ = ChooseEffectLut(address, effect);
        _effectRack.IsfRequested += address => _ = ChooseEffectIsf(address);
        _effectRack.CustomPaletteRequested += (address, effect) => _ = EditRetroPalette(address, effect);
        _effectRack.BrowseRetroPalettesRequested += () => _ = OpenRetroPalettes();
        _effectRack.PerformanceRequested += target => OpenPerformance(target);
        _effectRack.MidiMappingsRequested += target => OpenMidiMappings(target);
        _masterFx = Ui.Button("Master FX", () => OpenEffectInspector(EffectScope.Master), "small");
        _pause = Ui.Button("Pause", () => _engine.Execute(new(ControlAction.PauseLayer, _selectedLayer)), "small");
        _resolution.SelectionChanged += (_, _) => { if (!_updating && _resolution.SelectedIndex >= 0) _engine.SetResolution((MediaResolution)_resolution.SelectedIndex); };
        _blend.SelectionChanged += (_, _) => { if (!_updating && _blend.SelectedItem is BlendDescriptor blend && SelectedClip is { } clip) _engine.SetClipBlend(_selectedLayer, clip.Id, blend.Mode); };
        _color.SelectionChanged += (_, _) => { if (!_updating && _color.SelectedIndex >= 0) _engine.SetClipColor(_selectedLayer, _selectedSlot, PadColors.Choices[_color.SelectedIndex].Midi); };
        Content = BuildLayout();
        _engine.HistoryChanged += RefreshHistory;
        _engine.PerformanceLockChanged += RefreshPerformanceLock;
        RefreshHistory();
        _engine.Changed += OnChanged;
        _engine.CueReady=plan=>_media.IsReady(plan);
        _engine.ReadLoopPass = _media.CurrentLoopPass;
        _engine.CueCanPrepare=plan=>_media.CanPrepare(_engine.Project,plan.Clips);
        _engine.SelectedClipBeatLengthRequested = TryApplyMidiClipBeatLength;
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
            else { RefreshMidi(); if (Program.NodeOptions is { } options) StartNodeInstance(options); else StartAudio(); _ = InitializeRecovery(); }
        };
        Closing += (_, e) => { if (!_closing) { e.Cancel = true; if (!_confirmingClose && !_recoveryDialog) _ = ConfirmClose(); } };
        Closed += (_, _) => { _closing = true; CloseRecording(); StopAudio(); CloseVirtualCamera(); CloseSpout(); CloseMappedOutputs(); _auditionWindow?.Close(); _liveInputWindow?.Close(); _nodesWindow?.Close(); _ = StopNodeHost(); _importCancellation?.Cancel(); _heartbeat.Stop(); _transportTimer?.Stop(); _libraryWindow?.Close(); _midiMappingsWindow?.Close(); _thumbnails.Dispose(); _outputWindow?.Close(); _midi.Dispose(); _media.Dispose(); AppLog.Write("Closed cleanly"); };
        Closed += (_,_) => _showCheck?.Close();
        Closed += (_,_) => _performanceWindow?.Close();
        Closed += (_,_) => _showWindow?.Close();
        Closed += (_,_) => _oscWindow?.Close();
        Closed += (_,_) => _beatLooper?.Close();
        Closed += (_,_) => _playlistsWindow?.Close();
        Closed += (_,_) => ReleaseGroupCapture();
        KeyDown += OnKeyDown;
        KeyUp += (_, args) => _heldPatchKeys.Remove(args.Key);
        Deactivated += (_, _) => _heldPatchKeys.Clear();
        AttachBlackoutShortcut(this);
        AppLog.Write("Mixer window constructed");
    }

    private Control BuildLayout()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("64,*,44") };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 12, Margin = new Thickness(20, 0) };
        var wordmark = Ui.Row(
            new Border { Width = 4, Height = 25, Background = Ui.Brush(StudioColors.Accent), CornerRadius = new CornerRadius(1) },
            Ui.Text(Program.ProductName, 24, bold: true));
        Ui.Place(header, wordmark, 0);
        _undoButton = Ui.Button("Undo", () => RestoreEdit(false), "small");
        _redoButton = Ui.Button("Redo", () => RestoreEdit(true), "small");
        _undoButton.MinHeight = _redoButton.MinHeight = 36;
        _undoButton.FontSize = _redoButton.FontSize = 13;
        Ui.Place(header, Ui.Row(_undoButton, _redoButton, EditOnly(OpenMenuButton()), SaveMenuButton()), 1);
        Ui.Place(header, Ui.Row(EditOnly(Ui.Button("Import media", () => _ = ImportMedia())), EditOnly(LinkImportButton()), Ui.Button("Media library", OpenLibrary),
            LiveInputsMenu()), 2);
        Ui.Place(header, Ui.Row(_boothButton, Ui.Button("Open output", OpenOutput, "primary")), 3);
        Ui.Place(root, new Border { Child = header, Background = Ui.Brush(StudioColors.Surface),
            BorderBrush = Ui.Brush(StudioColors.Border), BorderThickness = new Thickness(0, 0, 0, 1) }, 0);

        const string workspaceColumns = "*,336";
        const double workspaceGap = 18;
        var workspace = new Grid { ColumnDefinitions = new ColumnDefinitions(workspaceColumns), RowDefinitions = new RowDefinitions("0,*"),
            Margin = new Thickness(20, 6, 20, 6), ColumnSpacing = workspaceGap };
        var matrix = new Grid { RowDefinitions = new RowDefinitions("48,78,*,Auto,Auto") };
        var matrixTitle = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var matrixIdentity = Ui.Stack(_sessionName, _matrixClipContext);
        matrixIdentity.Spacing = 1;
        matrixIdentity.VerticalAlignment = VerticalAlignment.Center;
        Ui.Place(matrixTitle, matrixIdentity, 0);
        _nodesButton = Ui.Button("Nodes",OpenNodes,"small");
        _showOrPlaylists = Ui.Button("Show", OpenShowOrPlaylists, "small");
        var matrixActions = Ui.Row(_performanceLock, _showOrPlaylists,
            Ui.Button("Perform", () => OpenPerformance(), "small"), _nodesButton, _addLayer,
            EditOnly(_removeLayer = Ui.Button("Remove layer", RemoveLayer, "small")));
        foreach (var action in matrixActions.Children) action.MinHeight = 40;
        Ui.Place(matrixTitle, matrixActions, 1);
        Ui.Place(matrix, matrixTitle, 0);
        var captions = new Grid { ColumnDefinitions = new ColumnDefinitions("116,*,96"), RowDefinitions = new RowDefinitions("34,44"),
            ColumnSpacing = 8, Margin = new Thickness(7,0,31,0) };
        BuildMatrixGroups(captions);
        _matrixRowsHeading = Ui.Text("Layers ↑", 12, StudioColors.Muted, true);
        Ui.Place(captions, _matrixRowsHeading, 0, 1);
        Ui.Place(captions, Ui.Text("Opacity", 12, StudioColors.Muted, true), 2, 1);
        Ui.Place(matrix, captions, 0, 1);
        _matrixScroll = new ScrollViewer { Name = "MatrixScroll", Content = BuildMatrixBody(), AllowAutoHide = false,
            Padding = new Thickness(0,0,8,0), VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Visible,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        _matrixScroll.Classes.Add("matrixScroll");
        Ui.Place(matrix, _matrixScroll, 0, 2);
        BuildMatrixColumnControls(captions, matrix, _matrixScroll);
        var bottom = BuildMatrixToolbar();
        bottom.Margin = new Thickness(0, 4, 0, 0); Ui.Place(matrix, bottom, 0, 4);
        Ui.Place(workspace, matrix, 0, 1);

        // Keep the live controls above the inspector and share the remaining height with Program.
        var side = new Grid { RowDefinitions = new RowDefinitions("28*,Auto,72*"), RowSpacing = 4 };
        side.RowDefinitions[0].MaxHeight = ProgramCardHeight;
        var previewFrame = new Panel { Background = Brushes.Black, Children = { _preview, _programDimmer } };
        var program = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        _fps.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetName(_collapseInspector, "Collapse or expand the inspector");
        var programHeader = Ui.Columns("Auto,*,Auto,Auto", _programHeading, _fps, BuildProgramActions(), _collapseInspector);
        programHeader.ColumnSpacing = 6;
        Ui.Place(program, programHeader, 0);
        Ui.Place(program, previewFrame, 0, 1);
        var programCard = Ui.Card(program, 10);
        programCard.Padding = new Thickness(10, 6);
        Ui.Place(side, programCard, 0);
        var learnMaster = EditOnly(Ui.Button("Learn", () => Learn(new(ControlAction.MasterOpacity)), "small"));
        ToolTip.SetTip(learnMaster, "Assign a MIDI control to master opacity");
        AutomationProperties.SetName(learnMaster, "Learn MIDI for master opacity");
        Ui.ConfigureFader(_master, "Master opacity");
        var masterFader = Ui.Stack(Ui.Columns("*,Auto", Ui.Text("Master", 13, StudioColors.Text, true), _masterReadout), _master);
        masterFader.Spacing = 0;
        var stopAll = Ui.Button("Stop all", () => _engine.StopAll());
        stopAll.MinHeight = 44;
        ToolTip.SetTip(stopAll, "Stop playback on every layer and cancel queued starts");
        var master = Ui.Columns("*,Auto,Auto,Auto", masterFader, learnMaster, _masterFx, stopAll);
        master.ColumnSpacing = 6;
        var liveControls = Ui.Stack(BuildLiveCueSummary(), BuildLiveCueActions(), master);
        liveControls.Spacing = 3;
        var liveCard = Ui.Card(liveControls, 10);
        liveCard.Padding = new Thickness(10, 4);
        Ui.Place(side, liveCard, 0, 1);

        _inspector.ItemsSource = new[] {
            new TabItem { Header = "Clip", Content = BuildClipInspector() },
            new TabItem { Header = "Effects", Content = _effectRack },
            new TabItem { Header = "MIDI", Content = BuildMidiPanel() },
            new TabItem { Header = "Audio", Content = BuildAudioPanel() },
            new TabItem { Header = "Set", Content = BuildSetInspector() }
        };
        _inspector.SelectedIndex = 0;
        void UpdateMatrixClipContextVisibility() => _matrixClipContext.IsVisible = !_inspector.IsVisible || _inspector.SelectedIndex != 0;
        _inspector.SelectionChanged += (_, e) =>
        {
            if (e.Source != _inspector) return;
            UpdateMatrixClipContextVisibility();
            if (_inspector.SelectedIndex == AudioTab) _ = ListAudioSources();
        };
        UpdateMatrixClipContextVisibility();
        Ui.Place(side, _inspector, 0, 2);
        // The inspector needs its share first. Height beyond that enlarges Program until the image fills the column.
        void ShareSpareHeight()
        {
            if (_collapseInspector.IsChecked != true)
                side.RowDefinitions[0].MinHeight = Math.Clamp(side.Bounds.Height - liveCard.Bounds.Height - InspectorHeight, 0, ProgramCardHeight);
        }
        side.SizeChanged += (_, _) => ShareSpareHeight();
        liveCard.SizeChanged += (_, _) => ShareSpareHeight();
        Ui.Place(workspace, side, 1, 1);
        _collapseInspector.IsCheckedChanged += (_, _) =>
        {
            var collapsed = _collapseInspector.IsChecked == true;
            _collapseInspector.Content = collapsed ? "Show inspector" : "Hide inspector";
            _inspector.IsVisible = !collapsed;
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
        var status = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8, Margin = new Thickness(2, 0) };
        _cancelImport = Ui.Button("Cancel operation", () => _importCancellation?.Cancel(), "small"); _cancelImport.IsVisible = false;
        Ui.Place(status, _status, 0); Ui.Place(status, _cancelImport, 1); Ui.Place(status, Ui.Text("F1  Shortcuts   F12  Blackout", 12, StudioColors.Muted), 2);
        Ui.Place(footer, status, 0);
        Ui.Place(footer, BuildLiveClipTiming(), 1);
        Ui.Place(root, footer, 0, 2);
        return root;
    }

    private void OpenEffectInspector(EffectScope scope)
    {
        _collapseInspector.IsChecked = false;
        _inspector.SelectedIndex = 1;
        _effectRack.SelectScope(scope);
    }

    private void OnChanged(ChangeKind kind)
    {
        _preview.ProgramSpoutOutput?.SetBlackout(_engine.Project.Blackout);
        _preview.ProgramVirtualCamera?.SetBlackout(_engine.Project.Blackout);
        if (kind == ChangeKind.Structure && !ReferenceEquals(_matrixProject, _engine.Project))
            _preview.ProgramVirtualCamera?.Invalidate();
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
        if (kind is ChangeKind.Structure or ChangeKind.Playback or ChangeKind.ClipPlayback or ChangeKind.PlaybackCompleted) _media.Synchronize(_engine.Project);
        else if (kind == ChangeKind.Parameter) _media.SynchronizeClipTempo(_engine.Project);
        SynchronizeCuePreparation();
        if (kind is ChangeKind.ClipPlayback or ChangeKind.Presentation) RefreshVisibleThumbnails();
        if (_learnTarget?.EffectId is { } effectId && _engine.FindEffect(effectId) is null) { _learnTarget = null; _learnStatus.Text = "Target removed; MIDI learning cancelled."; }
        if (kind == ChangeKind.Structure && _learnTarget is { } learning && MixerEngine.IsSelectedClipBeatPreset(learning.Action) &&
            (IsPresentationSet || !ReferenceEquals(_matrixProject, _engine.Project))) CancelMidiLearn();
        if (kind == ChangeKind.Structure && _learnTarget?.Action is (ControlAction.LookMorph or ControlAction.StartLookMorph) &&
            !ReferenceEquals(_matrixProject, _engine.Project)) CancelMidiLearn();
        if (kind == ChangeKind.Structure) RebuildRows();
        else if (kind == ChangeKind.Bank)
        {
            var retainFocus = FocusManager?.GetFocusedElement() is ClipTile;
            SelectApcBank();
            ScrollMatrixTo(BankOffset);
            if (retainFocus) FocusSelectedTile();
        }
        if (kind is ChangeKind.Structure or ChangeKind.Library) _libraryWindow?.RefreshCatalog();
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
        if (!ReferenceEquals(_matrixProject, _engine.Project) || _renderedBank != _engine.Project.SlotBank)
        {
            _matrixProject = _engine.Project;
            SelectApcBank();
            offset = BankOffset;
        }
        if (_engine.Find(_selectedLayer) is null) _selectedLayer = _engine.Project.Layers[0].Id;
        _selectedSlot = Math.Clamp(_selectedSlot, 0, _engine.SlotCount-1);
        _selection.Reconcile(_selection.LayerId is { } selectionLayer ? _engine.Find(selectionLayer) : null);
        _rows.Children.Clear(); _rowViews.Clear();
        for (var i = 0; i < _engine.Project.Layers.Count; i++)
        {
            var layer = _engine.Project.Layers[i];
            var view = new LayerRow(this, layer, i);
            _rowViews.Add(layer.Id, view); _rows.Children.Add(view.Container);
        }
        ApplyMatrixOffset(offset);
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
            _master.Value = _engine.Project.MasterOpacity;
            _masterReadout.Text = $"{_engine.Project.MasterOpacity*100:0}%";
            _masterFx.Content = "Master FX" + (_engine.Project.MasterEffects.Count > 0 ? $" · {_engine.Project.MasterEffects.Count}" : "");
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
            RefreshMidiFeedback();
            RefreshAudioChoices();
            RefreshLibraryDestination();
            foreach (var row in _rowViews.Values) row.Refresh();
            var layer = _engine.Find(_selectedLayer)!;
            var clip = layer.Clips[_selectedSlot];
            RefreshPresentationMode(layer);
            _selected.Text = clip?.Name ?? "Empty slot";
            _source.Text = $"{layer.Name} / slot {_selectedSlot + 1:00}";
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
        _boothButton.Content = enabled ? "Booth view on" : "Booth view";
        _programDimmer.IsVisible = enabled;
        foreach (var row in _rowViews.Values)
            row.SetThumbnailOpacity(enabled ? BoothThumbnailOpacity : NormalThumbnailOpacity);
    }

    private void Select(Guid layer, int slot, bool launch)
    {
        _selectedLayer = layer; _selectedSlot = slot;
        if (_engine.Find(layer) is { } selectedLayer) _selection.Select(selectedLayer, slot, ClipSelectionMode.Replace);
        if (launch) LaunchSelected();
        Refresh();
    }
    private void LaunchSelected()
    {
        if (!IsPresentationSet) _engine.Execute(new(ControlAction.LaunchClip, _selectedLayer, _selectedSlot));
        else if (SelectedClip is { } clip && !_engine.StartPlaylist(_selectedLayer, clip.Id))
            SetStatus("Select an image, video or GIF in an available presentation feed.");
    }
    private void ClearSelected() => _engine.SetClip(_selectedLayer, _selectedSlot, null);
    private void RemoveLayer()
    {
        var layer = _engine.Find(_selectedLayer)!;
        if (layer.Clips.Any(c => c is not null)) { SetStatus("Clear the layer's clips before removing it."); return; }
        _engine.RemoveLayer(_selectedLayer);
    }
    private void AddGenerator()
    {
        var name = _generator.SelectedItem as string ?? "Aurora";
        if (_engine.Find(_selectedLayer)!.Clips[_selectedSlot] is not null) { SetStatus("Choose an empty slot, or clear the selected slot first."); return; }
        _engine.SetClip(_selectedLayer, _selectedSlot, new() { Name = name, Source = name, Kind = SourceKind.Generator, PadColor = 49 });
    }

    private async Task ImportMedia()
    {
        if (_fileDialogOpen || !CanEdit()) return;
        _fileDialogOpen = true;
        var editRevision = _engine.PerformanceLockRevision;
        var targetLayer = _selectedLayer;
        var targetSlot = _selectedSlot;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import clips, images or a shader", AllowMultiple = true,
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
            _ => $"Learning {target.Action}… Move a knob/fader or press a pad."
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
            if ((target.Action == ControlAction.StartLookMorph || MixerEngine.IsSelectedClipBeatPreset(target.Action)) &&
                message is { Kind: MidiMessageKind.ControlChange, Value: < 64 }) return;
            if (!_engine.Bind(message,target)) { _learnTarget = null; _learnStatus.Text = "Target unavailable or mapping limit reached; select a target again."; SetStatus(_learnStatus.Text); return; }
            _learnTarget = null;
            _learnStatus.Text = $"Mapped {message.Device} / {message.Kind} {message.Number} → {_engine.DescribeMidiTarget(target)}";
            SetStatus(_learnStatus.Text);
            return;
        }
        _engine.ApplyMidi(message,ApcMiniProfile.Resolve(message,_engine.Project));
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
        if (_importing) { LibraryStatus("Finish or cancel the current media operation before opening a session."); return; }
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
        AttachBlackoutShortcut(window);
        window.KeyDown += (_, args) =>
        {
            if (args.Key == Key.F11) { window.WindowState = window.WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen; args.Handled = true; }
            if (args.Key == Key.Escape) { window.WindowState = WindowState.Normal; args.Handled = true; }
        };
        window.Closed += (_, _) => { _outputWindow = null; _outputSurface = null; };
        window.Show();
        var external = Screens.All.FirstOrDefault(s => !s.IsPrimary);
        if (external is not null) window.Position = new PixelPoint(external.WorkingArea.X + 40, external.WorkingArea.Y + 40);
        SetStatus("Output open · move to a display · F11 fullscreen · Esc windowed");
    }

    private void Heartbeat()
    {
        _effectRack.RefreshPerformance();
        _midiMappingsWindow?.RefreshPickup();
        RefreshPerformanceReadouts();
        RecoveryHeartbeat();
        if (DateTime.UtcNow >= _nextThumbnailRefresh)
        { _nextThumbnailRefresh = DateTime.UtcNow.AddSeconds(2); _libraryWindow?.RefreshMetadata(); RefreshVisibleThumbnails(); _thumbnails.CheckFiles(); }
        var live = _engine.Project.Layers.Count(l => l.ActiveClip is not null && !l.Muted);
        _fps.Text = $"{_preview.FramesPerSecond:0} FPS · {live} live";
        var previewPacing = _preview.IsPreviewPaced ? "\nPreview target 30 FPS while output is under load" : "";
        ToolTip.SetTip(_fps, $"{_fps.Text} · {_preview.LastEffectPasses} FX passes\n{_preview.DeviceDescription}{previewPacing}");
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
        .Concat(_libraryWindow?.VisiblePosters ?? [])
        .Concat(_showWindow?.VisiblePosters ?? []));

    private void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape && _directGroupKind is not null)
        { CancelMatrixGrouping(); args.Handled = true; return; }
        if (FocusManager?.GetFocusedElement() is not TextBox && args.KeyModifiers.HasFlag(KeyModifiers.Control) && args.Key is Key.Z or Key.Y)
        { RestoreEdit(args.Key == Key.Y || args.KeyModifiers.HasFlag(KeyModifiers.Shift)); args.Handled = true; return; }
        if (TryLaunchPatchShortcut(args) || HandleMatrixKey(args)) return;
        if (args.Key == Key.Escape) { _engine.Execute(new(ControlAction.Blackout)); args.Handled = true; }
        if (args.KeyModifiers.HasFlag(KeyModifiers.Control) && args.Key == Key.S) { _ = SaveProject(); args.Handled = true; }
        if (args.KeyModifiers.HasFlag(KeyModifiers.Control) && args.Key == Key.O) { _ = LoadProject(); args.Handled = true; }
        if (args.KeyModifiers == KeyModifiers.Control && args.Key == Key.N) { _ = OpenNewSet(demo: false); args.Handled = true; }
        if (args.KeyModifiers != KeyModifiers.None) return;
        if (args.Key == Key.F1) { OpenShortcuts(); args.Handled = true; }
        if (args.Key == Key.F8) { _ = SaveStill(); args.Handled = true; }
        if (args.Key == Key.F9) { _ = ToggleRecording(); args.Handled = true; }
    }

    private void SetStatus(string text) { _status.Text = text; ToolTip.SetTip(_status, text); }
    private void ShowError(Exception error) { SetStatus(error.Message); AppLog.Write(error.ToString()); }

    private sealed class LayerRow
    {
        private const double TileHeight = 104, CompactTileHeight = 74;
        private static readonly IBrush TileCaption = Ui.Brush(StudioColors.Recessed);
        private static readonly IBrush TileIdle = Ui.Brush(StudioColors.Raised);
        private static readonly IBrush TileSelected = Ui.Brush("#303940");
        private static readonly IBrush TileActive = Ui.Brush("#282E27");
        private static readonly IBrush TileDrop = Ui.Brush("#433322");
        private static readonly IBrush TileOutline = Ui.Brush(StudioColors.ControlBorder);
        private static readonly IBrush TileSelection = Ui.Brush(StudioColors.Selection);
        private static readonly IBrush TileLive = Ui.Brush(StudioColors.Live);
        private static readonly IBrush TileQueued = Ui.Brush(StudioColors.Pending);
        private static readonly IBrush TileMuted = Ui.Brush(StudioColors.Danger);
        private static readonly IBrush TileText = Ui.Brush(StudioColors.Text);
        private static readonly IBrush TileSecondary = Ui.Brush(StudioColors.Muted);
        private static readonly IReadOnlyDictionary<int, IBrush> PadLabelBrushes =
            PadColors.Choices.ToDictionary(pad => pad.Midi, pad => CreatePadLabelBrush(pad.Hex));
        private static readonly IBrush DefaultPadLabelBrush = CreatePadLabelBrush(PadColors.Hex(-1));

        private readonly MainWindow _host;
        private readonly LayerState _layer;
        private readonly int _rowIndex;
        private readonly MatrixClipStrip _strip = new();
        private readonly ClipTile[] _clips;
        private readonly TextBlock[] _clipBadges;
        private readonly TextBlock[] _clipNames;
        private readonly TextBlock[] _clipStates;
        private readonly TextBlock[] _clipQueues;
        private readonly Border[] _clipSelections;
        private readonly Border[] _clipGroupMarkers;
        private readonly Border[] _clipGroupDrafts;
        private readonly TextBlock[] _clipGroupLabels;
        private readonly Image[] _clipPreviews;
        private readonly Slider _opacity;
        private readonly TextBlock _opacityValue=Ui.Text("",11,StudioColors.Text,true);
        private readonly Button _mute;
        private readonly Button _fx;
        private readonly TextBlock _protected=Ui.Text("COLUMN PROTECTED",9,StudioColors.Pending,true);
        private readonly TextBlock _muted=Ui.Text("MUTED",10,StudioColors.Danger,true);
        public Border Container { get; }
        public Control ClipStrip => _strip;

        public LayerRow(MainWindow host, LayerState layer, int index)
        {
            _host = host; _layer = layer; _rowIndex = index; _clips = new ClipTile[MatrixColumns + 1];
            _clipBadges = new TextBlock[_clips.Length];
            _clipNames = new TextBlock[_clips.Length];
            _clipStates = new TextBlock[_clips.Length];
            _clipQueues = new TextBlock[_clips.Length];
            _clipSelections = new Border[_clips.Length];
            _clipGroupMarkers = new Border[_clips.Length];
            _clipGroupDrafts = new Border[_clips.Length];
            _clipGroupLabels = new TextBlock[_clips.Length];
            _clipPreviews = new Image[_clips.Length];
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("116,*,96"), ColumnSpacing = 8, MinHeight = 50 };
            var number = Ui.Text($"{index + 1:00}", 11, StudioColors.Muted, true);
            var label = Ui.Button(layer.Name, () => host.Select(layer.Id, 0, false), "small");
            label.Padding = new Thickness(2, 0);
            label.Background = Brushes.Transparent;
            label.BorderThickness = new Thickness(0);
            label.HorizontalAlignment = HorizontalAlignment.Stretch;
            label.HorizontalContentAlignment = HorizontalAlignment.Left;
            label.Content = Ui.Text(layer.Name, 12);
            AutomationProperties.SetName(label, layer.Name);
            ToolTip.SetTip(label, layer.Name);
            _mute = Ui.Button("M", () => host._engine.ToggleMute(layer.Id), "small");
            var stop = Ui.Button("■", () => host._engine.Execute(new(ControlAction.StopLayer, layer.Id)), "small");
            _fx = Ui.Button("FX", () => {
                host.Select(layer.Id, layer.ActiveSlot ?? 0, false);
                host.OpenEffectInspector(EffectScope.Layer);
            }, "small");
            foreach (var action in new[] { _mute, stop, _fx })
            {
                action.MinHeight = 40;
                action.Padding = new Thickness(3, 2);
                action.HorizontalAlignment = HorizontalAlignment.Stretch;
            }
            ToolTip.SetTip(_mute, "Mute layer");
            ToolTip.SetTip(stop, "Stop layer");
            AutomationProperties.SetName(_mute, $"Mute {layer.Name}");
            AutomationProperties.SetName(stop, $"Stop {layer.Name}");
            AutomationProperties.SetName(_fx, $"{layer.Name} effects");
            var actions = Ui.Columns("*,*,*", _mute, stop, _fx);
            actions.ColumnSpacing = 4;
            var controls = Ui.Stack(Ui.Columns("Auto,*", number, label), actions, _muted, _protected);
            controls.Spacing = 3;
            Ui.Place(grid, controls, 0);
            for (var i = 0; i < _clips.Length; i++)
            {
                var button = new ClipTile(host, layer.Id, i);
                button.HorizontalAlignment = HorizontalAlignment.Stretch; button.VerticalAlignment = VerticalAlignment.Center; button.Padding = new Thickness(2);
                button.Height = host._compactMatrix.IsChecked == true ? CompactTileHeight : TileHeight;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.VerticalContentAlignment = VerticalAlignment.Stretch;
                _clipBadges[i] = Ui.Text("", 9, bold: true);
                _clipNames[i] = Ui.Text("", 11, StudioColors.Text, bold: true);
                _clipNames[i].MaxLines = 2;
                _clipStates[i] = Ui.Text("", 10, bold: true);
                _clipQueues[i] = Ui.Text("", 10, StudioColors.Pending, bold: true);
                var content = new Grid { ClipToBounds = true, IsHitTestVisible = false };
                _clipPreviews[i] = new Image { Stretch = Stretch.Uniform };
                content.Children.Add(_clipPreviews[i]);
                var tileHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), VerticalAlignment = VerticalAlignment.Top };
                Ui.Place(tileHeader, new Border { Background = TileCaption, Padding = new Thickness(4, 2),
                    HorizontalAlignment = HorizontalAlignment.Left, Child = _clipBadges[i] }, 0);
                _clipSelections[i] = new Border { Background = TileCaption, Padding = new Thickness(4, 2),
                    Child = Ui.Text("✓", 10, StudioColors.Selection, bold: true) };
                Ui.Place(tileHeader, _clipSelections[i], 1);
                content.Children.Add(tileHeader);
                _clipGroupLabels[i] = Ui.Text("", 10, StudioColors.Text, true);
                _clipGroupMarkers[i] = new Border
                {
                    Name = "MatrixClipGroupMarker", IsVisible = false, BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(4, 0, 0, 0), Child = _clipGroupLabels[i]
                };
                var caption = Ui.Stack(_clipGroupMarkers[i], _clipQueues[i], _clipStates[i], _clipNames[i]); caption.Spacing = 0;
                content.Children.Add(new Border { Background = TileCaption, Padding = new Thickness(2),
                    VerticalAlignment = VerticalAlignment.Bottom, Child = caption });
                _clipGroupDrafts[i] = new Border
                {
                    Name = "MatrixClipGroupDraft", IsVisible = false, BorderBrush = Ui.Brush(StudioColors.Selection),
                    BorderThickness = new Thickness(2), Background = Ui.Brush("#14B5C7D9"), CornerRadius = new CornerRadius(3),
                    Child = new Border { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                        Background = Ui.Brush(StudioColors.Recessed), Padding = new Thickness(4, 2),
                        Child = Ui.Text("✓", 11, StudioColors.Selection, true) }
                };
                content.Children.Add(_clipGroupDrafts[i]);
                button.Content = content;
                host.WireDropTarget(button, layer.Id, () => button.Slot);
                _clips[i] = button; _strip.Children.Add(button);
            }
            SetThumbnailOpacity(host._boothMode ? BoothThumbnailOpacity : NormalThumbnailOpacity);
            Ui.Place(grid, _strip, 1);
            _opacity = new Slider { Minimum = 0, Maximum = 1, Value = layer.Opacity, VerticalAlignment = VerticalAlignment.Center };
            _opacity.PropertyChanged += (_, args) => { if (!host._updating && args.Property == Slider.ValueProperty) host._engine.Execute(new(ControlAction.LayerOpacity, layer.Id), _opacity.Value); };
            Ui.ConfigureFader(_opacity, layer.Name + " opacity");
            _opacity.Height = 40;
            _opacityValue.HorizontalAlignment = HorizontalAlignment.Right;
            var fader=Ui.Stack(_opacityValue,_opacity); fader.Spacing=0; fader.VerticalAlignment=VerticalAlignment.Center;
            Ui.Place(grid, fader, 2);
            Container = new Border { Padding = new Thickness(6), Background = Ui.Brush(StudioColors.Surface), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = grid };
            host.WireDropTarget(Container, layer.Id, () => layer.Clips.FindLastIndex(c => c is not null)+1);
        }

        public ClipTile? FindTile(int slot) => _clips.FirstOrDefault(tile => tile.IsVisible && tile.Slot == slot);

        public ClipTile? TileAt(Point point) => new Rect(_strip.Bounds.Size).Contains(point)
            ? _clips.FirstOrDefault(tile => tile.IsVisible && tile.Bounds.Contains(point)) : null;

        public void SetViewport(int first, int count, double fraction)
        {
            _strip.SetFraction(fraction);
            for (var i = 0; i < _clips.Length; i++)
            {
                _clips[i].SetSlot(first + i);
                _clips[i].IsVisible = i < count;
            }
        }

        public void SetThumbnailOpacity(double opacity)
        {
            foreach (var image in _clipPreviews) image.Opacity = opacity;
        }

        public void SetTileDensity(bool compact)
        {
            foreach (var tile in _clips) tile.Height = compact ? CompactTileHeight : TileHeight;
        }

        public void RefreshDrivenOpacity(PerformanceFrame frame)
        {
            var target=new ControlTarget(ControlAction.LayerOpacity,_layer.Id); var driven=_host._engine.IsDriven(target);
            _opacityValue.Text=driven ? $"{_layer.Opacity:P0} → {frame.Read(target,_layer.Opacity):P0}" : _layer.Opacity.ToString("P0");
            ToolTip.SetTip(_opacityValue,driven ? "Manual base → effective · "+_host._engine.DriverStatus(target) : _host._engine.DriverStatus(target));
        }
        public void Refresh()
        {
            _opacity.Value = _layer.Opacity;
            if (_host.IsPresentationSet)
            {
                var state = _host._engine.ReadPlaylist(_layer.Id);
                _protected.Text = state.Phase.ToString().ToUpperInvariant();
                _protected.IsVisible = state.Phase is PlaylistPhase.Preparing or PlaylistPhase.Waiting or PlaylistPhase.Blocked;
                ToolTip.SetTip(_protected, state.Error ?? state.Next?.Name);
            }
            else
            {
                _protected.Text = "COLUMN PROTECTED";
                _protected.IsVisible = _layer.IgnoreColumnLaunch;
                ToolTip.SetTip(_protected, null);
            }
            _muted.IsVisible = _layer.Muted;
            _mute.Foreground = _layer.Muted ? TileMuted : TileSecondary;
            Avalonia.Automation.AutomationProperties.SetName(_mute, $"{(_layer.Muted ? "Unmute" : "Mute")} {_layer.Name}");
            _fx.Content = _layer.Effects.Count > 0 ? $"{_layer.Effects.Count} FX" : "FX";
            _fx.Foreground = _layer.EffectsEnabled && _layer.Effects.Any(e => e.Enabled && e.Mix > 0) ? TileLive : TileSecondary;
            ToolTip.SetTip(_fx, "Layer effects · applied to every clip" + (_layer.EffectsEnabled ? "" : " · chain bypassed"));
            Container.BorderBrush = Ui.Brush(_host._dropLayer == _layer.Id ? StudioColors.Accent :
                _host._selectedLayer == _layer.Id ? StudioColors.ControlBorder : StudioColors.Border);
            RefreshSlots();
        }

        public void RefreshSlots()
        {
            var inputReady = _layer.ActiveClip?.Kind == SourceKind.Patch ? _host._media.PatchFor(_layer.Id)?.IsReady == true :
                _layer.ActiveClip?.Kind.IsLiveInput() != true || _host._media.FrameFor(_layer.Id) is not null;
            var activeState = _layer.Muted ? "MUTED" : !inputReady
                ? (_host._media.ErrorFor(_layer.Id) is null ? "WAIT" : "OFFLINE")
                : _layer.Paused ? "PAUSED" : "LIVE";
            var activeBrush = _layer.Muted ? TileMuted : !inputReady ? TileQueued : _layer.Paused ? TileText : TileLive;
            var playlist = _host.IsPresentationSet;
            var run = playlist ? _host._engine.ReadPlaylist(_layer.Id) : default;
            var queuedClipId = playlist
                ? (run.Phase != PlaylistPhase.Stopped && run.Next?.Id != run.Current?.Id ? run.Next?.Id : null)
                : _host._engine.QueuedFor(_layer.Id)?.ClipId;
            for (var i = 0; i < _clips.Length; i++)
            {
                var button = _clips[i];
                if (!button.IsVisible) continue;
                var slot = button.Slot;
                var clip = slot < _layer.Clips.Count ? _layer.Clips[slot] : null;
                var active = _layer.ActiveSlot == slot;
                var selected = clip is not null && _host._selection.LayerId == _layer.Id && _host._selection.Ids.Contains(clip.Id);
                var currentSlot = _host._selectedLayer == _layer.Id && _host._selectedSlot == slot;
                var drop = _host._dropLayer == _layer.Id && _host._dropSlot == slot;
                var queued = clip is not null && queuedClipId == clip.Id;
                var cut = clip is not null && _host._cutClips?.Ids.Contains(clip.Id) == true;
                button.Background = drop ? TileDrop : selected ? TileSelected : active ? TileActive : clip is null ? TileCaption : TileIdle;
                button.BorderBrush = drop || queued ? TileQueued : currentSlot || selected ? TileSelection : active ? activeBrush : TileOutline;
                var type = clip is null ? "" : ClipPresentation.TypeLabel(clip);
                _clipBadges[i].Text = clip is null ? "+" : clip.Kind switch
                {
                    SourceKind.Generator => "GEN", SourceKind.LiveCapture => "INPUT", SourceKind.Spout => "SPOUT", _ => type
                };
                _clipStates[i].Text = active ? activeState : "";
                _clipStates[i].Foreground = activeBrush;
                _clipStates[i].IsVisible = active;
                _clipQueues[i].Text = queued ? (playlist ? "NEXT" : "QUEUED") : "";
                _clipQueues[i].IsVisible = queued;
                _clipSelections[i].IsVisible = selected;
                _clipBadges[i].Foreground = clip is null ? TileSecondary : PadLabelBrushes.GetValueOrDefault(clip.PadColor, DefaultPadLabelBrush);
                _clipBadges[i].FontSize = clip is null ? 16 : 9;
                var name = clip?.Name ?? "Empty";
                if (_clipNames[i].Text != name)
                {
                    _clipNames[i].TextWrapping = name.Any(char.IsWhiteSpace) ? TextWrapping.WrapWithOverflow : TextWrapping.NoWrap;
                    _clipNames[i].Text = name;
                }
                _clipNames[i].Foreground = clip is null ? TileSecondary : TileText;
                var clipGroup = clip is null ? null : _host._clipGroupsById.GetValueOrDefault(clip.Id);
                var picked = clip is not null && _host._matrixGroupPicks.Contains(clip.Id);
                _clipGroupDrafts[i].IsVisible = picked;
                var areaGroup = _host._areaGroupsByCell.GetValueOrDefault((_rowIndex, slot));
                var groupMarker = _clipGroupMarkers[i];
                if (!ReferenceEquals(groupMarker.Tag, clipGroup))
                {
                    groupMarker.Tag = clipGroup;
                    groupMarker.IsVisible = clipGroup is not null;
                    if (clipGroup is not null)
                    {
                        groupMarker.BorderBrush = Ui.Brush(clipGroup.Color);
                        _clipGroupLabels[i].Text = clipGroup.Name;
                    }
                }
                button.Opacity = cut ? .55 : 1;
                var accessibleName = $"{_layer.Name}, slot {slot + 1:00}, {clip?.Name ?? "empty"}"
                    + (active ? $", {activeState.ToLowerInvariant()}" : "") + (queued ? ", queued" : "")
                    + (selected ? ", selected" : "") + (cut ? ", cut" : "") + (picked ? ", picked for group" : "");
                Avalonia.Automation.AutomationProperties.SetName(button, accessibleName);
                var action = _host._selectionMode ? "Toggle selection"
                    : playlist && clip is not null && !PlaylistSettings.Supports(clip.Kind) ? "Select a media slide to play"
                    : playlist ? "Play feed from this slide" : "Launch clip";
                var locked = _host._engine.PerformanceLocked;
                var groups = (areaGroup is null ? "" : $"\nArea · {areaGroup.Name}") +
                    (clipGroup is null ? "" : $"\nClip group · {clipGroup.Name}");
                var patchHelp = locked || _host.IsPresentationSet || _host._directGroupKind is not null ? "" : " Shift+F10 opens patch actions.";
                Avalonia.Automation.AutomationProperties.SetHelpText(button,
                    (clip is null ? (locked ? "Empty slot. Edits locked." : "Empty slot. Paste or drop media here.") : $"{action} with Enter or Space.") + patchHelp + groups);
                var tip = clip is null
                    ? $"Slot {slot + 1} · " + (locked ? "Edits locked" : "Drop files or clips here")
                    : $"{type} · {clip.Name}\n{(clip.Kind.IsLiveInput() && active ? _host._media.LiveInputStatus(_layer.Id) : clip.Kind == SourceKind.LiveCapture ? "Windows video device" : clip.Source)}\n{(ClipPlayback.Supports(clip.Kind) ? (playlist ? "" : clip.Playback.ModeLabel+" · ")+clip.Playback.RangeLabel : "")}\n{action} · Ctrl/Shift-click: select" +
                        (locked ? "" : " · Drag: move\nDrop here: insert and push occupied slots right");
                ToolTip.SetTip(button, tip + groups);
            }
            RefreshThumbnails();
        }

        private static IBrush CreatePadLabelBrush(string hex)
        {
            var color = Color.Parse(hex);
            return new ImmutableSolidColorBrush(Color.FromRgb((byte)(color.R * .48 + 255 * .52),
                (byte)(color.G * .48 + 255 * .52), (byte)(color.B * .48 + 255 * .52)));
        }

        public void RefreshThumbnails()
        {
            for (var i = 0; i < _clips.Length; i++)
            {
                var clip = _clips[i].IsVisible ? _layer.Clips.ElementAtOrDefault(_clips[i].Slot) : null;
                _clipPreviews[i].Source = clip is null ? null : _host._thumbnails.Get(clip.Id);
                if (clip is not null && _host._thumbnails.ErrorFor(clip.Id) is { } error)
                    ToolTip.SetTip(_clips[i], $"{clip.Name}\nPreview unavailable: {error}\nClick to try playback. Preview shows the source without effects.");
            }
        }
    }
}
