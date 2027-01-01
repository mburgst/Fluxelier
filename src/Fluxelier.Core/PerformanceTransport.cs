using System.Diagnostics;

namespace Fluxelier.Core;

public enum LaunchQuantization { Immediate, Beat, Bar, TwoBeats, TwoBars, FourBars }
/// <summary>The steps of the launch grid in musical order. Longer steps count from the last Sync 1.</summary>
public static class LaunchGrid
{
    public static IReadOnlyList<(LaunchQuantization Value, string Name)> Choices { get; } =
    [
        (LaunchQuantization.Immediate, "Immediate"), (LaunchQuantization.Beat, "Next beat"), (LaunchQuantization.TwoBeats, "Every 2 beats"),
        (LaunchQuantization.Bar, "Next bar · 4 beats"), (LaunchQuantization.TwoBars, "Every 2 bars"), (LaunchQuantization.FourBars, "Every 4 bars")
    ];
    public static int Beats(LaunchQuantization step) => step switch
    {
        LaunchQuantization.Beat => 1, LaunchQuantization.TwoBeats => 2, LaunchQuantization.Bar => 4,
        LaunchQuantization.TwoBars => 8, LaunchQuantization.FourBars => 16, _ => 0
    };
}
public sealed record QueuedLaunch(Guid LayerId,Guid ClipId,double Beat,bool FromColumn=false);

public static class ColumnLaunch
{
    public static ColumnCell CellForColumn(this LayerState layer, int slot) =>
        layer.IgnoreColumnLaunch ? ColumnCell.ProtectedLayer :
        layer.Clips.ElementAtOrDefault(slot) switch
        {
            null => ColumnCell.Empty,
            { IgnoreColumnLaunch: true } => ColumnCell.ProtectedClip,
            _ => ColumnCell.Target
        };

    public static bool CanLaunchByColumn(this LayerState layer, int slot) =>
        layer.CellForColumn(slot) == ColumnCell.Target;
}

public sealed partial class MixerEngine
{
    private readonly Dictionary<Guid,QueuedLaunch> _queued = [];
    public BeatClock Transport { get; }
    public IReadOnlyList<QueuedLaunch> QueuedLaunches => _queued.Values.ToArray();
    public QueuedLaunch? QueuedFor(Guid layerId) => _queued.GetValueOrDefault(layerId);

    /// <summary>An external clock sets the tempo. BPM entry, tempo controls and Tap have no effect meanwhile.</summary>
    public bool FollowsExternalClock { get; private set; }
    private bool _clockPlaying;
    private double? _clockPhase;
    private double _clockTempoSeconds;

    /// <summary>
    /// Called by the single control owner at its own rate. Small phase errors are corrected gradually so that visuals do not jump.
    /// Without Start or Continue from a MIDI sender the current beat stays where the user has set it. Music shows the beats,
    /// but the user decides which one is the first of the bar.
    /// </summary>
    public void FollowClock(ExternalClockReading reading)
    {
        if (reading is not { Receiving: true, Bpm: { } bpm })
        {
            ReleaseClock();
            return;
        }
        if (reading.BeatKnown || reading.Playing && (!FollowsExternalClock || !_clockPlaying)) _clockPhase = 0;
        else if (!FollowsExternalClock) _clockPhase = null;
        var started = !FollowsExternalClock;
        FollowsExternalClock = true;
        _clockPlaying = reading.Playing;
        var seconds = Transport.ReadTime().Seconds;
        var difference = Math.Abs(bpm - Project.TempoBpm);
        if (difference >= .08 && (started || difference >= 2 || Math.Abs(seconds - _clockTempoSeconds) >= .1))
        {
            _clockTempoSeconds = seconds;
            ApplyTempo(Math.Round(bpm, 1));
        }
        var position = Transport.Position;
        _clockPhase ??= position - reading.Beat;
        // Only the place inside the four-beat bar is shared. Queued starts keep their distance.
        var error = Math.IEEERemainder(reading.Beat + _clockPhase.Value - position, reading.BeatKnown ? 1 : 4);
        if (Math.Abs(error) > .2) MoveBeat(() => Transport.MovePhase(error));
        else if (Math.Abs(error) > .004) Transport.MovePhase(Math.Clamp(error * .1, -.008, .008));
    }
    public void ReleaseClock()
    {
        FollowsExternalClock = _clockPlaying = false;
        _clockPhase = null;
    }

