using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private readonly NumericUpDown _tempo = new() { Minimum = (decimal)BeatClock.MinimumBpm, Maximum = (decimal)BeatClock.MaximumBpm,
        Increment = 1, Value = 120, FormatString = "0.0", Width = 128, MinHeight = 36 };
    private readonly ComboBox _launchGrid = new() { ItemsSource = new[] { "Immediate", "Next beat", "Next bar · 4 beats" }, SelectedIndex = 0, Width = 152, MinHeight = 36 };
    private readonly TextBlock _beatLabel = Ui.Text("Beat 1 / 4",11,StudioColors.Accent), _queuedLabel = Ui.Text("",11,StudioColors.Pending);
    private readonly ProgressBar _beatPhase = new() { Minimum = 0, Maximum = 1, MinWidth = 0, Width = 64, Height = 4 };
    private Button _cancelQueued = null!, _tap = null!;
    private Control _transportPanel = null!;
    private const string TempoTip = "30–300 BPM · tempo changes preserve the current beat phase";
    private string TempoTab => _midiClockDevice is null ? "Audio" : "MIDI";
    private string TempoSource => _midiClockDevice is { } device ? $"the MIDI clock of {device}" : "the music";
    private DispatcherTimer? _transportTimer;

    private Control BuildTransportPanel()
    {
        _tempo.ValueChanged += (_,_) => { if (!_updating && _tempo.Value is { } bpm) _engine.SetTempo((double)bpm); };
        _launchGrid.SelectionChanged += (_,_) => { if (!_updating && _launchGrid.SelectedIndex >= 0) _engine.SetLaunchQuantization((LaunchQuantization)_launchGrid.SelectedIndex); };
        _tap = Ui.Button("Tap",() => _engine.TapTempo()); _tap.MinHeight = 36;
        var sync = Ui.Button("Sync 1",() => _engine.SynchronizeBeat(),"small"); sync.MinHeight = 36;
        ToolTip.SetTip(sync,"Set this moment to beat 1 of the four-beat bar · queued clips move to the next grid boundary · playing clips keep running");
        ToolTip.SetTip(_tap,"Tap on the beat · 2–8 taps estimate BPM · MIDI Learn is in the MIDI tab");
        ToolTip.SetTip(_launchGrid,"Clip and column starts follow this grid. Immediate releases queued starts now.");
        ToolTip.SetShowOnDisabled(_tempo, true);
        _cancelQueued = Ui.Button("Cancel queued",() => _engine.CancelQueuedLaunches(),"small"); _cancelQueued.MinHeight = 36;
        var phase = Ui.Stack(_beatLabel,_beatPhase); phase.Spacing = 3;
        // Reserve room for the status so queue changes keep the action and matrix in place.
        _queuedLabel.Width = 52;
        var panel = new WrapPanel
        {
            ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(0, 3),
            Children =
            {
                Ui.Row(Ui.Text("BPM", 11), _tempo, _tap, sync),
                Ui.Row(_launchGrid, phase),
                Ui.Row(_cancelQueued, _queuedLabel)
            }
        };
        return _transportPanel = panel;
    }
    private void StartTransportTimer()
    {
        _transportTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _transportTimer.Tick += (_,_) => { AdvanceMidiClock(); AdvanceAudio(); _nodeSession?.AdvanceScheduledCues(); _nodeSession?.AdvanceMediaTime(); _engine.AdvanceTransport(); _engine.AdvancePerformance(); _media.CompletePlayback(_engine); _engine.AdvanceShow(); RefreshCompletedClip(); RefreshBeatPhase(); };
        _transportTimer.Tick += (_, _) =>
        {
            if (!IsPresentationSet && _clock.ElapsedMilliseconds >= _nextLiveCueRefresh)
                RefreshLiveCues();
        };
        _transportTimer.Start();
    }
    private void RefreshTransportPanel()
    {
        _transportPanel.IsVisible = !IsPresentationSet;
        if (IsPresentationSet) return;
        _tempo.Value = (decimal)_engine.Project.TempoBpm;
        _tempo.IsEnabled = _tap.IsEnabled = !_engine.FollowsExternalClock;
        ToolTip.SetTip(_tempo, _engine.FollowsExternalClock ? $"The tempo follows {TempoSource} · change this in the {TempoTab} tab" : TempoTip);
        _launchGrid.SelectedIndex = (int)_engine.Project.LaunchQuantization;
        var queued = _engine.QueuedLaunches;
        _cancelQueued.IsEnabled = queued.Count > 0 || _engine.CueQueued || _engine.FollowActive;
        _queuedLabel.Text = queued.Count > 0 ? $"{queued.Count} queued" : "";
        ToolTip.SetTip(_queuedLabel,queued.Count > 0 ? string.Join("\n",queued.Select(q => $"{_engine.Find(q.LayerId)?.Name} · beat {q.Beat+1:0}")) : null);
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
