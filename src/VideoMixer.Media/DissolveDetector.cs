namespace VideoMixer.Media;

internal sealed class DissolveDetector(double sensitivity)
{
    internal const int Width = 32, Height = 18, SampleRate = 8;
    internal const int FrameBytes = Width * Height * 3;
    private const int Baseline = 12;
    private const int StandardHalf = 16;
    private const int LookAhead = StandardHalf + Baseline;
    private const int CenterStep = 2;
    private const int EdgeSamples = 12 * SampleRate;
    private const byte NearBlack = 12;
    private readonly byte[][] _frames = Enumerable.Range(0, 2 * LookAhead + 1).Select(_ => new byte[FrameBytes]).ToArray();
    private readonly byte[] _openingPeaks = new byte[EdgeSamples];
    private readonly byte[] _closingPeaks = new byte[EdgeSamples];
    private readonly List<SceneRange> _transitions = [];
    private int _sampleCount, _nextCenter = CenterStep, _lastHit = -SampleRate - 1;
    private int _firstStandard = -1, _lastStandard, _shortHalf;
    private double _shortStart, _shortEnd;
    internal double LastVisibleSeconds { get; private set; } = -1;

    internal void AddFrame(byte[] frame)
    {
        frame.CopyTo(_frames[_sampleCount % _frames.Length], 0);
        byte peak = 0;
        foreach (var value in frame) peak = Math.Max(peak, value);
        if (_sampleCount < EdgeSamples) _openingPeaks[_sampleCount] = peak;
        _closingPeaks[_sampleCount % EdgeSamples] = peak;
        if (peak >= 18)
            LastVisibleSeconds = _sampleCount / (double)SampleRate;
        _sampleCount++;
        if (_nextCenter + LookAhead < _sampleCount) EvaluateNextCenter();
    }

    internal IReadOnlyList<SceneRange> Finish()
    {
        while (_nextCenter + 4 < _sampleCount) EvaluateNextCenter();
        FinishGroup();
        return _transitions;
    }

    internal double? StableEdge(bool opening)
    {
        var count = Math.Min(_sampleCount, EdgeSamples);
        if (count == 0 || Peak(0) > NearBlack) return null;
        var firstLit = 1;
        while (firstLit < count && Peak(firstLit) <= NearBlack) firstLit++;
        var limit = Math.Min(count, firstLit + 3 * SampleRate);
        byte peak = 0;
        for (var i = firstLit; i < limit; i++) peak = Math.Max(peak, Peak(i));
        if (peak < 48) return null;

        // Follow a gradual rise away from black in either direction. An abrupt cut or
        // a brief flash has no ramp followed by a sustained bright side.
        var intermediate = 0;
        byte previous = 0;
        for (var i = firstLit; i + 2 < limit; i++)
        {
            var value = Peak(i);
            if (value + Math.Max(8, peak * .08) < previous) return null;
            if (value >= .98 * peak)
            {
                if (intermediate < 2 || Peak(i + 1) < .9 * peak || Peak(i + 2) < .9 * peak) return null;
                var stableSample = opening ? i + 1 : _sampleCount - 1 - i;
                return stableSample / (double)SampleRate;
            }
            if (value >= .15 * peak && value <= .85 * peak && value > previous) intermediate++;
            previous = Math.Max(previous, value);
        }
        return null;

        byte Peak(int offset) => opening ? _openingPeaks[offset] : _closingPeaks[(_sampleCount - 1 - offset) % EdgeSamples];
    }

    private void EvaluateNextCenter()
    {
        var center = _nextCenter;
        _nextCenter += CenterStep;
        if (center - _lastHit > SampleRate) FinishGroup();
        if (IsDissolve(center, StandardHalf))
        {
            if (_firstStandard < 0) _firstStandard = center;
            _lastStandard = _lastHit = center;
        }
        for (var half = 4; half <= 8; half += 4)
        {
            if (!IsDissolve(center, half)) continue;
            var seconds = center / (double)SampleRate;
            var trim = .5 + half / (2.0 * SampleRate);
            if (_shortHalf == 0 || half < _shortHalf)
            {
                _shortHalf = half;
                _shortStart = seconds - trim;
                _shortEnd = seconds + trim;
            }
            else if (half == _shortHalf) _shortEnd = seconds + trim;
            _lastHit = center;
            return;
        }
    }