    public bool SetTempo(double bpm)
    {
        if (FollowsExternalClock || !double.IsFinite(bpm) || bpm is < BeatClock.MinimumBpm or > BeatClock.MaximumBpm) return false;
        return ApplyTempo(bpm);
    }
    private bool ApplyTempo(double bpm)
    {
        if (Project.TempoBpm == bpm) return true;
        Transport.SetTempo(bpm); Project.TempoBpm = bpm; Changed?.Invoke(ChangeKind.Parameter); return true;
    }
    public void TapTempo()
    {
        if (FollowsExternalClock) return;
        AdvanceTransport();
        if (!Transport.Tap()) return;
        var tempoChanged = Project.TempoBpm != Transport.Bpm; Project.TempoBpm = Transport.Bpm;
        AdvanceTransport(); // A tap landing on the due beat releases an already queued launch exactly once.
        Changed?.Invoke(tempoChanged ? ChangeKind.Parameter : ChangeKind.Transport);
    }
    public void SetLaunchQuantization(LaunchQuantization quantization)
    {
        if (!Enum.IsDefined(quantization) || Project.LaunchQuantization == quantization) return;
        Project.LaunchQuantization = quantization;
        if (quantization == LaunchQuantization.Immediate) ReleaseQueued(double.PositiveInfinity);
        else
        {
            var next = Transport.NextBoundary(quantization);
            foreach (var id in _queued.Keys.ToArray()) _queued[id] = _queued[id] with { Beat = next };
        }
        if(_pendingCue is { } cue) {
            if(quantization==LaunchQuantization.Immediate)CommitCue(cue.Plan);
            else _pendingCue=(cue.Plan,Transport.NextBoundary(quantization));
        }
        Changed?.Invoke(ChangeKind.Parameter);
    }
    /// <summary>The user has named the current moment as beat 1.</summary>
    public event Action? BeatSynchronized;
    public void SynchronizeBeat()
    {
        BeatSynchronized?.Invoke();
        _clockPhase = null;
        MoveBeat(Transport.SynchronizeBar, newPhrase: true);
    }
    private void MoveBeat(Action move, bool newPhrase = false)
    {
        if(_follow?.Action.Clock==CueFollowClock.Beats)CancelCue();
        move();
        MoveAutopilot(newPhrase);
        var next = Transport.NextBoundary(Project.LaunchQuantization);
        foreach (var id in _queued.Keys.ToArray()) _queued[id] = _queued[id] with { Beat = next };
        if(_pendingCue is { } cue)_pendingCue=(cue.Plan,next);
        Changed?.Invoke(ChangeKind.Transport);
    }
    public void LaunchColumn(int slot)
    {
        if (Project.Mode == SetMode.Presentation || slot < 0 || slot >= SlotCount) return;
        var clips = Project.Layers.Where(layer => layer.CanLaunchByColumn(slot)).Select(layer => (Layer: layer, Clip: layer.Clips[slot]!)).ToArray();
        if (clips.Length == 0) return;
        // Empty cells cancel the previous request as before. Protected cells leave the row and its queue alone.
        foreach (var layer in Project.Layers)
            if (layer.CellForColumn(slot) == ColumnCell.Empty) _queued.Remove(layer.Id);
        RequestLaunches(clips,fromColumn:true);
    }
    private void RequestLaunches(IEnumerable<(LayerState Layer,ClipDefinition Clip)> clips,bool fromColumn=false,bool immediate=false)
    {
        immediate |= Project.LaunchQuantization == LaunchQuantization.Immediate;
        if(CueQueued || FollowActive)CancelCue();
        var next = Transport.NextBoundary(Project.LaunchQuantization); var instant = Stopwatch.GetTimestamp();
        foreach (var (layer,clip) in clips)
        {
            if (immediate)
            {
                _queued.Remove(layer.Id); StartLayer(layer,clip,instant);
                if (fromColumn) MarkColumn(layer.ActiveSlot!.Value);
            }
            else _queued[layer.Id] = new(layer.Id,clip.Id,next,fromColumn);
        }
        Changed?.Invoke(immediate ? ChangeKind.Playback : ChangeKind.Transport);
    }
    public void CancelQueuedLaunches()
    { if(PreparedCue is not null || _pendingCue is not null || FollowActive)CancelCue(); if (_queued.Count == 0) return; _queued.Clear(); Changed?.Invoke(ChangeKind.Transport); }
    /// <summary>Called by the single control owner. A late tick releases each due request once, without catch-up retriggers.</summary>
    public void AdvanceTransport() { if (_queued.Count > 0) ReleaseQueued(Transport.Position); }
    private void ReleaseQueued(double beat)
    {
        if(FollowActive && _queued.Values.Any(q=>q.Beat<=beat+1e-9))CancelCue();
        var launched = false; var removed = false; var instant = Stopwatch.GetTimestamp();
        foreach (var pending in _queued.Values.Where(q => q.Beat <= beat+1e-9).ToArray())
        {
            _queued.Remove(pending.LayerId); removed = true;
            if (Find(pending.LayerId) is not { } layer) continue;
            var slot = layer.Clips.FindIndex(c => c?.Id == pending.ClipId); if (slot < 0) continue;
            if (pending.FromColumn && !layer.CanLaunchByColumn(slot)) continue;
            StartLayer(layer,layer.Clips[slot]!,instant); launched = true;
            if (pending.FromColumn) MarkColumn(slot);
        }
        if (launched) Changed?.Invoke(ChangeKind.Playback);
        else if (removed) Changed?.Invoke(ChangeKind.Transport);
    }
    private void PruneQueuedLaunches(ChangeKind kind)
    {
        if (kind != ChangeKind.Structure) return;
        foreach (var item in _queued.Values.ToArray())
            if (Find(item.LayerId)?.Clips.Any(c => c?.Id == item.ClipId) != true) _queued.Remove(item.LayerId);
    }
    private void ResetTransport()
    { _queued.Clear(); Transport.Reset(Project.TempoBpm); }
}
