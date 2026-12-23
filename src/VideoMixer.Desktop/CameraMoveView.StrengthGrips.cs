using Avalonia;
using Avalonia.Media;

namespace VideoMixer.Desktop;

internal sealed partial class CameraMoveView
{
    internal readonly record struct StrengthGrip(Point Center, Vector Axis, double Inner, double Travel,
        double Strength, double? Override, double? Angle, Vector Offset = default)
    {
        internal Point At(double strength) => Center + Axis * (Inner + Travel * strength) + Offset;
        internal Point Position => At(Strength);
    }

    private static readonly Pen GripHalo = new(Brushes.Black, 3.5);
    private static readonly Pen BeforePen = new(Ui.Brush("#7EE5ED"), 1.5);
    private static readonly Pen AfterPen = new(Ui.Brush("#FFC47F"), 1.5);
    private (bool Before, StrengthGrip Grip, Point Press, Vector OtherOffset)? _gripDrag;
    internal bool? InspectingBefore => _gripDrag?.Before;
    internal event Action<bool, double?, double?>? GripEdited;

    internal (StrengthGrip Before, StrengthGrip After)? StrengthGrips()
    {
        if (WaypointLeg is not { } returning || Move is not { } move || !move.LegSmoothWaypoints(returning) ||
            move.LegPath(returning).Waypoints is not { } points || (uint)SelectedWaypoint >= points.Points.Length) return null;

        var sections = points.Points.Length + 1d;
        var area = Area;
        var index = SelectedWaypoint + 1;
        var center = PathPoint(move, area, returning, index / sections);
        var edgeRoom = Math.Min(Math.Min(center.X, Bounds.Width - center.X), Math.Min(center.Y, Bounds.Height - center.Y));
        var radius = Math.Clamp(edgeRoom - 15, 2, 82);
        var inner = Math.Min(22, radius * .55);
        var point = points.Points[SelectedWaypoint];
        var strengths = move.WaypointJoin(point, returning);
        var sides = point.SideOverrides(returning);
        var angles = point.GripAngles(returning);
        var before = MakeGrip(returning ? 1 : -1, strengths.Before, sides.Strength(true), angles.Before, sides.Weight(true));
        var after = MakeGrip(returning ? -1 : 1, strengths.After, sides.Strength(false), angles.Ray(false), sides.Weight(false));
        if (angles.Linked) after = after with { Axis = -before.Axis };
        if (_gripDrag is { } drag)
        {
            if (drag.Before && before.Angle is null) before = before with { Axis = drag.Grip.Axis };
            if (!drag.Before && after.Angle is null) after = after with { Axis = drag.Grip.Axis };
            if (angles.Linked)
            {
                if (drag.Before) after = after with { Axis = -before.Axis };
                else before = before with { Axis = -after.Axis };
            }
            return (before with { Offset = drag.Before ? drag.Grip.Offset : drag.OtherOffset },
                after with { Offset = drag.Before ? drag.OtherOffset : drag.Grip.Offset });
        }

        // Keep a very short proportional grip pickable beside the knot. The leader ends at its true length.
        if (sides.Ratio.HasValue)
        {
            before = OffsetShortGrip(before);
            after = OffsetShortGrip(after);
        }
        // Separate coincident targets visually without changing either authored ray.
        Vector separation = after.Position - before.Position;
        if (separation.Length >= 16) return (before, after);
        var normal = new Vector(-before.Axis.Y, before.Axis.X);
        var offset = normal * (normal * separation < 0 ? -8 : 8);
        return (before with { Offset = before.Offset - offset }, after with { Offset = after.Offset + offset });

        StrengthGrip OffsetShortGrip(StrengthGrip grip)
        {
            var minimum = Math.Min(16, edgeRoom - 7);
            var extra = Math.Max(0, minimum - (grip.Inner + grip.Travel * grip.Strength));
            return grip with { Offset = grip.Axis * extra };
        }

        StrengthGrip MakeGrip(int sign, double strength, double? strengthOverride, double? angle, double weight)
        {
            Vector axis;
            if (angle is { } degrees)
            {
                var (sin, cos) = Math.SinCos(degrees * (Math.PI / 180));
                axis = new(cos, sin);
            }
            else
            {
                // The rendered one-sided tangent also respects source aspect, zoom and edge constraints.
                axis = PathPoint(move, area, returning, (index + sign * .0001) / sections) - center;
                if (axis.Length < .00001) axis = PathPoint(move, area, returning, (index + sign) / sections) - center;
                axis = axis.Length > .00001 ? axis / axis.Length : new Vector(sign, 0);
            }
            return new(center, axis, inner * weight, radius - inner, strength, strengthOverride, angle);
        }
    }

    private void DrawStrengthGrips(DrawingContext context)
    {
        if (StrengthGrips() is not { } grips) return;
        Draw(grips.Before, BeforePen, true);
        Draw(grips.After, AfterPen, false);

        void Draw(StrengthGrip grip, Pen pen, bool round)
        {
            var tip = grip.Position;
            var start = grip.Center + grip.Axis * Math.Min(10, grip.Inner);
            var end = tip - grip.Offset;
            context.DrawLine(GripHalo, start, end);
            context.DrawLine(pen, start, end);
            if (grip.Offset != default) context.DrawLine(pen, end, tip);
            if (round) context.DrawEllipse(pen.Brush, HandleOutline, tip, 6, 6);
            else context.DrawRectangle(pen.Brush, HandleOutline, new Rect(tip.X - 5.5, tip.Y - 5.5, 11, 11));
        }
    }

    private bool PickStrengthGrip(Point position)
    {
        if (StrengthGrips() is not { } grips) return false;
        var toBefore = (Vector)(position - grips.Before.Position);
        var toAfter = (Vector)(position - grips.After.Position);
        var before = toBefore.SquaredLength <= toAfter.SquaredLength;
        var distance = before ? toBefore.SquaredLength : toAfter.SquaredLength;
        if (distance > 12 * 12) return false;
        // A nearby waypoint can still be selected by clicking its center.
        var returning = WaypointLeg!.Value;
        var count = Move!.LegPath(returning).Waypoints!.Points.Length;
        for (var i = 0; i < count; i++)
        {
            var knot = PathPoint(Move, Area, returning, (i + 1d) / (count + 1));
            if (((Vector)(position - knot)).SquaredLength < distance) return false;
        }
        _gripDrag = (before, before ? grips.Before : grips.After, position, before ? grips.After.Offset : grips.Before.Offset);
        return true;
    }

    private void DragStrengthGrip(Point position)
    {
        if (_gripDrag is not { } drag || WaypointLeg is not { } leg || Move?.LegSmoothWaypoints(leg) != true) return;
        Vector delta = position - drag.Press;
        if (delta.Length < .05 && !_pointDragged) return;
        _pointDragged = true;
        var grip = drag.Grip;
        var initialLength = grip.Inner + grip.Travel * grip.Strength;
        var ray = grip.Axis * initialLength + delta;
        var length = ray.Length;
        var strength = Math.Abs(length - initialLength) < .01 ? grip.Override :
            Math.Round(Math.Clamp((length - grip.Inner) / grip.Travel, 0, 1), 4);
        var degrees = grip.Angle;
        if (length > 1 && (ray * grip.Axis < 0 || Math.Abs(ray.X * grip.Axis.Y - ray.Y * grip.Axis.X) > .01))
            degrees = (Math.Round(Math.Atan2(ray.Y, ray.X) * (180 / Math.PI), 2) + 360) % 360;
        GripEdited?.Invoke(drag.Before, strength, degrees);
    }
}
