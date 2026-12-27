using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private readonly NumericUpDown _tempo = new() { Minimum = (decimal)BeatClock.MinimumBpm, Maximum = (decimal)BeatClock.MaximumBpm,
        Increment = 1, Value = 120, FormatString = "0.0", Width = 128, MinHeight = 36 };
    private readonly ComboBox _launchGrid = new() { ItemsSource = LaunchGrid.Choices.Select(step => step.Name).ToArray(), SelectedIndex = 0, Width = 136, MinHeight = 36 };
    private readonly TextBlock _beatLabel = Ui.Text("Beat 1 / 4",11,StudioColors.Accent);
    private readonly ProgressBar _beatPhase = new() { Minimum = 0, Maximum = 1, MinWidth = 0, Width = 64, Height = 4 };
    private Button _cancelQueued = null!, _tap = null!;
    private WrapPanel _transportPanel = null!;
    private Control[] _transportGroups = [];
    private const string TempoTip = "30–300 BPM · tempo changes preserve the current beat phase";
    private string TempoTab => _midiClockDevice is null ? "Audio" : "MIDI";
    private string TempoSource => _midiClockDevice is { } device ? $"the MIDI clock of {device}" : "the music";
    private DispatcherTimer? _transportTimer;

    private WrapPanel BuildTransportPanel()
    {
        _tempo.ValueChanged += (_,_) => { if (!_updating && _tempo.Value is { } bpm) _engine.SetTempo((double)bpm); };
        _launchGrid.SelectionChanged += (_,_) => { if (!_updating && _launchGrid.SelectedIndex >= 0) _engine.SetLaunchQuantization(LaunchGrid.Choices[_launchGrid.SelectedIndex].Value); };
        _tap = Ui.Button("Tap",() => _engine.TapTempo()); _tap.MinHeight = 36;
        var sync = Ui.Button("Sync 1",() => _engine.SynchronizeBeat(),"small"); sync.MinHeight = 36;
        ToolTip.SetTip(sync,"Set this moment to beat 1 of the four-beat bar · queued clips move to the next grid boundary · playing clips keep running");
        ToolTip.SetTip(_tap,"Tap on the beat · 2–8 taps estimate BPM");
        ToolTip.SetTip(_launchGrid,"Clip and column starts follow this grid. Immediate releases queued starts now.");
        ToolTip.SetShowOnDisabled(_tempo, true);
        AutomationProperties.SetName(_launchGrid, "Launch grid");
        _cancelQueued = Ui.WithIcon(Ui.Button("Cancel queued",() => _engine.CancelQueuedLaunches(),"small"),IconKind.Close,IconRoom.DropsLabel,11); _cancelQueued.MinHeight = 36;
        AutomationProperties.SetName(_cancelQueued, "Cancel queued starts");
        _tempo.Maps(new ControlTarget(ControlAction.Tempo));
        _tap.Maps(new ControlTarget(ControlAction.TapTempo));
        sync.Maps(new ControlTarget(ControlAction.SyncBeat));
        _cancelQueued.Maps(new ControlTarget(ControlAction.CancelQueued));
        var phase = Ui.Stack(_beatLabel,_beatPhase); phase.Spacing = 3;
        _transportGroups = [Ui.Row(Ui.Text("BPM", 11), _tempo, _tap, sync), Ui.Row(_launchGrid, phase, _cancelQueued), BuildAutopilotControls()];
        _transportPanel = new() { ItemSpacing = 8, LineSpacing = 6 };
        _transportPanel.Children.AddRange(_transportGroups);
        // In a small window the controls share one line, so that the matrix keeps its height.
        _transportPanel.SizeChanged += (_, args) =>
        {
            var narrow = args.NewSize.Width < 860;
            _transportPanel.SetValue(IconLabel.NarrowProperty, narrow);
            _tempo.Width = narrow ? 116 : 128;
            _launchGrid.Width = narrow ? 126 : 136;
            // The number of waiting starts does not move the controls beside it.
            _cancelQueued.Width = narrow ? 36 : 124;
        };
        return _transportPanel;
    }
    private void StartTransportTimer()
    {
        _transportTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _transportTimer.Tick += (_,_) => { AdvanceMidiClock(); AdvanceAudio(); AdvanceRemote(); _nodeSession?.AdvanceScheduledCues(); _nodeSession?.AdvanceMediaTime(); _engine.AdvanceTransport(); _engine.AdvancePerformance(); _media.CompletePlayback(_engine); _engine.AdvanceShow(); RefreshCompletedClip(); RefreshBeatPhase(); RefreshAutopilotRows(); RefreshPlayback(); };
        _transportTimer.Tick += (_, _) =>
        {
            if (!IsPresentationSet && _clock.ElapsedMilliseconds >= _nextLiveCueRefresh)
                RefreshLiveCues();
        };
        _transportTimer.Start();
    }
    private long _nextPlaybackRefresh;

    /// <summary>What moves while clips run: the lines on the tiles, the position of the selected clip and the crossfader.</summary>
    private void RefreshPlayback()
    {
        if (_clock.ElapsedMilliseconds < _nextPlaybackRefresh) return;
        _nextPlaybackRefresh = _clock.ElapsedMilliseconds + 66;
        foreach (var row in _rowViews.Values) row.RefreshTime();
        RefreshClipTransport();
        _effectRack.RefreshPerformance();
        RefreshPerformanceReadouts();
        if (_engine.IsCrossfading || _engine.IsDriven(CrossfadeTarget)) RefreshCrossfader();
    }

    private void RefreshTransportPanel()
    {
        foreach (var group in _transportGroups) group.IsVisible = !IsPresentationSet;
        if (IsPresentationSet) return;
        _tempo.Value = (decimal)_engine.Project.TempoBpm;
        _tempo.IsEnabled = _tap.IsEnabled = !_engine.FollowsExternalClock;
        ToolTip.SetTip(_tempo, _engine.FollowsExternalClock ? $"The tempo follows {TempoSource} · change this in the {TempoTab} tab" : TempoTip);
        for (var i = 0; i < LaunchGrid.Choices.Count; i++) if (LaunchGrid.Choices[i].Value == _engine.Project.LaunchQuantization) _launchGrid.SelectedIndex = i;
        var queued = _engine.QueuedLaunches;
        _cancelQueued.IsEnabled = queued.Count > 0 || _engine.CueQueued || _engine.FollowActive;
        _cancelQueued.Content = queued.Count > 0 ? $"Cancel {queued.Count} queued" : "Cancel queued";
        ToolTip.SetTip(_cancelQueued,queued.Count > 0 ? string.Join("\n",queued.Select(q => $"{_engine.Find(q.LayerId)?.Name} · beat {q.Beat+1:0}")) : "Cancel starts that wait for the launch grid");
        RefreshAutopilotControls();
        RefreshBeatPhase();
    }
    private void RefreshBeatPhase()
    {
        if (IsPresentationSet) return;
        var beat = _engine.Transport.Position;
        var label = $"{(_engine.FollowsExternalClock ? TempoTab : "Beat")} {(int)Math.Floor(beat)%4+1} / 4";
        if (_beatLabel.Text != label) _beatLabel.Text = label;
        _beatPhase.Value = beat-Math.Floor(beat);
    }
    private void TriggerColumn(int slot)
    {
        if (IsPresentationSet) return;
        _engine.Execute(new(ControlAction.LaunchColumn,Slot:slot));
        SetStatus($"Column {slot+1:00} · "+(_engine.Project.LaunchQuantization == LaunchQuantization.Immediate ? "launched" : "queued")+" · empty cells keep playing");
    }
}
