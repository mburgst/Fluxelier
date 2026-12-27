namespace Fluxelier.Core;

/// <summary>Monotonic beat phase. Tempo changes preserve phase; tap explicitly aligns it to a whole beat.</summary>
public sealed class BeatClock
{
    public const double MinimumBpm = 30, MaximumBpm = 300;
    private readonly TimeProvider _time;
    private long _origin;
    private double _anchorSeconds, _anchorBeat, _phaseOffset, _phraseBeat;
    private double? _lastTap;
    private readonly Queue<double> _tapIntervals = [];
    public double Bpm { get; private set; } = 120;
    public int TapCount => _tapIntervals.Count+(_lastTap is null ? 0 : 1);
    private double Seconds => _time.GetElapsedTime(_origin,_time.GetTimestamp()).TotalSeconds;
    public double Position => _anchorBeat+(Seconds-_anchorSeconds)*Bpm/60;
    internal double ElapsedBeats => Position + _phaseOffset;
    public (double Beat,double Seconds) ReadTime() { var seconds=Seconds; return (_anchorBeat+(seconds-_anchorSeconds)*Bpm/60,seconds); }
    public BeatClock(TimeProvider? time = null) { _time = time ?? TimeProvider.System; Reset(120); }
    public void Reset(double bpm)
    {
        Validate(bpm); Bpm = bpm; _origin = _time.GetTimestamp(); _anchorSeconds = _anchorBeat = _phaseOffset = _phraseBeat = 0;
        _lastTap = null; _tapIntervals.Clear();
    }
    public void SetTempo(double bpm)
    {
        Validate(bpm); var now = Seconds;
        _anchorBeat += (now-_anchorSeconds)*Bpm/60; _anchorSeconds = now; Bpm = bpm;
    }
    public bool Tap()
    {
        var now = Seconds;
        if (_lastTap is { } previous)
        {
            var interval = now-previous;
            if (interval < .15) return false; // Duplicate taps / contact bounce do not reset a measured tempo.
            if (interval is >= .18 and <= 2.2)
            {
                _tapIntervals.Enqueue(interval); while (_tapIntervals.Count > 7) _tapIntervals.Dequeue();
                SetTempo(Math.Round(Math.Clamp(60/_tapIntervals.Average(),MinimumBpm,MaximumBpm),1));
            }
            else _tapIntervals.Clear();
        }
        _lastTap = now;
        AlignPhase(now, Math.Round(_anchorBeat+(now-_anchorSeconds)*Bpm/60,MidpointRounding.AwayFromZero));
        return true;
    }
    public double NextBoundary(LaunchQuantization quantization)
    {
        var beat = Position;
        var step = LaunchGrid.Beats(quantization);
        return step == 0 ? beat : _phraseBeat + (Math.Floor((beat - _phraseBeat + 1e-9) / step) + 1) * step;
    }
    /// <summary>The first multiple of a round at or after a beat. Rounds count from the last Sync 1.</summary>
    internal double RoundAt(double beat, double length) => _phraseBeat + Math.Ceiling((beat - _phraseBeat) / length - 1e-9) * length;
    public void SynchronizeBar()
    {
        var now = Seconds;
        _phraseBeat = Math.Floor((_anchorBeat+(now-_anchorSeconds)*Bpm/60)/4)*4;
        AlignPhase(now, _phraseBeat);
        _lastTap = null; _tapIntervals.Clear();
    }
    /// <summary>Moves the phase without changing the elapsed beats that running modulations use.</summary>
    internal void MovePhase(double beats)
    {
        var now = Seconds;
        AlignPhase(now, _anchorBeat + (now - _anchorSeconds) * Bpm / 60 + beats);
    }
    private void AlignPhase(double seconds, double beat)
    {
        _phaseOffset += _anchorBeat + (seconds - _anchorSeconds) * Bpm / 60 - beat;
        _anchorBeat = beat;
        _anchorSeconds = seconds;
    }
    private static void Validate(double bpm)
    { if (!double.IsFinite(bpm) || bpm is < MinimumBpm or > MaximumBpm) throw new ArgumentOutOfRangeException(nameof(bpm)); }
}
