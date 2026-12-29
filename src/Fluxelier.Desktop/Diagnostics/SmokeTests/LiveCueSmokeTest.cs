using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyLiveCueControls(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name, string? detail = null)
        {
            if (!condition) throw new IOException($"Main window live cues: {name}. {detail}");
            checks[name] = true;
        }
        async Task Wait(Func<bool> ready, string name)
        {
            for (var attempt = 0; attempt < 250 && !ready(); attempt++) await Task.Delay(20);
            Check(ready(), name);
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void TypeNumber(NumericUpDown input, params string[] entries)
        {
            var editor = input.GetVisualDescendants().OfType<TextBox>().Single();
            editor.Focus();
            foreach (var text in entries) editor.Text = text;
            editor.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Enter });
        }
        static bool ShowsLoopScene(VideoFrame? frame, int channel)
        {
            if (frame is null) return false;
            lock (frame.SyncRoot)
            {
                var center = ((frame.Height / 2) * frame.Width + frame.Width / 2) * 4;
                return frame.Pixels[center + channel] > 240 && frame.Pixels[center] < 10;
            }
        }

        var executable = _media.FfmpegPath ?? throw new IOException("The live cue test needs FFmpeg for its synthetic video.");
        var source = Path.Combine(directory, "live-cues.mkv");
        await CreateClipRangeFixture(executable, source);
        var fixture = new MixerEngine();
        fixture.SeedDemo();
        fixture.Project.Name = "Live cues";
        var layer = fixture.Project.Layers[0];
        var otherLayer = fixture.Project.Layers[1];
        fixture.SetClip(layer.Id, 0, new() { Name = "Green wash", Source = source, Kind = SourceKind.Video, Playback = new(1, 2, ClipPlayMode.OnceHold) });
        fixture.SetClip(layer.Id, 1, new() { Name = "Blue entrance", Source = source, Kind = SourceKind.Video, Playback = new(2, 3, ClipPlayMode.OnceHold) });
        fixture.SetClip(layer.Id, 2, new() { Name = "Tempo loop", Source = source, Kind = SourceKind.Video });
        fixture.SetClip(layer.Id, 3, new() { Name = "Missing video", Source = Path.Combine(directory, "absent-live-video.mkv"), Kind = SourceKind.Video });
        const string longClipName = "ChromaticRibbonLongTitle";
        fixture.SetClip(layer.Id, 6, new() { Name = longClipName, Source = "Orbit", Kind = SourceKind.Generator });
        fixture.SetClip(otherLayer.Id, 0, new() { Name = "Independent launch", Source = "Grid", Kind = SourceKind.Generator });
        fixture.SetClip(otherLayer.Id, 1, new() { Name = "Other loop", Source = source, Kind = SourceKind.Video, Playback = new(0, 3, LoopBeats: 4) });
        var programClip = layer.Clips[0]!;
        var tempoClip = layer.Clips[2]!;
        var otherLoop = otherLayer.Clips[1]!;
        var fourPad = new MidiMessage("Beat preset test", MidiMessageKind.Note, 0, 4, 33);
        var eightButton = new MidiMessage("Beat preset test", MidiMessageKind.ControlChange, 0, 8, 127);
        var eightReleased = eightButton with { Value = 0 };
        var first = new ShowCue(Guid.NewGuid(), "Opening wash", "", [new(layer.Id, layer.Clips[0]!.Id)]);
        var second = new ShowCue(Guid.NewGuid(), "Blue entrance", "", [new(layer.Id, layer.Clips[1]!.Id)]);

        var previousProject = _engine.Project;
        var previousWindowState = WindowState;
        var previousWidth = Width;
        var previousHeight = Height;
        var previousInspector = _inspector.SelectedIndex;
        try
        {
            _engine.Load(fixture.Project);
            WindowState = WindowState.Normal;
            Width = 1100;
            Height = 720;
            _inspector.SelectedIndex = 0;
            Select(layer.Id, 0, false);
            await Wait(() => Bounds is { Width: 1100, Height: 720 } && _preview.Bounds.Height > 0,
                "Main window lays out at 1100 by 720");
            await Task.Delay(80);

            Check(!_liveCueSummary.IsVisible && !_liveCueActions.IsVisible && FitsIn(_blackout, this) && FitsIn(_master, this),
                "A set without cues leaves their room to Program and the inspector");
            using (var emptyCues = new RenderTargetBitmap(new PixelSize(1100,720),new Vector(96,96)))
            {
                emptyCues.Render(this);
                emptyCues.Save(Path.Combine(directory,"first-cue-1100.png"),PngBitmapEncoderOptions.Default);
            }
            NewCue();
            await Wait(() => _showWindow is { CueTabs.SelectedIndex: 1, CueName.IsFocused: true },
                "New cue opens the editor with keyboard focus on the cue name");
            var cueEditor = _showWindow!;
            var note = cueEditor.GetVisualDescendants().OfType<TextBox>().Single(input => input.PlaceholderText == "Operator note");
            note.Text = "Operator-only draft";
            Check(cueEditor.HasPendingCueEdits, "A note by itself marks a new cue as an unsaved draft");
            cueEditor.CueTabs.SelectedIndex = 0;
            NewCue();
            Check(cueEditor.CueTabs.SelectedIndex == 1 && note.Text == "Operator-only draft" && _engine.Project.Show.Cues.IsEmpty,
                "Returning through the New cue action preserves the unsaved note");
            cueEditor.Close();

            _engine.SetPerformanceLocked(true);
            NewCue();
            Check(_showWindow is { CueTabs.SelectedIndex: 0 } && _engine.Project.Show.Cues.IsEmpty,
                "The New cue action opens Play under Lock edits");
            _showWindow!.Close();
            _engine.SetPerformanceLocked(false);

            fixture.SaveCue(first);
            fixture.SaveCue(second);
            _engine.Load(fixture.Project);
            Check(_liveCueSummary.IsVisible && _liveCueNext.IsVisible && !_matrixClipContext.IsVisible,
                "Saved cues show the selector and the Clip tab displays the selection details");

            await Wait(() => FindTile(layer.Id, 6)?.GetVisualDescendants().OfType<TextBlock>()
                .Any(block => block.Text == longClipName && block.Bounds.Width > 0) == true,
                "The clip label is laid out after the matrix is rebuilt");
            var title = FindTile(layer.Id, 6)!.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == longClipName);
            Check(title.TextLayout.TextLines is [{ HasCollapsed: true }], "A long single-word clip name is shortened on one line");

            var actions = new[] { _liveCuePrepare, _liveCueGo, _liveCueCancel, _blackout };
            var presets = new[] { _liveClipFourBeats, _liveClipEightBeats };
            bool CuesFit() => _preview.Bounds.Height >= 70 && _programHeading.Bounds.Width >= 50 &&
                new Control[] { _programHeading, _preview, _liveCueNow, _liveCueNext, _liveCueReadiness, _liveCueDetail }
                    .All(control => FitsIn(control, this)) &&
                actions.All(button => button.Bounds is { Width: >= 44, Height: >= 44 } && FitsIn(button, this));
            bool PresetsFit() => FitsIn(_liveClipTiming, this) &&
                presets.All(button => button.Bounds is { Width: >= 44, Height: >= 40 } && FitsIn(button, _liveClipTiming));
            Check(CuesFit() && FitsIn(_liveClipTimingMode, this) && FitsIn(_liveClipSpeed, this) && _liveClipSpeed.IsEnabled &&
                !_liveClipTimingMode.IsEnabled, "Program, Now, Next, readiness, four touch-sized actions and one-shot speed fit at 1100 by 720",
                $"preview {_preview.Bounds.Height:0}, heading {_programHeading.Bounds.Width:0}, actions " + string.Join(" ", actions.Select(button => $"{button.Bounds.Width:0}×{button.Bounds.Height:0}")) +
                ", outside " + string.Join(" ", new (string, Control)[] { ("preview", _preview), ("now", _liveCueNow), ("next", _liveCueNext), ("readiness", _liveCueReadiness), ("detail", _liveCueDetail), ("mode", _liveClipTimingMode), ("speed", _liveClipSpeed) }
                    .Where(entry => !FitsIn(entry.Item2, this)).Select(entry => entry.Item1)));
            Check(PresetsFit() && presets.All(button => !button.IsEnabled), "Both beat presets fit at 1100 by 720 and are disabled for one-shots");
            _collapseInspector.IsChecked = true;
            _compactMatrix.IsChecked = true;
            var precedingTile = FindTile(layer.Id, 5)!;
            precedingTile.Focus(NavigationMethod.Tab);
            precedingTile.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Right });
            await Task.Delay(80);
            Check(!_inspector.IsVisible && CuesFit() && PresetsFit() && FindTile(layer.Id, 0) is { } compactTile &&
                Math.Abs(compactTile.Bounds.Height - 74) <= 1 / RenderScaling,
                "Collapsed inspector and compact tiles keep Program, cues and the beat buttons visible at 1100 by 720");
            Check(_selectedSlot == 6 && layer.ActiveClip is null && _matrixClipContext.IsVisible && FitsIn(_matrixClipContext, this) &&
                _matrixClipContext.Text == $"{longClipName} · slot 07" && _matrixClipContext.TextLayout.TextLines is [{ HasCollapsed: false }],
                "Arrow navigation shows the full focused clip name above the compact matrix without launching it");
            using (var compact = new RenderTargetBitmap(new PixelSize(1100,720),new Vector(96,96)))
            {
                compact.Render(this);
                compact.Save(Path.Combine(directory,"live-cues-matrix-1100.png"),PngBitmapEncoderOptions.Default);
            }
            _compactMatrix.IsChecked = false;
            _collapseInspector.IsChecked = false;
            Select(layer.Id, 0, false);
            await Task.Delay(80);
            var clipViewport = InspectorViewport(_clipInspectorScroll);
            bool PadsFit(int start) => _cuePads.Skip(start).Take(8).All(control => FitsIn(control, clipViewport) &&
                control.Bounds is { Height: >= 33, Width: >= 26 });
            Check(_cuePads.Length == 16 && FitsIn(_clipPosition, clipViewport) && PadsFit(0),
                "The position and the cue points of the clip remain visible below the live controls",
                $"Viewport {clipViewport.Bounds}, position {_clipPosition.TranslatePoint(default, clipViewport)}, " +
                $"pads {_cuePads[0].TranslatePoint(default, clipViewport)} {_cuePads[0].Bounds.Size}");
            if (_cuePage.IsVisible)
            {
                Check(FitsIn(_cuePage, clipViewport), "The compact cue page control is visible beside the position bar");
                Click(_cuePage);
                await Wait(() => PadsFit(8) && !_cuePads[0].IsVisible, "Compact cue page shows positions 9 to 16");
                Click(_cuePage);
                await Wait(() => PadsFit(0) && !_cuePads[15].IsVisible, "The original eight points return without launching a clip");
            }
            else Check(PadsFit(8), "Both rows of eight clip points fit the inspector together");
            Check(_clipActions.Flyout is MenuFlyout clipMenu && clipMenu.Items.Contains(_sizeAndPositionAction) &&
                _sizeAndPositionAction.IsVisible && FitsIn(_clipActions, this),
                "Compact video framing is reachable through the visible clip actions menu");
            Check(_liveCueNext.SelectedItem is null && !_liveCuePrepare.IsEnabled && !_liveCueGo.IsEnabled &&
                !_liveCueCancel.IsEnabled && layer.ActiveClip is null, "Opening a set leaves live cue controls idle");

            Select(layer.Id, 2, false);
            _liveClipSpeed.Value = 1.5m;
            Check(tempoClip.Playback.Speed == 1.5 && programClip.Playback.Speed == 1 && layer.ActiveClip is null,
                "Changing speed in the live workspace edits the selected placement without starting it");
            Click(_liveClipEightBeats);
            Check(_liveTimingProbe is { IsCancellationRequested: false } && _liveClipBeats.Value == 8,
                "The eight-beat preset holds the requested length while resolving the source");
            Select(otherLayer.Id, 0, false);
            await Wait(() => _liveTimingProbe is null, "Selecting another clip cancels the outstanding duration probe");
            Check(tempoClip.Playback.LoopBeats is null && !_liveClipTimingMode.IsEnabled && !_liveClipSpeed.IsEnabled,
                "A cancelled duration probe edits no clip and generator timing is disabled");

            Select(layer.Id, 3, false);
            Click(_liveClipFourBeats);
            await Wait(() => _liveTimingProbe is null && _liveClipTimingMode.SelectedIndex == 0,
                "Missing duration restores manual speed in the live row");
            Check(layer.Clips[3]!.Playback == new ClipPlayback() && _status.Text!.Contains("Set Out in Trim…"),
                "Missing media leaves the timing unchanged and explains how to set Out");

            Select(layer.Id, 2, false);
            var undoCount = _engine.UndoCount;
            Click(_liveClipEightBeats);
            await Wait(() => tempoClip.Playback is { LoopBeats: 8, OutSeconds: 3, Speed: 1.5 } && _liveClipBeats.IsEnabled,
                "One click in Speed mode resolves Out and sets eight beats");
            Check(_engine.UndoCount == undoCount + 1 && _liveClipBeats.Value == 8 &&
                _liveClipEightBeats.Classes.Contains("primary") && !_liveClipFourBeats.Classes.Contains("primary") && layer.ActiveClip is null,
                "The eight-beat preset highlights the stored length with one undo step and no launch");
            Click(_undoButton);
            Check(tempoClip.Playback is { LoopBeats: null, OutSeconds: null, Speed: 1.5 } && _liveClipTimingMode.SelectedIndex == 0,
                "Undo restores the original Speed mode and open-ended range");
            Click(_redoButton);
            Check(tempoClip.Playback.LoopBeats == 8 && _liveClipBeats.Value == 8 && _liveClipEightBeats.Classes.Contains("primary"),
                "Redo restores the eight-beat setting and its highlight");

            undoCount = _engine.UndoCount;
            Click(_liveClipFourBeats);
            Check(tempoClip.Playback.LoopBeats == 4 && _liveClipBeats.Value == 4 &&
                _liveClipFourBeats.Classes.Contains("primary") && !_liveClipEightBeats.Classes.Contains("primary") && _engine.UndoCount == undoCount + 1,
                "One click switches from eight to four beats and moves the highlight");
            Click(_liveClipFourBeats);
            Check(_engine.UndoCount == undoCount + 1, "Clicking the current preset leaves undo history intact");
            await Wait(() => FitsIn(_liveClipBeats, this), "Beat length is visible beside the cue controls");
            undoCount = _engine.UndoCount;
            TypeNumber(_liveClipBeats, "1", "8");
            Check(tempoClip.Playback.LoopBeats == 8 && _engine.UndoCount == undoCount + 1 && CuesFit() && layer.ActiveClip is null,
                "Entering eight beats commits one edit with all cues visible and no launch");
            _liveClipTimingMode.SelectedIndex = 0;
            Check(tempoClip.Playback is { Speed: 1.5, LoopBeats: null } && _liveClipSpeed.Value == 1.5m,
                "Switching back to speed restores the clip's manual multiplier");
            Click(_undoButton);
            Check(tempoClip.Playback.LoopBeats == 8 && _liveClipBeats.Value == 8, "Undo restores beat mode and its length in the main window");

            Check(CuesFit() && PresetsFit(), "Clip timing keeps both beat presets beside the cue controls");
            Learn(new(ControlAction.SelectedClipFourBeats));
            HandleMidi(fourPad with { Value = 0 });
            Check(_learnTarget?.Action == ControlAction.SelectedClipFourBeats && _engine.Project.MidiBindings.Count == 0,
                "A Note release leaves four-beat learning armed");
            HandleMidi(fourPad);
            Check(tempoClip.Playback.LoopBeats == 8 && _learnTarget is null &&
                _engine.Project.MidiBindings.Any(b => b.Number == fourPad.Number && b.Target == new ControlTarget(ControlAction.SelectedClipFourBeats)),
                "Learning the four-beat pad creates a selection-wide mapping without changing the clip");

            Select(otherLayer.Id, 1, false);
            Learn(new(ControlAction.SelectedClipEightBeats));
            HandleMidi(eightReleased);
            Check(_learnTarget?.Action == ControlAction.SelectedClipEightBeats, "A low CC leaves eight-beat learning armed");
            HandleMidi(eightButton);
            HandleMidi(eightButton);
            Check(otherLoop.Playback.LoopBeats == 4 && _learnTarget is null &&
                _engine.Project.MidiBindings.Any(b => b.Number == eightButton.Number && b.Target == new ControlTarget(ControlAction.SelectedClipEightBeats)),
                "The eight-beat CC is learned and a held press does not change the clip");

            Select(otherLayer.Id, 0, false);
            HandleMidi(fourPad);
            Check(tempoClip.Playback.LoopBeats == 8 && _engine.LastMidiFeedback?.State == MidiInputState.Unavailable,
                "Selecting a generator makes the learned preset unavailable");
            Select(otherLayer.Id, 1, false);
            HandleMidi(eightReleased);
            HandleMidi(eightButton);
            Check(otherLoop.Playback.LoopBeats == 8 && otherLayer.ActiveClip is null && _engine.LastMidiFeedback?.State == MidiInputState.Applied,
                "A learned preset edits the selected loop without launching it");
            Select(layer.Id, 2, false);
            HandleMidi(fourPad);
            HandleMidi(eightButton);
            Check(tempoClip.Playback.LoopBeats == 4 && otherLoop.Playback.LoopBeats == 8,
                "The preset follows clip selection and a held CC cannot fire on the newly selected clip");
            HandleMidi(eightReleased);
            HandleMidi(eightButton);
            Check(tempoClip.Playback.LoopBeats == 8 && _liveClipEightBeats.Classes.Contains("primary"),
                "Releasing and pressing the CC applies eight beats to the newly selected clip");
            Learn(new(ControlAction.SelectedClipFourBeats));
            CancelMidiLearn();
            Check(_learnTarget is null && _engine.Project.MidiBindings.Count == 2, "Learning can be cancelled and keeps the existing mappings");
            Select(layer.Id, 0, false);

            OpenShow();
            var show = _showWindow!;
            _liveCueNext.SelectedItem = first;
            Check(_engine.SelectedCueId == first.Id && (show.CueList.SelectedItem as ListBoxItem)?.Tag as Guid? == first.Id &&
                _liveCuePrepare.IsEnabled && !_liveCueGo.IsEnabled && layer.ActiveClip is null,
                "Main-window cue selection updates Show without preparing or launching");
            show.SetDraft("Unsaved cue", new CueClip(layer.Id, layer.Clips[0]!.Id));
            Click(_liveCuePrepare);
            Check(_engine.PreparedCue is null && _status.Text == ShowWindow.PendingCueEditsMessage,
                "Main-window Prepare respects the open cue draft");
            show.Close();
            OpenShow();
            show = _showWindow!;

            Click(_liveCuePrepare);
            await Wait(() => _liveCueReadiness.Text == "Ready" && _liveCueGo.IsEnabled && show.GoButton.IsEnabled,
                "Both windows see the held first video frame become ready");
            var firstPlan = _engine.PreparedCue;
            var firstFrame = _media.PreparedFrame(layer.Id);
            show.CueList.SelectedItem = show.CueList.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, second.Id));
            Check(ReferenceEquals(_liveCueNext.SelectedItem, second) && _liveCueReadiness.Text == "Armed" &&
                _liveCueDetail.Text == first.Name && !_liveCueGo.IsEnabled, "An armed cue remains identified while another cue is selected");
            Click(_liveCueGo);
            Check(ReferenceEquals(_engine.PreparedCue, firstPlan) && layer.ActiveClip is null,
                "Go cannot launch a prepared cue different from Next");

            _liveCueNext.SelectedItem = first;
            Learn(new(ControlAction.SelectedClipFourBeats));
            Check(_learnTarget?.Action == ControlAction.SelectedClipFourBeats, "A new learn request is armed before locking edits");
            _engine.SetPerformanceLocked(true);
            Learn(new(ControlAction.SelectedClipEightBeats));
            HandleMidi(fourPad with { Number = 90 });
            Check(_learnTarget is null && _engine.Project.MidiBindings.Count == 2,
                "Edit lock cancels learning and blocks any new MIDI mapping");
            Click(_liveCueGo);
            Check(_liveCueNow.Text == first.Name && ReferenceEquals(_liveCueNext.SelectedItem, second) &&
                ReferenceEquals(_media.FrameFor(layer.Id), firstFrame) && !_liveCueGo.IsEnabled,
                "Go under edit lock transfers the decoder and advances Now and Next");

            Click(_liveCuePrepare);
            await Wait(() => _liveCueReadiness.Text == "Ready", "Next can be prepared under edit lock");
            Check(ReferenceEquals(_media.FrameFor(layer.Id), firstFrame) && !_liveClipSpeed.IsEnabled && !_liveClipTimingMode.IsEnabled,
                "Prepare leaves Program in place while edit lock disables clip timing");
            Select(layer.Id, 3, false);
            HandleMidi(fourPad);
            Check(_liveTimingProbe is null && layer.Clips[3]!.Playback.LoopBeats is null &&
                _engine.LastMidiFeedback?.State == MidiInputState.Unavailable,
                "Edit lock leaves a loop in manual timing out of the learned beat switch");

            Select(layer.Id, 2, false);
            var historyWhileLocked = _engine.UndoCount;
            var readyPlanWhileLocked = _engine.PreparedCue;
            var readyFrameWhileLocked = _media.PreparedFrame(layer.Id);
            HandleMidi(fourPad);
            Check(presets.All(button => !button.IsEnabled) &&
                tempoClip.Playback.LoopBeats == 4 && _engine.LastMidiFeedback?.State == MidiInputState.Applied &&
                _engine.UndoCount == historyWhileLocked && _engine.PerformanceLocked,
                "A learned Note changes the beat length as a live action while editing stays locked");
            HandleMidi(eightReleased);
            HandleMidi(eightButton);
            Check(tempoClip.Playback.LoopBeats == 8 && _liveClipBeats.Value == 8 && CuesFit() && PresetsFit() &&
                ReferenceEquals(_engine.PreparedCue, readyPlanWhileLocked) && ReferenceEquals(_media.PreparedFrame(layer.Id), readyFrameWhileLocked) &&
                _liveCueReadiness.Text == "Ready" && _liveCueGo.IsEnabled && ReferenceEquals(_media.FrameFor(layer.Id), firstFrame),
                "The learned CC updates the selected loop and keeps Program and the independent cue ready at 1100 by 720 under edit lock");
            show.Close();
            Focus();
            await Task.Delay(80);
            using (var snapshot = new RenderTargetBitmap(new PixelSize(1100, 720), new Vector(96, 96)))
            {
                snapshot.Render(this);
                snapshot.Save(Path.Combine(directory, "live-cues-1100.png"), PngBitmapEncoderOptions.Default);
            }
            checks["Live workspace screenshot with edit lock at 1100 by 720"] = "live-cues-1100.png";
            Select(layer.Id, 0, false);
            _engine.SetPerformanceLocked(false);
            _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            await Task.Delay(80);
            var secondPlan = _engine.PreparedCue;
            var secondFrame = _media.PreparedFrame(layer.Id);
            var revision = layer.PlaybackRevision;
            var frameVersion = firstFrame!.Version;
            undoCount = _engine.UndoCount;
            TypeNumber(_liveClipSpeed, "0", "2");
            Check(programClip.Playback.Speed == 2 && layer.Paused && layer.PlaybackRevision == revision &&
                ReferenceEquals(_media.FrameFor(layer.Id), firstFrame) && firstFrame.Version == frameVersion && _engine.UndoCount == undoCount + 1,
                "Editing speed on the paused live clip preserves its active frame and pause");
            Check(_liveCueReadiness.Text == "Ready" && _liveCueGo.IsEnabled && ReferenceEquals(_engine.PreparedCue, secondPlan) &&
                ReferenceEquals(_media.PreparedFrame(layer.Id), secondFrame), "Clip timing leaves an independent prepared cue ready");
            Click(_undoButton);
            Check(_liveClipSpeed.Value == 1 && programClip.Playback.Speed == 1 && firstFrame.Version == frameVersion,
                "Undo refreshes the manual speed in the live row without seeking");

            Select(layer.Id, 2, false);
            _inspector.SelectedIndex = 1;
            await Wait(() => FitsIn(_liveClipBeats, this) && _liveClipBeats.Value == 8 && CuesFit() && PresetsFit(),
                "The timing row, presets and all cue controls remain visible in the Effects tab");
            HandleMidi(fourPad);
            HandleMidi(eightReleased);
            HandleMidi(eightButton);
            Check(_liveCueReadiness.Text == "Ready" && _liveCueGo.IsEnabled && ReferenceEquals(_engine.PreparedCue, secondPlan) &&
                ReferenceEquals(_media.PreparedFrame(layer.Id), secondFrame), "The MIDI presets leave an independent prepared cue ready");
            _inspector.SelectedIndex = 0;

            _engine.SetTempo(30);
            _engine.SetLaunchQuantization(LaunchQuantization.Bar);
            _engine.SynchronizeBeat();
            _engine.Execute(new(ControlAction.LaunchClip, otherLayer.Id));
            Click(_liveCueGo);
            Check(_engine.CueQueued && _liveCueReadiness.Text == "Queued" && _liveCueCancel.IsEnabled && !_liveCueGo.IsEnabled,
                "Quantized Go exposes the queued cue and prevents a second Go");
            Click(_liveCueCancel);
            Check(!_engine.CueQueued && _engine.PreparedCue is null && !_liveCueCancel.IsEnabled &&
                _engine.QueuedFor(otherLayer.Id) is not null && _liveCueNow.Text == first.Name &&
                ReferenceEquals(_media.FrameFor(layer.Id), firstFrame),
                "Cancel releases the cue without stopping Program or cancelling an independent clip");
            _engine.CancelQueuedLaunches();

            var program = await _preview.ProbeAsync();
            Check(program.Green > 240 && program.Blue < 5, "Program shows the started cue");
            Click(_blackout);
            Check(_engine.Project.Blackout && _programHeading.Text == "Program · Blackout" &&
                await _preview.ProbeBrightnessAsync() < .1, "Blackout beside the cues blacks out Program");
            _liveCueNext.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyUpEvent, Key = Key.F12 });
            Check(!_engine.Project.Blackout && (await _preview.ProbeAsync()).Green > 240 &&
                ReferenceEquals(_media.FrameFor(layer.Id), firstFrame), "F12 from the cue selector restores the same Program decoder");

            _engine.SetLaunchQuantization(LaunchQuantization.Immediate);
            _engine.SetTempo(120);
            Select(layer.Id, 2, true);
            await Wait(() => ReferenceEquals(layer.ActiveClip, tempoClip) && ShowsLoopScene(_media.FrameFor(layer.Id), 1),
                "The selected tempo loop reaches its green scene after the red intro");
            var loopFrame = _media.FrameFor(layer.Id)!;
            revision = layer.PlaybackRevision;
            _engine.SetPerformanceLocked(true);
            historyWhileLocked = _engine.UndoCount;
            var loopVersion = loopFrame.Version;
            HandleMidi(fourPad);
            await Wait(() => loopFrame.Version > loopVersion, "Program presents another frame after switching to four beats under edit lock");
            Check(tempoClip.Playback.LoopBeats == 4 && !layer.Paused && layer.PlaybackRevision == revision &&
                ReferenceEquals(layer.ActiveClip, tempoClip) && ReferenceEquals(loopFrame, _media.FrameFor(layer.Id)) &&
                (ShowsLoopScene(loopFrame, 1) || ShowsLoopScene(loopFrame, 2)) && PresetsFit() && CuesFit(),
                "The learned four-beat pad continues the running loop past its intro with all live controls visible");
            loopVersion = loopFrame.Version;
            HandleMidi(eightReleased);
            HandleMidi(eightButton);
            await Wait(() => loopFrame.Version > loopVersion, "Program presents another frame after switching back to eight beats under edit lock");
            Check(tempoClip.Playback.LoopBeats == 8 && !layer.Paused && layer.PlaybackRevision == revision &&
                ReferenceEquals(layer.ActiveClip, tempoClip) && ReferenceEquals(loopFrame, _media.FrameFor(layer.Id)) &&
                (ShowsLoopScene(loopFrame, 1) || ShowsLoopScene(loopFrame, 2)) && _liveClipEightBeats.Classes.Contains("primary") &&
                _engine.PerformanceLocked && _engine.UndoCount == historyWhileLocked,
                "The learned eight-beat button continues from the same scene with editing still locked");

            _engine.SetPerformanceLocked(false);
            Check(_media.SetBeatSlice(layer, tempoClip, 1) && _media.BeatSliceLength(layer.Id) == 1 &&
                ReferenceEquals(loopFrame,_media.FrameFor(layer.Id)) && tempoClip.Playback.LoopBeats == 8,
                "Beat Looper uses a local slice without editing the saved beat count or creating a replacement decoder");
            loopVersion = loopFrame.Version;
            await Wait(() => loopFrame.Version > loopVersion, "Beat Looper renders within the selected slice");
            Check(_media.ReleaseBeatSlice(layer) && _media.BeatSliceLength(layer.Id) is null && layer.PlaybackRevision == revision &&
                ReferenceEquals(loopFrame,_media.FrameFor(layer.Id)), "Exiting Beat Looper rejoins the parent clip in the original decoder");
            Check(_engine.SetClipCuePoints(layer.Id, tempoClip, null, new(1.35)), "Save a cue point on the beat-synced loop");
            _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            loopVersion = loopFrame.Version;
            Check(_media.JumpToCuePoint(layer, tempoClip, 1.35), "Trigger a cue point in the running decoder");
            await Wait(() => loopFrame.Version > loopVersion && ShowsLoopScene(loopFrame, 1), "Jump decodes the chosen source time while paused");
            Check(ReferenceEquals(loopFrame, _media.FrameFor(layer.Id)) && layer.Paused && layer.PlaybackRevision == revision &&
                tempoClip.Playback.InSeconds == 0 && tempoClip.Playback.LoopBeats == 8,
                "Clip cue point preserves decoder and pause, with the original In and beat length intact");
            var cueHistory = _engine.UndoCount;
            var editingPoints = OpenClipCuePoints(15);
            await Wait(() => OwnedWindows.OfType<ClipCuePointsWindow>().Any(editor => editor.IsVisible && editor.ClientSize.Width > 0),
                "The clip cue editor opens on a running, paused clip");
            var pointEditor = OwnedWindows.OfType<ClipCuePointsWindow>().Single();
            try
            {
                var inputs = pointEditor.GetVisualDescendants().OfType<TextBox>().ToDictionary(input => AutomationProperties.GetName(input)!);
                var ninth = inputs["Clip cue point 9"];
                var last = inputs["Clip cue point 16"];
                var save = SmokeButton(pointEditor, "Save cue points");
                await Wait(() => inputs.Count == 16 && inputs.Values.All(input => FitsIn(input, pointEditor)) && FitsIn(save, pointEditor),
                    "The two-column editor shows all sixteen fields with Save in reach");
                ninth.Text = "1.5";
                last.Text = "2.35";
                await SmokeCapture(pointEditor, Path.Combine(directory, "clip-cue-points.png"));
                checks["clip-cue-points.png"] = "clip-cue-points.png";
                pointEditor.Width = 430;
                pointEditor.Height = 420;
                await Wait(() => pointEditor.ClientSize.Width <= 431 && FitsIn(save, pointEditor) && FitsIn(SmokeButton(pointEditor, "Close"), pointEditor),
                    "The narrow cue editor keeps Save and Close outside its scrolling fields");
                last.Text = "-1";
                Click(save);
                Check(pointEditor.IsVisible && !editingPoints.IsCompleted && tempoClip.CuePoints == new ClipCuePoints(1.35) && _engine.UndoCount == cueHistory,
                    "Invalid point 16 leaves every cue point in the draft");
                last.Text = "2,35";
                Click(save);
                await editingPoints;
            }
            finally { if (pointEditor.IsVisible) pointEditor.Close(); }
            Check(tempoClip.CuePoints == new ClipCuePoints(1.35, Nine: 1.5, Sixteen: 2.35) && _engine.UndoCount == cueHistory + 1,
                "Saving both halves of the clip cue editor is one undo step");
            var pointPad = new MidiMessage("Cue point test", MidiMessageKind.Note, 0, 100, 127);
            Learn(new(ControlAction.SelectedClipCuePoint, Slot: 15));
            HandleMidi(pointPad);
            HandleMidi(pointPad with { Value = 0 });
            Check(_engine.Project.MidiBindings.Any(binding => binding.Device == pointPad.Device &&
                binding.Target == new ControlTarget(ControlAction.SelectedClipCuePoint, Slot: 15)),
                "MIDI learn accepts the sixteenth clip cue point");
            _engine.SetPerformanceLocked(true);
            loopVersion = loopFrame.Version;
            HandleMidi(pointPad);
            await Wait(() => loopFrame.Version > loopVersion && ShowsLoopScene(loopFrame, 2),
                "A learned pad reaches the blue scene at point 16 under edit lock");
            Check(ReferenceEquals(loopFrame, _media.FrameFor(layer.Id)) && layer.Paused && layer.PlaybackRevision == revision &&
                tempoClip.Playback.InSeconds == 0 && tempoClip.Playback.LoopBeats == 8,
                "The upper cue bank uses the same paused decoder and timing");
            _engine.SetPerformanceLocked(false);
            loopVersion = loopFrame.Version;
            Click(_cuePads[0]);
            await Wait(() => loopFrame.Version > loopVersion && ShowsLoopScene(loopFrame, 1),
                "The first cue pad still jumps to its original green scene");
            _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            _engine.SetLayerTransition(layer.Id, .32);
            _engine.SelectCue(second.Id);
            Click(_liveCuePrepare);
            await Wait(() => _liveCueReadiness.Text == "Ready", "Second cue is ready for an isolated rehearsal");
            OpenShow();
            show = _showWindow!;
            var livePlan = _engine.PreparedCue;
            await Wait(() => show.RehearseCueButton.IsEnabled, "Show offers the moving rehearsal");
            Click(show.RehearseCueButton);
            for (var attempt = 0; attempt < 250 && show.Rehearsal?.RehearseGo.IsEnabled != true; attempt++) await Task.Delay(20);
            Check(show.Rehearsal?.RehearseGo.IsEnabled == true, "Rehearsal prepares its own media", show.RehearsalStatus);
            var rehearsal = show.Rehearsal!;
            Click(rehearsal.RehearseGo);
            await Task.Delay(500);
            Check((await rehearsal.Surface.ProbeAsync()).Blue > 228 && ReferenceEquals(livePlan, _engine.PreparedCue) &&
                ReferenceEquals(layer.ActiveClip, tempoClip) && ReferenceEquals(loopFrame, _media.FrameFor(layer.Id)),
                "Moving cue rehearsal plays its transition independently of live playback and preparation");
            rehearsal.Close();
            await rehearsal.Cleanup;
            await Wait(() => show.LoopExitButton.IsEnabled, "Show can arm the ready cue for this loop boundary");
            Click(show.LoopExitButton);
            Check(_engine.CueQueued && ReferenceEquals(layer.ActiveClip, tempoClip), "Go after loop keeps the current loop playing while queued");
            await Wait(() => _engine.CurrentCueId == second.Id && !_engine.CueQueued, "The ready cue starts at the next loop boundary");
            _engine.StopAll();
            _engine.SetLayerTransition(layer.Id,0);
            _engine.SetClip(layer.Id,4,new() { Name = "Reverse", Kind = SourceKind.Video, Source = source,
                Playback = new(0,3,ClipPlayMode.OnceHold,Speed:2,Direction:ClipDirection.Reverse) });
            _engine.Execute(new(ControlAction.LaunchClip,layer.Id,4));
            await Wait(() => ShowsLoopScene(_media.FrameFor(layer.Id),2), "Reverse starts near Out with the blue scene");
            await Wait(() => _media.Ended(layer.Id), "Bounded reverse decodes through the complete trim");
            var reverseFrame = _media.FrameFor(layer.Id)!;
            lock (reverseFrame.SyncRoot)
            {
                var middle = ((reverseFrame.Height/2)*reverseFrame.Width+reverseFrame.Width/2)*4;
                Check(reverseFrame.Pixels[middle]>240 && reverseFrame.Pixels[middle+2]<10, "Reverse one-shot holds the red image at In");
            }
            _engine.SetClip(layer.Id,5,new() { Name = "Ping-pong", Kind = SourceKind.Video, Source = source,
                Playback = new(0,3,Speed:2,Direction:ClipDirection.PingPong) });
            _engine.Execute(new(ControlAction.LaunchClip,layer.Id,5));
            await Wait(() => ShowsLoopScene(_media.FrameFor(layer.Id),2), "Ping-pong reaches the blue scene on its forward leg");
            await Wait(() => ShowsLoopScene(_media.FrameFor(layer.Id),1), "Ping-pong reverses through the green scene at the boundary");
            Check(_media.ErrorFor(layer.Id) is null && !_media.Ended(layer.Id), "Ping-pong stays in one active playback branch");

            var normal = layer.Clips[4]!;
            var resource = _engine.Project.Resources.Single(item => item.Id == normal.ResourceId);
            var alternate = Path.Combine(directory,"live-cues-proxy.mkv");
            File.Copy(source,alternate,true);
            var proxy = await VideoProxyInspector.InspectAsync(resource,alternate,FfmpegLocator.FindProbe(),default);
            var existingFrame = _media.FrameFor(layer.Id);
            Check(_engine.SetVideoProxy(resource,proxy) && ReferenceEquals(_media.FrameFor(layer.Id),existingFrame) && !_media.UsesProxy(layer.Id),
                "Attaching a matching video proxy leaves the current decoder intact");
            _engine.SetClipPlayback(layer.Id,normal.Id,normal.Playback with { Speed = .5 });
            Check(_engine.SetClipKeyframes(layer.Id,normal,null,null,null,new ClipKeyframeTrack(null,null,true,
                [new(0,.70),new(3,1)])), "An explicit source range accepts a manual speed ramp");
            var rampTimer = System.Diagnostics.Stopwatch.StartNew();
            _engine.Execute(new(ControlAction.LaunchClip,layer.Id,4));
            await Wait(() => _media.UsesProxy(layer.Id) && ShowsLoopScene(_media.FrameFor(layer.Id),2),
                "Next launch decodes the chosen proxy and preserves direction");
            await Wait(() => _media.Ended(layer.Id), "The speed ramp reaches the end of the reversed source");
            Check(rampTimer.Elapsed.TotalSeconds < 4 && normal.Playback.Speed == .5,
                "The ramp changes decoding speed while the base speed stays authored");
            _engine.SetProjectMode(SetMode.Presentation);
            await Task.Delay(80);
            Check(!_liveCueSummary.IsEffectivelyVisible && !_liveCueGo.IsEffectivelyVisible && !_liveClipTiming.IsEffectivelyVisible && FitsIn(_blackout, this),
                "Presentation keeps Blackout available and hides the VJ cue and timing controls");
        }
        finally
        {
            _showWindow?.Close();
            _engine.SetPerformanceLocked(false);
            _engine.Load(previousProject);
            _inspector.SelectedIndex = previousInspector;
            Width = previousWidth;
            Height = previousHeight;
            WindowState = previousWindowState;
        }
    }
}
