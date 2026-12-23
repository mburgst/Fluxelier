using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public class CameraMoveTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ProportionalEditsKeepTheCapturedRatioThroughClampingZeroAndUnlinking(bool shorterBefore)
    {
        var sides = shorterBefore ? new CameraWaypointSides(.2, .6) : new CameraWaypointSides(.6, .2);
        sides = sides.WithMode(CameraGripLengthMode.Proportional, .8);
        var ratio = sides.Ratio;
        sides = sides.WithStrength(shorterBefore, .3);
        Assert.Equal(.9, sides.Strength(!shorterBefore)!.Value, 12);
        sides = sides.WithStrength(shorterBefore, .8);
        Assert.Equal(1d, sides.Strength(!shorterBefore));
        Assert.Equal(1d / 3, sides.Strength(shorterBefore)!.Value, 12);
        sides = sides.WithStrength(!shorterBefore, 0);
        Assert.Equal(0d, sides.Strength(shorterBefore));
        sides = sides.WithStrength(!shorterBefore, .75);
        Assert.Equal(.25, sides.Strength(shorterBefore)!.Value, 12);
        Assert.Equal(ratio, sides.Ratio);
        var inherited = sides.WithStrength(shorterBefore, null);
        Assert.Equal(.3, inherited.EffectiveStrength(shorterBefore, .9), 12);
        var independent = inherited.WithMode(CameraGripLengthMode.Independent, .9);
        Assert.Null(independent.Strength(!shorterBefore));
        Assert.Equal(.3, independent.Strength(shorterBefore)!.Value, 12);
    }

    [Fact]
    public void ProportionsCaptureInheritedAndZeroLengthSides()
    {
        var mixed = new CameraWaypointSides(null, .8).WithMode(CameraGripLengthMode.Proportional, .2);
        Assert.Equal(new CameraGripRatio(.25, 1), mixed.Ratio);
        Assert.Equal(.1, mixed.WithStrength(false, .4).Strength(true));
        var inheritedScale = new CameraWaypointSides(.2, null).WithMode(CameraGripLengthMode.Proportional, .8);
        Assert.Null(inheritedScale.Strength(false));
        Assert.Equal(.1, inheritedScale.EffectiveStrength(true, .4));
        var zero = new CameraWaypointSides(.8, 0).WithMode(CameraGripLengthMode.Proportional, .35);
        Assert.Equal(zero, zero.WithStrength(false, 1));
        Assert.Equal(0d, zero.WithStrength(true, .5).Strength(false));
        var empty = default(CameraWaypointSides).WithMode(CameraGripLengthMode.Proportional, 0);
        Assert.Equal(new CameraGripRatio(1, 1), empty.Ratio);
        Assert.Null(empty.Strength(true));
        Assert.Equal(.75, empty.WithStrength(false, .75).Strength(true));
    }

    [Fact]
    public void EitherLengthCanSetOrClearTheSharedStrength()
    {
        Assert.Equal(0d, new CameraWaypointSides(0, .8).WithLink(true).Strength(false));
        var sides = new CameraWaypointSides(null, .8).WithLink(true);
        Assert.Equal(.8, sides.Strength(true));
        sides = sides.WithStrength(false, 0);
        Assert.Equal(0d, sides.Strength(true));
        sides = sides.WithStrength(true, 1);
        Assert.Equal(1d, sides.Strength(false));
        Assert.Equal(new CameraWaypointSides(1, 1), sides.WithLink(false));
        var inherited = sides.WithStrength(false, null);
        Assert.True(inherited.Linked);
        Assert.Null(inherited.Strength(true));
        Assert.Null(inherited.Strength(false));
    }

    [Theory]
    [InlineData(CameraPath.Straight, false, false)]
    [InlineData(CameraPath.Straight, true, true)]
    [InlineData(CameraPath.Sine, false, true)]
    [InlineData(CameraPath.Sine, true, false)]
    public void SharedGripLengthShapesBothSidesOfOnlyTheSelectedLeg(CameraPath path, bool returning, bool linkedAngles)
    {
        var geometry = new CameraGeometry(1.7, 1);
        var angles = new CameraGripAngles(130, 25).WithLink(linkedAngles);
        var point = new CameraWaypoint(.52, .68) { OutwardAngles = angles, ReturnAngles = angles };
        var move = new CameraMove(new(.2,.3,.2), new(.8,.3,.25), 3, path, .06, 1, CameraLoop.PingPong,
            Waypoints: new([point]), SmoothWaypoints: true, SmoothingStrength: .35, ReturnSmoothingStrength: .6);
        CameraMove WithLengths(CameraWaypointSides sides) => move with { Waypoints = new([returning
            ? point with { ReturnSides = sides } : point with { OutwardSides = sides }]) };

        var inherited = default(CameraWaypointSides).WithLink(true);
        var shorter = WithLengths(inherited.WithStrength(true, .15));
        var longer = WithLengths(inherited.WithStrength(false, .85));
        var proportional = new CameraWaypointSides(.2, .8).WithMode(CameraGripLengthMode.Proportional, .35);
        var resized = WithLengths(proportional.WithStrength(true, .125));
        foreach (var t in new[] { .37, .63 })
        {
            Assert.Equal(geometry.ViewAtProgress(move, t, returning), geometry.ViewAtProgress(WithLengths(inherited), t, returning));
            Assert.Equal(geometry.ViewAtProgress(move, t, !returning), geometry.ViewAtProgress(longer, t, !returning));
            Assert.Equal(geometry.ViewAtProgress(WithLengths(new(.85, .85)), t, returning), geometry.ViewAtProgress(longer, t, returning));
            Assert.NotEqual(geometry.ViewAtProgress(shorter, t, returning), geometry.ViewAtProgress(longer, t, returning));
            Assert.Equal(geometry.ViewAtProgress(WithLengths(new(.125, .5)), t, returning), geometry.ViewAtProgress(resized, t, returning));
            Assert.Equal(geometry.ViewAtProgress(move, t, !returning), geometry.ViewAtProgress(resized, t, !returning));
        }
    }

    [Fact]
    public void LinkingAlignsToTheApproachOrUsesTheOnlyExplicitRay()
    {
        var linked = new CameraGripAngles(30, 95).WithLink(true);
        Assert.Equal(30, linked.Ray(true));
        Assert.Equal(210, linked.Ray(false));
        linked = linked.WithRay(false, 160);
        Assert.Equal(340, linked.Before);
        Assert.Equal(new CameraGripAngles(340, 160), linked.WithLink(false));
        Assert.Equal(0, new CameraGripAngles(null, 180).WithLink(true).Before);
        Assert.InRange(new CameraGripAngles(null, Math.BitDecrement(180d)).WithLink(true).Before!.Value, 0, Math.BitDecrement(360d));
        var automatic = linked.WithRay(false, null);
        Assert.True(automatic.Linked);
        Assert.Null(automatic.Ray(true));
        Assert.Null(automatic.Ray(false));
    }

    [Theory]
    [InlineData(CameraPath.Straight, false)]
    [InlineData(CameraPath.Sine, false)]
    [InlineData(CameraPath.Straight, true)]
    [InlineData(CameraPath.Sine, true)]
    public void LinkedRaysMeetWithOneVelocityIncludingAtZeroStrength(CameraPath path, bool returning)
    {
        var geometry = new CameraGeometry(2.4, 1.5);
        var axes = new CameraGripAngles(35, null).WithLink(true);
        var sides = new CameraWaypointSides(0, .9);
        var point = returning ? new CameraWaypoint(.54, .62) { ReturnAngles = axes, ReturnSides = sides }
            : new CameraWaypoint(.54, .62) { OutwardAngles = axes, OutwardSides = sides };
        var move = new CameraMove(new(.2,.3,.16), new(.8,.35,.32), 4, path, .06, 2, CameraLoop.PingPong,
            Waypoints: new([point]), SmoothWaypoints: true);
        var independent = move with { Waypoints = new([point with { OutwardAngles = default, ReturnAngles = default }]) };
        Assert.Equal(geometry.ViewAtProgress(move, .39, !returning), geometry.ViewAtProgress(independent, .39, !returning));
        Assert.Equal(geometry.ViewAtProgress(independent with { SmoothWaypoints = false }, .39, returning),
            geometry.ViewAtProgress(move with { SmoothWaypoints = false }, .39, returning));
        const double h = 1e-8;
        var knot = geometry.ViewAtProgress(move, .5, returning);
        var left = geometry.ViewAtProgress(move, .5 - h, returning);
        var right = geometry.ViewAtProgress(move, .5 + h, returning);
        var vx = ((knot.X - left.X) + (knot.Width - left.Width) / 2) * geometry.SourceAspect / h;
        var vy = ((knot.Y - left.Y) + (knot.Height - left.Height) / 2) / h;
        Assert.InRange(Math.Abs(vx - ((right.X - knot.X) + (right.Width - knot.Width) / 2) * geometry.SourceAspect / h), 0, .001);
        Assert.InRange(Math.Abs(vy - ((right.Y - knot.Y) + (right.Height - knot.Height) / 2) / h), 0, .001);
        var (sin, cos) = double.SinCosPi((returning ? 35d : 215d) / 180);
        Assert.True(vx * cos + vy * sin > .1);
        Assert.InRange(Math.Abs(vy * cos - vx * sin), 0, .001);
    }

    [Theory]
    [InlineData(0.905)]
    [InlineData(0.095)]
    public void LinkedGripsShortenTogetherNearAnEdgeAndRetainTheDiagonalAngle(double x)
    {
        var geometry = new CameraGeometry(1, 1);
        var point = new CameraWaypoint(x, .55) { OutwardAngles = new CameraGripAngles(45, null).WithLink(true) };
        var move = new CameraMove(new(.2,.3,.18), new(.8,.7,.18), Waypoints: new([point]), SmoothWaypoints: true);
        const double h = 1e-8;
        var knot = geometry.ViewAtProgress(move, .5);
        var left = geometry.ViewAtProgress(move, .5 - h);
        var right = geometry.ViewAtProgress(move, .5 + h);
        Assert.True(left.X > knot.X && right.X < knot.X);
        Assert.InRange((left.Y - knot.Y) / (left.X - knot.X), .999, 1.001);
        Assert.InRange((right.Y - knot.Y) / (right.X - knot.X), .999, 1.001);
    }

    [Theory]
    [InlineData(0, .6, 40)]
    [InlineData(1, .5, 270)]
    [InlineData(.3, 1, 150)]
    public void LinkedHandlesShareTheZoomConstraintAtSourceEdges(double x, double y, double degrees)
    {
        var geometry = new CameraGeometry(1.7, 1.3);
        var point = new CameraWaypoint(x, y) { OutwardAngles = new CameraGripAngles(degrees, null).WithLink(true),
            OutwardSides = new(.12, 1) };
        var move = new CameraMove(new(.2,.3,.1), new(.8,.7,.5), Path: CameraPath.Sine, Waypoints: new([point]), SmoothWaypoints: true);
        const double h = .00000002;
        var knot = geometry.ViewAtProgress(move, .5);
        var left = geometry.ViewAtProgress(move, .5 - h);
        var right = geometry.ViewAtProgress(move, .5 + h);
        Assert.InRange(Math.Abs((knot.X - left.X) / h - (right.X - knot.X) / h), 0, .001);
        Assert.InRange(Math.Abs((knot.Y - left.Y) / h - (right.Y - knot.Y) / h), 0, .001);
        for (int i = 0; i <= 100; i++)
        {
            var crop = geometry.ViewAtProgress(move, i / 100d);
            Assert.InRange(crop.X, -1e-12, 1 - crop.Width + 1e-12);
            Assert.InRange(crop.Y, -1e-12, 1 - crop.Height + 1e-12);
        }
    }

    [Theory]
    [InlineData(1, .5, 90)]
    [InlineData(.5, 1, 180)]
    public void ACardinalGripRunsAlongTheSourceBoundary(double x, double y, double degrees)
    {
        var geometry = new CameraGeometry(1, 1);
        var point = new CameraWaypoint(x, y) { OutwardAngles = new(degrees, null) };
        var move = new CameraMove(new(.3,.3,.2), new(.7,.7,.2), Waypoints: new([point]), SmoothWaypoints: true);
        var knot = geometry.ViewAtProgress(move, .5);
        var approach = geometry.ViewAtProgress(move, .5 - 1e-6);
        var (sin, cos) = double.SinCosPi(degrees / 180);
        var alongEdge = (approach.X - knot.X) * cos + (approach.Y - knot.Y) * sin;
        Assert.True(alongEdge > 1e-7);
        Assert.True(Math.Abs((approach.X - knot.X) * sin - (approach.Y - knot.Y) * cos) < 1e-9);
    }

    [Theory]
    [InlineData(CameraPath.Straight, false)]
    [InlineData(CameraPath.Straight, true)]
    [InlineData(CameraPath.Sine, false)]
    [InlineData(CameraPath.Sine, true)]
    public void DirectedGripsSetIndependentOneSidedTangentsInSourcePixels(CameraPath path, bool returning)
    {
        var geometry = new CameraGeometry(2.4, 1.5);
        var point = new CameraWaypoint(.5, .52);
        var move = new CameraMove(new(.2,.3,.16), new(.8,.35,.32), 4, path, .06, 2, CameraLoop.PingPong,
            Waypoints: new([point]), SmoothWaypoints: true);
        CameraMove WithAngles(double? before, double? after) => move with { Waypoints = new([returning
            ? point with { ReturnAngles = new(before, after) } : point with { OutwardAngles = new(before, after) }]) };

        var shaped = WithAngles(0, 237);
        var knot = geometry.ViewAtProgress(shaped, .5, returning);
        foreach (var before in new[] { true, false })
        {
            var sign = before == returning ? 1 : -1;
            var near = geometry.ViewAtProgress(shaped, .5 + sign * .0000001, returning);
            var dx = (near.X + near.Width / 2 - knot.X - knot.Width / 2) * geometry.SourceAspect;
            var dy = near.Y + near.Height / 2 - knot.Y - knot.Height / 2;
            var (sin, cos) = Math.SinCos((before ? 0 : 237) * (Math.PI / 180));
            var length = Math.Sqrt(dx * dx + dy * dy);
            var automatic = geometry.ViewAtProgress(move, .5 + sign * .0000001, returning);
            var autoLength = double.Hypot((automatic.X + automatic.Width / 2 - knot.X - knot.Width / 2) * geometry.SourceAspect,
                automatic.Y + automatic.Height / 2 - knot.Y - knot.Height / 2);
            Assert.InRange(length / autoLength, .9999, 1.0001);
            Assert.InRange(Math.Abs(dx / length - cos), 0, .0001);
            Assert.InRange(Math.Abs(dy / length - sin), 0, .0001);

            var t = .5 + sign * .12;
            Assert.Equal(geometry.ViewAtProgress(shaped, t, returning),
                geometry.ViewAtProgress(before ? WithAngles(0, null) : WithAngles(null, 237), t, returning));
            Assert.Equal(geometry.ViewAtProgress(move, t, !returning), geometry.ViewAtProgress(shaped, t, !returning));
            Assert.Equal(geometry.ViewAtProgress(move with { SmoothWaypoints = false }, t, returning),
                geometry.ViewAtProgress(shaped with { SmoothWaypoints = false }, t, returning));
        }
        Assert.Equal(geometry.ViewAtProgress(move, .5, returning), knot);
        var edgePoint = new CameraWaypoint(0, 1) { OutwardAngles = new(135, 135) };
        var edge = move with { Waypoints = new([edgePoint, edgePoint]) };
        for (var i = 0; i <= 100; i++)
        {
            var view = geometry.ViewAtProgress(edge, i / 100d);
            Assert.InRange(view.X, -1e-12, 1 - view.Width + 1e-12);
            Assert.InRange(view.Y, -1e-12, 1 - view.Height + 1e-12);
        }
    }

    [Theory]
    [InlineData(CameraPath.Straight, false)]
    [InlineData(CameraPath.Straight, true)]
    [InlineData(CameraPath.Sine, false)]
    [InlineData(CameraPath.Sine, true)]
    public void ApproachAndDepartureFollowTravelDirectionAndMeetAtTheWaypoint(CameraPath path, bool returning)
    {
        var geometry = new CameraGeometry(1.7, 1);
        var point = new CameraWaypoint(.52, .75);
        var move = new CameraMove(new(.2,.25,.15), new(.8,.35,.3), 2, path, .08, 1,
            CameraLoop.PingPong, ReturnSeconds: 1.5, Waypoints: new([point]), SmoothWaypoints: true);
        CameraMove WithSides(double? before, double? after) => move with { Waypoints = new([returning
            ? point with { ReturnSides = new(before, after) } : point with { OutwardSides = new(before, after) }]) };

        var approachOnly = WithSides(.15, null);
        var departureOnly = WithSides(null, .95);
        var both = WithSides(.15, .95);
        foreach (var t in new[] { .2, .35, .43, .49, .51, .57, .65, .8 })
        {
            bool approaching = returning ? t > .5 : t < .5;
            var baseline = geometry.ViewAtProgress(move, t, returning);
            Assert.Equal(baseline, geometry.ViewAtProgress(approaching ? departureOnly : approachOnly, t, returning));
            var expected = geometry.ViewAtProgress(approaching ? approachOnly : departureOnly, t, returning);
            Assert.NotEqual(baseline, expected);
            Assert.Equal(expected, geometry.ViewAtProgress(both, t, returning));
            Assert.Equal(geometry.ViewAtProgress(move, t, !returning), geometry.ViewAtProgress(both, t, !returning));
            Assert.Equal(baseline, geometry.ViewAtProgress(WithSides(.5, .5), t, returning));
        }
        const double h = .00000002;
        var knot = geometry.ViewAtProgress(both, .5, returning);
        var left = geometry.ViewAtProgress(both, .5 - h, returning);
        var right = geometry.ViewAtProgress(both, .5 + h, returning);
        Assert.Equal(point.X, knot.X + knot.Width / 2, 12);
        Assert.Equal(point.Y, knot.Y + knot.Height / 2, 12);
        Assert.InRange(Math.Abs((knot.X - left.X) / h - (right.X - knot.X) / h), 0, .001);
        Assert.InRange(Math.Abs((knot.Y - left.Y) / h - (right.Y - knot.Y) / h), 0, .001);
    }

    [Theory]
    [InlineData(CameraPath.Straight)]
    [InlineData(CameraPath.Sine)]
    public void PointStrengthEditsOnlyItsTwoAdjacentSectionsAndTheChosenLeg(CameraPath path)
    {
        var geometry = new CameraGeometry(1.7, 1);
        var points = new CameraWaypoints([new(.3, .65), new(.54, .24), new(.73, .68)]);
        var original = new CameraMove(new(.15, .4, .14), new(.86, .4, .32), 4, path, .08, 2,
            CameraLoop.PingPong, ReturnSeconds: 2, Waypoints: points, SmoothWaypoints: true,
            SmoothingStrength: .45, ReturnSmoothingStrength: .7);
        var middle = points.Points[1] with { SmoothingStrength = .95 };
        var outwardOnly = original with { Waypoints = new(points.Points.SetItem(1, middle)) };
        var both = original with { Waypoints = new(points.Points.SetItem(1, middle with { ReturnSmoothingStrength = .12 })) };
        foreach (var t in new[] { .12, .39, .61, .87 })
        {
            var outward = geometry.ViewAtProgress(original, t);
            var back = geometry.ViewAtProgress(original, t, true);
            Assert.Equal(back, geometry.ViewAtProgress(outwardOnly, t, true));
            Assert.Equal(geometry.ViewAtProgress(outwardOnly, t), geometry.ViewAtProgress(both, t));
            var shapedOut = geometry.ViewAtProgress(both, t);
            var shapedBack = geometry.ViewAtProgress(both, t, true);
            if (t is < .25 or > .75)
            {
                Assert.Equal(outward, shapedOut);
                Assert.Equal(back, shapedBack);
            }
            else
            {
                Assert.NotEqual(outward, shapedOut);
                Assert.NotEqual(back, shapedBack);
                Assert.Equal(outward.Width, shapedOut.Width);
                Assert.Equal(back.Height, shapedBack.Height);
            }
        }
        foreach (var returning in new[] { false, true })
        {
            const double h = .00000002;
            var knot = geometry.ViewAtProgress(both, .5, returning);
            var left = geometry.ViewAtProgress(both, .5 - h, returning);
            var right = geometry.ViewAtProgress(both, .5 + h, returning);
            Assert.Equal(middle.X, knot.X + knot.Width / 2, 12);
            Assert.Equal(middle.Y, knot.Y + knot.Height / 2, 12);
            Assert.InRange(Math.Abs((knot.X - left.X) / h - (right.X - knot.X) / h), 0, .001);
            Assert.InRange(Math.Abs((knot.Y - left.Y) / h - (right.Y - knot.Y) / h), 0, .001);
        }
    }

    [Fact]
    public void ReversingTheSidesRetracesThePathIncludingAOneSidedDirectJoin()
    {
        var geometry = new CameraGeometry(1, 1);
        var point = new CameraWaypoint(.5, .76) { OutwardSides = new(0, 1), ReturnSides = new(1, 0) };
        var move = new CameraMove(new(.2,.3,.2), new(.8,.3,.2), 2, Loop: CameraLoop.PingPong,
            Waypoints: new([point]), SmoothWaypoints: true);
        var direct = move with { SmoothWaypoints = false };
        foreach (var t in new[] { .31, .49, .5, .51, .69 })
        {
            var outward = geometry.ViewAtProgress(move, t);
            Assert.Equal(outward, geometry.ViewAtProgress(move, t, true));
            if (t <= .5) Assert.Equal(geometry.ViewAtProgress(direct, t), outward);
            else Assert.NotEqual(geometry.ViewAtProgress(direct, t), outward);
            Assert.Equal(geometry.ViewAtProgress(direct with { Waypoints = new([new(point.X, point.Y)]) }, t),
                geometry.ViewAtProgress(direct, t, true));
        }
    }

    [Fact]
    public void IndividualPointsCanRoundAZeroStrengthLegOrKeepASharpCorner()
    {
        var geometry = new CameraGeometry(1, 1);
        var points = new CameraWaypoints([new(.4, .75) { SmoothingStrength = 1, ReturnSmoothingStrength = 0 },
            new(.65, .25) { SmoothingStrength = 0 }]);
        var move = new CameraMove(new(.15,.35,.15), new(.85,.65,.3), 3, Loop: CameraLoop.PingPong,
            Waypoints: points, SmoothWaypoints: true, SmoothingStrength: 0, ReturnSmoothingStrength: .8);
        var direct = move with { SmoothWaypoints = false };
        Assert.NotEqual(geometry.At(direct, .65), geometry.At(move, .65));
        Assert.Equal(geometry.At(direct, 2.3), geometry.At(move, 2.3));
        Assert.NotEqual(geometry.At(direct, 3.65), geometry.At(move, 3.65));
        Assert.Equal(geometry.At(direct, 5.3), geometry.At(move, 5.3));
        var separate = move with { ReturnPath = new(CameraPath.Straight, .1, 1, new([new(.45,.7) { ReturnSmoothingStrength = 1 }])) };
        Assert.Equal(geometry.At(move, .65), geometry.At(separate, .65));
        Assert.NotEqual(geometry.At(move, 5.3), geometry.At(separate, 5.3));
    }

    [Theory]
    [InlineData(CameraPath.Straight, null)]
    [InlineData(CameraPath.Sine, null)]
    [InlineData(CameraPath.Straight, .15)]
    [InlineData(CameraPath.Sine, .15)]
    [InlineData(CameraPath.Straight, 1d)]
    [InlineData(CameraPath.Sine, 1d)]
    public void SmoothJoinsPassThroughKnotsWithTheSameVelocityOnBothSides(CameraPath path, double? strength)
    {
        var geometry = new CameraGeometry(2, 1);
        var move = new CameraMove(new(.15, .55, .1), new(.82, .56, .28), 4, path, .12, 2,
            CameraLoop.PingPong, ReturnSeconds: 2, Waypoints: new([new(.34, .70), new(.52, .23), new(.69, .65)]),
            ReturnSmoothWaypoints: true, ReturnSmoothingStrength: strength);
        var direct = move with { ReturnSmoothWaypoints = false };
        const double h = .00000002;
        for (var index = 0; index < 3; index++)
        {
            double t = (index + 1d) / 4;
            var point = move.Waypoints!.Points[index];
            var center = geometry.ViewAtProgress(move, t, true);
            Assert.Equal(point.X, center.X + center.Width / 2, 12);
            Assert.Equal(point.Y, center.Y + center.Height / 2, 12);
            var left = geometry.ViewAtProgress(move, t - h, true);
            var right = geometry.ViewAtProgress(move, t + h, true);
            Assert.InRange(Math.Abs((center.X - left.X) / h - (right.X - center.X) / h), 0, .001);
            Assert.InRange(Math.Abs((center.Y - left.Y) / h - (right.Y - center.Y) / h), 0, .001);
            Assert.Equal(geometry.At(direct, 4 + 2 * (1 - t)).Width, center.Width, 12);
        }
        Assert.Equal(geometry.At(direct, .3), geometry.At(move, .3));
        Assert.NotEqual(geometry.At(direct, 4.44), geometry.At(move, 4.44));
        Assert.Equal(geometry.View(move.End), geometry.At(move, 4));
        Assert.Equal(geometry.View(move.Start), geometry.At(move, 6));
    }

    [Fact]
    public void StrengthChangesTheWidthOfATurnWhileHittingTheSamePoint()
    {
        var geometry = new CameraGeometry(1, 1);
        var move = new CameraMove(new(.2, .25, .12), new(.8, .25, .24), 2, Loop: CameraLoop.PingPong,
            Waypoints: new([new(.5, .75)]), SmoothWaypoints: true);
        var chord = geometry.At(move with { SmoothWaypoints = false }, .75);
        var previousDeviation = -1d;
        foreach (var strength in new[] { 0d, .2, .5, .8, 1d })
        {
            var shaped = move with { SmoothingStrength = strength, ReturnSmoothingStrength = 1 - strength };
            var crop = geometry.At(shaped, .75);
            // Signed deviation of the center from the straight first section.
            var deviation = .3 * (crop.Y - chord.Y) - .5 * (crop.X - chord.X);
            Assert.True(deviation > previousDeviation);
            previousDeviation = deviation;
            Assert.Equal(chord.Width, crop.Width);
            var knot = geometry.At(shaped, 3);
            Assert.Equal(.5, knot.X + knot.Width / 2, 12);
            Assert.Equal(.75, knot.Y + knot.Height / 2, 12);
            var expectedReturn = geometry.At(move with { SmoothingStrength = 1 - strength }, .75);
            Assert.Equal(expectedReturn, geometry.At(shaped, 3.25));
            Assert.Equal(crop, geometry.At(shaped with { ReturnSmoothingStrength = null }, 3.25));
        }
        Assert.Equal(geometry.At(move, .75), geometry.At(move with { SmoothingStrength = .5 }, .75));
        Assert.Equal(chord, geometry.At(move with { SmoothingStrength = 0 }, .75));
        var tight = move with { SmoothingStrength = .05 };
        Assert.Equal(chord, geometry.At(tight, .75));
    }

    [Fact]
    public void ZeroStrengthFollowsTheDirectWaveAndOtherLoopModesIgnoreTheReturnOverride()
    {
        var geometry = new CameraGeometry(1.7, 1);
        var move = new CameraMove(new(.2, .3, .15), new(.75, .7, .4), 2, CameraPath.Sine, .4, 3,
            CameraLoop.PingPong, Waypoints: new([new(.42, .72)]), SmoothWaypoints: true, SmoothingStrength: 0,
            ReturnSmoothingStrength: .9);
        foreach (var t in new[] { .12, .43, .73, 1.15, 1.84 })
        {
            var direct = geometry.At(move with { SmoothWaypoints = false }, t);
            Assert.Equal(direct, geometry.At(move, t));
            foreach (var loop in new[] { CameraLoop.Once, CameraLoop.Restart })
                Assert.Equal(direct, geometry.At(move with { Loop = loop }, t));
            Assert.Equal(geometry.At(move with { SmoothWaypoints = false }, 4 - t),
                geometry.At(move with { ReturnSmoothWaypoints = false }, 4 - t));
        }
    }

    [Fact]
    public void SmoothAndDirectCanSharePointsWhileInheritingOrOverridingTheOutwardJoin()
    {
        var geometry = new CameraGeometry(1, 1);
        var move = new CameraMove(new(.2, .25, .2), new(.8, .25, .2), 2, Loop: CameraLoop.PingPong,
            Waypoints: new([new(.5, .75)]), SmoothWaypoints: true);
        var expected = geometry.View(new(.35, .5625, .2));
        Assert.Equal(expected.Y, geometry.At(move, .5).Y, 12);
        Assert.Equal(expected.Y, geometry.At(move, 3.5).Y, 12);
        var corners = move with { ReturnSmoothWaypoints = false };
        Assert.Equal(.50, geometry.At(corners, 3.5).Y + .1, 12);
        Assert.Equal(expected.Y, geometry.At(corners, .5).Y, 12);
        foreach (var loop in new[] { CameraLoop.Once, CameraLoop.Restart })
            Assert.Equal(geometry.At(move, .5), geometry.At(corners with { Loop = loop }, .5));
        var sine = move with { Path = CameraPath.Sine, Waypoints = null };
        Assert.Equal(geometry.At(sine with { SmoothWaypoints = false }, .3), geometry.At(sine, .3));
    }

    [Theory]
    [InlineData(CameraPath.Straight, .5)]
    [InlineData(CameraPath.Sine, .5)]
    [InlineData(CameraPath.Straight, 1)]
    [InlineData(CameraPath.Sine, .12)]
    [InlineData(CameraPath.Sine, 1)]
    public void SmoothZoomHandlesCoincidentPointsAndTurnsAtSourceEdges(CameraPath path, double strength)
    {
        var geometry = new CameraGeometry(1.7, 1);
        var move = new CameraMove(new(.2, .5, .12), new(.75, .5, 1), 5, path, -.45, 4,
            Waypoints: new([new(.4, .45), new(.4, .45), new(1, 0), new(1, .9)]), SmoothWaypoints: true,
            SmoothingStrength: strength);
        var edgeTime = 3d;
        const double h = .0000001;
        var atEdge = geometry.At(move, edgeTime);
        Assert.Equal(1, atEdge.X + atEdge.Width, 12);
        Assert.Equal(0, atEdge.Y, 12);
        var left = geometry.At(move, edgeTime - h);
        var right = geometry.At(move, edgeTime + h);
        Assert.InRange(Math.Abs((atEdge.X - left.X) / h - (right.X - atEdge.X) / h), 0, .002);
        Assert.InRange(Math.Abs((atEdge.Y - left.Y) / h - (right.Y - atEdge.Y) / h), 0, .002);
        for (var i = 0; i <= 500; i++)
        {
            var crop = geometry.At(move, i / 100d);
            Assert.InRange(crop.X, -1e-12, 1 - crop.Width + 1e-12);
            Assert.InRange(crop.Y, -1e-12, 1 - crop.Height + 1e-12);
            Assert.Equal(.12 + .88 * i / 500, crop.Height, 12);
        }
    }

    [Theory]
    [InlineData(CameraPath.Straight)]
    [InlineData(CameraPath.Sine)]
    public void PingPongVisitsEachLegsPointsInTravelOrderWithContinuousZoom(CameraPath path)
    {
        var geometry = new CameraGeometry(2, 1);
        var move = new CameraMove(new(.2, .5, .2), new(.8, .5, .5), 3, path, Loop: CameraLoop.PingPong,
            StartHoldSeconds: 1, EndHoldSeconds: 2, ReturnSeconds: 6,
            ReturnPath: new(path, -.12, 3, new([new(.35, .3), new(.7, .35)])),
            Waypoints: new([new(.3, .7), new(.6, .75)]));
        void At(double seconds, double x, double y, double size)
        {
            var actual = geometry.At(move, seconds);
            Assert.Equal(x, actual.X + actual.Width / 2, 10);
            Assert.Equal(y, actual.Y + actual.Height / 2, 10);
            Assert.Equal(size * geometry.MaxWidth, actual.Width, 10);
        }
        At(1, .2, .5, .2);
        At(2, .3, .7, .3);
        At(3, .6, .75, .4);
        At(5, .8, .5, .5);
        At(8, .7, .35, .4);
        At(10, .35, .3, .3);
        At(12, .2, .5, .2);
        var inherited = move with { ReturnPath = null };
        Assert.Equal(geometry.At(move, 3), geometry.At(inherited, 8));
        Assert.Equal(geometry.At(move, 2), geometry.At(inherited, 10));
        var nearEdge = move with { Waypoints = new([new(0, 1)]) };
        var crop = geometry.At(nearEdge, 2.5);
        Assert.Equal(0, crop.X, 12);
        Assert.Equal(1, crop.Y + crop.Height, 12);
    }

    [Fact]
    public void WaveCrossesEachWaypointWithTheAuthoredNumberOfCyclesPerSection()
    {
        var geometry = new CameraGeometry(1, 1);
        var move = new CameraMove(new(.2, .5, .1), new(.8, .5, .3), 2, CameraPath.Sine, .1, 2,
            Waypoints: new([new(.5, .5)]));
        foreach (var time in new[] { .125, 1.125 })
        {
            var crop = geometry.At(move, time);
            Assert.Equal(.6, crop.Y + crop.Height / 2, 12);
            Assert.Equal(.2 + .3 * time, crop.X + crop.Width / 2, 12);
        }
    }

    [Theory]
    [InlineData(CameraPath.Straight, CameraPath.Sine)]
    [InlineData(CameraPath.Sine, CameraPath.Straight)]
    [InlineData(CameraPath.Sine, CameraPath.Sine)]
    public void EachLegUsesItsOwnPathBetweenTheAuthoredCrops(CameraPath outward, CameraPath back)
    {
        var geometry = new CameraGeometry(2, 1);
        var move = new CameraMove(new(.25, .5, .2), new(.75, .5, .4), 4, outward, .1, 1, CameraLoop.PingPong,
            StartHoldSeconds: 1, EndHoldSeconds: .5, ReturnSeconds: 2, ReturnPath: new(back, -.2, 2));
        var start = geometry.View(move.Start);
        var end = geometry.View(move.End);
        Assert.Equal(start, geometry.At(move, .5));
        Assert.Equal(end, geometry.At(move, 5.25));
        Assert.Equal(start, geometry.At(move, 7.5));
        var forward = geometry.At(move, 1.5);
        var returning = geometry.At(move, 7.25);
        Assert.Equal(.5 + (outward == CameraPath.Sine ? .1 * Math.Sin(Math.PI / 4) : 0), forward.Y + forward.Height / 2, 12);
        Assert.Equal(.5 + (back == CameraPath.Sine ? -.2 : 0), returning.Y + returning.Height / 2, 12);
        Assert.Equal(forward.Width, returning.Width);
        Assert.Equal(forward, geometry.At(move with { ReturnPath = null }, 7.25));
        Assert.Equal(returning, geometry.At(move, 7507.25));
        foreach (var loop in new[] { CameraLoop.Once, CameraLoop.Restart })
            Assert.Equal(geometry.At(move with { ReturnPath = null, Loop = loop }, 1.5), geometry.At(move with { Loop = loop }, 1.5));
    }

    [Theory]
    [InlineData(CameraPath.Straight)]
    [InlineData(CameraPath.Sine)]
    public void ReturnRampsOnlyShapeTheReturnLeg(CameraPath path)
    {
        var geometry = new CameraGeometry(2, 1);
        var original = new CameraMove(new(.25, .45, .2), new(.7, .55, .4), 4, path, -.15, 2,
            CameraLoop.PingPong, true, new(1.5, .25), 1, .5, 2);
        var move = original with { ReturnAccelerateSeconds = .25, ReturnBrakeSeconds = 1 };
        foreach (var seconds in new[] { .5, 1.25, 3.5, 5, 5.25, 7.5 })
            Assert.Equal(geometry.At(original, seconds), geometry.At(move, seconds));

        foreach (var (elapsed, progress) in new[] { (5.625, 1 - 5d / 152), (7.0, 5d / 38) })
        {
            var actual = geometry.At(move, elapsed);
            var expected = geometry.ViewAtProgress(move, progress);
            Assert.Equal(expected.X, actual.X, 12);
            Assert.Equal(expected.Y, actual.Y, 12);
            Assert.Equal(expected.Width, actual.Width, 12);
        }
        var linear = move with { EaseInOut = false };
        Assert.Equal(geometry.At(linear, 6), geometry.At(move with { ReturnAccelerateSeconds = 0, ReturnBrakeSeconds = 0 }, 6));
    }

    [Fact]
    public void AnInheritedReturnPhaseFitsBesideTheExplicitPhase()
    {
        var move = new CameraMove(new(.25, .5, .2), new(.75, .5, .4), 4, Loop: CameraLoop.PingPong,
            EaseInOut: true, RampTimes: new(3, 1), ReturnSeconds: 2);
        Assert.Equal((1.5, .5), move.LegRamps(true));
        Assert.Equal((.125, .5), (move with { ReturnAccelerateSeconds = .125 }).LegRamps(true));
        Assert.Equal((.25, 1.75), (move with { ReturnBrakeSeconds = 1.75 }).LegRamps(true));
        Assert.Equal((2d, 0d), (move with { ReturnAccelerateSeconds = 2 }).LegRamps(true));
        Assert.Equal((3d, 1d), (move with { ReturnBrakeSeconds = 1.75 }).LegRamps(false));
    }

    [Theory]
    [InlineData(.5)]
    [InlineData(2)]
    [InlineData(8)]
    public void PingPongUsesEachLegDurationBetweenItsHolds(double returnSeconds)
    {
        var geometry = new CameraGeometry(2, 1);
        var move = new CameraMove(new(.25, .45, .2), new(.7, .55, .4), 4, CameraPath.Sine, -.15, 2,
            CameraLoop.PingPong, StartHoldSeconds: .5, EndHoldSeconds: 1.25, ReturnSeconds: returnSeconds);
        var period = .5 + 4 + 1.25 + returnSeconds;
        foreach (var cycle in new[] { 0d, period, period * 1000 })
        {
            Assert.Equal(geometry.View(move.Start), geometry.At(move, cycle + .25));
            Assert.Equal(geometry.ViewAtProgress(move, .25), geometry.At(move, cycle + 1.5));
            Assert.Equal(geometry.View(move.End), geometry.At(move, cycle + 4.5));
            Assert.Equal(geometry.View(move.End), geometry.At(move, cycle + 5.75));
            Assert.Equal(geometry.ViewAtProgress(move, .75), geometry.At(move, cycle + 5.75 + returnSeconds / 4));
            Assert.Equal(geometry.View(move.Start), geometry.At(move, cycle + period));
        }
        foreach (var loop in new[] { CameraLoop.Once, CameraLoop.Restart })
            Assert.Equal(geometry.At(move with { Loop = loop, ReturnSeconds = null }, 6), geometry.At(move with { Loop = loop }, 6));
    }

    [Theory]
    [InlineData(1.5, 19d / 24)] // Short return scales the 2s/1s ramps to 1s/0.5s.
    [InlineData(5, 373d / 384)] // Long enough to retain both ramp times.
    public void AsymmetricEasingUsesRealSecondsOnTheReturn(double returnSeconds, double expectedProgress)
    {
        var geometry = new CameraGeometry(2, 1);
        var move = new CameraMove(new(.25, .45, .2), new(.7, .55, .4), 6, CameraPath.Sine, -.15, 2,
            CameraLoop.PingPong, true, new(2, 1), ReturnSeconds: returnSeconds);
        var expected = geometry.ViewAtProgress(move, expectedProgress);
        var actual = geometry.At(move, 6.5);
        Assert.Equal(expected.X, actual.X, 12);
        Assert.Equal(expected.Y, actual.Y, 12);
        Assert.Equal(expected.Width, actual.Width, 12);
        Assert.Equal(geometry.At(move with { ReturnSeconds = null }, .5), geometry.At(move, .5));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(.5, 0)]
    [InlineData(0, 1.25)]
    [InlineData(.5, 1.25)]
    public void PingPongAddsEachHoldOutsideTheMovingLegs(double startHold, double endHold)
    {
        var geometry = new CameraGeometry(2, 1);
        var moving = new CameraMove(new(.25, .45, .2), new(.7, .55, .4), 2, CameraPath.Sine, -.15, 2,
            CameraLoop.PingPong, true, new(.5, 1.25));
        var held = moving with { StartHoldSeconds = startHold, EndHoldSeconds = endHold };
        var period = startHold + 2 * moving.Seconds + endHold;
        foreach (var cycle in new[] { 0d, period, period * 1000 })
        {
            Assert.Equal(0, held.PositionAt(cycle + startHold / 2, out _, out var startRemaining));
            Assert.Equal(startHold / 2, startRemaining);
            Assert.Equal(geometry.View(held.Start), geometry.At(held, cycle + startHold));
            var arrival = cycle + startHold + moving.Seconds;
            Assert.Equal(moving.Seconds, held.PositionAt(arrival + endHold / 2, out _, out var endRemaining));
            Assert.Equal(endHold / 2, endRemaining);
            Assert.Equal(geometry.View(held.End), geometry.At(held, arrival + endHold));
            foreach (var seconds in new[] { .125, 1.0, 1.875 })
            {
                Assert.Equal(geometry.At(moving, seconds), geometry.At(held, cycle + startHold + seconds));
                Assert.Equal(geometry.At(moving, moving.Seconds + seconds), geometry.At(held, arrival + endHold + seconds));
            }
        }
        foreach (var loop in new[] { CameraLoop.Once, CameraLoop.Restart })
            foreach (var seconds in new[] { 0d, .25, 2, 2.5, 8 })
                Assert.Equal(geometry.At(moving with { Loop = loop }, seconds), geometry.At(held with { Loop = loop }, seconds));
    }

    [Theory]
    [InlineData(CameraPath.Straight)]
    [InlineData(CameraPath.Sine)]
    public void AccelerationAndBrakingFollowTheDirectionOfEachLeg(CameraPath path)
    {
        var geometry = new CameraGeometry(2, 1);
        var move = new CameraMove(new(.25, .45, .2), new(.7, .55, .4), 6, path, -.15, 2, CameraLoop.PingPong, true, new(1.5, 3));
        void Check(double time, double progress)
        {
            var actual = geometry.At(move, time);
            var expected = geometry.ViewAtProgress(move, progress);
            Assert.Equal(expected.X, actual.X, 12);
            Assert.Equal(expected.Y, actual.Y, 12);
            Assert.Equal(expected.Width, actual.Width, 12);
        }
        Check(0, 0);
        Check(.75, .3125 / 4.5);
        Check(1.5, 1 / 4.5);
        Check(2.25, 1.75 / 4.5);
        Check(3, 2.5 / 4.5);
        Check(4.5, 1 - .625 / 4.5);
        Check(6, 1);
        Check(6.75, 1 - .3125 / 4.5);
        Check(10.5, .625 / 4.5);
        Check(12, 0);
        Check(1200.75, .3125 / 4.5);

        var linear = move with { EaseInOut = false };
        var legacy = move with { RampTimes = null };
        foreach (var time in new[] { 0d, .5, 2, 3, 5, 6, 7, 9.5, 12 })
        {
            Assert.Equal(geometry.At(linear, time), geometry.At(move with { RampTimes = new(0, 0) }, time));
            Assert.Equal(geometry.At(legacy, time).X, geometry.At(move with { RampTimes = new(3, 3) }, time).X, 12);
        }
        Assert.Equal(geometry.View(move.End), geometry.At(move with { RampTimes = new(0, 6), Loop = CameraLoop.Once }, 10));
        Assert.Equal(geometry.View(move.Start), geometry.At(move with { RampTimes = new(6, 0), Loop = CameraLoop.Restart }, 6));
    }

    [Theory]
    [InlineData(CameraPath.Straight)]
    [InlineData(CameraPath.Sine)]
    public void EasingRetracesThePathAndZoomWithGentleTurns(CameraPath path)
    {
        var geometry = new CameraGeometry(2, 1);
        var move = new CameraMove(new(.25, .45, .2), new(.7, .55, .4), 4, path, -.15, 2, CameraLoop.PingPong);
        var eased = move with { EaseInOut = true };
        // A quarter of a leg takes the eased camera 5/32 of the way along the path.
        Assert.Equal(geometry.At(move, .625), geometry.At(eased, 1));
        Assert.Equal(geometry.At(move, 3.375), geometry.At(eased, 3));
        Assert.Equal(geometry.At(eased, 3), geometry.At(eased, 5));
        Assert.Equal(geometry.At(eased, 1), geometry.At(eased, 7));
        Assert.Equal(geometry.View(move.End), geometry.At(eased, 4));
        Assert.Equal(geometry.View(move.Start), geometry.At(eased, 8));
        Assert.Equal(geometry.At(eased, 1), geometry.At(eased, 8001));
        Assert.Equal(geometry.View(move.End), geometry.At(eased with { Loop = CameraLoop.Once }, 10));
        Assert.Equal(geometry.At(eased, 1), geometry.At(eased with { Loop = CameraLoop.Restart }, 5));
        foreach (var turn in new[] { 4d, 8d })
        {
            var before = geometry.At(eased, turn - .001);
            var after = geometry.At(eased, turn + .001);
            var atTurn = geometry.At(eased, turn);
            Assert.Equal(before.X, after.X, 12);
            Assert.InRange(Math.Abs(before.X - atTurn.X), 0, 1e-6);
            Assert.InRange(Math.Abs(before.Y - atTurn.Y), 0, 1e-6);
            Assert.InRange(Math.Abs(before.Width - atTurn.Width), 0, 1e-6);
        }
    }

    [Theory]
    [InlineData(CameraPath.Straight)]
    [InlineData(CameraPath.Sine)]
    public void RepetitionWrapsOrRetracesTheEntireCrop(CameraPath path)
    {
        var geometry = new CameraGeometry(2, 1);
        var once = new CameraMove(new(.25, .45, .2), new(.7, .55, .4), 4, path, -.15, 2);
        var restart = once with { Loop = CameraLoop.Restart };
        var pendulum = once with { Loop = CameraLoop.PingPong };
        Assert.Equal(geometry.View(once.Start), geometry.At(pendulum, -1));
        Assert.Equal(geometry.View(once.End), geometry.At(once, 4000));
        foreach (var t in new[] { 0d, .25, 1, 2.5, 3.75 })
        {
            var forward = geometry.At(once, t);
            Assert.Equal(forward, geometry.At(restart, 4000 + t));
            Assert.Equal(forward, geometry.At(pendulum, 4000 + t));
            Assert.Equal(forward, geometry.At(pendulum, 4008 - t));
        }
        Assert.Equal(geometry.View(once.Start), geometry.At(restart, 4));
        Assert.Equal(geometry.View(once.End), geometry.At(pendulum, 4));
        Assert.Equal(geometry.View(once.End), geometry.ViewAtPosition(restart, 4));
        Assert.Equal(0d, (restart with { Seconds = .1 }).PositionAt(.3));
    }

    [Theory]
    [InlineData(5.3, 16d / 9)]
    [InlineData(.6, 16d / 9)]
    [InlineData(3, .5625)]
    public void PathPreservesBothFramesAspectAndBounds(double source, double canvas)
    {
        var geometry = new CameraGeometry(source, canvas);
        var move = new CameraMove(new(0, 0, 1), new(1, 1, .01), 4, CameraPath.Sine, -.5, 8);
        Assert.Equal(geometry.View(move.Start), geometry.At(move, -1));
        Assert.Equal(geometry.View(move.End), geometry.At(move, 8));
        for (var i = 0; i <= 160; i++)
        {
            var view = geometry.At(move, i / 40d);
            Assert.InRange(view.X, -1e-12, 1 - view.Width + 1e-12);
            Assert.InRange(view.Y, -1e-12, 1 - view.Height + 1e-12);
            Assert.Equal(canvas, view.Width * source / view.Height, 10);
        }
    }

    [Fact]
    public void SineOffsetsThePathPerpendicularlyAndZoomReachesTheEnd()
    {
        var geometry = new CameraGeometry(2, 1);
        var move = new CameraMove(new(.25, .5, .2), new(.75, .5, .4), 4);
        var straight = geometry.At(move, 1);
        var up = geometry.At(move with { Path = CameraPath.Sine, Amplitude = -.2 }, 1);
        var down = geometry.At(move with { Path = CameraPath.Sine, Amplitude = .2 }, 1);
        Assert.Equal(straight.X, up.X, 10);
        Assert.Equal(.2, straight.Y - up.Y, 10);
        Assert.Equal(.2, down.Y - straight.Y, 10);
        Assert.Equal(.125, up.Width, 10);
        Assert.Equal(geometry.View(move.End), geometry.At(move, move.Seconds));
    }
}
