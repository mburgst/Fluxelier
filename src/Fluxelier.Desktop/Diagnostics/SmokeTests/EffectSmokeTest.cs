using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyEffectPipeline(Dictionary<string, object> checks, LayerState layer, string shaderFile)
    {
        var clip = layer.ActiveClip!;
        var clipAddress = new EffectAddress(EffectScope.Clip, layer.Id, clip.Id);
        var layerAddress = new EffectAddress(EffectScope.Layer, layer.Id);
        var masterAddress = new EffectAddress(EffectScope.Master);
        void Check(bool condition, string name, object? data = null)
        {
            if (!condition) throw new InvalidOperationException("Effect GPU test failed: " + name);
            checks[name] = data ?? true;
        }
        async Task<FrameProbe> Expect(double r, double g, double b, string name)
        {
            var probe = await _preview.ProbeAsync();
            Check(Math.Abs(probe.Red-r*255) < 3 && Math.Abs(probe.Green-g*255) < 3 && Math.Abs(probe.Blue-b*255) < 3,
                name, new { probe.Red, probe.Green, probe.Blue });
            return probe;
        }
        _engine.AddEffect(clipAddress, EffectKind.Invert);
        var brightness = _engine.AddEffect(layerAddress, EffectKind.Brightness)!;
        _engine.Execute(new(ControlAction.EffectParameter, EffectId: brightness.Id), .25);
        _engine.AddEffect(masterAddress, EffectKind.Invert);
        await Expect(.6,.9,.75,"Clip → layer → master order");
        var output = await _outputSurface!.ProbeAsync();
        Check(Math.Abs(output.Red-.6*255) < 3 && Math.Abs(output.Green-.9*255) < 3, "Effect chain reaches external output");
        _engine.SetChainEnabled(masterAddress, false);
        await Expect(.4,.1,.25,"Master chain bypass");
        _engine.SetChainEnabled(layerAddress, false);
        await Expect(.8,.2,.5,"Layer chain bypass");
        var invertClip = clip.Effects[0];
        _engine.Execute(new(ControlAction.EffectMix, EffectId: invertClip.Id), .5);
        await Expect(.5,.5,.5,"Effect wet/dry interpolation");
        _engine.Execute(new(ControlAction.EffectMix, EffectId: invertClip.Id), 1);
        var second = clip with { Id = Guid.NewGuid(), Effects = [] };
        _engine.SetClip(layer.Id, 1, second);
        _engine.SetChainEnabled(layerAddress, true);
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
        await Expect(.1,.4,.25,"Other clip inherits only its layer effects");
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        await Expect(.4,.1,.25,"Launching clip restores its own chain");

        _engine.SetChainEnabled(clipAddress, false); _engine.SetChainEnabled(layerAddress, false);
        _engine.SetChainEnabled(masterAddress, true); _engine.ReplaceEffects(masterAddress, []);
        var gain = _engine.AddEffect(masterAddress, EffectKind.Brightness)!;
        _engine.Execute(new(ControlAction.EffectParameter, EffectId: gain.Id), .25);
        var invert = _engine.AddEffect(masterAddress, EffectKind.Invert)!;
        await Expect(.9,.6,.75,"Brightness then invert");
        _engine.MoveEffect(masterAddress, invert.Id, -1);
        await Expect(.4,.1,.25,"Reordered invert then brightness");
        var midi = new MidiMessage("GPU test controller", MidiMessageKind.ControlChange, 0, 17, 0);
        _engine.Bind(midi, new(ControlAction.EffectMix, EffectId: invert.Id));
        _engine.ApplyMappedMidi(midi);
        await Expect(.1,.4,.25,"MIDI mix changes reordered effect");
        _engine.ReplaceEffects(masterAddress, []);
        foreach (var descriptor in EffectCatalog.All)
        {
            var effect = _engine.AddEffect(masterAddress, descriptor.Kind)!;
            if (effect.Kind == EffectKind.BeatStutter)
                _engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: "hold"), 1);
            await _preview.ProbeAsync();
            // Particles compare two images at least 1/30 s apart. A frame in between draws none yet.
            for (var attempt = 0; effect.Kind == EffectKind.MotionParticles && _preview.LastEffectPasses < 2 && attempt < 30; attempt++)
                await _preview.ProbeAsync();
            var passes = _preview.LastEffectPasses;
            var expectedPasses = descriptor.Kind switch
            {
                EffectKind.HandCutout or EffectKind.ImageMask or EffectKind.HslColorMixer or EffectKind.ColorCurves or EffectKind.CubeLut or EffectKind.Displacement
                    or EffectKind.IsfFilter => passes == 0,
                EffectKind.Bloom or EffectKind.Halation or EffectKind.TiltShift => passes == 4,
                EffectKind.PixelSorting => passes == 3,
                EffectKind.AnamorphicStreaks => passes == 5,
                EffectKind.LightRays => passes == 3,
                EffectKind.ImageParticles or EffectKind.LumaMesh => passes == 2,
                EffectKind.MotionParticles => passes is 2 or 3,
                _ when TemporalEffects.Supports(descriptor.Kind) => passes is 1 or 2,
                // The solid-color fixture can still be waiting for a usable depth map.
                // The Spout/depth scenario verifies completed inference and actual pixels.
                _ when ModelDepthEffects.Supports(descriptor.Kind) => passes is 0 or 1,
                _ => passes == 1
            };
            Check(_preview.RenderError is null && expectedPasses, "GPU effect " + descriptor.Name);
            _engine.Execute(new(ControlAction.EffectEnabled, EffectId: effect.Id));
            await Expect(.2,.8,.5,"Bypass " + descriptor.Name);
            Check(_preview.LastEffectPasses == 0, "Disabled pass skipped " + descriptor.Name);
            _engine.RemoveEffect(masterAddress, effect.Id);
        }

        // Live shader replacement and transparent effect inputs must recover without stale pixels.
        // The tile preview reads the same file in the background.
        static async Task Unlocked(Action change)
        {
            for (var attempt = 0; ; attempt++)
            {
                try { change(); return; }
                catch (IOException) when (attempt < 50) { await Task.Delay(20); }
            }
        }
        Task Shader(string body) => Unlocked(() => File.WriteAllText(shaderFile, "void mainImage(out vec4 c, in vec2 p) { " + body + " }"));
        await Shader("c = vec4(0.2, 0.8, 0.5, 0.0);");
        await Task.Delay(650);
        _engine.AddEffect(masterAddress, EffectKind.Invert);
        _engine.SetChainEnabled(clipAddress, true); _engine.SetChainEnabled(masterAddress, false);
        await Expect(0,0,0,"Clip invert preserves transparent alpha");
        await Shader("c = invalidIdentifier;");
        await Task.Delay(650);
        await _preview.ProbeAsync();
        Check(_preview.RenderError is not null, "Invalid shader hot reload reports compiler error");
        await Shader("c = vec4(0.2, 0.8, 0.5, 1.0);");
        await Task.Delay(650); _engine.SetChainEnabled(clipAddress, false);
        await Expect(.2,.8,.5,"Shader file hot reload restores pixels");
        Check(_preview.RenderError is null, "Corrected shader recovers without restart");
        await Unlocked(() => File.Delete(shaderFile));
        await Task.Delay(1000);
        await Expect(.2,.8,.5,"Running shader keeps its picture while its file is unavailable");
        Check(_preview.RenderError is null, "Unavailable shader file does not interrupt a compiled shader");
        await Shader("c = vec4(0.6, 0.3, 0.1, 1.0);");
        await Task.Delay(1000);
        await Expect(.6,.3,.1,"Returned shader file reloads");
        await Shader("c = vec4(0.2, 0.8, 0.5, 1.0);");
        await Task.Delay(1000);
        await Expect(.2,.8,.5,"Shader file returns to its original pixels");

        // Spatial operations must run on the previous stage, rather than on the original source.
        var spatial = Path.Combine(Path.GetDirectoryName(shaderFile)!, "spatial.frag");
        // Keep headroom on both sides of the edge so Sharpen remains observable after SDR clamping.
        await File.WriteAllTextAsync(spatial,"void mainImage(out vec4 c, in vec2 p) { vec2 uv=p/iResolution.xy; c=vec4(uv.x,uv.y,mix(.2,.8,step(.4,uv.x)),1.0); }");
        _engine.SetClip(layer.Id, 2, MediaImport.FromFile(spatial)); _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 2));
        _engine.ReplaceEffects(masterAddress, []); _engine.SetChainEnabled(masterAddress, true);
        var rotation = _engine.AddEffect(masterAddress, EffectKind.Rotate)!;
        _engine.Execute(new(ControlAction.EffectParameter, EffectId: rotation.Id), .61);
        var mirror = _engine.AddEffect(masterAddress, EffectKind.Mirror)!;
        var before = await _preview.ProbeAsync();
        _engine.MoveEffect(masterAddress, mirror.Id, -1);
        var after = await _preview.ProbeAsync();
        Check(before.Fingerprint != after.Fingerprint, "Spatial effect order changes rendered pixels");
        _engine.ReplaceEffects(masterAddress, []);
        var unfiltered = await _preview.ProbeAsync();
        foreach (var kind in new[] { EffectKind.ChromaticAberration, EffectKind.Halftone, EffectKind.Scanlines,
            EffectKind.Sepia, EffectKind.Solarize, EffectKind.Sharpen, EffectKind.Twirl, EffectKind.WaveDistortion })
        {
            var effect = _engine.AddEffect(masterAddress,kind)!;
            var filtered = await _preview.ProbeAsync();
            Check(filtered.Fingerprint != unfiltered.Fingerprint, "Effect changes image: " + kind);
            _engine.Execute(new(ControlAction.EffectMix, EffectId: effect.Id),0);
            Check((await _preview.ProbeAsync()).Fingerprint == unfiltered.Fingerprint, "Zero wet mix restores image: " + kind);
            _engine.RemoveEffect(masterAddress,effect.Id);
        }
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
    }
}
