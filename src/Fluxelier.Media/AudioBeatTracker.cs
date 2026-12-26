using Fluxelier.Core;

namespace Fluxelier.Media;

/// <summary>
/// Estimates tempo and beat of music from a live signal. The capture thread feeds samples,
/// the control owner reads the result. It finds beats, not the first beat of a bar.
/// </summary>
public sealed class AudioBeatTracker
{
    public const double SlowestBpm = 60, FastestBpm = 200;
    private const int FrameRate = 100, WindowSize = 1024, History = 1024, MinimumHistory = 400, EstimateEvery = 25;
    private const double Lock = .25, Keep = .07, ReleaseSeconds = 6, MinimumAttacks = .05;
    // Preference for the tempo that people would tap. Scale narrows it to the choice of the user.
    private const double NeutralTempo = 120, NeutralSpread = .75;
    private readonly object _sync = new();
    private readonly PowerSpectrum _spectrum = new(WindowSize);
    private readonly int _hop;
    private readonly double _sampleRate;
    private readonly float[] _block = new float[WindowSize];
    private readonly int[] _bandEdges;
    private readonly double[] _previous, _current;
    private readonly double[] _onsets = new double[History], _kicks = new double[History];
    private readonly double[] _novelty = new double[History], _kickNovelty = new double[History], _correlation = new double[3 * History / 4];
    private int _filled, _pending;
    private long _frames;
    private double _origin = double.NaN, _lastAudio = double.NegativeInfinity;
    private double _center = NeutralTempo, _spread = NeutralSpread;
    // Result: beat(t) = _beat + (t - _beatTime) * _bpm / 60
    private double _bpm, _beat, _beatTime, _confidence, _confidentUntil;
    private double _candidate;
    private int _candidateVotes, _phaseVotes;
    private bool _locked, _phaseChosen;

