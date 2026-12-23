namespace VideoMixer.Core;

public readonly partial record struct CameraGeometry
{
    // Even a zero-length linked grip needs a small neighborhood in which to meet the shared tangent.
    private const double MinLinkedStrength = .025;

    private (double X, double Y) WaypointTangent(CameraCrop previous, CameraCrop point, CameraCrop next,
        double common, double strength, double distance, CameraGripAngles angles, bool returning, bool atStart)
    {
        var tangent = SideTangent(previous, point, next, common, strength, distance);
        if (!angles.Linked)
        {
            return angles.Ray(atStart == returning) is { } ray
                ? DirectedTangent(point, atStart ? next : previous, ray, tangent, atStart ? 1 : -1) : tangent;
        }

        // Both sections use the same forward tangent and both zoom bounds, including on the return.
        var axis = angles.Ray(returning);
        var speed = double.Hypot(tangent.X * SourceAspect, tangent.Y);
        if (speed <= 1e-10)
        {
            // A folded path has no central direction. Prefer its outgoing chord; a repeated knot can stop.
            speed = Math.Min(ChordLength(previous, point), ChordLength(point, next));
            axis ??= Math.Atan2(next.Y - point.Y, (next.X - point.X) * SourceAspect) * (180 / Math.PI);
        }
        if (axis is not { } degrees) return tangent;
        var (sin, cos) = double.SinCosPi(degrees / 180);
        var dx = cos / SourceAspect;
        var sizeStep = (next.Size - previous.Size) / 2;
        var room = Math.Min(HandleRoom(point, point.Size + sizeStep / 3, dx, sin),
            HandleRoom(point, point.Size - sizeStep / 3, -dx, -sin));
        // Shorten both handles along their axis. At the boundary, project onto its feasible tangent.
        if (room > 0) speed = Math.Min(speed, 3 * room);
        return (BoundedTangent(speed * dx, point.X, point.Size, sizeStep, MaxWidth),
            BoundedTangent(speed * sin, point.Y, point.Size, sizeStep, MaxHeight));
    }

    // At full reach these are the cubic Hermite weights. Shorter support confines the
    // turn to the vicinity of the knot while keeping the same endpoint derivative.
    private static double JoinWeight(double distance, double reach)
    {
        if (distance >= reach) return 0;
        var remaining = 1 - distance / reach;
        return distance * remaining * remaining;
    }

    private static double WaveFade(double distance, int cycles, double strength) =>
        strength > 0 ? Math.Min(1, 2 * cycles * distance / strength) : 1;

    private (double X, double Y) SideTangent(CameraCrop previous, CameraCrop point, CameraCrop next,
        double common, double strength, double distance)
    {
        var side = KnotTangent(previous, point, next, strength);
        if (strength == common || distance >= .25 ||
            Math.Max(common, strength) <= CameraMove.DefaultSmoothingStrength) return side;
        // Keep the shared velocity at the knot, then blend into this side's bounded handle.
        var shared = KnotTangent(previous, point, next, common);
        var u = 4 * distance;
        var blend = u * u * (3 - 2 * u);
        return (shared.X + (side.X - shared.X) * blend, shared.Y + (side.Y - shared.Y) * blend);
    }

    private (double X, double Y) KnotTangent(CameraCrop previous, CameraCrop point, CameraCrop next, double strength)
    {
        // Weight the central tangent by the shorter chord in source pixels. Coincident knots have zero tangent.
        var before = ChordLength(previous, point);
        var after = ChordLength(point, next);
        var weight = before + after > 0 ? Math.Min(before, after) / (before + after) : 0;
        if (strength > CameraMove.DefaultSmoothingStrength && before > 0 && after > 0)
        {
            // Lengthen the shared handle in proportion to the change of direction.
            var dot = (point.X - previous.X) * SourceAspect * (next.X - point.X) * SourceAspect +
                (point.Y - previous.Y) * (next.Y - point.Y);
            var turn = Math.Clamp(1 - (dot / before) / after, 0, 1);
            weight *= 1 + (2 * strength - 1) * turn;
        }
        var sizeStep = (next.Size - previous.Size) / 2;
        return (BoundedTangent((next.X - previous.X) * weight, point.X, point.Size, sizeStep, MaxWidth),
            BoundedTangent((next.Y - previous.Y) * weight, point.Y, point.Size, sizeStep, MaxHeight));
    }

    private double ChordLength(CameraCrop a, CameraCrop b)
    {
        var dx = (b.X - a.X) * SourceAspect;
        var dy = b.Y - a.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private (double X, double Y) DirectedTangent(CameraCrop knot, CameraCrop neighbor, double degrees,
        (double X, double Y) automatic, int sign)
    {
        var (sin, cos) = double.SinCosPi(degrees / 180);
        var dx = cos / SourceAspect;
        // Rotate the existing tangent in source pixels. At a stationary cusp use the adjacent chord.
        var speed = double.Hypot(automatic.X * SourceAspect, automatic.Y);
        var length = (speed > 1e-10 ? speed : ChordLength(knot, neighbor)) / 3;
        // Fit this Bezier handle at its interpolated zoom, shortening along the ray at an edge.
        var size = knot.Size + (neighbor.Size - knot.Size) / 3;
        length = Math.Max(0, Math.Min(length, HandleRoom(knot, size, dx, sin)));
        var handle = Constrain(new(knot.X + length * dx, knot.Y + length * sin, size));
        return (sign * 3 * (handle.X - knot.X), sign * 3 * (handle.Y - knot.Y));
    }

    private double HandleRoom(CameraCrop knot, double size, double dx, double dy)
    {
        return Math.Min(Room(knot.X, dx, MaxWidth * size / 2), Room(knot.Y, dy, MaxHeight * size / 2));

        static double Room(double center, double direction, double half) => direction switch
        {
            > 0 => (1 - half - center) / direction,
            < 0 => (half - center) / direction,
            _ => double.PositiveInfinity
        };
    }

    private static double BoundedTangent(double tangent, double center, double size, double sizeStep, double extent)
    {
        // Both Bezier handles (center ± tangent/3) must fit the crop at their respective zoom levels.
        var before = extent * (size - sizeStep / 3) / 2;
        var after = extent * (size + sizeStep / 3) / 2;
        var min = 3 * Math.Max(after - center, center - (1 - before));
        var max = 3 * Math.Min(1 - after - center, center - before);
        return Math.Min(max, Math.Max(min, tangent));
    }

    private static double BoundedWave(double offset, double center, double halfSize, double strength)
    {
        var room = Math.Max(0, offset < 0 ? center - halfSize : 1 - halfSize - center);
        var distance = Math.Abs(offset);
        var band = room * strength;
        var threshold = room - band;
        if (distance <= threshold) return offset;
        // Meet the original wave with unit slope, then approach the source edge continuously.
        return Math.CopySign(room - band * (band / (distance - threshold + band)), offset);
    }
}
