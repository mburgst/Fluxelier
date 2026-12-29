using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    internal CheckBox ColumnProtection { get; }=new() { Content="Protect from column launches",MinHeight=40 };
    private readonly Image _inspectorPreview = new() { Width = 60, Height = 42, Stretch = Stretch.Uniform };
    private readonly TextBlock _clipState = Ui.Text("", 10, StudioColors.Accent, true);
    private readonly TextBlock _setLayerName = Ui.Text("", 14, bold: true);
    private Button _launchClip = null!, _clipActions = null!, _clipFx = null!, _previewClip = null!;
    private Button _slideSettings = null!;
    private Button _sizeAndPosition = null!;
    private MenuItem _sizeAndPositionAction = null!;
    private Button _cameraMove = null!;
    private MenuItem _cameraMoveAction = null!;
    private MenuItem _cuePoints = null!, _beatLooperAction = null!;
    private MenuItem _copies = null!, _keyframes = null!;
    private MenuItem _newPatchFromClip = null!;
    private Grid _clipAppearance = null!;
    private Expander _padSettings = null!;
    private readonly ComboBox _clipStart = new() { ItemsSource = new[] { "Plays when launched", "Runs while held", "Press on, press off" }, MinHeight = 40, FontSize = 13 };
    private readonly CheckBox _clipInAutopilot = new() { Content = "Autopilot may start this clip", MinHeight = 36 };
    private const string ClipColumnHelp = "Skip on column launches, including whole-column autopilot. Direct starts, cues and per-layer autopilot still work.";
    private readonly CheckBox _clipColumnProtection = new() { Content = "Skip this clip in columns", MinHeight = 36 };
    private readonly ComboBox _layerTransition = new() { ItemsSource = TransitionCatalog.All.Select(style => style.Name).ToArray(), MinHeight = 40, MaxDropDownHeight = 420 };
    private readonly NumericUpDown _layerTransitionSeconds = new() { Minimum = 0, Maximum = 10, Increment = .1m, FormatString = "0.0", MinHeight = 40 };
    private readonly ComboBox _layerAutopilot = new() { ItemsSource = new[] { "Follows the plan of the set", "Has its own plan", "Left out" }, MinHeight = 40 };
    private readonly AutopilotPlanFields _layerPlan = new() { Name = "LayerAutopilotPlan" };
    private Control _layerTransitionFields = null!, _layerAutopilotFields = null!;
    private ScrollViewer _clipInspectorScroll = null!;
    private ClipDefinition? _shownClip;
    private ClipDefinition? SelectedClip => _engine.Find(_selectedLayer)?.Clips.ElementAtOrDefault(_selectedSlot);

    private static Grid InspectorButtons(params Control[] controls)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(',', controls.Select(_ => "*"))), ColumnSpacing = 8 };
        for (var i = 0; i < controls.Length; i++)
        {
            controls[i].MinHeight = 40; controls[i].HorizontalAlignment = HorizontalAlignment.Stretch;
            if (controls[i] is Button button) button.HorizontalContentAlignment = HorizontalAlignment.Center;
            Ui.Place(grid, controls[i], i);
        }
        return grid;
    }

    private Control BuildClipInspector()
    {
        _source.FontSize = 12; _selected.FontSize = 17;
        var identity = new Grid { ColumnDefinitions = new ColumnDefinitions("60,*,40"), ColumnSpacing = 8 };
        Ui.Place(identity, new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(5), ClipToBounds = true, Child = _inspectorPreview }, 0);
        var caption = Ui.Stack(_clipState, _selected, _source);
        caption.Spacing = 1; caption.VerticalAlignment = VerticalAlignment.Center;
        Ui.Place(identity, caption, 1);
        ToolTip.SetTip(_inspectorPreview, "Source preview · before effects and blending");
        _trimClipAction = Ui.MenuAction("Trim & playback…", () => _ = EditClipPlayback());
        _excerptClipAction = Ui.MenuAction("Create excerpts…", () => _ = CreateClipExcerpts());
        _sizeAndPositionAction = Ui.MenuAction("Size & position…", () => _ = EditClipFraming());
        _cameraMoveAction = EditOnly(Ui.MenuAction("Camera move…", () => _ = EditCameraMove()));
        _cuePoints = Ui.MenuAction("Cue points…", () => _ = OpenClipCuePoints());
        _beatLooperAction = Ui.MenuAction("Beat Looper…", OpenBeatLooper);
        _copies = CopyMenu("Playback copy", () => SelectedVideoResource() is { } video ? [video] : []);
        _keyframes = Ui.MenuAction("Clip keyframes…", () => _ = EditClipKeyframes());
        _newPatchFromClip = Ui.MenuAction("New node patch…", () => _ = OpenPatchEditor(_selectedLayer, _selectedSlot));
        var actions = new MenuFlyout { Items = {
            _trimClipAction, _excerptClipAction, _sizeAndPositionAction, _cameraMoveAction, _cuePoints, _beatLooperAction,
            _copies, _keyframes, _newPatchFromClip,
            Ui.MenuAction("Rename clip…", () => _ = RenameSelection(false)),
            Ui.MenuAction("Learn launch pad", () => Learn(new(ControlAction.LaunchClip, _selectedLayer, _selectedSlot))),
            new Separator(), Ui.MenuAction("Clear clip", ClearSelected) } };
        _clipActions = new Button { Content = "•••", Flyout = actions, Width = 40, MinHeight = 40, Padding = new Thickness(6), VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_clipActions, "Clip actions");
        AutomationProperties.SetName(_clipActions, "Clip actions");
        Ui.Place(identity, _clipActions, 2);
        _launchClip = Ui.Button("Launch", LaunchSelected, "primary");
        _previewClip = Ui.Button("Preview…", () =>
        {
            if (SelectedClip is null || SelectedClip.Kind == SourceKind.Patch) _ = OpenPatchEditor(_selectedLayer, _selectedSlot);
            else _ = PreviewSelectedClip();
        });
        _blend.FontSize = 13; EditOnly(_blend);
        AutomationProperties.SetName(_blend, "Selected clip blend mode");
        _clipFx = Ui.Button("Clip effects", () => OpenEffectInspector(EffectScope.Clip));
        _clipFx.MinHeight = 40;
        _clipFx.Padding = new Thickness(8, 4);
        _clipAppearance = Ui.Columns("Auto,*,Auto", Ui.Text("Blend", 12, StudioColors.Muted), _blend, _clipFx);
        var header = Ui.Stack(identity, InspectorButtons(_previewClip, _launchClip, _pause), _clipAppearance);
        header.Spacing = 6;
        _color.MinHeight = 40; _color.FontSize = 13;
        ToolTip.SetTip(_clipStart, "What a click, key or pad does. Columns, cues and the autopilot ignore this trigger mode.");
        _clipStart.SelectionChanged += (_, _) =>
        {
            if (!_updating && _clipStart.SelectedIndex >= 0 && SelectedClip is { } clip) _engine.SetClipTrigger(_selectedLayer, [clip.Id], (ClipTrigger)_clipStart.SelectedIndex);
        };
        _clipInAutopilot.IsCheckedChanged += (_, _) =>
        {
            if (!_updating && SelectedClip is { } clip) _engine.SetClipAutopilot(_selectedLayer, [clip.Id], _clipInAutopilot.IsChecked == true);
        };
        ToolTip.SetTip(_clipColumnProtection, ClipColumnHelp);
        AutomationProperties.SetHelpText(_clipColumnProtection, ClipColumnHelp);
        _clipColumnProtection.IsCheckedChanged += (_, _) =>
        {
            if (!_updating && SelectedClip is { } clip && _engine.Find(_selectedLayer) is { } layer)
                SetClipColumnProtection(layer, [clip.Id], _clipColumnProtection.IsChecked == true);
        };
        _padSettings = new Expander { Header = "Start, pad color & MIDI", HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = Ui.Stack(Ui.Field("Start", _clipStart), _clipColumnProtection, _clipInAutopilot, Ui.Field("Pad color", _color),
                InspectorButtons(Ui.Button("Learn launch pad or key", () => Learn(new(ControlAction.LaunchClip, _selectedLayer, _selectedSlot))))) };
        var trim = Ui.Button("Trim…", () => _ = EditClipPlayback());
        var poster = Ui.Button("Poster…", () => _ = EditClipPoster());
        var excerpts = Ui.Button("Excerpts…", () => _ = CreateClipExcerpts());
        foreach (var (button, label) in new[] { (trim, "Trim & playback"), (poster, "Choose poster"), (excerpts, "Create excerpts") })
        {
            button.Padding = new Thickness(6, 4);
            ToolTip.SetTip(button, label);
            AutomationProperties.SetName(button, label);
        }
        ToolTip.SetTip(trim, "Trim, playback speed and loop length in beats.");
        EditOnly(trim); EditOnly(poster); EditOnly(excerpts);
        _clipPlaybackCard = Ui.Card(Ui.Stack(BuildClipTransport(), InspectorButtons(trim, poster, excerpts), _playbackSummary), 8);
        _slideSettings = Ui.Button("Slide settings…", () => OpenPlaylists(SelectedClip?.Id));
        _slideSettings.MinHeight = 40;
        _sizeAndPosition = EditOnly(Ui.Button("Size & position…", () => _ = EditClipFraming()));
        _cameraMove = EditOnly(Ui.Button("Camera move…", () => _ = EditCameraMove()));
        var framing = InspectorButtons(_sizeAndPosition, _cameraMove);
        BuildGeneratorCards();
        var body = Ui.Stack(_slideSettings, _clipPlaybackCard, _textCard, _colorCard, framing, _padSettings);
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 8 };
        Ui.Place(grid, Ui.Card(header, 10), 0);
        _clipInspectorScroll = Ui.InspectorScroll(body);
        _clipInspectorScroll.SizeChanged += (_, _) => FitCuePads();
        Ui.Place(grid, _clipInspectorScroll, 0, 1);
        return grid;
    }

    private Control BuildSetInspector()
    {
        ColumnProtection.IsCheckedChanged+=(_,_) => { if(!_updating) _engine.SetIgnoreColumnLaunch(_selectedLayer,ColumnProtection.IsChecked==true); };
        ToolTip.SetTip(ColumnProtection,"Keep this layer unchanged on column launches. Direct clip launches, Stop and MIDI layer controls still work. Undo available.");
        _resolution.Width = double.NaN; _resolution.HorizontalAlignment = HorizontalAlignment.Stretch; _resolution.MinHeight = 40;
        AutomationProperties.SetName(_resolution, "Media decode quality");
        ToolTip.SetTip(_resolution, "File media quality for all layers. In 4K, put Transform first in Clip effects for detailed crops from the original file.");
        var settings = Ui.Columns("*,*", Ui.Field("Mode · stops playback", BuildSetMode()), Ui.Field("Decode quality", EditOnly(_resolution)));
        var header = Ui.Stack(settings, InspectorButtons(Ui.Button("Output profiles & mapping…", OpenOutputMapping)));
        header.Spacing = 4;

        var layer = Ui.Stack(_setLayerName, EditOnly(ColumnProtection),
            InspectorButtons(_layerEffects = Ui.Button("Layer effects", () => OpenEffectInspector(EffectScope.Layer)),
                EditOnly(_renameLayer = Ui.Button("Rename layer", () => _ = RenameSelection(true)))),
            BuildLayerTransition(), BuildLayerAutopilot());
        layer.Spacing = 6;

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        Ui.Place(layout, Ui.Card(header, 8), 0);
        Ui.Place(layout, Ui.InspectorScroll(Ui.Card(layer, 8)), 0, 1);
        return layout;
    }

    private Control BuildLayerTransition()
    {
        AutomationProperties.SetName(_layerTransition, "Transition between clips");
        AutomationProperties.SetName(_layerTransitionSeconds, "Transition duration in seconds");
        ToolTip.SetTip(_layerTransitionSeconds, "Seconds from one clip to the next. 0 cuts.");
        _layerTransition.HorizontalAlignment = HorizontalAlignment.Stretch;
        _layerTransition.SelectionChanged += (_, _) =>
        {
            if (!_updating && _layerTransition.SelectedIndex >= 0) _engine.SetLayerTransitionStyle(_selectedLayer, TransitionCatalog.All[_layerTransition.SelectedIndex].Style);
        };
        _layerTransitionSeconds.ValueChanged += (_, _) =>
        {
            if (!_updating && _layerTransitionSeconds.Value is { } seconds) _engine.SetLayerTransition(_selectedLayer, (double)seconds);
        };
        var fields = Ui.Columns("*,124", Ui.Field("Transition", _layerTransition), Ui.Field("Seconds", _layerTransitionSeconds));
        return _layerTransitionFields = EditOnly(fields);
    }

    private Control BuildLayerAutopilot()
    {
        _layerAutopilot.SelectionChanged += (_, _) =>
        {
            // The first change refreshes the panel, so the choice is read before it.
            var choice = _layerAutopilot.SelectedIndex;
            if (_updating || choice < 0 || _engine.Find(_selectedLayer) is not { } layer) return;
            if (layer.SkipAutopilot != (choice == 2)) _engine.ToggleLayerAutopilot(layer.Id);
            if (choice is 0 or 1) _engine.SetLayerAutopilot(layer.Id, choice == 0 ? null : layer.Autopilot ?? _engine.Project.Autopilot.Plan);
            Refresh();
        };
        _layerPlan.Changed += plan => _engine.SetLayerAutopilot(_selectedLayer, plan);
        return _layerAutopilotFields = EditOnly(Ui.Stack(Ui.Field("Autopilot", _layerAutopilot), _layerPlan));
    }

    private void RefreshLayerSettings(LayerState layer)
    {
        _layerTransitionFields.IsVisible = _layerAutopilotFields.IsVisible = !IsPresentationSet;
        for (var i = 0; i < TransitionCatalog.All.Count; i++) if (TransitionCatalog.All[i].Style == layer.TransitionStyle) _layerTransition.SelectedIndex = i;
        ToolTip.SetTip(_layerTransition, TransitionCatalog.Get(layer.TransitionStyle).Hint);
        if (!_layerTransitionSeconds.IsKeyboardFocusWithin) _layerTransitionSeconds.Value = (decimal)layer.TransitionSeconds;
        _layerAutopilot.SelectedIndex = layer.SkipAutopilot ? 2 : layer.Autopilot is null ? 0 : 1;
        // Whole columns change together, so a layer cannot keep its own time.
        _layerAutopilot.IsEnabled = !_engine.Project.Autopilot.WholeColumns;
        _layerPlan.IsVisible = _layerAutopilot is { SelectedIndex: 1, IsEnabled: true };
        _layerPlan.Show(layer.Autopilot ?? _engine.Project.Autopilot.Plan, columns: false);
    }

    private void RefreshInspectorPreview() => _inspectorPreview.Source = SelectedClip is { } clip ? _thumbnails.Get(clip.Id) : null;

    private void RefreshCompletedClip()
    {
        if (!IsPresentationSet && _clipState.Text?.StartsWith("LIVE") == true && _engine.Find(_selectedLayer) is { } layer &&
            ReferenceEquals(layer.ActiveClip,SelectedClip) && _media.Ended(layer.Id))
        { RefreshClipInspector(layer,SelectedClip); _pause.IsEnabled = false; }
    }

    private void RefreshClipInspector(LayerState layer, ClipDefinition? clip)
    {
        if (!ReferenceEquals(_shownClip, clip))
        {
            _shownClip = clip;
            _clipInspectorScroll.Offset = default;
        }
        var live = clip is not null && ReferenceEquals(layer.ActiveClip, clip);
        var liveInput = clip?.Kind.IsLiveInput() == true;
        var patch = clip?.Kind == SourceKind.Patch;
        var waitingForInput = live && (liveInput && _media.FrameFor(layer.Id) is null ||
            patch && _media.PatchFor(layer.Id)?.IsReady != true);
        var state = live ? (_media.Ended(layer.Id) ? "ENDED" : layer.Muted ? "MUTED" : _engine.Project.Hides(layer) ? "HIDDEN" : waitingForInput ? "NO IMAGE" : layer.Paused ? "PAUSED" : "LIVE") : "SELECTED";
        _clipState.Text = clip is null ? "EMPTY SLOT" : $"{state} · {ClipPresentation.TypeLabel(clip)}";
        _clipState.Foreground = Ui.Brush(state switch
        {
            "LIVE" => StudioColors.Live,
            "MUTED" or "HIDDEN" => StudioColors.Danger,
            "NO IMAGE" => StudioColors.Pending,
            _ => StudioColors.Muted
        });
        _launchClip.Content = waitingForInput ? "Retry input" : live ? "Retrigger" : "Launch";
        _previewClip.IsEnabled = _launchClip.IsEnabled = _clipAppearance.IsEnabled = clip is not null;
        _previewClip.IsEnabled &= clip?.Kind != SourceKind.Spout;
        _previewClip.Content = patch ? "Edit patch…" : clip is null && !IsPresentationSet ? "New patch…" : "Preview…";
        if (clip is null || patch) _previewClip.IsEnabled = !IsPresentationSet && !_engine.PerformanceLocked;
        _newPatchFromClip.IsVisible = !IsPresentationSet && clip is not null && !patch;
        ToolTip.SetTip(_previewClip, clip?.Kind == SourceKind.Spout ? "Launch the Spout sender from the matrix." : null);
        _slideSettings.IsVisible = IsPresentationSet && clip is not null && PlaylistSettings.Supports(clip.Kind);
        _sizeAndPosition.IsVisible = _sizeAndPositionAction.IsVisible = clip is not null && ClipFraming.Supports(clip.Kind);
        _cameraMove.IsVisible = _cameraMoveAction.IsVisible = _sizeAndPosition.IsVisible;
        RefreshGeneratorCards(clip);
        _cuePoints.IsVisible = !IsPresentationSet && clip is not null && ClipPlayback.Supports(clip.Kind);
        _beatLooperAction.IsVisible = !IsPresentationSet && clip?.Playback.LoopBeats is not null;
        _copies.IsVisible = SelectedVideoResource() is not null;
        _keyframes.IsVisible = !IsPresentationSet && clip is not null && !clip.Kind.IsLiveInput() &&
            (ClipPlayback.Supports(clip.Kind) || clip.Effects.Count > 0 || clip.Automation is not null);
        ColumnProtection.IsVisible = !IsPresentationSet;
        if (IsPresentationSet)
        {
            _launchClip.Content = "Play";
            _launchClip.IsEnabled = _slideSettings.IsVisible && _engine.CanPlayPlaylist(layer.Id);
        }
        _clipActions.IsEnabled = _padSettings.IsEnabled = clip is not null && !_engine.PerformanceLocked;
        var blendHelp = clip is null ? "Select a clip to edit its blend mode." : BlendCatalog.Get(clip.Blend).Description;
        ToolTip.SetTip(_blend, blendHelp);
        AutomationProperties.SetHelpText(_blend, blendHelp);
        _clipFx.Content = clip is not null && GeneratorCatalog.DrawnBy(clip) is not null ? "Shader controls" : clip?.Effects.Count > 0 ? $"Clip effects · {clip.Effects.Count}" : "Add clip effects";
        _setLayerName.Text = $"{(IsPresentationSet ? "Feed" : "Layer")} · {_engine.Project.NameOf(layer)}";
        ToolTip.SetTip(_setLayerName, layer.Name);
        ColumnProtection.IsChecked=layer.IgnoreColumnLaunch;
        RefreshLayerSettings(layer);
        _clipStart.SelectedIndex = clip is null ? -1 : (int)clip.Trigger;
        _clipInAutopilot.IsChecked = clip is { SkipAutopilot: false } && !liveInput;
        _clipInAutopilot.IsEnabled = !liveInput;
        _clipColumnProtection.IsChecked = clip?.IgnoreColumnLaunch == true;
        _clipStart.IsVisible = _clipColumnProtection.IsVisible = _clipInAutopilot.IsVisible = !IsPresentationSet;
        if (_clipStart.Parent is Control startField) startField.IsVisible = !IsPresentationSet;
        _trimClipAction.IsVisible = _excerptClipAction.IsVisible = _clipPlaybackCard.IsVisible = clip is not null && ClipPlayback.Supports(clip.Kind);
        _playbackSummary.Text = clip is null || !ClipPlayback.Supports(clip.Kind) ? "" : PlaybackSummary(clip, live && _media.UsesProxy(layer.Id));
        ToolTip.SetTip(_playbackSummary, _playbackSummary.Text);
        RefreshClipTransport();
        ToolTip.SetTip(_selected, clip?.Name ?? "Empty slot");
        if (patch && live) ToolTip.SetTip(_clipState, _media.PatchFor(layer.Id)?.Error);
        else if (liveInput && live) ToolTip.SetTip(_clipState, _media.HandCutoutStatus(layer.Id) ?? _media.LiveInputStatus(layer.Id));
        else ToolTip.SetTip(_clipState, null);
        RefreshInspectorPreview();
    }

    /// <summary>What Trim &amp; playback has set, in as few words as possible.</summary>
    private string PlaybackSummary(ClipDefinition clip, bool proxy)
    {
        var playback = PlaylistSettings.PlaybackFor(_engine.Project.Mode, clip);
        var parts = new List<string>();
        if (!IsPresentationSet) parts.Add(clip.Playback.ModeLabel);
        if (clip.Playback.InSeconds > 0 || clip.Playback.OutSeconds is not null) parts.Add(clip.Playback.RangeLabel);
        if (!IsPresentationSet && clip.Playback.Direction != ClipDirection.Forward) parts.Add(clip.Playback.Direction == ClipDirection.Reverse ? "Reverse" : "Ping-pong");
        if (!IsPresentationSet && clip.Playback.LoopFadeSeconds > 0) parts.Add($"Loop fade {clip.Playback.LoopFadeSeconds:0.0} s");
        if (playback.LoopBeats is { } beats) parts.Add($"{beats:0.##} beats at {playback.SpeedAtTempo(_engine.Project.TempoBpm):0.##}×");
        else if (playback.Speed != 1) parts.Add($"{playback.Speed:0.##}×");
        if (proxy) parts.Add("Proxy");
        return parts.Count == 0 ? "Whole file" : string.Join(" · ", parts);
    }
}
