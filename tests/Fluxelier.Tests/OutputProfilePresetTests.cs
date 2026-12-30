using System.Text.Json.Nodes;
using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class OutputProfilePresetTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("Fluxelier-outputs-").FullName;
    private string PresetPath => Path.Combine(_directory, "Pillar" + OutputProfilePreset.Extension);
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task RoundTripCopiesOnlyScreenSettingsAndRetainsDestinationInputsByPosition()
    {
        var source = new OutputProfile
        {
            Name = "Private name", Width = 1080, Height = 1920, UseSelectedLayers = true, LayerIds = [Guid.NewGuid()],
            Calibration = new() { Blue = 1.1, Gamma = 1.2, BlendGamma = 1.6, Right = .2 },
            Slices =
            [
                new()
                {
                    Name = "Left", Input = OutputSliceSource.Layer, InputId = Guid.NewGuid(),
                    Source = new(0, .1, 1d / 3, .7), Destination = new() { TopRight = new(.9, .15) },
                    QuarterTurns = 3, FlipX = true, FlipY = true, Fit = OutputFit.Fill, Enabled = false,
                    Mesh = OutputMesh.Flat(5, 3, false).Move(2, new(.5, .15)),
                    Mask = new([new(0, 0), new(1, 0), new(.5, 1)])
                },
                new() { Name = "Right", Input = OutputSliceSource.Program },
                new() { Name = "Banner", Input = OutputSliceSource.Group, InputId = Guid.NewGuid() }
            ]
        };
        await OutputProfilePreset.Capture(source, "  Pillar  ").SaveAsync(PresetPath);
        var text = await File.ReadAllTextAsync(PresetPath);
        foreach (var forbidden in new[] { "Private name", "\"Id\"", "LayerIds", "UseSelectedLayers", "Input", "Display", "Canvas", "Monitor" })
            Assert.DoesNotContain(forbidden, text);
        var preset = await OutputProfilePreset.LoadAsync(PresetPath);
        Assert.Equal("Pillar", preset.Name);
        var target = new OutputProfile
        {
            Name = "Screen B", UseSelectedLayers = true, LayerIds = [Guid.NewGuid()],
            Slices =
            [
                new() { Input = OutputSliceSource.Group, InputId = Guid.NewGuid() },
                new() { Input = OutputSliceSource.Layer, InputId = Guid.NewGuid() }
            ]
        };
        var result = preset.ApplyTo(target);
        Assert.Equal(target.Id, result.Id);
        Assert.Equal(target.Name, result.Name);
        Assert.True(result.UseSelectedLayers);
        Assert.Equal(target.LayerIds, result.LayerIds);
        Assert.Equal((1080, 1920, 3), (result.Width, result.Height, result.Slices.Length));
        Assert.Equal(source.Calibration, result.Calibration);
        for (var i = 0; i < 2; i++)
        {
            var before = target.Slices[i];
            var after = result.Slices[i];
            Assert.Equal((before.Id, before.Input, before.InputId), (after.Id, after.Input, after.InputId));
        }
        var first = result.Slices[0];
        var original = source.Slices[0];
        Assert.Equal(original with { Id = first.Id, Input = first.Input, InputId = first.InputId, Mesh = null, Mask = null },
            first with { Mesh = null, Mask = null });
        Assert.Equal((5, 3, false), (first.Mesh!.Columns, first.Mesh.Rows, first.Mesh.Smooth));
        Assert.True(first.Mesh.Points.SequenceEqual(original.Mesh!.Points));
        Assert.True(first.Mask!.Vertices.SequenceEqual(original.Mask!.Vertices));
        Assert.Equal(OutputSliceSource.Profile, result.Slices[2].Input);
        Assert.Null(result.Slices[2].InputId);
        Assert.NotEqual(source.Slices[2].Id, result.Slices[2].Id);
        Assert.NotEqual(result.Slices[2].Id, preset.ApplyTo(target).Slices[2].Id);
    }

    [Fact]
    public void FewerSlicesKeepTheFirstLocalInputAndOneUndoRestoresTheWholeDraft()
    {
        var engine = new MixerEngine();
        var target = new OutputProfile { Slices = [new() { Input = OutputSliceSource.Program }, new()] };
        var before = new OutputConfiguration { CanvasWidth = 2560, Profiles = [target, new()] };
        Assert.True(engine.ApplyOutputs(engine.Project, engine.Project.Outputs, before));
        engine.ClearHistory();
        var profile = OutputProfilePreset.Capture(new() { Height = 800 }, "Short").ApplyTo(target);
        var survivor = Assert.Single(profile.Slices);
        Assert.Equal(target.Slices[0].Id, survivor.Id);
        Assert.Equal(OutputSliceSource.Program, survivor.Input);
        var draft = before with { Profiles = before.Profiles.SetItem(0, profile) };
        Assert.Same(before, engine.Project.Outputs);
        Assert.True(engine.ApplyOutputs(engine.Project, before, draft));
        Assert.Equal(1, engine.UndoCount);
        Assert.Equal(2560, engine.Project.Outputs.CanvasWidth);
        Assert.Same(before.Profiles[1], engine.Project.Outputs.Profiles[1]);
        engine.Undo();
        Assert.Same(before, engine.Project.Outputs);
    }

    [Theory]
    [InlineData("format")]
    [InlineData("version")]
    [InlineData("name")]
    [InlineData("size")]
    [InlineData("calibration")]
    [InlineData("null")]
    [InlineData("empty")]
    [InlineData("count")]
    [InlineData("geometry")]
    [InlineData("mesh")]
    [InlineData("mask")]
    [InlineData("fit")]
    [InlineData("route")]
    [InlineData("identity")]
    [InlineData("truncated")]
    [InlineData("duplicate")]
    public async Task InvalidOrNonPortableFilesAreRejectedBeforeReview(string field)
    {
        await OutputProfilePreset.Capture(new(), "Original").SaveAsync(PresetPath);
        var file = JsonNode.Parse(await File.ReadAllTextAsync(PresetPath))!.AsObject();
        var slices = file["Slices"]!.AsArray();
        var slice = slices[0]!.AsObject();
        switch (field)
        {
            case "format": file["Format"] = "Fluxelier.RetroPalette"; break;
            case "version": file["Version"] = 2; break;
            case "name": file["Name"] = "Bad\nname"; break;
            case "size": file["Width"] = 8192; break;
            case "calibration": file["Calibration"]!["Red"] = 3; break;
            case "null": slices[0] = null; break;
            case "empty": slices.Clear(); break;
            case "count": while (slices.Count < 9) slices.Add(slice.DeepClone()); break;
            case "geometry": slice["Destination"]!["TopRight"]!["X"] = 0; break;
            case "mesh": slice["Mesh"] = JsonNode.Parse("""{"Columns":5,"Rows":5,"Points":[]}"""); break;
            case "mask": slice["Mask"] = JsonNode.Parse("""{"Vertices":[]}"""); break;
            case "fit": slice["Fit"] = "unknown"; break;
            case "route": slice["Input"] = "Program"; break;
            case "identity": file["Id"] = Guid.NewGuid(); break;
            case "truncated": slice.Remove("Destination"); break;
        }
        var text = file.ToJsonString();
        if (field == "duplicate") text = "{\"Version\":1," + text[1..];
        await File.WriteAllTextAsync(PresetPath, text);
        await Assert.ThrowsAsync<InvalidDataException>(() => OutputProfilePreset.LoadAsync(PresetPath));
    }

    [Fact]
    public async Task MaximumMeshFitsAndCancelledWritesLeaveThePreviousFileIntact()
    {
        var profile = new OutputProfile
        {
            Slices = [.. Enumerable.Range(0, 8).Select(i => new OutputSlice { Name = $"Surface {i}", Mesh = OutputMesh.Flat(24, 24) })]
        };
        var preset = OutputProfilePreset.Capture(profile, "First");
        await preset.SaveAsync(PresetPath);
        Assert.Equal(8, (await OutputProfilePreset.LoadAsync(PresetPath)).SliceCount);
        var next = OutputProfilePreset.Capture(new(), "Second");
        var cancelled = new CancellationToken(canceled: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.SaveAsync(PresetPath, cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OutputProfilePreset.LoadAsync(PresetPath, cancelled));
        Assert.Equal("First", (await OutputProfilePreset.LoadAsync(PresetPath)).Name);
        Assert.Single(Directory.GetFiles(_directory));
        await next.SaveAsync(PresetPath);
        Assert.Equal("Second", (await OutputProfilePreset.LoadAsync(PresetPath)).Name);
        await File.WriteAllBytesAsync(PresetPath, new byte[OutputProfilePreset.MaximumBytes + 1]);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => OutputProfilePreset.LoadAsync(PresetPath));
        Assert.Contains("512 KiB", error.Message);
    }
}
