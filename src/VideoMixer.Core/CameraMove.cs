using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

public enum CameraPath { Straight, Sine }
public enum CameraLoop { Once, Restart, PingPong }
public enum CameraGripLengthMode { Independent, Equal, Proportional }

// Weights relative to the longer grip. Keeping these even at zero scale preserves the captured ratio.
public readonly record struct CameraGripRatio(double Before, double After)
{
    internal bool IsValid => Before is >= 0 and <= 1 && After is >= 0 and <= 1 && (Before == 1 || After == 1);
}

// Before and After are always relative to the direction of travel.
public readonly record struct CameraWaypointSides(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Before,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? After)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Linked { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CameraGripRatio? Ratio { get; init; }
    [JsonIgnore]
    public CameraGripLengthMode Mode => Ratio.HasValue ? CameraGripLengthMode.Proportional :
        Linked ? CameraGripLengthMode.Equal : CameraGripLengthMode.Independent;
    // Linked sides store their common scale in Before. A null scale inherits the point strength.
    internal bool IsValid => Before is null or (>= 0 and <= 1) && After is null or (>= 0 and <= 1) &&
        (!Linked || After is null) && (Ratio is null || Linked && Ratio.Value.IsValid);

    public double Weight(bool before) => (before ? Ratio?.Before : Ratio?.After) ?? 1;
    public double? Strength(bool before) => Linked ? Before * Weight(before) : before ? Before : After;
    public double EffectiveStrength(bool before, double inherited) => Strength(before) ?? inherited * Weight(before);

    public CameraWaypointSides WithMode(CameraGripLengthMode mode, double inherited)
    {
        if (mode == Mode) return this;
        if (mode == CameraGripLengthMode.Proportional)
        {
            var before = EffectiveStrength(true, inherited);
            var after = EffectiveStrength(false, inherited);
            var scale = Math.Max(before, after);
            // If the longer grip already follows the point, keep that inheritance for the pair.
            var fixedScale = (before == scale && Strength(true).HasValue) || (after == scale && Strength(false).HasValue);
            return new(fixedScale ? scale : null, null)
            {
                Linked = true, Ratio = scale > 0 ? new(before / scale, after / scale) : new(1, 1)
            };
        }
        // On unlink, a side scaled below the inherited strength needs its own value to keep its length.
        var first = Weight(true) == 1 ? Strength(true) : EffectiveStrength(true, inherited);
        var second = Weight(false) == 1 ? Strength(false) : EffectiveStrength(false, inherited);
        return mode switch
        {
            CameraGripLengthMode.Independent => new(first, second),
            CameraGripLengthMode.Equal => new(Ratio.HasValue ? first : first ?? second, null) { Linked = true },
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }

    public CameraWaypointSides WithLink(bool linked) => linked == Linked ? this :
        WithMode(linked ? CameraGripLengthMode.Equal : CameraGripLengthMode.Independent, CameraMove.DefaultSmoothingStrength);

    public CameraWaypointSides WithStrength(bool before, double? strength)
    {
        if (Ratio.HasValue && strength is { } value)
        {
            var weight = Weight(before);
            if (weight == 0 || Strength(before) == value) return this;
            return this with { Before = value >= weight ? 1 : value / weight };
        }
        return before || Linked ? this with { Before = strength } : this with { After = strength };
    }
}

// Rays from the knot towards the grips, measured clockwise from the right in square source pixels.
public readonly record struct CameraGripAngles(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Before,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? After)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Linked { get; init; }
    // A linked pair stores only its incoming ray. A null ray keeps the axis automatic.
    internal bool IsValid => Before is null or (>= 0 and < 360) && After is null or (>= 0 and < 360) &&
        (!Linked || After is null);

    private static double? Opposite(double? degrees) => degrees >= 180 ? degrees - 180 : (degrees + 180) % 360;
    public double? Ray(bool before) => before ? Before : Linked ? Opposite(Before) : After;

    public CameraGripAngles WithLink(bool linked)
    {
        if (linked == Linked) return this;
        return linked ? new(Before ?? Opposite(After), null) { Linked = true } : new(Before, Ray(false));
    }

    public CameraGripAngles WithRay(bool before, double? degrees)
    {
        if (Linked) return this with { Before = before ? degrees : Opposite(degrees) };
        return before ? this with { Before = degrees } : this with { After = degrees };
    }
}

