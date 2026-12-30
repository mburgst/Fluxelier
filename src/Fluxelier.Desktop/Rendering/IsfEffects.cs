using Silk.NET.OpenGL;
using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private const int MaximumIsfPrograms = 24;
    private readonly Dictionary<IsfFilter, GpuProgram?> _isfPrograms = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<IsfFilter> _usedIsf = new(ReferenceEqualityComparer.Instance);

    private GpuProgram? IsfProgram(IsfFilter filter)
    {
        if (!_isfPrograms.TryGetValue(filter, out var program))
        {
            if (_isfPrograms.Count >= MaximumIsfPrograms)
            {
                var unused = _isfPrograms.Keys.FirstOrDefault(shader => !_usedIsf.Contains(shader));
                if (unused is null)
                {
                    RenderError ??= "Too many active ISF shaders on this output.";
                    return null;
                }
                if (_isfPrograms.Remove(unused, out var retired) && retired is not null) _gl!.DeleteProgram(retired.Handle);
            }
            try { program = CompileIsf(filter); }
            catch (Exception error) { RenderError ??= filter.Name + " · " + error.Message; }
            _isfPrograms.Add(filter, program);
        }
        _usedIsf.Add(filter);
        if (program is null) RenderError ??= filter.Name + " could not compile on this output.";
        return program;
    }

    private GpuProgram CompileIsf(IsfFilter filter) => Compile(ShaderLibrary.Header(_es) + IsfShaders.Fragment(filter),
        IsfShaders.Vertex(filter) is { } vertex ? ShaderLibrary.Header(_es) + vertex : null);

    private int ApplyIsfFilter(int source, EffectDefinition effect, IsfFilter filter, double seconds)
    {
        if (IsfProgram(filter) is not { } program) return source;
        var destination = source == 0 ? 1 : 0;
        // A shader can leave out fragments, so nothing of an earlier picture may remain.
        BindTarget(destination, clear: true);
        _gl!.Disable(EnableCap.Blend);
        Use(program, seconds);
        BindInput(Target(source).Texture);
        BindIsf(program, effect, filter);
        Draw();
        LastEffectPasses++;
        return destination;
    }

    private void BindIsf(GpuProgram program, EffectDefinition effect, IsfFilter filter)
    {
        var gl = _gl!;
        gl.Uniform1(program.Uniform("fluxImage"), 0);
        gl.Uniform1(program.Uniform("uAmount"), (float)effect.Amount);
        gl.Uniform1(program.Uniform("uMix"), (float)effect.Mix);
        gl.Uniform1(program.Uniform("uEffectBlend"), (int)effect.MixBlend);
        foreach (var input in filter.Inputs)
        {
            var location = program.Uniform(input.Name);
            float Real(int index)
            {
                var parameter = input.Parameters[index];
                return (float)(parameter.Minimum + effect.Parameter(parameter.Key) * (parameter.Maximum - parameter.Minimum));
            }
            switch (input.Type)
            {
                case IsfInputType.Bool: gl.Uniform1(location, effect.Parameter(input.Name) >= .5 ? 1 : 0); break;
                case IsfInputType.Choice: gl.Uniform1(location, input.Choices[(int)Math.Round(effect.Parameter(input.Name) * (input.Choices.Length - 1))]); break;
                case IsfInputType.Float: gl.Uniform1(location, Real(0)); break;
                case IsfInputType.Point: gl.Uniform2(location, Real(0), Real(1)); break;
                case IsfInputType.Color:
                    // The range of a channel is only there for its display in percent.
                    float Channel(int index) => (float)effect.Parameter(input.Parameters[index].Key);
                    gl.Uniform4(location, Channel(0), Channel(1), Channel(2), Channel(3));
                    break;
            }
        }
    }
}
