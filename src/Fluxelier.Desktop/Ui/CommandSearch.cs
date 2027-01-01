using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

/// <param name="Words">Other words people may look for.</param>
internal sealed record AppCommand(string Group, string Name, Action Run, string? Keys = null, string? Words = null);

/// <summary>A search field over the main window that lists every command. It takes the keyboard while it is open.</summary>
internal sealed class CommandSearch : Border
{
    private readonly TextBox _query = new() { PlaceholderText = "Search commands, cues and recent sets…", MinHeight = 40, FontSize = 15 };
    private readonly ListBox _results = new() { MaxHeight = 400, Background = Brushes.Transparent };
    private readonly TextBlock _empty = Ui.Help("Nothing found");
    private IReadOnlyList<AppCommand> _commands = [];
    private IInputElement? _returnFocus;

    internal IReadOnlyList<AppCommand> Shown => _results.ItemsSource as IReadOnlyList<AppCommand> ?? [];
    internal TextBox Query => _query;

    internal CommandSearch()
    {
        IsVisible = false;
        Width = 620;
        Margin = new Thickness(0, 72, 0, 0);
        VerticalAlignment = VerticalAlignment.Top;
        HorizontalAlignment = HorizontalAlignment.Center;
        Background = Ui.Brush(StudioColors.Surface);
        BorderBrush = Ui.Brush(StudioColors.Accent);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(6);
        Padding = new Thickness(12);
        BoxShadow = new BoxShadows(new BoxShadow { Blur = 28, OffsetY = 8, Color = Color.FromArgb(150, 0, 0, 0) });
        AutomationProperties.SetName(_query, "Search commands");
        AutomationProperties.SetName(_results, "Commands");
        ScrollViewer.SetHorizontalScrollBarVisibility(_results, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        _results.ItemTemplate = new FuncDataTemplate<AppCommand>((command, _) => command is null ? null : Row(command));
        _empty.Margin = new Thickness(12, 8);
        Child = Ui.Stack(_query, new Panel { Children = { _results, _empty } });
        // TextChanged arrives later. Enter could then still run a command of the previous list.
        _query.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) Filter(); };
        _results.PointerReleased += (_, args) => { if (args.InitialPressMouseButton == MouseButton.Left) RunSelected(); };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, (_, args) => args.Handled |= IsVisible, RoutingStrategies.Bubble);
        LostFocus += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (IsVisible && !IsKeyboardFocusWithin) Close(returnFocus: false); });
    }

    internal void Open(IReadOnlyList<AppCommand> commands, IInputElement? focused)
    {
        _commands = commands;
        _returnFocus = focused;
        _query.Text = "";
        IsVisible = true;
        Filter();
        _query.Focus();
    }

    internal void Close(bool returnFocus = true)
    {
        if (!IsVisible) return;
        IsVisible = false;
        _commands = [];
        if (returnFocus) (_returnFocus ?? TopLevel.GetTopLevel(this))?.Focus();
        _returnFocus = null;
    }

    private void Filter()
    {
        var query = _query.Text ?? "";
        var found = _commands.Select((command, index) => (Command: command, Index: index, Rank: CommandMatch.Rank(query, command.Name, command.Words + " " + command.Group)))
            .Where(entry => entry.Rank is not null).OrderBy(entry => entry.Rank).ThenBy(entry => entry.Index).Select(entry => entry.Command).ToArray();
        _results.ItemsSource = found;
        _results.SelectedIndex = found.Length > 0 ? 0 : -1;
        _results.IsVisible = found.Length > 0;
        _empty.IsVisible = found.Length == 0;
    }

    private void OnKey(object? sender, KeyEventArgs args)
    {
        switch (args.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Enter: RunSelected(); break;
            case Key.Down: Move(1); break;
            case Key.Up: Move(-1); break;
            case Key.PageDown: Move(8); break;
            case Key.PageUp: Move(-8); break;
            default: return;
        }
        args.Handled = true;
    }

    private void Move(int step)
    {
        if (Shown.Count == 0) return;
        _results.SelectedIndex = Math.Clamp(_results.SelectedIndex + step, 0, Shown.Count - 1);
        _results.ScrollIntoView(_results.SelectedIndex);
    }

    private void RunSelected()
    {
        if (_results.SelectedItem is not AppCommand command) return;
        Close();
        command.Run();
    }

    private static Grid Row(AppCommand command)
    {
        var row = Ui.Columns("*,Auto,96", Ui.Text(command.Name, 13), Ui.Text(command.Keys ?? "", 11, StudioColors.Accent),
            Ui.Text(command.Group, 11, StudioColors.Muted));
        row.MinHeight = 24;
        return row;
    }
}

