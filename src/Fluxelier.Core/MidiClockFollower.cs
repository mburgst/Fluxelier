namespace Fluxelier.Core;

public enum MidiClockSignal { Pulse, Start, Continue, Stop, SongPosition }

/// <summary>Tempo and position of an external MIDI clock at one point in time.</summary>
/// <param name="Receiving">Pulses are arriving. False after a short gap in the signal.</param>
/// <param name="Playing">The sender has announced a position with Start or Continue and has not stopped since.</param>
/// <param name="Bpm">Measured tempo, or null until enough pulses have arrived.</param>
/// <param name="Beat">Song position in beats. Only meaningful while playing.</param>
public readonly record struct MidiClockReading(bool Receiving, bool Playing, double? Bpm, double Beat);

/// <summary>
/// Measures the 24 pulses per beat of a MIDI clock. Pulses arrive on the MIDI driver's thread;
/// the control owner reads the result at its own rate.
/// </summary>
public sealed class MidiClockFollower(TimeProvider? time = null)
{
    public const int PulsesPerBeat = 24;
    private const int Window = 10 * PulsesPerBeat, MinimumPulses = PulsesPerBeat / 2;
    private static readonly double SlowestInterval = 60 / (BeatClock.MinimumBpm * .9) / PulsesPerBeat;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly object _sync = new();
    private readonly double[] _times = new double[Window];
    private readonly long _origin = (time ?? TimeProvider.System).GetTimestamp();
    private long _pulses;
    private int _count, _outliers;
    private double _intercept, _interval;
    /// <summary>Song position of a pulse is its running number plus this offset.</summary>
    private long _songOffset;
    private long _stoppedAt;
    private bool _playing;

    public void Receive(MidiClockSignal signal, int songPosition = 0) => Receive(signal, songPosition, _time.GetTimestamp());

    internal void Receive(MidiClockSignal signal, int songPosition, long timestamp)
    {
        var now = _time.GetElapsedTime(_origin, timestamp).TotalSeconds;
        lock (_sync)
        {
            switch (signal)
            {
                case MidiClockSignal.Pulse: AddPulse(now); break;
                case MidiClockSignal.Start: Play(0); break;
                case MidiClockSignal.Continue: Play(_playing ? _pulses + _songOffset : _stoppedAt); break;
                case MidiClockSignal.Stop:
                    if (_playing) _stoppedAt = _pulses + _songOffset;
                    _playing = false;
                    break;
                // A song position counts sixteenth notes. Senders place it while stopped, before Continue.
                case MidiClockSignal.SongPosition:
                    _stoppedAt = Math.Max(0, songPosition) * (long)(PulsesPerBeat / 4);
                    if (_playing) Play(_stoppedAt);
                    break;
            }
        }
    }

    public MidiClockReading Read()
    {
        var now = _time.GetElapsedTime(_origin).TotalSeconds;
        lock (_sync)
        {
            if (_count == 0) return new(false, false, null, 0);
            var sinceLast = now - _times[(int)((_pulses - 1) % Window)];
            var receiving = sinceLast < Math.Max(.35, 6 * (_interval > 0 ? _interval : SlowestInterval));
            if (_interval <= 0) return new(receiving, false, null, 0);
            var bpm = 60 / (_interval * PulsesPerBeat);
            // The fitted line smooths the jitter of single pulses. It may not run ahead of a stalled sender.
            var pulse = Math.Min((now - _intercept) / _interval, _pulses + .5);
            return new(receiving, _playing && receiving, bpm is >= BeatClock.MinimumBpm and <= BeatClock.MaximumBpm ? bpm : null,
                (pulse + _songOffset) / PulsesPerBeat);
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _count = _outliers = 0;
            _interval = 0;
            _playing = false;
            _stoppedAt = 0;
        }
    }

    // The first pulse after Start or Continue is the announced position itself.
    private void Play(long position)
    {
        _songOffset = position - _pulses;
        _playing = true;
    }

    private void AddPulse(double now)
    {
        if (_count > 0)
        {
            var previous = _times[(int)((_pulses - 1) % Window)];
            if (now - previous > Math.Max(.35, 6 * _interval)) Restart();
            else if (_count >= MinimumPulses && Math.Abs(now - (_intercept + _interval * _pulses)) > Math.Max(.006, _interval * .4))
            {
                // One late pulse is driver jitter. Several in a row are a new tempo.
                if (++_outliers >= 3) Restart(keep: _outliers);
            }
            else _outliers = 0;
        }
        _times[(int)(_pulses % Window)] = now;
        _pulses++;
        // Two seconds average the jitter of any tempo without following a real change too slowly.
        var span = _interval > 0 ? (int)Math.Clamp(2 / _interval, 2 * PulsesPerBeat, Window) : Window;
        _count = Math.Min(_count + 1, span);
        Fit();
    }

    private void Restart(int keep = 0)
    {
        _count = Math.Min(_count, keep);
        _outliers = 0;
    }

    private void Fit()
    {
        // The previous tempo stays valid until the new one is measured. Only its phase follows at once.
        var measurable = _count >= MinimumPulses;
        if (!measurable && _interval <= 0) return;
        var first = _pulses - _count;
        double meanX = (_count - 1) / 2d, meanY = 0;
        for (var i = 0; i < _count; i++) meanY += _times[(int)((first + i) % Window)];
        meanY /= _count;
        if (measurable)
        {
            double covariance = 0, variance = 0;
            for (var i = 0; i < _count; i++)
            {
                covariance += (i - meanX) * (_times[(int)((first + i) % Window)] - meanY);
                variance += (i - meanX) * (i - meanX);
            }
            if (covariance <= 0) return;
            _interval = covariance / variance;
        }
        _intercept = meanY - _interval * (first + meanX);
    }
}
