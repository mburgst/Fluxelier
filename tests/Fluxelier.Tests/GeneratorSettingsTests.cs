using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class GeneratorSettingsTests
{
    private static ClipDefinition Generator(string name) => new() { Name = name, Kind = SourceKind.Generator, Source = name };

    private static (MixerEngine Engine, LayerState Layer, ClipDefinition Clip) With(string generator)
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, Generator(generator));
        return (engine, layer, layer.Clips[0]!);
    }

    [Fact]
    public void OnlyTheTextGeneratorTakesSeveralLines()
    {
        var text = new TitleGraphic("one\ntwo\r\nthree\n");
        Assert.True(text.IsValidFor(Generator(GeneratorCatalog.Text)));
        Assert.Equal(["one", "two", "three"], text.Lines);
        Assert.False(text.IsValidFor(Generator(GeneratorCatalog.LowerThird)));
        Assert.False(text.IsValidFor(Generator(GeneratorCatalog.Countdown)));
        Assert.False(new TitleGraphic(" \n ").IsValidFor(Generator(GeneratorCatalog.Text)));
        Assert.False(new TitleGraphic("tab\there").IsValidFor(Generator(GeneratorCatalog.Text)));
        Assert.True(new TitleGraphic(new string('a', TitleGraphic.MaximumTextCharacters)).IsValidFor(Generator(GeneratorCatalog.Text)));
        Assert.False(new TitleGraphic(new string('a', TitleGraphic.MaximumTextCharacters + 1)).IsValidFor(Generator(GeneratorCatalog.Text)));
        Assert.False(new TitleGraphic(string.Join('\n', Enumerable.Repeat("x", TitleGraphic.MaximumLines + 1))).IsValidFor(Generator(GeneratorCatalog.Text)));
    }

    [Fact]
    public void EveryGeneratorKnowsItsMotions()
    {
        foreach (var name in new[] { GeneratorCatalog.Text, GeneratorCatalog.Countdown, GeneratorCatalog.LowerThird })
            foreach (var motion in Enum.GetValues<TitleMotion>())
                Assert.Equal(TitleGraphic.MotionsFor(name).Contains(motion), new TitleGraphic("text") { Motion = motion }.IsValidFor(Generator(name)));
        Assert.Equal([.25, 1, 4], new[] { 0, .5, 1 }.Select(speed => new TitleGraphic("a") { Speed = speed }.SpeedFactor));
    }

    [Theory]
    [InlineData(.2, 0, .5)] [InlineData(5, 0, .5)] [InlineData(double.NaN, 0, .5)] [InlineData(1, .7, .5)] [InlineData(1, 0, 1.1)]
    public void ValuesOutsideTheirRangeAreRefused(double size, double x, double speed) =>
        Assert.False(new TitleGraphic("text") { Size = size, X = x, Speed = speed }.IsValidFor(Generator(GeneratorCatalog.Text)));

    [Fact]
    public void TypingIsOneStepInTheHistory()
    {
        var (engine, layer, clip) = With(GeneratorCatalog.Text);
        engine.ClearHistory();
        foreach (var typed in new[] { "F", "Fl", "Flu" })
            Assert.True(engine.SetTitleGraphic(layer.Id, clip, clip.TitleGraphic, new(typed), "title:text"));
        Assert.Equal(("Flu", 1), (clip.TitleGraphic!.Text, engine.UndoCount));
        Assert.False(engine.SetTitleGraphic(layer.Id, clip, null, new("late")));
        engine.Undo();
        Assert.Null(clip.TitleGraphic);
        engine.Redo();
        Assert.Equal("Flu", clip.TitleGraphic!.Text);
        engine.SetPerformanceLocked(true);
        Assert.False(engine.SetTitleGraphic(layer.Id, clip, clip.TitleGraphic, new("locked")));
    }

    [Fact]
    public void AColorClipKeepsItsColors()
    {
        var (engine, layer, clip) = With(GeneratorCatalog.Color);
        Assert.Equal(new ColorFill(), ColorFill.For(clip));
        var fill = new ColorFill(0x112233, 0xAABBCC, FillShape.Linear, 45);
        Assert.True(engine.SetColorFill(layer.Id, clip, fill));
        Assert.Equal(fill, ProjectStorage.CreateSnapshot(engine.Project).Layers[0].Clips[0]!.Fill);
        Assert.False(engine.SetColorFill(layer.Id, clip, fill with { Color = 0x1000000 }));
        Assert.False(engine.SetColorFill(layer.Id, clip, fill with { Angle = 400 }));
        engine.Undo();
        Assert.Null(clip.Fill);
        var (_, other, rings) = With("Rings");
        Assert.False(engine.SetColorFill(other.Id, rings, fill));
    }

    [Fact]
    public void AllSettingsOfATextSurviveSaving()
    {
        var (engine, layer, clip) = With(GeneratorCatalog.Text);
        var graphic = new TitleGraphic("one\ntwo", "three", Color: 0x336699, Alignment: TitleAlignment.Right)
        { Font = "Georgia", Light = true, Look = TitleLook.Outline, Motion = TitleMotion.Credits, Size = 2.5, X = -.25, Y = .1, Speed = .8 };
        Assert.True(engine.SetTitleGraphic(layer.Id, clip, null, graphic));
        Assert.Equal(graphic, ProjectStorage.CreateSnapshot(engine.Project).Layers[0].Clips[0]!.TitleGraphic);
    }

    private const string Rings = """
        /*{ "ISFVSN": "2", "DESCRIPTION": "rings", "INPUTS": [
            { "NAME": "center", "TYPE": "point2D", "DEFAULT": [0.5, 20], "MIN": [0, 10], "MAX": [1, 30] },
            { "NAME": "hit", "TYPE": "event" },
            { "NAME": "far", "TYPE": "float", "DEFAULT": 9, "MIN": 0, "MAX": 4 },
            { "NAME": "free", "TYPE": "float", "DEFAULT": 3 },
            { "NAME": "count", "TYPE": "long", "MIN": 2, "MAX": 5, "DEFAULT": 3 },
            { "NAME": "tint", "TYPE": "color", "DEFAULT": [1, 0.5, 0] }, ] }*/
        #version 120
        #define TWICE(x) (2.0 * (x))
        void main() { if (length(isf_FragNormCoord - center) > TWICE(0.2)) discard; gl_FragColor = tint; }
        """;

    [Fact]
    public void AnIsfShaderWithoutAPictureIsAGenerator()
    {
        var shader = new IsfFilter("Rings", Rings);
        Assert.False(shader.NeedsImage);
        Assert.Equal([IsfInputType.Point, IsfInputType.Bool, IsfInputType.Float, IsfInputType.Float, IsfInputType.Choice, IsfInputType.Color], shader.Inputs.Select(input => input.Type));
        Assert.Equal(["center.X", "center.Y"], shader.Inputs[0].Parameters.Select(parameter => parameter.Key));
        Assert.Equal([.5, .5], shader.Inputs[0].Parameters.Select(parameter => parameter.Default));
        Assert.Equal((1d, 4d), (shader.Inputs[2].Parameters[0].Default, shader.Inputs[2].Parameters[0].Maximum));
        Assert.Equal((1d, 3d), (shader.Inputs[3].Parameters[0].Default, shader.Inputs[3].Parameters[0].Maximum));
        Assert.Equal([2, 3, 4, 5], shader.Inputs[4].Choices.ToArray());
        Assert.Equal(1 / 3d, shader.Inputs[4].Parameters[0].Default, 9);
        Assert.Equal([1, .5, 0, 1], shader.Inputs[5].Parameters.Select(parameter => parameter.Default));
        Assert.DoesNotContain("#version", shader.FragmentBody);
        Assert.Contains("#define TWICE", shader.FragmentBody);
    }

    [Theory]
    [InlineData("""{"INPUTS":[{"NAME":"startImage","TYPE":"image"},{"NAME":"endImage","TYPE":"image"}]}""", "transition")]
    [InlineData("""{"INPUTS":[{"NAME":"inputImage","TYPE":"image"},{"NAME":"mask","TYPE":"image"}]}""", "second picture")]
    [InlineData("""{"INPUTS":[{"NAME":"wave","TYPE":"audio"}]}""", "sound")]
    [InlineData("""{"PASSES":[{"TARGET":"buffer","PERSISTENT":true}]}""", "passes")]
    [InlineData("""{"IMPORTED":{"noise":{"PATH":"noise.png"}}}""", "pictures of its own")]
    [InlineData("""{"INPUTS":[{"NAME":"gl_bad","TYPE":"float"}]}""", "identifiers")]
    [InlineData("""{"INPUTS":[{"NAME":"a","TYPE":"cube"}]}""", "unknown kind")]
    public void UnsupportedIsfShadersSayWhy(string header, string reason) =>
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => new IsfFilter("Test", $"/*{header}*/ void main() {{ gl_FragColor = vec4(1.0); }}")).Message);

    [Fact]
    public void IsfFilesBecomeClipsThatCarryTheirShader()
    {
        var folder = Directory.CreateTempSubdirectory("fluxelier-isf-").FullName;
        try
        {
            string Write(string name, string text) { var path = Path.Combine(folder, name); File.WriteAllText(path, text); return path; }
            var generator = MediaImport.FromFile(Write("Rings.fs", Rings));
            Assert.Equal(("Rings", SourceKind.Generator, GeneratorCatalog.Color, 0u), (generator.Name, generator.Kind, generator.Source, generator.Fill!.Color));
            Assert.Same(generator.Effects[0], GeneratorCatalog.DrawnBy(generator));
            Assert.Equal("ISF", ClipPresentation.TypeLabel(generator));

            const string filter = """/*{"ISFVSN":"2","INPUTS":[{"NAME":"inputImage","TYPE":"image"}]}*/ varying vec2 side; void main() { gl_FragColor = IMG_NORM_PIXEL(inputImage, side); }""";
            Write("Shift.vs", "varying vec2 side; void main() { isf_vertShaderInit(); side = isf_FragNormCoord + 0.1; }");
            var adjustment = MediaImport.FromFile(Write("Shift.fs", filter));
            Assert.True(GeneratorCatalog.IsAdjustment(adjustment));
            Assert.Null(GeneratorCatalog.DrawnBy(adjustment));
            Assert.Contains("side = isf_FragNormCoord", adjustment.Effects[0].Isf!.Vertex);

            Assert.Equal(SourceKind.Generator, MediaImport.FromFile(Write("also.frag", Rings)).Kind);
            Assert.Equal(SourceKind.Shader, MediaImport.FromFile(Write("toy.glsl", "/* no header */ void mainImage(out vec4 c, in vec2 p) { c = vec4(1.0); }")).Kind);

            var engine = new MixerEngine();
            var layer = engine.Project.Layers[0];
            Assert.True(engine.InsertClips(layer.Id, 0, [generator, adjustment]).Success);
            var saved = ProjectStorage.CreateSnapshot(engine.Project).Layers[0].Clips;
            Assert.Equal(Rings, saved[0]!.Effects[0].Isf!.Code);
            Assert.Equal(adjustment.Effects[0].Isf!.Vertex, saved[1]!.Effects[0].Isf!.Vertex);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Theory]
    [InlineData("5:00", 300)] [InlineData(" 90 ", 90)] [InlineData("0:01", 1)] [InlineData("99:59", 5999)]
    [InlineData("0", null)] [InlineData("100:00", null)] [InlineData("1:2:3", null)] [InlineData("-5", null)] [InlineData("", null)]
    public void ACountdownReadsMinutesAndSeconds(string text, int? seconds) => Assert.Equal(seconds, TitleGraphic.ReadTime(text));
}