public sealed partial class MainWindow
{
    private readonly CommandSearch _commandSearch = new();

    /// <summary>What belongs to the application and not to the set.</summary>
    private Button BuildAppMenu()
    {
        var search = Ui.MenuAction("Search commands…", OpenCommandSearch);
        search.InputGesture = new KeyGesture(Key.K, KeyModifiers.Control);
        var shortcuts = Ui.MenuAction("Keyboard shortcuts…", OpenShortcuts);
        shortcuts.InputGesture = new KeyGesture(Key.F1);
        // A narrow window needs the room for the buttons, so the name gives way first.
        var name = new Viewbox
        {
            StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left,
            Child = Ui.Row(new Border { Width = 4, Height = 25, Background = Ui.Brush(StudioColors.Accent), CornerRadius = new CornerRadius(1) },
                Ui.Text(Program.ProductName, 24, bold: true), Ui.Text("▾", 14, StudioColors.Muted))
        };
        var button = new Button
        {
            Content = name, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Padding = new Thickness(0, 4, 4, 4),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Flyout = new MenuFlyout { Items = {
                search, shortcuts, BuildWorkspaceMenu(), _layerGroupsMenu, new Separator(),
                Ui.MenuAction("Phone remote control…", OpenRemoteControl), Ui.MenuAction("Unattended start…", OpenUnattendedStart), new Separator(),
                Ui.MenuAction("Show readiness…", OpenReadiness),
                Ui.MenuAction("Show check & diagnostics…", OpenShowCheck),
                Ui.MenuAction("Video decoding…", OpenVideoDecoding), Ui.MenuAction("System info…", () => _ = OpenSystemInfo()) } }
        };
        AutomationProperties.SetName(button, "Application menu");
        ToolTip.SetTip(button, "Workspaces, show readiness, command search and application tools");
        return button;
    }

    private void OpenCommandSearch()
    {
        CancelStopConfirmation();
        _commandSearch.Open(Commands(), FocusManager?.GetFocusedElement());
    }

