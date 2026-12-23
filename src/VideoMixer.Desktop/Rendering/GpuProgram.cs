using Silk.NET.OpenGL;

namespace VideoMixer.Desktop.Rendering;

internal sealed class GpuProgram(GL gl, uint handle)
{
    public uint Handle { get; } = handle;
    public bool StandardDefaultsSet { get; set; }
    private readonly Dictionary<string, int> _uniforms = [];

    public int Uniform(string name) =>
        _uniforms.TryGetValue(name, out var location) ? location : _uniforms[name] = gl.GetUniformLocation(Handle, name);

    public static GpuProgram Compile(GL gl, string vertexSource, string fragmentSource)
    {
        uint vertex = 0, fragment = 0, program = 0;
        try
        {
            vertex = CompileStage(gl, ShaderType.VertexShader, vertexSource);
            fragment = CompileStage(gl, ShaderType.FragmentShader, fragmentSource);
            program = gl.CreateProgram();
            gl.AttachShader(program, vertex);
            gl.AttachShader(program, fragment);
            gl.LinkProgram(program);
            gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);
            if (linked == 0) throw new InvalidOperationException(gl.GetProgramInfoLog(program));
            return new(gl, program);
        }
        catch
        {
            if (program != 0) gl.DeleteProgram(program);
            throw;
        }
        finally
        {
            if (vertex != 0) gl.DeleteShader(vertex);
            if (fragment != 0) gl.DeleteShader(fragment);
        }
    }

    private static uint CompileStage(GL gl, ShaderType type, string source)
    {
        var shader = gl.CreateShader(type);
        try
        {
            gl.ShaderSource(shader, source);
            gl.CompileShader(shader);
            gl.GetShader(shader, ShaderParameterName.CompileStatus, out var compiled);
            if (compiled == 0) throw new InvalidOperationException(gl.GetShaderInfoLog(shader));
            return shader;
        }
        catch
        {
            gl.DeleteShader(shader);
            throw;
        }
    }
}
