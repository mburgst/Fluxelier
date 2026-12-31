using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private bool _recordingAlpha;

    // Run before opening the encoder and again on each recorded frame. Processing a finished
    // opaque mix as transparent would change what master effects and adjustments see.
    internal string? AlphaRecordingIssue()
    {
        var project = engine.Project;
        if (project.Mode != SetMode.Vj) return "Alpha needs VJ mode. Choose ProRes 422 for a presentation.";
        if (project.MasterEffectsEnabled && project.MasterEffects.Count != 0)
            return "Bypass Master effects or choose ProRes 422.";
        var show = project.Show;
        if (show.CrossfadeEnabled && (show.A.EffectsEnabled && show.A.Effects.Count != 0 ||
            show.B.EffectsEnabled && show.B.Effects.Count != 0))
            return "Bypass A/B bus effects or choose ProRes 422.";
        // These treatments use the finished bus alpha for their RGB, or expose opaque black
        // while moving between buses. Per-layer transitions operate on the original sources.
        if (show.CrossfadeEnabled && show.Mix.Style is TransitionStyle.Negative or TransitionStyle.Flash or
            TransitionStyle.Burn or TransitionStyle.Dip or TransitionStyle.Zoom or TransitionStyle.Inset or TransitionStyle.FlyIn)
            return $"A/B {TransitionCatalog.Get(show.Mix.Style).Name} needs opaque video. Choose Dissolve or ProRes 422.";
        foreach (var layer in project.Layers)
            if ((layer.ActiveClip is { } clip && GeneratorCatalog.IsAdjustment(clip) ||
                layer.Transition is { } outgoing && GeneratorCatalog.IsAdjustment(outgoing.Clip)) && !project.Hides(layer))
                return "Stop adjustment clips or choose ProRes 422.";
        return null;
    }

    private void PresentRecordingAlpha(uint source, int x, int y, int width, int height)
    {
        if (engine.Project.Blackout) return; // Export target was cleared to opaque black.
        const string key = "recording:alpha";
        // Undo premultiplication after interpolation. Additive blends may carry more light
        // than source-over coverage can represent, so extend alpha just enough for straight RGB.
        if (!_programs.TryGetValue(key, out var program))
            _programs[key] = program = Compile(ShaderLibrary.Header(_es) + """
                in vec2 vUv;
                out vec4 outputColor;
                uniform sampler2D uTexture;
                uniform float uMaster;
                void main() {
                    vec4 c=texture(uTexture,vUv);
                    float a=max(c.a,max(c.r,max(c.g,c.b)));
                    outputColor=a>0.0 ? vec4(c.rgb*(uMaster/a),a) : vec4(0.0);
                }
                """);
        _gl!.Viewport(x, y, (uint)width, (uint)height);
        Use(program, 0);
        BindInput(source);
        _gl.Uniform1(program.Uniform("uMaster"), OutputMaster);
        Draw();
    }
}
