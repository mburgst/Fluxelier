using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class OutputMeshTests
{
    private static void Near(OutputPoint expected, OutputPoint actual, double tolerance = 1e-9)
    {
        Assert.InRange(actual.X, expected.X - tolerance, expected.X + tolerance);
        Assert.InRange(actual.Y, expected.Y - tolerance, expected.Y + tolerance);
    }

    [Theory]
    [InlineData(2, 2, true)]
    [InlineData(3, 5, true)]
    [InlineData(9, 9, true)]
    [InlineData(4, 3, false)]
    public void FlatMeshChangesNothing(int columns, int rows, bool smooth)
    {
        var mesh = OutputMesh.Flat(columns, rows, smooth);
        Assert.True(mesh.IsValid);
        foreach (var x in new[] { 0, .13, .5, .77, 1 })
            foreach (var y in new[] { 0, .31, .5, 1 }) Near(new(x, y), mesh.At(x, y));
    }

    [Fact]
    public void ThreePointsGiveAParabolaAndStraightLinesAFold()
    {
        // The middle of the upper edge moves up by 20 %.
        var mesh = OutputMesh.Flat(3, 2).Move(1, new(.5, -.2));
        Near(new(.5, -.2), mesh.At(.5, 0));
        Near(new(.25, -.15), mesh.At(.25, 0));
        Near(new(.25, .425), mesh.At(.25, .5));
        Near(new(.25, 1), mesh.At(.25, 1));
        Near(new(.25, -.1), (mesh with { Smooth = false }).At(.25, 0));
    }

    [Fact]
    public void CurvePassesThroughItsPointsWithoutAKink()
    {
        var mesh = OutputMesh.Flat(5, 2);
        var heights = new[] { 0, -.05, .1, .02, 0 };
        for (var i = 1; i < 4; i++) mesh = mesh.Move(i, new(i / 4d, heights[i]));
        for (var i = 0; i < 5; i++) Near(new(i / 4d, heights[i]), mesh.At(i / 4d, 0));
        for (var i = 1; i < 4; i++)
        {
            const double step = 1e-5;
            var left = (mesh.At(i / 4d, 0).Y - mesh.At(i / 4d - step, 0).Y) / step;
            var right = (mesh.At(i / 4d + step, 0).Y - mesh.At(i / 4d, 0).Y) / step;
            Assert.InRange(left - right, -.01, .01);
        }
    }

    [Fact]
    public void CornersBelongToTheDestinationAndPointsHaveLimits()
    {
        var mesh = OutputMesh.Flat(3, 3);
        Assert.Same(mesh, mesh.Move(0, new(.1, .1)));
        Assert.Same(mesh, mesh.Move(8, new(.1, .1)));
        Assert.Equal(new(-1, 2), mesh.Move(4, new(-7, 7)).Points[4]);
        Assert.False((mesh with { Points = mesh.Points.SetItem(2, new(.9, 0)) }).IsValid);
        Assert.False((mesh with { Points = mesh.Points.SetItem(4, new(double.NaN, 0)) }).IsValid);
        Assert.False((mesh with { Points = mesh.Points.SetItem(4, new(.5, 2.1)) }).IsValid);
        Assert.False((mesh with { Points = mesh.Points.RemoveAt(4) }).IsValid);
        Assert.False((mesh with { Points = default }).IsValid);
        Assert.False(new OutputMesh(1, 9, mesh.Points).IsValid);
        Assert.False(new OutputMesh(10, 2, OutputMesh.Flat(5, 4).Points).IsValid);
    }

    [Fact]
    public void AnotherNumberOfPointsKeepsTheShape()
    {
        var mesh = OutputMesh.Flat(3, 3).Move(1, new(.5, -.2)).Move(4, new(.55, .4)).Move(7, new(.5, .9));
        var fine = mesh.Resample(5, 9);
        Assert.True(fine.IsValid);
        for (var x = 0d; x <= 1; x += .125)
            for (var y = 0d; y <= 1; y += .125) Near(mesh.At(x, y), fine.At(x, y), .004);
        var folded = (mesh with { Smooth = false }).Resample(5, 5);
        Assert.False(folded.Smooth);
        Near((mesh with { Smooth = false }).At(.3, .8), folded.At(.3, .8));
    }

    [Fact]
    public void PlaceReversesTheMapForEveryKindOfQuad()
    {
        OutputQuad[] quads =
        [
            new(),
            new() { TopLeft = new(.1, .2), TopRight = new(.9, .05), BottomRight = new(.8, .95), BottomLeft = new(.2, .7) },
            // The line through the vanishing points lies between this one and the origin.
            new() { TopLeft = new(.80, .80), TopRight = new(.95, .55), BottomRight = new(1, 1), BottomLeft = new(.70, .97) }
        ];
        foreach (var quad in quads)
        {
            Assert.True(OutputHomography.TryCreate(quad, out var map));
            foreach (var place in new OutputPoint[] { new(0, 0), new(1, 0), new(1, 1), new(0, 1), new(.5, .5), new(.2, .9) })
            {
                var (x, y, w) = map.Place(place);
                Assert.True(w > 0);
                Near(place, map.Map(new(x / w, y / w)), 1e-7);
            }
            Near(quad.BottomLeft, map.Place(new(0, 1)) is var corner ? new(corner.X / corner.W, corner.Y / corner.W) : default, 1e-7);
        }
    }

    [Fact]
    public void TrianglesCoverTheSliceOnce()
    {
        OutputHomography.TryCreate(new() { TopLeft = new(.1, .1), TopRight = new(.9, 0), BottomRight = new(1, .9), BottomLeft = new(0, 1) }, out var map);
        var mesh = OutputMesh.Flat(3, 4).Move(4, new(.6, .4));
        var triangles = mesh.Triangulate(map);
        Assert.Equal(16 * 24 * 6 * 5, triangles.Length);
        var area = 0d;
        for (var i = 0; i < triangles.Length; i += 15)
        {
            double U(int corner) => triangles[i + corner * 5 + 3];
            double V(int corner) => triangles[i + corner * 5 + 4];
            var part = ((U(1) - U(0)) * (V(2) - V(0)) - (U(2) - U(0)) * (V(1) - V(0))) / 2;
            Assert.True(part > 0);
            area += part;
            for (var corner = 0; corner < 3; corner++)
            {
                var at = i + corner * 5;
                var expected = map.Place(mesh.At(U(corner), V(corner)));
                Assert.True(triangles[at + 2] > 0);
                Near(new(expected.X / expected.W, expected.Y / expected.W), new(triangles[at] / triangles[at + 2], triangles[at + 1] / triangles[at + 2]), 1e-5);
            }
        }
        Assert.InRange(area, .99999, 1.00001);
    }

    [Fact]
    public void MeshIsSavedValidatedAndRemovedFromOlderSets()
    {
        var engine = new MixerEngine();
        var outputs = engine.Project.Outputs;
        string Saved() => System.Text.Encoding.UTF8.GetString(ProjectStorage.Serialize(engine.Project));
        Assert.DoesNotContain("\"mesh\"", Saved(), StringComparison.OrdinalIgnoreCase);
        OutputConfiguration With(OutputMesh mesh) =>
            outputs with { Enabled = true, Profiles = [outputs.Profiles[0] with { Slices = [outputs.Profiles[0].Slices[0] with { Mesh = mesh }] }] };
        var bent = OutputMesh.Flat(3, 3, smooth: false).Move(4, new(.4, .6));
        Assert.False(engine.ApplyOutputs(engine.Project, outputs, With(bent with { Rows = 4 })));
        Assert.True(engine.ApplyOutputs(engine.Project, outputs, With(bent)));
        var copy = ProjectStorage.Deserialize(ProjectStorage.Serialize(engine.Project));
        ProjectStorage.Validate(copy, new());
        var mesh = copy.Outputs.Profiles[0].Slices[0].Mesh!;
        Assert.Equal((3, 3, false), (mesh.Columns, mesh.Rows, mesh.Smooth));
        Assert.Equal(bent.Points, mesh.Points.AsEnumerable());
        copy.Version = 45;
        ProjectStorage.Validate(copy, new());
        Assert.Null(copy.Outputs.Profiles[0].Slices[0].Mesh);
        Assert.True(engine.Undo());
        Assert.Same(outputs, engine.Project.Outputs);
    }
}