public readonly record struct CameraWaypoint(double X, double Y)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SmoothingStrength { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ReturnSmoothingStrength { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CameraWaypointSides OutwardSides { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CameraWaypointSides ReturnSides { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CameraGripAngles OutwardAngles { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CameraGripAngles ReturnAngles { get; init; }

    internal bool IsValid => X is >= 0 and <= 1 && Y is >= 0 and <= 1 &&
        SmoothingStrength is null or (>= 0 and <= 1) && ReturnSmoothingStrength is null or (>= 0 and <= 1) &&
        OutwardSides.IsValid && ReturnSides.IsValid && OutwardAngles.IsValid && ReturnAngles.IsValid;

    public double? StrengthOverride(bool returning) => returning ? ReturnSmoothingStrength : SmoothingStrength;
    public CameraWaypointSides SideOverrides(bool returning) => returning ? ReturnSides : OutwardSides;
    public CameraGripAngles GripAngles(bool returning) => returning ? ReturnAngles : OutwardAngles;
}

// Points are stored from the start crop towards the end crop, also for the return path.
public sealed record CameraWaypoints(ImmutableArray<CameraWaypoint> Points)
{
    public const int Maximum = 16;
    internal bool IsValid => !Points.IsDefaultOrEmpty && Points.Length <= Maximum &&
        Points.All(p => p.IsValid);
    internal bool HasStrengthOverrides => Points.Any(p => p.SmoothingStrength.HasValue || p.ReturnSmoothingStrength.HasValue);
    internal bool HasSideOverrides => Points.Any(p => p.OutwardSides != default || p.ReturnSides != default);
    internal bool HasGripAngles => Points.Any(p => p.OutwardAngles != default || p.ReturnAngles != default);
    internal bool HasLinkedGrips => Points.Any(p => p.OutwardAngles.Linked || p.ReturnAngles.Linked);
    internal bool HasLinkedLengths => Points.Any(p => p.OutwardSides.Linked || p.ReturnSides.Linked);
    internal bool HasProportionalLengths => Points.Any(p => p.OutwardSides.Ratio.HasValue || p.ReturnSides.Ratio.HasValue);

    public bool Equals(CameraWaypoints? other) => other is not null &&
        (Points == other.Points || Points.AsSpan().SequenceEqual(other.Points.AsSpan()));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var point in Points.AsSpan()) hash.Add(point);
        return hash.ToHashCode();
    }
}

public readonly record struct CameraPathSettings(CameraPath Path, double Amplitude, int Cycles,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CameraWaypoints? Waypoints = null)
{
    internal bool IsValid => Enum.IsDefined(Path) && Amplitude is >= -.5 and <= .5 && Cycles is >= 1 and <= 8 &&
        Waypoints is not { IsValid: false };
}

public sealed record CameraRampTimes(double AccelerateSeconds, double BrakeSeconds)
{
    internal bool Fits(double seconds) => AccelerateSeconds >= 0 && BrakeSeconds >= 0 &&
        AccelerateSeconds + BrakeSeconds <= Math.BitIncrement(seconds);
}

// X/Y are source-relative centers. Size is a fraction of the largest crop with the canvas aspect.
public readonly record struct CameraCrop(double X, double Y, double Size)
{
    public const double MinimumSize = .01;
    internal bool IsValid => X is >= 0 and <= 1 && Y is >= 0 and <= 1 && Size is >= MinimumSize and <= 1;
}

public sealed record CameraMove(CameraCrop Start, CameraCrop End, double Seconds = 5, CameraPath Path = CameraPath.Straight,
    double Amplitude = .15, int Cycles = 1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CameraLoop Loop = CameraLoop.Once,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool EaseInOut = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CameraRampTimes? RampTimes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double StartHoldSeconds = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double EndHoldSeconds = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ReturnSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ReturnAccelerateSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ReturnBrakeSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CameraPathSettings? ReturnPath = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CameraWaypoints? Waypoints = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool SmoothWaypoints = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ReturnSmoothWaypoints = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? SmoothingStrength = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ReturnSmoothingStrength = null)
{
    public const int MaxHoldSeconds = 3600;
    public const double DefaultSmoothingStrength = .5;

    internal bool IsValid => Start.IsValid && End.IsValid && Seconds is >= .1 and <= 3600 && LegPath(false).IsValid &&
        (ReturnPath?.IsValid ?? true) && Enum.IsDefined(Loop) && (RampTimes?.Fits(Seconds) ?? true) &&
        SmoothingStrength is null or (>= 0 and <= 1) && ReturnSmoothingStrength is null or (>= 0 and <= 1) &&
        StartHoldSeconds is >= 0 and <= MaxHoldSeconds && EndHoldSeconds is >= 0 and <= MaxHoldSeconds &&
        ReturnSeconds is null or (>= .1 and <= 3600) && ReturnAccelerateSeconds is null or (>= 0 and <= 3600) &&
        ReturnBrakeSeconds is null or (>= 0 and <= 3600) && (!EaseInOut || Loop != CameraLoop.PingPong ||
            (ReturnAccelerateSeconds ?? 0) + (ReturnBrakeSeconds ?? 0) <= Math.BitIncrement(LegDuration(true)));

    public double LegDuration(bool returning) => returning && Loop == CameraLoop.PingPong ? ReturnSeconds ?? Seconds : Seconds;

    public CameraPathSettings LegPath(bool returning) => returning && Loop == CameraLoop.PingPong && ReturnPath is { } path
        ? path : new(Path, Amplitude, Cycles, Waypoints);

    public bool LegSmoothWaypoints(bool returning) => returning && Loop == CameraLoop.PingPong
        ? ReturnSmoothWaypoints ?? SmoothWaypoints : SmoothWaypoints;

    public double LegSmoothingStrength(bool returning)
    {
        if (!LegSmoothWaypoints(returning)) return 0;
        var outward = SmoothingStrength ?? DefaultSmoothingStrength;
        return returning && Loop == CameraLoop.PingPong ? ReturnSmoothingStrength ?? outward : outward;
    }

    public double WaypointSmoothingStrength(CameraWaypoint point, bool returning) => LegSmoothWaypoints(returning)
        ? point.StrengthOverride(returning && Loop == CameraLoop.PingPong) ?? LegSmoothingStrength(returning) : 0;

    public (double Common, double Before, double After) WaypointJoin(CameraWaypoint point, bool returning)
    {
        if (!LegSmoothWaypoints(returning)) return default;
        var common = WaypointSmoothingStrength(point, returning);
        var sides = point.SideOverrides(returning && Loop == CameraLoop.PingPong);
        return (common, sides.EffectiveStrength(true, common), sides.EffectiveStrength(false, common));
    }

    public (double Accelerate, double Brake) LegRamps(bool returning)
    {
        var accelerate = RampTimes?.AccelerateSeconds ?? Seconds / 2;
        var brake = RampTimes?.BrakeSeconds ?? Seconds / 2;
        if (!returning || Loop != CameraLoop.PingPong) return (accelerate, brake);

        var duration = LegDuration(true);
        if (accelerate + brake > duration)
        {
            var scale = duration / (accelerate + brake);
            accelerate *= scale;
            brake *= scale;
        }
        // A specified phase owns its seconds. An inherited phase can use the remaining time.
        return (ReturnAccelerateSeconds ?? Math.Clamp(duration - (ReturnBrakeSeconds ?? 0), 0, accelerate),
            ReturnBrakeSeconds ?? Math.Clamp(duration - (ReturnAccelerateSeconds ?? 0), 0, brake));
    }

    public double PositionAt(double elapsed) => PositionAt(elapsed, out _);

    public double PositionAt(double elapsed, out bool returning) => PositionAt(elapsed, out returning, out _);

    public double PositionAt(double elapsed, out bool returning, out double holdRemaining)
    {
        returning = false;
        holdRemaining = 0;
        elapsed = Math.Max(0, elapsed);
        if (Loop == CameraLoop.Once) return Math.Min(elapsed, Seconds);
        var pingPong = Loop == CameraLoop.PingPong;
        var departure = pingPong ? StartHoldSeconds : 0;
        var arrival = departure + Seconds;
        var returnStart = arrival + (pingPong ? EndHoldSeconds : 0);
        var period = pingPong ? returnStart + LegDuration(true) : Seconds;
        var phase = elapsed < period ? elapsed : elapsed % period;
        // Decimal durations can leave the remainder one floating-point step short of a full period.
        if (elapsed >= period && period - phase <= Math.BitIncrement(elapsed) - elapsed) phase = 0;
        if (phase < departure)
        {
            holdRemaining = departure - phase;
            return 0;
        }
        if (phase < arrival) return phase - departure;
        if (phase <= returnStart)
        {
            holdRemaining = returnStart - phase;
            return Seconds;
        }
        returning = true;
        return period - phase;
    }

    internal double ProgressAtPosition(double seconds, bool returning)
    {
        var duration = LegDuration(returning);
        var t = Math.Clamp(seconds / duration, 0, 1);
        if (!EaseInOut || t is 0 or 1) return t;
        if (RampTimes is null && duration <= Seconds && (!returning || ReturnAccelerateSeconds is null && ReturnBrakeSeconds is null))
            return t * t * (3 - 2 * t);

        var (accelerate, brake) = LegRamps(returning);
        var start = returning ? brake : accelerate;
        var end = returning ? accelerate : brake;
        // Integrate the ramp speed 2u - u². It meets the cruising speed with zero acceleration.
        var distance = duration - (start + end) / 3;
        if (seconds < start) return RampDistance(seconds, start) / distance;
        if (duration - seconds < end) return 1 - RampDistance(duration - seconds, end) / distance;
        return (seconds - start / 3) / distance;
    }

    private static double RampDistance(double seconds, double ramp)
    {
        var u = seconds / ramp;
        return seconds * u * (1 - u / 3);
    }
}

public readonly record struct CameraView(double X, double Y, double Width, double Height);

public readonly partial record struct CameraGeometry(double SourceAspect, double CanvasAspect)
{
    public double MaxWidth => Math.Min(1, CanvasAspect / SourceAspect);
    public double MaxHeight => Math.Min(1, SourceAspect / CanvasAspect);

    public CameraCrop Constrain(CameraCrop crop)
    {
        var size = Math.Clamp(crop.Size, CameraCrop.MinimumSize, 1);
        var halfW = MaxWidth * size / 2;
        var halfH = MaxHeight * size / 2;
        return new(Math.Clamp(crop.X, halfW, 1 - halfW), Math.Clamp(crop.Y, halfH, 1 - halfH), size);
    }

    public CameraView View(CameraCrop crop)
    {
        crop = Constrain(crop);
        var w = MaxWidth * crop.Size;
        var h = MaxHeight * crop.Size;
        return new(crop.X - w / 2, crop.Y - h / 2, w, h);
    }

    public CameraView At(CameraMove move, double seconds) => ViewAtPosition(move, move.PositionAt(seconds, out var returning), returning);

    public CameraView ViewAtPosition(CameraMove move, double seconds, bool returning = false) =>
        ViewAtProgress(move, move.ProgressAtPosition(seconds, returning), returning);

    public CameraView ViewAtProgress(CameraMove move, double t) => ViewAtProgress(move, t, false);

    public CameraView ViewAtProgress(CameraMove move, double t, bool returning)
    {
        returning = returning && move.Loop == CameraLoop.PingPong;
        var a = Constrain(move.Start);
        var b = Constrain(move.End);
        if (t <= 0) return View(a);
        if (t >= 1) return View(b);
        var path = move.LegPath(returning);
        var fromStrength = path.Waypoints is null ? 0 : move.LegSmoothingStrength(returning);
        var toStrength = fromStrength;
        (double X, double Y) bend = default;
        if (path.Waypoints is { } waypoints)
        {
            var sections = waypoints.Points.Length + 1;
            var position = t * sections;
            var section = Math.Min((int)position, sections - 1);
            var start = a;
            var end = b;
            a = Knot(start, end, waypoints, section);
            b = Knot(start, end, waypoints, section + 1);
            t = position - section;
            var fromCommon = fromStrength;
            var toCommon = toStrength;
            CameraGripAngles fromAngles = default, toAngles = default;
            // Section indices increase from the start crop even when the camera travels back.
            if (section > 0)
            {
                var join = move.WaypointJoin(waypoints.Points[section - 1], returning);
                fromStrength = returning ? join.Before : join.After;
                fromCommon = join.Common;
                fromAngles = waypoints.Points[section - 1].GripAngles(returning);
                if (fromAngles.Linked && move.LegSmoothWaypoints(returning)) fromStrength = Math.Max(MinLinkedStrength, fromStrength);
            }
            if (section + 1 < sections)
            {
                var join = move.WaypointJoin(waypoints.Points[section], returning);
                toStrength = returning ? join.After : join.Before;
                toCommon = join.Common;
                toAngles = waypoints.Points[section].GripAngles(returning);
                if (toAngles.Linked && move.LegSmoothWaypoints(returning)) toStrength = Math.Max(MinLinkedStrength, toStrength);
            }
            if (fromStrength > 0 || toStrength > 0)
            {
                var previous = section == 0 ? a : Knot(start, end, waypoints, section - 1);
                var next = section + 2 > sections ? b : Knot(start, end, waypoints, section + 2);
                var chord = (X: b.X - a.X, Y: b.Y - a.Y);
                var from = section == 0 || fromStrength == 0 ? chord :
                    WaypointTangent(previous, a, b, fromCommon, fromStrength, t, fromAngles, returning, true);
                var to = section + 1 == sections || toStrength == 0 ? chord :
                    WaypointTangent(a, b, next, toCommon, toStrength, 1 - t, toAngles, returning, false);
                var fromWeight = JoinWeight(t, Math.Min(1, 2 * fromStrength));
                var toWeight = JoinWeight(1 - t, Math.Min(1, 2 * toStrength));
                bend = (fromWeight * (from.X - chord.X) + toWeight * (chord.X - to.X),
                    fromWeight * (from.Y - chord.Y) + toWeight * (chord.Y - to.Y));
            }
        }
        var x = a.X + (b.X - a.X) * t + bend.X;
        var y = a.Y + (b.Y - a.Y) * t + bend.Y;
        var size = a.Size + (b.Size - a.Size) * t;
        if (path.Path == CameraPath.Sine)
        {
            // Calculate the perpendicular in square source pixels, including on very wide panoramas.
            var dx = (b.X - a.X) * SourceAspect;
            var dy = b.Y - a.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            var wave = path.Amplitude * Math.Min(1, SourceAspect) * Math.Sin(Math.Tau * path.Cycles * t);
            if (fromStrength > 0 || toStrength > 0)
            {
                // Each section has its own normal. Fade its wave slope to zero at the shared knot.
                var fade = Math.Min(WaveFade(t, path.Cycles, fromStrength), WaveFade(1 - t, path.Cycles, toStrength));
                wave *= fade * (2 - fade);
            }
            var waveX = length > 1e-10 ? -wave * dy / (length * SourceAspect) : 0;
            var waveY = length > 1e-10 ? wave * dx / length : wave;
            var strength = fromStrength + (toStrength - fromStrength) * (t * t * (3 - 2 * t));
            x += strength > 0 ? BoundedWave(waveX, x, MaxWidth * size / 2, strength) : waveX;
            y += strength > 0 ? BoundedWave(waveY, y, MaxHeight * size / 2, strength) : waveY;
        }
        return View(new(x, y, size));
    }

    private CameraCrop Knot(CameraCrop start, CameraCrop end, CameraWaypoints waypoints, int index)
    {
        var sections = waypoints.Points.Length + 1;
        if (index == 0) return start;
        if (index == sections) return end;
        var point = waypoints.Points[index - 1];
        return Constrain(new(point.X, point.Y, start.Size + (end.Size - start.Size) * ((double)index / sections)));
    }
}
