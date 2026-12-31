using System.Text.Json.Nodes;
using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class GeneratorLookTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("Fluxelier-looks-").FullName;
    private string LookPath => Path.Combine(_directory, "Opening" + GeneratorLook.Extension);
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static ClipDefinition Title()
    {
        var pulse = EffectCatalog.Create(EffectKind.BeatPulse) with
        {
            Amount = .42, Mix = .8, MixBlend = BlendMode.Screen, Enabled = false
        };
        Assert.True(EffectParameters.Set(pulse, "shape", .5));
        return new()
        {
            Kind = SourceKind.Generator, Source = GeneratorCatalog.Text, Name = "Opening",
            TitleGraphic = new("Welcome\nBienvenue")
            {
                Font = "Segoe UI", Motion = TitleMotion.Bounce, MotionScale = .35, MotionSeconds = 2,
                MotionLoop = true, Look = TitleLook.Outline, Speed = .8, X = .1
            },
            Effects = [pulse], EffectsEnabled = false, Blend = BlendMode.Add, PadColor = 12
        };
    }

    [Fact]
    public async Task RoundTripFreezesAppearanceAndCreatesIndependentClipsWithoutShowState()
    {
        var original = Title();
        var pulse = original.Effects[0];
        original.ResourceId = Guid.NewGuid();
        original.Trigger = ClipTrigger.Hold;
        original.IgnoreColumnLaunch = original.SkipAutopilot = true;
        original.Automation = new([new(pulse.Id, null, false, [new(0, 0), new(1, 1)])]);
        var look = GeneratorLook.Capture(original);
        pulse.Amount = 1;
        original.Effects.Clear();
        original.Name = "Edited";
        await look.SaveAsync(LookPath);
        var text = await File.ReadAllTextAsync(LookPath);
        foreach (var forbidden in new[] { "Edited", "\"Id\"", "ResourceId", "Automation", "Trigger",
                     "IgnoreColumnLaunch", "SkipAutopilot", "Patch", "Playback", "OriginUrl" })
            Assert.DoesNotContain(forbidden, text);

        var loaded = await GeneratorLook.LoadAsync(LookPath);
        Assert.Equal(("Opening", GeneratorCatalog.Text, 1), (loaded.Name, loaded.Source, loaded.EffectCount));
        var first = loaded.CreateClip();
        var second = loaded.CreateClip();
        Assert.Equal(original.TitleGraphic, first.TitleGraphic);
        Assert.Equal((12, BlendMode.Add, false), (first.PadColor, first.Blend, first.EffectsEnabled));
        Assert.False(first.IgnoreColumnLaunch || first.SkipAutopilot);
        Assert.Equal(ClipTrigger.Normal, first.Trigger);
        Assert.Null(first.ResourceId);
        Assert.Null(first.Automation);
        Assert.NotEqual(original.Id, first.Id);
        Assert.NotEqual(first.Id, second.Id);
        var effect = Assert.Single(first.Effects);
        Assert.NotEqual(pulse.Id, effect.Id);
        Assert.NotEqual(effect.Id, second.Effects[0].Id);
        Assert.Equal((EffectKind.BeatPulse, .42, .8, BlendMode.Screen, false, .5),
            (effect.Kind, effect.Amount, effect.Mix, effect.MixBlend, effect.Enabled, effect.Parameter("shape")));
        effect.Amount = .1;
        Assert.Equal(.42, second.Effects[0].Amount);

        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        Assert.True(engine.InsertClips(layer.Id, 0, [first, second]).Success);
        Assert.NotNull(first.ResourceId);
        Assert.Equal(first.ResourceId, second.ResourceId);
        ProjectStorage.Validate(ProjectStorage.CreateSnapshot(engine.Project), engine.Limits);
    }

    [Fact]
    public async Task GradientAndBuiltInAnimationsSurviveTransfer()
    {
        var fill = new ColorFill(0x0F4477, 0xFFA048, FillShape.Linear, 28);
        foreach (var source in GeneratorCatalog.Names.Where(GeneratorCatalog.IsPicture))
        {
            var clip = new ClipDefinition
            {
                Kind = SourceKind.Generator, Source = source, Name = source,
                Fill = source == GeneratorCatalog.Color ? fill : null,
                Effects = [EffectCatalog.Create(EffectKind.Strobe)]
            };
            Assert.True(GeneratorLook.CanCapture(clip));
            await GeneratorLook.Capture(clip).SaveAsync(LookPath);
            var copy = (await GeneratorLook.LoadAsync(LookPath)).CreateClip();
            Assert.Equal((clip.Source, clip.Fill), (copy.Source, copy.Fill));
            Assert.Equal(EffectKind.Strobe, Assert.Single(copy.Effects).Kind);
        }
    }

    [Fact]
    public void RejectsUnsupportedAndDisguisedSourcesEvenWhenBypassed()
    {
        static void Reject(ClipDefinition clip)
        {
            Assert.False(GeneratorLook.CanCapture(clip));
            Assert.Throws<InvalidDataException>(() => GeneratorLook.Capture(clip));
        }

        Assert.False(GeneratorLook.CanCapture(null));
        foreach (var kind in Enum.GetValues<SourceKind>().Where(kind => kind != SourceKind.Generator))
            Reject(new() { Kind = kind, Source = "Aurora" });
        Reject(new() { Source = GeneratorCatalog.LayersBelow });
        Reject(new() { Source = "Aurora " });
        Reject(new() { Source = "Aurora", OriginUrl = "https://example.invalid" });
        Reject(new() { Source = GeneratorCatalog.Color, TitleGraphic = new("Wrong source") });
        Reject(new() { Source = "Aurora", Fill = new() });
        Reject(Title() with { TitleGraphic = new("x") { Font = "file:///example.ttf#Family" } });
        Reject(Title() with { Effects = [new() { Amount = double.NaN }] });
        Reject(Title() with { Effects = [new() { Mix = double.PositiveInfinity }] });
        Reject(Title() with { Effects = [new() { DisplacementMap = new(null, "Rings") }] });
        foreach (var kind in new[] { EffectKind.IsfFilter, EffectKind.CubeLut, EffectKind.ImageMask,
            EffectKind.Displacement, EffectKind.HandCutout, EffectKind.DepthFocus, EffectKind.DepthMap })
            Reject(Title() with { Effects = [new() { Kind = kind, Enabled = false }] });
    }

    [Theory]
    [InlineData("format")]
    [InlineData("version")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("id")]
    [InlineData("resource")]
    [InlineData("path")]
    [InlineData("patch")]
    [InlineData("automation")]
    [InlineData("name")]
    [InlineData("pad")]
    [InlineData("blend")]
    [InlineData("font")]
    [InlineData("motion")]
    [InlineData("fill")]
    [InlineData("count")]
    [InlineData("null")]
    [InlineData("kind")]
    [InlineData("shader")]
    [InlineData("effectId")]
    [InlineData("amount")]
    [InlineData("mix")]
    [InlineData("matte")]
    [InlineData("choice")]
    [InlineData("key")]
    public async Task InvalidFilesFailBeforePreview(string field)
    {
        await GeneratorLook.Capture(Title()).SaveAsync(LookPath);
        var file = JsonNode.Parse(await File.ReadAllTextAsync(LookPath))!.AsObject();
        var stages = file["Effects"]!.AsArray();
        var effect = stages[0]!.AsObject();
        switch (field)
        {
            case "format": file["Format"] = "Fluxelier.OutputProfile"; break;
            case "version": file["Version"] = 2; break;
            case "missing": file.Remove("EffectsEnabled"); break;
            case "id": file["Id"] = Guid.NewGuid(); break;
            case "resource": file["ResourceId"] = Guid.NewGuid(); break;
            case "path": file["Source"] = @"C:\Media\clip.frag"; break;
            case "patch": file["Patch"] = new JsonObject(); break;
            case "automation": file["Automation"] = new JsonObject(); break;
            case "name": file["Name"] = "Bad\nname"; break;
            case "pad": file["PadColor"] = 128; break;
            case "blend": file["Blend"] = 0; break;
            case "font": file["Title"]!["Font"] = @"\\host\share\Open.ttf"; break;
            case "motion": file["Title"]!["MotionScale"] = .01; break;
            case "fill": file["Fill"] = new JsonObject(); break;
            case "count": while (stages.Count <= EffectCatalog.MaxPerChain) stages.Add(effect.DeepClone()); break;
            case "null": stages[0] = null; break;
            case "kind": effect["Kind"] = "IsfFilter"; break;
            case "shader": effect["Isf"] = new JsonObject(); break;
            case "effectId": effect["Id"] = Guid.NewGuid(); break;
            case "amount": effect["Amount"] = -1; break;
            case "mix": effect["Mix"] = 2; break;
            case "matte": effect["MixBlend"] = "LumaMatte"; break;
            case "choice": effect["Parameters"]!["shape"] = .26; break;
            case "key": effect["Parameters"]!["missing"] = .5; break;
        }
        var json = file.ToJsonString();
        if (field == "duplicate") json = "{\"Version\":1," + json[1..];
        await File.WriteAllTextAsync(LookPath, json);
        await Assert.ThrowsAsync<InvalidDataException>(() => GeneratorLook.LoadAsync(LookPath));
    }

    [Fact]
    public async Task ReadsAreBoundedAndCancellationKeepsTheLastCompleteLook()
    {
        await GeneratorLook.Capture(Title()).SaveAsync(LookPath);
        var next = GeneratorLook.Capture(Title() with { Name = "Second" });
        var cancelled = new CancellationToken(canceled: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.SaveAsync(LookPath, cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GeneratorLook.LoadAsync(LookPath, cancelled));
        Assert.Equal("Opening", (await GeneratorLook.LoadAsync(LookPath)).Name);
        Assert.Single(Directory.GetFiles(_directory));
        await next.SaveAsync(LookPath);
        Assert.Equal("Second", (await GeneratorLook.LoadAsync(LookPath)).Name);
        await File.WriteAllBytesAsync(LookPath, new byte[GeneratorLook.MaximumBytes + 1]);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => GeneratorLook.LoadAsync(LookPath));
        Assert.Contains("64 KiB", error.Message);
    }
}
