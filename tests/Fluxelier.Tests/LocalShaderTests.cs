using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class LocalShaderTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("fluxelier-local-shader-");
    public void Dispose() => _folder.Delete(recursive: true);

    private string Write(string code, string name = "Canvas.frag")
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllText(path, code);
        return path;
    }

    private const string Picture = "void main() { gl_FragColor = vec4(1.0); }";

    [Fact]
    public async Task EmbeddedControlsKeepTheirSourceAndDefaultsWithoutExternalFiles()
    {
        const string program = """
            #version 330 core
            // Credits belong with this file. uniform int pretend;
            uniform float speed = 3.0; uniform bool moving = true;
            uniform vec2 center = vec2(0.5, 0.25);
            uniform lowp vec4 shade = vec4(1., .2, .5, 1.);
            uniform vec3 tint = vec3(.1, .2, .3);
            uniform float u_time;
            in vec2 uv;
            layout(location = 0) out vec4 paint;
            void fill(out vec4 target) { target = vec4(tint, 1.0) * shade; }
            void main() { fill(paint); }
            """;
        var path = Write(program);
        var clip = MediaImport.FromFile(path);
        Assert.Equal("GLSL", ClipPresentation.TypeLabel(clip));
        var shader = Assert.Single(clip.Effects).Isf!;
        Assert.True(shader.FromGlsl);
        Assert.False(shader.NeedsImage);
        Assert.Equal(11, shader.Parameters.Length);
        Assert.Equal(3d, shader.Parameters[0].Maximum);
        Assert.Equal(.1875.ToString("0.####"), shader.Parameters[0].Format(.0625));
        Assert.Equal(.25.ToString("0.####"), shader.Parameters[3].Format(.25));
        Assert.Equal([1d, 1d, .5, .25, 1, .2, .5, 1, .1, .2, .3], shader.Parameters.Select(value => value.Default));
        Assert.Contains("Credits belong with this file.", shader.Code);
        Assert.Contains("void fill(out vec4 target)", shader.FragmentBody);
        Assert.DoesNotContain("#version", shader.FragmentBody);
        Assert.Equal(program, File.ReadAllText(path));

        var engine = new MixerEngine();
        Assert.True(engine.InsertClips(engine.Project.Layers[0].Id, 0, [clip]).Success);
        var package = Path.Combine(_folder.FullName, "portable.mixpack");
        await SessionPackage.ExportAsync(package, engine.Project, engine.Limits);
        File.Delete(path);
        var loaded = await SessionPackage.ImportAsync(package, Path.Combine(_folder.FullName, "into"), engine.Limits);
        var copy = loaded.Project.Layers[0].Clips[0]!;
        Assert.Equal("GLSL", ClipPresentation.TypeLabel(copy));
        Assert.Equal(shader.Code, copy.Effects[0].Isf!.Code);
        // The generator is a normal library resource. Neither it nor the stage references the original file.
        var resource = Assert.Single(loaded.Project.Resources);
        Assert.Equal(copy.ResourceId, resource.Id);
        Assert.Equal(SourceKind.Generator, resource.Kind);
        Assert.Equal(GeneratorCatalog.Color, resource.Source);
        Assert.Equal(resource.Source, copy.Source);
        Assert.DoesNotContain(path, copy.Effects[0].Isf!.Code);
    }

    [Theory]
    [InlineData("u_resolution", "vec2", "RENDERSIZE")]
    [InlineData("resolution", "vec3", "iResolution")]
    [InlineData("time", "float", "iTime")]
    [InlineData("u_delta", "float", "iTimeDelta")]
    [InlineData("u_frame", "int", "iFrame")]
    [InlineData("u_frame", "float", "float(iFrame)")]
    public void GlobalsUseTheRenderClockAndViewport(string name, string type, string expected)
    {
        var shader = LocalShader.ReadEffect(Write($"uniform {type} {name}; " + Picture));
        Assert.Empty(shader.Parameters);
        Assert.Contains($"#define {name} {expected}", shader.FragmentBody);
        Assert.Contains($"#undef {name}", shader.FragmentBody);
    }

    [Fact]
    public void ADeclaredImageBecomesTheInputOfAnAdjustment()
    {
        var file = Write("""
            #ifdef GL_ES
            precision mediump float;
            #endif
            varying vec2 v_texcoord;
            uniform sampler2D u_texture;
            void main(void) {
                gl_FragColor = texture2D(u_texture, v_texcoord);
            }
            """, "Source.glsl");
        var clip = MediaImport.FromFile(file);
        Assert.True(GeneratorCatalog.IsAdjustment(clip));
        var filter = LocalShader.ReadEffect(file);
        Assert.True(filter.NeedsImage);
        Assert.Empty(filter.Parameters);
        Assert.Contains("#define u_texture inputImage", filter.FragmentBody);
        Assert.Contains("#define texture fluxRead", filter.FragmentBody);
        Assert.DoesNotContain("precision mediump", filter.FragmentBody);
    }

    [Theory]
    [InlineData("uniform sampler2D imageA;", "sampler2D")]
    [InlineData("uniform sampler2D u_tex0; uniform sampler2D inputImage;", "sampler2D")]
    [InlineData("uniform sampler2D iChannel0;", "iChannel0")]
    [InlineData("uniform float u_resolution;", "u_resolution")]
    [InlineData("uniform vec3 tint = vec3(1., 2., 3.);", "literal values")]
    [InlineData("uniform float size = 1e500;", "finite number")]
    [InlineData("uniform float amount[4];", "arrays")]
    [InlineData("uniform bool repeatIt;uniform float repeatIt;", "Duplicate")]
    [InlineData("uniform mat4 matrix;", "mat4")]
    [InlineData("uniform vec2 mouse;", "mouse")]
    [InlineData("out vec4 extra;", "gl_FragColor")]
    [InlineData("#include \"private.glsl\"", "#include")]
    [InlineData("uniform vec4 gl_color;", "reserved")]
    [InlineData("uniform int number;", "uniform")]
    public void UnsupportedDeclarationsDoNotHideTheNextValidFile(string declaration, string hint)
    {
        var unsupported = Write(declaration + "\n" + Picture);
        var good = Write(Picture, "Fine.frag");
        var batch = MediaImport.PrepareBatch([unsupported, good]);
        Assert.Contains(hint, Assert.Single(batch.Errors));
        Assert.Equal("Fine", Assert.Single(batch.Clips).Name);
    }

    [Fact]
    public void ShadertoyAndIsfKeepTheirImportPaths()
    {
        var linked = Write("/* void main() {} */ void mainImage(out vec4 c, in vec2 p) { c=vec4(0.0); }");
        Assert.Equal(SourceKind.Shader, MediaImport.FromFile(linked).Kind);
        Assert.Throws<InvalidDataException>(() => LocalShader.ReadEffect(linked));
        Assert.Throws<InvalidDataException>(() => ShaderSourceRules.ValidateShadertoy(Picture));
        var isf = Write("/*{\"INPUTS\":[]}*/ " + Picture, "Stage.glsl");
        Assert.Equal("ISF", ClipPresentation.TypeLabel(MediaImport.FromFile(isf)));
        Assert.False(LocalShader.ReadEffect(isf).FromGlsl);
    }

    [Theory]
    [InlineData(".frag")]
    [InlineData(".glsl")]
    public void LargeLinkedSourcesCanTravelWithoutEmbeddingOrCompilingThem(string extension)
    {
        const string image = "void mainImage(out vec4 c, in vec2 p) { c=vec4(0.0); }";
        var padding = "\n/*" + new string('x', 170_000) + "*/";
        var linked = Write(image + padding, "Linked" + extension);
        var clip = MediaImport.FromFile(linked);
        Assert.Equal(SourceKind.Shader, clip.Kind);
        Assert.Equal(linked, clip.Source);
        Assert.Empty(clip.Effects);
        Assert.Throws<InvalidDataException>(() => LocalShader.ReadEffect(linked));
        var oversized = Write(Picture + padding, "Large" + extension);
        Assert.Throws<InvalidDataException>(() => MediaImport.FromFile(oversized));
    }

    [Fact]
    public void EmbeddedSourceAndControlsAreBounded()
    {
        var longSource = Write("//" + new string('A', IsfFilter.MaximumBytes) + "\n" + Picture);
        Assert.Throws<InvalidDataException>(() => MediaImport.FromFile(longSource));
        var tooMany = Write(string.Concat(Enumerable.Range(0, 11).Select(i => $"uniform vec4 color{i};")) + Picture);
        Assert.Contains("controls", Assert.Throws<InvalidDataException>(() => MediaImport.FromFile(tooMany)).Message);
    }
}
