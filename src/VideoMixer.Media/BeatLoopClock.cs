namespace VideoMixer.Media;

/// <summary>Local clip position in continuous loop passes. Changes anchor the same position at the new rate.</summary>
internal sealed class BeatLoopClock
{
    private sealed record Anchor(long Timestamp, double Passes, double Bpm, double LoopBeats, bool Paused)
    {
        public double PassesPerSecond => Bpm / (60 * LoopBeats);
    }

    private readonly TimeProvider _time;
    private Anchor _anchor;

    public BeatLoopClock(double bpm, double loopBeats, bool paused, TimeProvider? timeProvider = null, double initialPass = 0)
    {
        _time = timeProvider ?? TimeProvider.System;
        _anchor = new(_time.GetTimestamp(), initialPass, bpm, loopBeats, paused);
    }

    public (double Passes, double PassesPerSecond) Read()
    {
        var anchor = Volatile.Read(ref _anchor);
        return (Position(anchor, _time.GetTimestamp()), anchor.PassesPerSecond);
    }

    private double Position(Anchor anchor, long now) => anchor.Passes +
        (anchor.Paused ? 0 : _time.GetElapsedTime(anchor.Timestamp, now).TotalSeconds * anchor.PassesPerSecond);

    public void SetTempo(double bpm) => Reanchor(bpm: bpm);
    public void SetLoopBeats(double beats) => Reanchor(loopBeats: beats);
    public void SetPaused(bool paused) => Reanchor(paused: paused);

    private void Reanchor(double? bpm = null, double? loopBeats = null, bool? paused = null)
    {
        var anchor = Volatile.Read(ref _anchor);
        var newBpm = bpm ?? anchor.Bpm;
        var newLoopBeats = loopBeats ?? anchor.LoopBeats;
        var newPaused = paused ?? anchor.Paused;
        if (newBpm == anchor.Bpm && newLoopBeats == anchor.LoopBeats && newPaused == anchor.Paused) return;
        var now = _time.GetTimestamp();
        Volatile.Write(ref _anchor, new(now, Position(anchor, now), newBpm, newLoopBeats, newPaused));
    }
}
