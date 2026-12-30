using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class DenseOutputMeshTests
{
    [Fact]
    public void EveryMeshKeepsItsKnotsWithinTheExistingGeometryBudget()
    {
        Assert.Equal(24, OutputMesh.MaximumPoints);
        for (var points = OutputMesh.MinimumPoints; points <= OutputMesh.MaximumPoints; points++)
        {
            var segments = OutputMesh.Segments(points);
            Assert.InRange(segments, 2 * (points - 1), 64);
            Assert.Equal(0, segments % (points - 1));
            if (points <= 9) Assert.Equal(8 * (points - 1), segments);
        }
        var grid = OutputMesh.Flat(24, 24);
        Assert.True(grid.IsValid);
        Assert.False(new OutputMesh(25, 2, OutputMesh.Flat(10, 5).Points).IsValid);
        Assert.False(new OutputMesh(2, 25, OutputMesh.Flat(5, 10).Points).IsValid);
        Assert.Throws<ArgumentOutOfRangeException>(() => OutputMesh.Segments(25));
        Assert.Throws<ArgumentOutOfRangeException>(() => OutputMesh.Segments(1));
        Assert.True(OutputHomography.TryCreate(new(), out var map));
        var geometry = grid.Triangulate(map);
        Assert.Equal(46 * 46 * 6 * 5, geometry.Length);
        for (var index = 0; index < geometry.Length; index += 5)
        {
            Assert.Equal(geometry[index + 3], geometry[index] / geometry[index + 2], 5);
            Assert.Equal(geometry[index + 4], geometry[index + 1] / geometry[index + 2], 5);
        }
    }

    [Theory]
    [InlineData(24, 24, true)]
    [InlineData(24, 12, false)]
    [InlineData(13, 5, true)]
    [InlineData(5, 13, true)]
    [InlineData(9, 17, false)]
    [InlineData(2, 24, true)]
    public void MovingAndResettingDenseControlsPreservesTheOtherPoints(int columns, int rows, bool smooth)
    {
        var flat = OutputMesh.Flat(columns, rows, smooth);
        var grid = flat;
        for (var i = 1; i < flat.Points.Length; i += 3)
        {
            var point = grid.Points[i];
            grid = grid.Move(i, new(point.X + .004, point.Y - .007));
        }
        Assert.True(grid.IsValid);
        for (var i = 0; i < grid.Points.Length; i++)
        {
            var at = grid.At(flat.Points[i].X, flat.Points[i].Y);
            Assert.Equal(grid.Points[i].X, at.X, 10);
            Assert.Equal(grid.Points[i].Y, at.Y, 10);
        }
        var target = columns + 1;
        var moved = grid.Move(target, new(.2, .4));
        var restored = moved.ResetPoint(target);
        Assert.Same(restored, restored.ResetPoint(target));
        Assert.Equal(flat.Points[target], restored.Points[target]);
        Assert.Same(grid, grid.ResetPoint(0));
        Assert.Same(grid, grid.Resample(columns, rows));
        Assert.Equal(grid.Points.SetItem(target, flat.Points[target]), restored.Points.AsEnumerable());
    }

    [Fact]
    public void AllSixtyFourDenseSlicesRoundTripInsideTheExistingSetBudget()
    {
        var grid = OutputMesh.Flat(24, 24).Move(277, new(.08, .51));
        var project = new MixerEngine().Project;
        project.Outputs = new()
        {
            Enabled = true,
            Profiles = [.. Enumerable.Range(0, 8).Select(i => new OutputProfile
            {
                Name = $"Profile {i}",
                Slices = [.. Enumerable.Range(0, 8).Select(j => new OutputSlice { Name = $"Slice {j}", Mesh = grid })]
            })]
        };
        var bytes = ProjectStorage.Serialize(project);
        Assert.True(bytes.Length <= ProjectStorage.MaximumBytes);
        var restored = ProjectStorage.Deserialize(bytes);
        ProjectStorage.Validate(restored, new());
        Assert.Equal(grid.Points, restored.Outputs.Profiles[7].Slices[7].Mesh!.Points.AsEnumerable());
    }

    [Fact]
    public void ResamplingAQuadraticPillarPreservesItsCurveAndFitsASet()
    {
        var pillar = OutputMesh.Flat(3, 2).Move(1, new(.5, .4));
        var dense = pillar.Resample(24, 24);
        Assert.True(dense.IsValid);
        for (var i = 0; i <= 100; i++)
        {
            var x = i / 100d;
            foreach (var y in new[] { 0, .03, .17, .5, .93, 1 })
            {
                var point = dense.At(x, y);
                Assert.Equal(x, point.X, 10);
                Assert.Equal(y + (1 - y) * 1.6 * x * (1 - x), point.Y, 10);
            }
        }
        var engine = new MixerEngine();
        var original = engine.Project.Outputs;
        Assert.True(engine.ApplyOutputs(engine.Project, original,
            new() { Enabled = true, Profiles = [new() { Slices = [new() { Mesh = dense }] }] }));
        var restored = ProjectStorage.Deserialize(ProjectStorage.Serialize(engine.Project));
        ProjectStorage.Validate(restored, new());
        Assert.Equal(dense.Points, restored.Outputs.Profiles[0].Slices[0].Mesh!.Points.AsEnumerable());
        Assert.True(engine.Undo());
        Assert.Same(original, engine.Project.Outputs);
    }
}