    public AudioBeatTracker(int sampleRate = 48000)
    {
        if (sampleRate is < 16000 or > 192000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        _sampleRate = sampleRate;
        _hop = sampleRate / FrameRate;
        double[] edges = [30, 60, 100, 150, 220, 320, 450, 640, 900, 1270, 1800, 2540, 3600, 5100, 7200, 10000, 14000];
        var hertz = sampleRate / (double)WindowSize;
        _bandEdges = edges.Select(edge => Math.Min(WindowSize / 2, Math.Max(1, (int)Math.Round(edge / hertz)))).ToArray();
        _previous = new double[edges.Length - 1];
        _current = new double[edges.Length - 1];
    }

    /// <summary>Share of the signal that repeats with the beat, from 0 to 1.</summary>
    public double Confidence { get { lock (_sync) return _confidence; } }

    /// <summary>Adds mono samples. The time names the end of the block in seconds of any steady clock.</summary>
    public void Process(ReadOnlySpan<float> samples, double endTime)
    {
        lock (_sync)
        {
            _lastAudio = endTime;
            Align(endTime - samples.Length / _sampleRate);
            while (!samples.IsEmpty)
            {
                var count = Math.Min(samples.Length, _hop - _pending);
                samples[..count].CopyTo(_block.AsSpan(WindowSize - _hop + _pending));
                samples = samples[count..];
                _pending += count;
                if (_pending < _hop) return;
                _pending = 0;
                AddFrame();
                _block.AsSpan(_hop).CopyTo(_block);
            }
        }
    }

    /// <summary>The time uses the same clock as <see cref="Process"/>.</summary>
    public ExternalClockReading Read(double time)
    {
        lock (_sync)
        {
            var receiving = _locked && time - _lastAudio < .5;
            return new(receiving, false, _locked ? _bpm : null, _beat + (time - _beatTime) * _bpm / 60, BeatKnown: true);
        }
    }

    /// <summary>Doubles or halves the tempo and prefers the new range from now on.</summary>
    public void Scale(double factor)
    {
        if (factor is not (.5 or 2)) throw new ArgumentOutOfRangeException(nameof(factor));
        lock (_sync)
        {
            if (!_locked || _bpm * factor is < SlowestBpm or > FastestBpm) return;
            _beat *= factor;
            _bpm *= factor;
            _center = _bpm;
            _spread = .3;
            _candidateVotes = 0;
        }
    }

    /// <summary>The user hears a beat at this time. The detected beat moves there and no longer jumps to an off-beat by itself.</summary>
    public void PlaceBeat(double time)
    {
        lock (_sync)
        {
            if (!_locked) return;
            Advance(time);
            _beat = Math.Round(_beat);
            _phaseVotes = 0;
            _phaseChosen = true;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _filled = _pending = _candidateVotes = _phaseVotes = 0;
            _frames = 0;
            _locked = false;
            _confidence = 0;
            _origin = double.NaN;
            _lastAudio = double.NegativeInfinity;
            (_center, _spread) = (NeutralTempo, NeutralSpread);
            Array.Clear(_block);
            Array.Clear(_previous);
        }
    }

    // Packets arrive with jitter. The frame clock follows their average and only jumps after a gap.
    private void Align(double startTime)
    {
        var measured = startTime - (_frames * _hop + _pending) / _sampleRate;
        if (double.IsNaN(_origin) || Math.Abs(measured - _origin) > .1)
        {
            if (!double.IsNaN(_origin)) _filled = 0;
            _origin = measured;
        }
        else _origin += (measured - _origin) * .02;
    }

    // An attack reaches its strongest rise when it passes the middle of the window.
    private double FrameTime(double frame) => _origin + (frame + 1) * _hop / _sampleRate - WindowSize / 2 / _sampleRate;

    private void AddFrame()
    {
        _spectrum.Transform(_block);
        double onset = 0, kick = 0;
        for (var band = 0; band < _current.Length; band++)
        {
            double power = 0;
            for (var bin = _bandEdges[band]; bin < Math.Max(_bandEdges[band] + 1, _bandEdges[band + 1]); bin++) power += _spectrum[bin];
            // The logarithm compares relative changes, so quiet and loud music behave alike above the noise floor.
            _current[band] = Math.Log(1 + 200 * Math.Sqrt(power) / WindowSize * 4);
            var rise = Math.Max(0, _current[band] - _previous[band]);
            onset += rise;
            if (band < 3) kick += rise;
            _previous[band] = _current[band];
        }
        var slot = (int)(_frames % History);
        _onsets[slot] = onset;
        _kicks[slot] = kick;
        _frames++;
        _filled = Math.Min(_filled + 1, History);
        if (_filled >= MinimumHistory && _frames % EstimateEvery == 0) Estimate();
    }

    private void Estimate()
    {
        var count = _filled;
        Whiten(_onsets, _novelty, count);
        Whiten(_kicks, _kickNovelty, count);
        if (Attacks(count) < MinimumAttacks) Array.Clear(_correlation);
        else Correlate(count);
        var now = FrameTime(_frames - 1);
        double best = 0, bestScore = double.NegativeInfinity;
        for (var bpm = SlowestBpm; bpm <= FastestBpm; bpm *= 1.003)
        {
            var distance = Math.Log2(bpm / _center) / _spread;
            var score = Comb(bpm) * Math.Exp(-.5 * distance * distance);
            if (score > bestScore) (best, bestScore) = (bpm, score);
        }
        var strength = Comb(best);
        if (!_locked)
        {
            _confidence = Math.Clamp(strength, 0, 1);
            // Four matching estimates in a row avoid a start on speech or a single noise.
            if (strength < Lock) { _candidateVotes = 0; return; }
            if (_candidateVotes > 0 && Math.Abs(best / _candidate - 1) < .03) _candidateVotes++;
            else _candidateVotes = 1;
            _candidate = best;
            if (_candidateVotes < 4) return;
            Start(Refine(best, count), now, count);
            return;
        }

        var kept = Comb(_bpm);
        _confidence = Math.Clamp(kept, 0, 1);
        if (kept > Keep) _confidentUntil = now + ReleaseSeconds;
        else if (now > _confidentUntil) { _locked = false; _candidateVotes = 0; return; }
        var keptDistance = Math.Log2(_bpm / _center) / _spread;
        if (Math.Abs(best / _bpm - 1) > .03 && strength > Lock && bestScore > 1.25 * kept * Math.Exp(-.5 * keptDistance * keptDistance))
        {
            if (_candidateVotes > 0 && Math.Abs(best / _candidate - 1) < .03) _candidateVotes++;
            else _candidateVotes = 1;
            _candidate = best;
            // Another tempo has to win for two seconds. A short fill does not count as a new song.
            if (_candidateVotes >= 8) Start(Refine(best, count), now, count);
            return;
        }
        _candidateVotes = 0;
        if (kept <= Keep) return;
        var refined = Refine(_bpm, count);
        Advance(now);
        if (Math.Abs(refined / _bpm - 1) < .03) _bpm += (refined - _bpm) * .15;
        FollowPhase(now, count);
    }

    private void Start(double bpm, double now, int count)
    {
        _bpm = bpm;
        _locked = true;
        _phaseChosen = false;
        _candidateVotes = _phaseVotes = 0;
        _confidentUntil = now + ReleaseSeconds;
        _beatTime = now;
        _beat = 0;
        _beat = -BestPhase(now, count, 0, 1).Phase;
    }

    private void Advance(double now)
    {
        _beat += (now - _beatTime) * _bpm / 60;
        _beatTime = now;
    }

    private void FollowPhase(double now, int count)
    {
        // Offsets are fractions of one beat relative to the current prediction.
        var near = BestPhase(now, count, 0, .12);
        var any = BestPhase(now, count, 0, .5);
        if (!_phaseChosen && Math.Abs(any.Phase) > .12 && any.Score > near.Score * 1.35)
        {
            // Off-beats can be louder for a moment. The beat only moves when they stay louder.
            if (++_phaseVotes >= 10) { _beat -= any.Phase; _phaseVotes = 0; }
            return;
        }
        _phaseVotes = 0;
        _beat -= near.Phase * .25;
    }

    /// <summary>Finds where the attacks lie relative to the predicted beats. A positive phase means that they come later.</summary>
    private (double Phase, double Score) BestPhase(double now, int count, double center, double range)
    {
        var period = 60 / _bpm * _sampleRate / _hop;
        var beatNow = _beat + (now - _beatTime) * _bpm / 60;
        // Position of the latest predicted beat, counted in frames before the newest frame.
        var last = (beatNow - Math.Floor(beatNow)) * period;
        var steps = Math.Max(4, (int)Math.Ceiling(range * period * 2));
        double best = 0, bestScore = double.NegativeInfinity;
        for (var step = -steps; step <= steps; step++)
        {
            var phase = center + range * step / steps;
            double score = 0, weight = 1;
            for (var age = last - phase * period; age < count - 2; age += period, weight *= .93)
            {
                if (age < 1) continue;
                score += weight * (Sample(_novelty, count - 1 - age) + Sample(_kickNovelty, count - 1 - age));
            }
            if (score > bestScore) (best, bestScore) = (phase, score);
        }
        return (best, bestScore);
    }

    /// <summary>The strongest frequency close to the estimate over the whole history. Harmonics sharpen the peak.</summary>
    private double Refine(double bpm, int count)
    {
        double Power(double candidate)
        {
            double total = 0;
            for (var harmonic = 1; harmonic <= 4; harmonic++)
            {
                var (sine, cosine) = Math.SinCos(-2 * Math.PI * harmonic * candidate / 60 * _hop / _sampleRate);
                double real = 0, imaginary = 0, rotationReal = 1, rotationImaginary = 0;
                for (var index = 0; index < count; index++)
                {
                    var value = _novelty[index] + _kickNovelty[index];
                    real += value * rotationReal;
                    imaginary += value * rotationImaginary;
                    (rotationReal, rotationImaginary) = (rotationReal * cosine - rotationImaginary * sine, rotationReal * sine + rotationImaginary * cosine);
                }
                total += Math.Sqrt(real * real + imaginary * imaginary);
            }
            return total;
        }
        var width = bpm * .02;
        for (var round = 0; round < 3; round++, width /= 4)
        {
            double best = bpm, bestPower = 0;
            for (var step = -5; step <= 5; step++)
            {
                var candidate = bpm + width * step / 5;
                var power = Power(candidate);
                if (power > bestPower) (best, bestPower) = (candidate, power);
            }
            bpm = best;
        }
        return Math.Clamp(bpm, SlowestBpm, FastestBpm);
    }

    /// <summary>
    /// Repetition at one to four beats, minus the repetition between them. Without the second part, one and a half
    /// or three quarters of the tempo would score as well, because syncopated music repeats there too.
    /// </summary>
    private double Comb(double bpm)
    {
        var period = 60 / bpm * _sampleRate / _hop;
        double At(double beats) => Sample(_correlation, beats * period);
        // Two bars tell a broken beat from a chance match. At slow tempos the history is too short for them.
        var two = 8 * period < Math.Min(_correlation.Length, .75 * _filled) - 1 ? At(8) : At(4);
        var on = .35 * At(1) + .2 * At(2) + .25 * At(4) + .2 * two;
        double Between(double part) => (At(1 - part) + At(1 + part) + At(2 - part) + At(2 + part)) / 4;
        return on - Math.Max(0, Math.Max(.3 * Between(.5), .5 * Between(1 / 3d)));
    }

    // A steady tone has attacks as well, but only from rounding. Without a floor they would count as a rhythm.
    private double Attacks(int count)
    {
        double sum = 0;
        for (var index = 1; index <= count; index++) sum += _onsets[(int)((_frames - index) % History)];
        return sum / count;
    }

    private void Correlate(int count)
    {
        double energy = 1e-9;
        for (var index = 0; index < count; index++) energy += _novelty[index] * _novelty[index];
        energy /= count;
        for (var lag = 0; lag < _correlation.Length; lag++)
        {
            double sum = 0;
            for (var index = lag; index < count; index++) sum += _novelty[index] * _novelty[index - lag];
            _correlation[lag] = count - lag < History / 4 ? 0 : sum / (count - lag) / energy;
        }
    }

    /// <summary>Copies the history in time order, removes the slow average and smooths over three frames.</summary>
    private void Whiten(double[] source, double[] target, int count)
    {
        const int radius = 40;
        var first = _frames - count;
        double At(int index) => source[(int)((first + Math.Clamp(index, 0, count - 1)) % History)];
        double sum = 0;
        for (var index = -radius; index <= radius; index++) sum += At(index);
        double mean = 0;
        for (var index = 0; index < count; index++)
        {
            var smooth = (At(index - 1) + 2 * At(index) + At(index + 1)) / 4;
            target[index] = Math.Max(0, smooth - sum / (2 * radius + 1));
            mean += target[index];
            sum += At(index + radius + 1) - At(index - radius);
        }
        mean /= count;
        for (var index = 0; index < count; index++) target[index] -= mean;
    }

    private static double Sample(double[] values, double position)
    {
        var index = (int)position;
        if (index < 0 || index + 1 >= values.Length) return 0;
        var fraction = position - index;
        return values[index] * (1 - fraction) + values[index + 1] * fraction;
    }
}