    private List<AppCommand> Commands()
    {
        var list = new List<AppCommand>();
        void Add(string group, string name, Action run, string? keys = null, string? words = null, bool when = true)
        {
            if (when) list.Add(new(group, name, run, keys, words));
        }
        var edit = !_engine.PerformanceLocked;
        var vj = !IsPresentationSet;
        var clip = SelectedClip;

        Add("Live", _engine.Project.Blackout ? "Blackout off" : "Blackout on", () => _engine.Execute(new(ControlAction.Blackout)), "F12", "black dark");
        var resume = _engine.GroupPausedCount > 0;
        Add("Live", resume ? "Resume paused clips" : "Pause local clips", () =>
        {
            if (resume == (_engine.GroupPausedCount > 0)) ToggleGroupPause();
            else SetStatus("The pause state changed. Check the footer before continuing.");
        }, "Ctrl+Space", "pause all resume transport", vj && (resume || _engine.CanPauseClips));
        Add("Live", "Clear all solos", ClearAllSolos, words: "solo layers groups show hidden", when: vj && _engine.SoloCount > 0);
        Add("Live", "Stop all layers", RequestStopAll, words: "panic feeds");
        Add("Live", _engine.AutopilotRunning ? "Autopilot off" : "Autopilot on", () => _autopilotButton.IsChecked = !_engine.AutopilotRunning, words: "automatic random shuffle", when: vj);
        Add("Live", "Next autopilot change", () => _engine.AdvanceAutopilotNow(), words: "skip", when: _engine.AutopilotRunning);
        Add("Live", "Autopilot settings", () => _autopilotSettings.Flyout!.ShowAt(_autopilotSettings), words: "order beats shuffle", when: vj);
        Add("Live", "Beat 1 is now", () => _engine.SynchronizeBeat(), words: "sync tempo", when: vj);
        Add("Live", "Cancel queued starts", () => _engine.CancelQueuedLaunches(), when: vj);
        Add("Live", _boothMode ? "Booth view off" : "Booth view on", () => _boothButton.IsChecked = !_boothMode, words: "dim dark");
        Add("Live", _engine.PerformanceLocked ? "Unlock edits" : "Lock edits", () => _engine.SetPerformanceLocked(!_engine.PerformanceLocked), words: "protect");
        Add("Live", "Recording format…", OpenRecordingFormat, words: "ProRes 4444 alpha transparency MOV MP4 video size frame rate storage estimate", when: CanConfigureRecording);
        Add("Live", "Record sound", ToggleRecordingSound, words: "MP4 audio recording", when: CanConfigureRecording && !_settings.RecordProRes);
        Add("Live", "Recording folder…", () => _ = ChooseRecordingFolder(), words: "video destination");
        Add("Live", "Open recording folder", () => _ = OpenRecordingFolder(), words: "video destination");
        Add("Live", _preview.ProgramRecorder is null ? "Record Program" : "Stop recording", () => _ = ToggleRecording(), "F9", "video capture", _recordButton.IsEnabled);
        Add("Live", "Save still image", () => _ = SaveStill(), "F8", "screenshot picture");

        Add("Live", "Fade to the other group", () => _engine.FadeCrossfader(), words: "crossfader a/b auto take", when: vj && _engine.Project.Show.CrossfadeEnabled);

        Add("Output", "Open output", OpenOutput, words: "screen beamer projector fullscreen window");
        if (!vj) foreach (var feed in _engine.Project.Layers.Where(layer => _engine.CanPlayPlaylist(layer.Id)))
            Add("Output", "Open output · " + feed.Name, () => ShowPlaylistOutput(feed.Id), words: "screen feed");
        Add("Output", "Output profiles & mapping…", OpenOutputMapping, words: "warp blend mask projector edge", when: edit);
        Add("Output", "Close all outputs", CloseOutputs, when: OpenOutputs().Any());
        Add("Output", "Virtual camera output…", OpenVirtualCamera, words: "teams obs webcam");
        Add("Output", "Spout I/O…", OpenSpoutIo, words: "resolume touchdesigner texture");
        Add("Output", "LED lamps…", OpenLeds, words: "wled ddp artnet art-net strip matrix pixels lights");
        Add("Output", "Program scopes…", OpenProgramScopes, words: "waveform histogram levels");

        Add("Set", "Save session", () => _ = SaveProject(), "Ctrl+S");
        Add("Set", "Save session as…", () => _ = SaveProject(saveAs: true));
        Add("Set", "Collect set folder…", () => _ = CollectSetFolder(), words: "portable storage disk space originals copy share NAS export");
        Add("Set", "Export portable package…", () => _ = ExportPackage(), words: "copy usb share");
        Add("Set", "Open set or package…", () => _ = LoadProject(), "Ctrl+O", "load", edit);
        Add("Set", "New empty set", () => _ = OpenNewSet(demo: false), "Ctrl+N", when: edit);
        Add("Set", "Demo set", () => _ = OpenNewSet(demo: true), words: "example", when: edit);
        Add("Set", "Recovery…", () => _ = OpenRecovery(), words: "backup crash snapshot", when: edit);
        Add("Set", "Recovery options…", OpenRecoveryOptions, words: "backup interval autosave crash snapshots");
        Add("Set", "Save recovery snapshot now", SaveRecoveryNow, words: "backup autosave crash", when: CanSaveRecoveryNow);
        Add("Set", vj ? "Switch to Presentation mode" : "Switch to VJ mode", () => _setMode.SelectedIndex = vj ? 1 : 0, words: "signage feeds playlists", when: edit);

        Add("Add", "Media files…", () => _ = ImportMedia(), "Ctrl+I", "import video image gif apng shader", edit);
        Add("Add", "From YouTube…", () => _ = OpenYoutubeImport(), words: "import link download", when: edit);
        Add("Add", "From Shadertoy…", () => _ = OpenShadertoyImport(), words: "import link glsl", when: edit);
        Add("Add", "ISF or GLSL shader…", () => _ = ImportIsf(), words: "import effect fragment main mainImage local controls", when: edit && vj);
        if (edit && vj)
        {
            foreach (var name in GeneratorCatalog.Names.Where(name => name is not (GeneratorCatalog.LayersBelow or GeneratorCatalog.Blank)))
                Add("Add", (GeneratorCatalog.IsTitle(name) ? "Text · " : "Generator · ") + name, () => AddGenerator(name), words: "new clip title");
            Add("Add", "Blank clip", AddBlankClip, words: "new transparent clear layer cue column fade away");
            Add("Add", "Adjustment clip", AddAdjustmentClip, words: "new effects below layers");
        }
        Add("Add", "Missing demo media", () => _ = ImportDemoMedia(), words: "examples", when: edit);
        Add("Media", "Browse files", () => OpenBrowser(MediaPanel.Place.Files), words: "folders videos images drag");
        Add("Media", "Open generator look…", () => _ = OpenVisualLook(), words: "import visual json preset", when: vj);
        if (vj && clip is not null && GeneratorLook.CanCapture(clip))
            Add("Media", "Save generator look…", () => _ = SaveVisualLook(clip), words: "export visual json preset");
        Add("Media", "Favorite generators", () =>
        {
            OpenBrowser(MediaPanel.Place.Generators);
            _browser.GeneratorFilter.SelectedIndex = (int)GeneratorBrowser.Filter.Favorites;
        }, words: "starred visuals", when: vj);
        Add("Media", "Compare generators…", OpenGeneratorCompare, words: "preview patterns animated visuals overlays gallery", when: vj);
        Add("Media", "Browse generators", () => OpenBrowser(MediaPanel.Place.Generators), words: "sources text", when: vj);
        Add("Media", "Sources of this set", OpenSetSources, words: "library media manage files relink unused");
        Add("Media", "Show missing originals", () => { OpenSetSources(); _browser.Filter = MediaPanel.SourceFilter.Missing; }, words: "files offline relink filter");
        Add("Media", "Show unused sources", () => { OpenSetSources(); _browser.Filter = MediaPanel.SourceFilter.Unused; }, words: "library filter unplaced");
        Add("Media", "Show playback copies", () => { OpenSetSources(); _browser.Filter = MediaPanel.SourceFilter.Copies; }, words: "proxy hap filter");
        Add("Media", "Find missing files…", () => _ = FindMissingResources([]), words: "relink moved offline", when: edit);
        Add("Media", "Make Hap copies of all videos", () => _ = MakeCopies([.. VideosAmong().Select(video => video.Id)], VideoCopyKind.Hap), words: "proxy optimize convert performance review cache estimate disk space", when: edit);
        Add("Media", "Make Hap Q copies of all videos", () => _ = MakeCopies([.. VideosAmong().Select(video => video.Id)], VideoCopyKind.HapQ), words: "proxy optimize convert performance review cache estimate disk space", when: edit);
        Add("Media", "Make small copies of all videos", () => _ = MakeCopies([.. VideosAmong().Select(video => video.Id)], VideoCopyKind.Small), words: "proxy optimize convert performance review cache estimate disk space", when: edit);
        Add("Media", "Delete all playback copies…", () => _ = DeleteCopies(), words: "proxy hap space disk clean", when: edit);
        Add("Add", "Camera or video input…", () => _ = AddLiveInput(), words: "windows webcam capture grabber hdmi", when: edit);
        Add("Media", "Find clips…", () => _ = FindMatrixClip(), "Ctrl+F", "search file path source type group");
        if (_browser.Current == MediaPanel.Place.Set && _browser.Selection is { Count: > 0 } selectedSources)
            Add("Media", "Find placements…", FindPlacementsFor(selectedSources), words: "where used selected sources clips patches");

        Add("Clip", "Launch · " + clip?.Name, LaunchSelected, "Enter", when: clip is not null);
        if (edit && clip is not null && clip.Effects.Count < EffectCatalog.MaxPerChain)
            Add("Effects", "Try clip effects…", () =>
            {
                if (_engine.PerformanceLocked || !ReferenceEquals(clip, SelectedClip)) return;
                OpenEffectInspector(EffectScope.Clip);
                _effectRack.TryClipEffects(clip.Id);
            }, words: "preview demo browser generator prism");
        Add("Clip", "Trim & playback…", () => _ = EditClipPlayback(), words: "loop speed in out reverse", when: edit && clip is not null && ClipPlayback.Supports(clip.Kind));
        Add("Clip", "Size & position…", () => _ = EditClipFraming(), words: "crop scale move rotate", when: edit && clip is not null && ClipFraming.Supports(clip.Kind));
        Add("Clip", "Camera move…", () => _ = EditCameraMove(), words: "ken burns pan zoom", when: edit && clip is not null && ClipFraming.Supports(clip.Kind));
        Add("Clip", "Clip keyframes…", () => _ = EditClipKeyframes(), words: "automation", when: edit && vj && clip is not null && !clip.Kind.IsLiveInput());
        Add("Clip", "Node patch…", () => _ = OpenPatchEditor(_selectedLayer, _selectedSlot), words: "graph", when: edit && vj);

        Add("Window", vj ? "Show · cues & crossfader" : "Playlists", OpenShowOrPlaylists, words: "schedule slides order");
        Add("Show", _engine.Project.Show.CrossfadeEnabled ? "Turn A/B mixing off" : "Turn A/B mixing on", () => _engine.SetCrossfadeEnabled(!_engine.Project.Show.CrossfadeEnabled), words: "crossfader groups", when: edit && vj);
        Add("Window", "Perform · macros & modulation", () => OpenPerformance(), words: "lfo look morph gesture");
        Add("Window", "Nodes", OpenNodes, words: "network remote computers cluster");
        Add("Window", "Phone remote control…", OpenRemoteControl, words: "tablet mobile qr browser");
        Add("Window", "Unattended start…", OpenUnattendedStart, words: "autostart signage kiosk boot windows");
        Add("MIDI", "Map controls to MIDI and keys", () => SetMapping(true), "Ctrl+M", "learn assign controller keyboard", edit);
        Add("MIDI", "Controller profiles…", OpenControllerProfiles, words: "pads fader hardware device MIDI guide");
        Add("MIDI", "MIDI mappings…", () => OpenMidiMappings(), words: "controller keyboard keys learn");
        Add("MIDI", "Load mappings…", () => _ = ImportMidiMappings(), words: "controller file import", when: edit);
        Add("MIDI", "Save mappings…", () => _ = ExportMidiMappings(), words: "controller file export");
        Add("MIDI", "Reconnect MIDI devices", RefreshMidi, words: "controller refresh");
        Add("Window", "OSC…", OpenOscControl, words: "network control");
        list.AddRange(WorkspaceCommands());
        Add("Window", "Show readiness…", OpenReadiness, words: "preflight media outputs screens nodes checklist status");
        Add("Window", "Show check & diagnostics…", OpenShowCheck, words: "performance fps test");
        Add("Window", "Video decoding…", OpenVideoDecoding, words: "hardware acceleration d3d11 d3d11va gpu ffmpeg cpu fallback h264 hevc av1 hap");
        Add("Window", "System info…", () => _ = OpenSystemInfo(), words: "gpu version driver");
        Add("Window", "Keyboard shortcuts…", OpenShortcuts, "F1", "help keys");
        foreach (var (name, tab) in new[] { ("Clip", ClipTab), ("Effects", EffectsTab), ("Macros", MacrosTab), ("Media", MediaTab), ("Audio", AudioTab), ("MIDI", MidiTab), ("Set", SetTab) })
            Add("Inspector", "Show " + name + " tab", () => ShowInspector(tab), words: "panel");
        Add("Inspector", _collapseInspector.IsChecked == true ? "Show inspector" : "Hide inspector", () => _collapseInspector.IsChecked = _collapseInspector.IsChecked != true, words: "panel room");

        Add("Matrix", "Matrix overview…", OpenMatrixOverview, "Ctrl+Shift+F", "bank jump APC columns find active playing queued clips slots", when: _directGroupKind is null);
        Add("Matrix", "Review column…", () => OpenColumnReview(_selectedSlot), words: "inspect preview launch queue protected column draft cue", when: vj && _directGroupKind is null);
        if (vj && _directGroupKind is null) AddGroupFoldCommands((name, action, words) => Add("Matrix", name, action, words: words));
        Add("Matrix", _compactMatrix.IsChecked ? "Normal tiles" : "Compact tiles", () => _compactMatrix.IsChecked = !_compactMatrix.IsChecked, words: "size layers");
        Add("Matrix", "Add eight columns", AddClipColumns, words: "slots bank", when: _addBank.IsEnabled);
        Add("Matrix", vj ? "Add layer" : "Add feed", () => _engine.AddLayer(), words: "row", when: _addLayer.IsEnabled);
        Add("Matrix", vj ? "Remove layer" : "Remove feed", RemoveLayer, words: "row", when: _removeLayer.IsEnabled);
        Add("Matrix", "Layer groups…", OpenLayerGroups, words: "nested submix solo mute opacity blend", when: vj);
        if (vj)
            foreach (var group in _engine.Project.LayerGroups)
                Add("Effects", $"Group FX · {group.Name}", () =>
                {
                    if (_engine.Project.LayerGroupFor(group.Id) == group) OpenLayerGroupEffects(group.Id);
                }, words: "layer group effects chain");
        Add("Matrix", "Toggle clip protection from column launches", ToggleClipColumnProtection,
            words: "skip selected clips ignore trigger", when: vj && edit && clip is not null);
        Add("Matrix", "Color groups…", () => _ = OpenMatrixGroups(), words: "name columns areas", when: edit);
        Add("Matrix", "Draw a group over tiles", () => BeginMatrixGrouping(MatrixGroupKind.Area), words: "color area", when: edit);
        Add("Matrix", "Pick clips for a group", () => BeginMatrixGrouping(MatrixGroupKind.Clips), words: "color", when: edit);

        Add("Cue", "Review next cue…", OpenCueReview, words: "show changes layers keep restart missing hidden next", when: vj && _engine.SelectedCueId is not null);
        Add("Cue", "New cue…", NewCue, words: "scene show", when: edit && vj);
        if (vj) foreach (var cue in _engine.Project.Show.Cues) Add("Cue", "Prepare · " + cue.Name, () => { _engine.SelectCue(cue.Id); PrepareLiveCue(); }, words: "scene");
        if (edit) foreach (var path in _settings.RecentSets) Add("Recent", "Open · " + SetName(path), () => _ = OpenRecentSet(path));
        return list;
    }
}
