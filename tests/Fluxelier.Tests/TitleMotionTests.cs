using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class TitleMotionTests
{
    private static ClipDefinition Generator(string source) => new() { Name = source, Kind = SourceKind.Generator, Source = source };

    private static (MixerEngine Engine, LayerState Layer, ClipDefinition Clip) WithText()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, Generator(GeneratorCatalog.Text));
        return (engine, layer, layer.Clips[0]!);
    }

    [Theory]
    [InlineData(TitleMotion.ScaleUp, .25, 1)]
    [InlineData(TitleMotion.ScaleDown, 1, .25)]
    [InlineData(TitleMotion.Bounce, .25, 1)]
    public void TheClipClockDrivesOneMotionAndAnOptionalSmoothReturn(TitleMotion motion, double start, double end)
    {
        var title = new TitleGraphic("Stage") { Motion = motion, MotionSeconds = 2, MotionScale = .25, Size = 3, Speed = 0 };
        Assert.True(title.IsScaleMotion);
        Assert.True(title.IsValidFor(Generator(GeneratorCatalog.Text)));
        Assert.False(title.IsValidFor(Generator(GeneratorCatalog.Countdown)));
        Assert.False(title.IsValidFor(Generator(GeneratorCatalog.LowerThird)));
        Assert.Equal(start, title.ScaleAt(-1));
        Assert.Equal(start, title.ScaleAt(0));
        Assert.Equal(end, title.ScaleAt(2));
        Assert.Equal(end, title.ScaleAt(60));
        Assert.Equal(title.ScaleAt(.3), (title with { Speed = 1, Size = .5 }).ScaleAt(.3));
        if (motion != TitleMotion.Bounce) Assert.Equal(.625, title.ScaleAt(1));

        var loop = title with { MotionLoop = true };
        Assert.Equal(end, loop.ScaleAt(2));
        Assert.Equal(.625, loop.ScaleAt(3));
        Assert.Equal(start, loop.ScaleAt(4));
        Assert.Equal(loop.ScaleAt(.5), loop.ScaleAt(7200.5));
        for (var i = 0; i <= 400; i++) Assert.InRange(loop.ScaleAt(i / 100d), .25, 1);
    }

    [Fact]
    public void EachReboundIsSmallerAndOnlyTheNewMotionsChangeTheScale()
    {
        var bounce = new TitleGraphic("Stage") { Motion = TitleMotion.Bounce };
        Assert.Equal(1d, bounce.ScaleAt(.2), 10);
        Assert.Equal(1d, bounce.ScaleAt(.6), 10);
        Assert.InRange(bounce.ScaleAt(.4), .51, .85);
        Assert.InRange(bounce.ScaleAt(.8), .9, .999);
        Assert.Equal(1d, (bounce with { MotionScale = 1 }).ScaleAt(.4));
        foreach (var motion in Enum.GetValues<TitleMotion>().Where(value => (int)value <= (int)TitleMotion.Credits))
        {
            var other = bounce with { Motion = motion, MotionLoop = true };
            Assert.False(other.IsScaleMotion);
            Assert.Equal(1d, other.ScaleAt(.4));
        }
    }

    [Theory]
    [InlineData(.099, .5)]
    [InlineData(30.01, .5)]
    [InlineData(double.NaN, .5)]
    [InlineData(1, .099)]
    [InlineData(1, 1.01)]
    [InlineData(1, double.PositiveInfinity)]
    public void InvalidTimingAndScaleCannotEnterAnEditOrASet(double seconds, double scale)
    {
        var (engine, layer, clip) = WithText();
        engine.ClearHistory();
        var invalid = new TitleGraphic("Stage") { Motion = TitleMotion.ScaleUp, MotionSeconds = seconds, MotionScale = scale };
        Assert.False(engine.SetTitleGraphic(layer.Id, clip, null, invalid));
        Assert.Null(clip.TitleGraphic);
        Assert.Equal(0, engine.UndoCount);
        clip.TitleGraphic = invalid;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(engine.Project, engine.Limits));
    }

    [Fact]
    public void EditingAPausedTitleRetainsTheClockAndUndoNeverRestartsIt()
    {
        var (engine, layer, clip) = WithText();
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        Assert.True(layer.Paused);
        var revision = layer.PlaybackRevision;
        engine.ClearHistory();
        var animation = new TitleGraphic("North") { Motion = TitleMotion.Bounce, MotionScale = .1, MotionSeconds = 30 };
        Assert.True(engine.SetTitleGraphic(layer.Id, clip, null, animation));
        Assert.False(engine.SetTitleGraphic(layer.Id, clip, null, animation with { MotionLoop = true }));
        Assert.Equal(1, engine.UndoCount);
        Assert.True(engine.Undo());
        Assert.Null(clip.TitleGraphic);
        Assert.Same(clip, layer.ActiveClip);
        Assert.True(layer.Paused);
        Assert.Equal(revision, layer.PlaybackRevision);
        engine.StopAll();
        Assert.True(engine.Redo());
        Assert.Equal(animation, clip.TitleGraphic);
        Assert.Null(layer.ActiveClip);
    }

    [Theory]
    [InlineData(TitleMotion.Credits, TitleMotion.Credits)]
    [InlineData(TitleMotion.Bounce, TitleMotion.Still)]
    public void Schema51KeepsTheOriginalMotionAndDiscardsNewSettings(TitleMotion motion, TitleMotion expected)
    {
        var (engine, layer, clip) = WithText();
        var initial = new TitleGraphic("Stage") { Motion = motion, Speed = .8, Size = 2, X = .1, Look = TitleLook.Shadow };
        Assert.True(engine.SetTitleGraphic(layer.Id, clip, null, initial with { MotionSeconds = .1, MotionScale = .9, MotionLoop = true }));
        var old = ProjectStorage.CreateSnapshot(engine.Project);
        old.Version = 51;
        ProjectStorage.Validate(old, engine.Limits);
        Assert.Equal(initial with { Motion = expected }, old.Layers[0].Clips[0]!.TitleGraphic);
        old.Version = 51;
        old.Layers[0].Clips[0]!.TitleGraphic = initial with { Motion = (TitleMotion)127 };
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(old, engine.Limits));
    }

    [Fact]
    public async Task SessionsAndPortableSetsPreserveTheSelectedAnimation()
    {
        var (engine, layer, clip) = WithText();
        var title = new TitleGraphic("North\nStage", "Friday", Alignment: TitleAlignment.Right)
        {
            Motion = TitleMotion.ScaleDown, MotionLoop = true, MotionSeconds = 3.25, MotionScale = .35, Speed = .9
        };
        Assert.True(engine.SetTitleGraphic(layer.Id, clip, null, title));
        var folder = Directory.CreateTempSubdirectory("fluxelier-title-motion-");
        try
        {
            var path = Path.Combine(folder.FullName, "title.mix.json");
            var package = Path.Combine(folder.FullName, "title.mixpack");
            await ProjectStorage.SaveAsync(path, engine.Project);
            var loaded = await ProjectStorage.LoadAsync(path, engine.Limits);
            Assert.Equal(title, loaded.Layers[0].Clips[0]!.TitleGraphic);
            await SessionPackage.ExportAsync(package, engine.Project, engine.Limits);
            var restored = await SessionPackage.ImportAsync(package, Path.Combine(folder.FullName, "media"), engine.Limits);
            Assert.Equal(title, restored.Project.Layers[0].Clips[0]!.TitleGraphic);
        }
        finally { folder.Delete(recursive: true); }
    }
}
