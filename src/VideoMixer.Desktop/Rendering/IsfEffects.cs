using Silk.NET.OpenGL;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private const int MaximumIsfPrograms = 24;
    private readonly Dictionary<IsfFilter, GpuProgram?> _isfPrograms = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<IsfFilter> _usedIsf = new(ReferenceEqualityComparer.Instance);

    private int ApplyIsfFilter(int source, EffectDefinition effect, IsfFilter filter, double seconds)
    {
        var gl = _gl!;
        if (!_isfPrograms.TryGetValue(filter, out var program))
        {
            if (_isfPrograms.Count >= MaximumIsfPrograms)
            {
                var unused = _isfPrograms.Keys.FirstOrDefault(shader => !_usedIsf.Contains(shader));
                if (unused is null)
                {
                    RenderError ??= "Too many active ISF filters on this output.";
                    return source;
                }
                if (_isfPrograms.Remove(unused, out var retired) && retired is not null) gl.DeleteProgram(retired.Handle);
            }
            try { program = Compile(ShaderLibrary.Header(_es)+IsfShaders.Fragment(filter)); }
            catch (Exception error) { RenderError ??= filter.Name + " · " + error.Message; }
            _isfPrograms.Add(filter, program);
        }
        _usedIsf.Add(filter);
        if (program is null)
        {
            RenderError ??= filter.Name + " could not compile on this output.";
            return source;
        }
        var destination = source == 0 ? 1 : 0;
        BindTarget(destination);
        gl.Disable(EnableCap.Blend);
        Use(program,seconds);
        BindInput(Target(source).Texture);
        gl.Uniform1(program.Uniform("inputImage"),0);
        gl.Uniform1(program.Uniform("uAmount"),(float)effect.Amount);
        gl.Uniform1(program.Uniform("uMix"),(float)effect.Mix);
        foreach (var input in filter.Inputs)
        {
            var location = program.Uniform(input.Name);
            if (input.Type == IsfInputType.Color)
            {
                gl.Uniform4(location, (float)effect.Parameter(input.Parameters[0].Key), (float)effect.Parameter(input.Parameters[1].Key),
                    (float)effect.Parameter(input.Parameters[2].Key), (float)effect.Parameter(input.Parameters[3].Key));
                continue;
            }
            var value = effect.Parameter(input.Name);
            switch (input.Type)
            {
                case IsfInputType.Bool:
                    gl.Uniform1(location, value >= .5 ? 1 : 0);
                    break;
                case IsfInputType.Choice:
                    gl.Uniform1(location, input.Choices[(int)Math.Round(value*(input.Choices.Length-1))]);
                    break;
                case IsfInputType.Float:
                    var parameter = input.Parameters[0];
                    gl.Uniform1(location, (float)(parameter.Minimum+value*(parameter.Maximum-parameter.Minimum)));
                    break;
            }
        }
        Draw();
        LastEffectPasses++;
        return destination;
    }
}