    private bool IsDissolve(int center, int half)
    {
        if (center < half || center + half >= _sampleCount) return false;
        var before = Frame(center - half);
        var after = Frame(center + half);
        var distance = Distance(before, after);
        if (distance < 19 - 10 * sensitivity) return false;
        // A short window must cover most of the change, not just the middle of a longer fade.
        var shortWindow = half < StandardHalf;
        if (shortWindow && center >= StandardHalf && center + StandardHalf < _sampleCount &&
            distance < .8 * Distance(Frame(center - StandardHalf), Frame(center + StandardHalf))) return false;
        var leftMotion = Distance(Frame(Math.Max(0, center - half - Baseline)), before);
        var rightMotion = Distance(after, Frame(Math.Min(_sampleCount - 1, center + half + Baseline)));
        if (shortWindow && leftMotion + rightMotion > .5 * distance) return false;
        if (distance - (1.35 - .4 * sensitivity) * (leftMotion + rightMotion) < 6 - 6 * sensitivity) return false;

        // A working dissolve model has a genuinely mixed center and visibly different endpoints.
        // Reject an exposure ramp by allowing arbitrary gain/offset when comparing endpoint shapes.
        var middle = Frame(center);
        long aSum = 0, bSum = 0, aSquared = 0, bSquared = 0, aTimesB = 0;
        long blendLength = 0, blendAlong = 0, blendEnergy = 0;
        for (var i = 0; i < FrameBytes; i++)
        {
            var a = before[i]; var b = after[i];
            var direction = b - a; var fromStart = middle[i] - a;
            aSum += a; bSum += b; aSquared += a * a; bSquared += b * b; aTimesB += a * b;
            blendLength += direction * direction;
            blendAlong += direction * fromStart;
            blendEnergy += fromStart * fromStart;
        }
        var mix = blendAlong / (double)blendLength;
        if (mix is < .12 or > .88 || blendEnergy - mix * blendAlong > .24 * blendLength) return false;
        var aVariance = aSquared - aSum * aSum / (double)FrameBytes;
        var bVariance = bSquared - bSum * bSum / (double)FrameBytes;
        var covariance = aTimesB - aSum * bSum / (double)FrameBytes;
        return Math.Min(aVariance, bVariance) > 4 * FrameBytes &&
            covariance < .995 * Math.Sqrt(aVariance * bVariance);
    }

    private void FinishGroup()
    {
        if (_lastHit < 0) return;
        // A sustained change in the four-second window takes precedence over shorter
        // observations of the same fade. Short fades need only the shorter window's guard.
        var useStandard = _firstStandard >= 0 && (_shortHalf == 0 || _lastStandard - _firstStandard >= SampleRate * .75);
        var start = useStandard ? _firstStandard / (double)SampleRate - 1.5 : _shortStart;
        var end = useStandard ? _lastStandard / (double)SampleRate + 1.5 : _shortEnd;
        if (_transitions.Count == SceneDetector.MaximumScenes * 4)
            throw new InvalidDataException($"More than {SceneDetector.MaximumScenes} scenes found. Reduce sensitivity or scan hard cuts only.");
        if (_transitions.Count > 0 && start <= _transitions[^1].OutSeconds)
            _transitions[^1] = new(Math.Min(_transitions[^1].InSeconds, Math.Max(0, start)), Math.Max(end, _transitions[^1].OutSeconds));
        else _transitions.Add(new(Math.Max(0, start), end));
        _lastHit = -SampleRate - 1;
        _firstStandard = -1;
        _shortHalf = 0;
    }

    private byte[] Frame(int sample) => _frames[sample % _frames.Length];

    private static double Distance(byte[] a, byte[] b)
    {
        var sum = 0;
        for (var i = 0; i < FrameBytes; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / (double)FrameBytes;
    }
}
