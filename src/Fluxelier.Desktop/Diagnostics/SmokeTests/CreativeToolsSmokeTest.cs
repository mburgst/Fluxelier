using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyCreativeTools(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name, object? data = null)
        {
            if (!condition) throw new IOException($"Creative tools: {name} {data} {_preview.RenderError}");
            checks[name] = data ?? true;
        }

        var fixture = new MixerEngine();
        fixture.SeedDemo();
        var layer = fixture.Project.Layers[0];
        var mattePath = Path.Combine(directory, "alpha-contour.frag");
        var solidPath = Path.Combine(directory, "grading.frag");
        var movingPath = Path.Combine(directory, "freeze.frag");
        await File.WriteAllTextAsync(mattePath, "void mainImage(out vec4 c, in vec2 p) { float x=p.x/iResolution.x; c=vec4(1.,0.,0.,step(.45,x)*step(x,.55)); }");
        await File.WriteAllTextAsync(solidPath, "void mainImage(out vec4 c, in vec2 p) { c=vec4(.2,.45,.8,1.); }");
        await File.WriteAllTextAsync(movingPath, "void mainImage(out vec4 c, in vec2 p) { c=vec4(.5+.45*sin(iTime*8.),.1,.2,1.); }");
        fixture.SetClip(layer.Id, 0, MediaImport.FromFile(mattePath));
        fixture.SetClip(layer.Id, 1, MediaImport.FromFile(solidPath));
        fixture.SetClip(layer.Id, 2, MediaImport.FromFile(movingPath));
        fixture.SetClip(layer.Id, 3, new() { Name = "Lower third", Kind = SourceKind.Generator, Source = GeneratorCatalog.LowerThird,
            TitleGraphic = new("Fluxelier", "Projection test") });
        fixture.SetClip(layer.Id, 4, new() { Name = "Countdown", Kind = SourceKind.Generator, Source = GeneratorCatalog.Countdown,
            TitleGraphic = new("START", Seconds: 8) });
        var previous = _engine.Project;
        var previousProfile = _preview.OutputProfileId;
        try
        {
            _engine.Load(fixture.Project);
            var address = new EffectAddress(EffectScope.Layer, layer.Id);
            void Launch(int slot) => _engine.Execute(new(ControlAction.LaunchClip, layer.Id, slot));
            void Parameter(EffectDefinition effect, string name, double value) =>
                _engine.EditEffect(new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: name), value);

            Launch(0);
            var contour = _engine.AddEffect(address, EffectKind.AlphaContour)!;
            Parameter(contour, "width", 1);
            Parameter(contour, "softness", 0);
            var outer = await _preview.ProbeAtAsync(.568, .5);
            var inside = await _preview.ProbeAsync();
            Check(_preview.RenderError is null && outer.Green > 95 && inside.Red > 220,
                "Alpha contour draws into transparent pixels and keeps source interior", new { outer, inside });

            _engine.ReplaceEffects(address, []);
            var directional = _engine.AddEffect(address, EffectKind.DirectionalBlur)!;
            Parameter(directional, "angle", 0);
            var smeared = await _preview.ProbeAtAsync(.57, .5);
            Check(_preview.RenderError is null && smeared.Red > 12, "Directional blur spreads color and alpha", smeared);
            _engine.ReplaceEffects(address, []);
            var radial = _engine.AddEffect(address, EffectKind.RadialBlur)!;
            Parameter(radial, "centerX", .1);
            var radialSample = await _preview.ProbeAtAsync(.57, .5);
            Check(_preview.RenderError is null && radialSample.Red > 12, "Radial blur uses its movable center", radialSample);

            Launch(1);
            _engine.ReplaceEffects(address, []);
            var curves = _engine.AddEffect(address, EffectKind.ColorCurves)!;
            await _preview.ProbeAsync();
            Check(_preview.LastEffectPasses == 0, "Default curves are neutral and bypassed on GPU");
            for (var point = 0; point < ColorCurves.PointCount; point++) Parameter(curves, ColorCurves.Key("Red", point), 0);
            var corrected = await _preview.ProbeAsync();
            Check(_preview.RenderError is null && corrected.Red < 3 && corrected.Blue > 193, "Red curve changes the red channel", corrected);
            var maskRgb = new byte[160*90*2];
            for (var y = 0; y < 90; y++)
                maskRgb.AsSpan(y*160*2, 80*2).Fill(255);
            var mask = ImageMaskData.Encode("Left", 160, 90, maskRgb)!;
            Check(_engine.SetEffectImageMask(address, curves, null, mask), "Color curves accept an optional portable PNG mask");
            var left = await _preview.ProbeAtAsync(.3, .5);
            var right = await _preview.ProbeAtAsync(.7, .5);
            Check(left.Red < 3 && right.Red > 44, "Only the masked half receives the grade", new { left, right });

            _engine.ReplaceEffects(address, []);
            const string table = "LUT_3D_SIZE 2\n0 0 0\n0 0 1\n0 1 0\n0 1 1\n1 0 0\n1 0 1\n1 1 0\n1 1 1";
            var lut = _engine.AddEffect(address, EffectKind.CubeLut)!;
            Check(_engine.SetEffectLut(address, lut, null, CubeLutData.Parse(new StringReader(table), "Swap R/B")), "3D LUT attaches to the effect");
            var swapped = await _preview.ProbeAsync();
            Check(_preview.RenderError is null && Math.Abs(swapped.Red-204)<4 && Math.Abs(swapped.Green-115)<4 &&
                Math.Abs(swapped.Blue-51)<4, "3D LUT orders channels correctly and interpolates inside the cube", swapped);
            Check(_preview.ResidentLutTextures == 1, "3D LUT GPU cache is populated on use");
            var scope = await _preview.CaptureOutputAsync(160, 90, default);
            Check(ProgramScopesWindow.Plot(scope, false).Length == 160*128*4 &&
                ProgramScopesWindow.Plot(scope, true).Length == 480*128*4, "Program waveform and parade sample the rendered preview");
            _engine.ReplaceEffects(address, []);
            await _preview.ProbeAsync();
            Check(_preview.ResidentLutTextures == 0, "Inactive 3D LUT texture retires");

            var isf = new IsfFilter("Test filter", """
                /*{"INPUTS":[{"NAME":"inputImage","TYPE":"image"},{"NAME":"cut","TYPE":"float","MIN":0,"MAX":2,"DEFAULT":1},
                  {"NAME":"tint","TYPE":"color","DEFAULT":[1,0,1,1]},
                  {"NAME":"mode","TYPE":"long","VALUES":[4,8],"LABELS":["Direct","Swap"],"DEFAULT":4}]}*/
                void main() {
                    vec4 pixel=IMG_THIS_PIXEL(inputImage);
                    gl_FragColor=vec4((mode==4 ? pixel.rgb : pixel.bgr)*tint.rgb*cut,pixel.a);
                }
                """);
            await _preview.ValidateIsfAsync(isf, default);
            var filter = _engine.AddEffect(address, EffectKind.IsfFilter, isf)!;
            Parameter(filter, "cut", .25);
            Parameter(filter, "mode", 1);
            var filtered = await _preview.ProbeAsync();
            Check(_preview.RenderError is null && Math.Abs(filtered.Red-102)<4 && filtered.Green<3 && Math.Abs(filtered.Blue-25)<4,
                "ISF compiles as a true filter with input image, float, color and real enumerated choice values", filtered);
            _engine.ReplaceEffects(address, []);

            Launch(2);
            var freeze = _engine.AddEffect(address, EffectKind.Freeze)!;
            var held = await _preview.ProbeAsync();
            await Task.Delay(160);
            Check(_preview.RenderError is null && (await _preview.ProbeAsync()).Fingerprint == held.Fingerprint,
                "Freeze holds one frame while its source moves");
            var pad = new MidiMessage("Fixture pad", MidiMessageKind.Note, 0, 27, 127);
            _engine.Bind(pad, new(ControlAction.EffectEnabled, EffectId: freeze.Id));
            _engine.ApplyMappedMidi(pad);
            await _preview.ProbeAsync();
            Check(_preview.ResidentTemporalTargets == 0 && !freeze.Enabled, "MIDI bypass releases the held frame");
            _engine.ReplaceEffects(address, []);
            var stutter = _engine.AddEffect(address, EffectKind.BeatStutter)!;
            Parameter(stutter, "hold", 1);
            await _preview.ProbeAsync();
            Check(_preview.RenderError is null && _preview.ResidentTemporalTargets == 1, "Beat stutter uses one bounded frame target");
            _engine.ReplaceEffects(address, []);
            _engine.AddEffect(address, EffectKind.MotionParticles);
            await _preview.ProbeAsync();
            await Task.Delay(130);
            await _preview.ProbeAsync();
            Check(_preview.RenderError is null && _preview.ResidentTemporalTargets == 2 && _preview.LastEffectPasses is >= 2 and <= 3,
                "Directional motion particles use two low-resolution history frames and existing render targets");
            _engine.Execute(new(ControlAction.Blackout));
            await _preview.ProbeAsync();
            Check(_preview.ResidentTemporalTargets == 0, "Blackout releases held temporal frames");
            _engine.Execute(new(ControlAction.Blackout));
            _engine.ReplaceEffects(address, []);

            var title = await _preview.CaptureThumbnailAsync(layer.Clips[3]!, default);
            Check(_preview.RenderError is null && title.Rgba.AsSpan(0,4)[3] == 0 &&
                title.Rgba.Where((_, index) => index%4 == 3).Count(alpha => alpha > 220) > 200,
                "Lower third draws readable pixels over transparent space in source previews");
            Launch(4);
            var starting = await _preview.ProbeAsync();
            await Task.Delay(1150);
            Check(_preview.RenderError is null && starting.Fingerprint != (await _preview.ProbeAsync()).Fingerprint,
                "Countdown updates its rendered text from the clip clock");

            Launch(1);
            var solid = layer.Clips[1]!;
            var clipAddress = new EffectAddress(EffectScope.Clip,layer.Id,solid.Id);
            var gain = _engine.AddEffect(clipAddress,EffectKind.Brightness)!;
            var animation = new ClipKeyframeTrack(gain.Id,null,true,[new(0,.15),new(.65,.5)]);
            Check(_engine.SetClipKeyframes(layer.Id,solid,null,gain.Id,null,animation),"Authored clip keyframes are accepted on a live shader effect");
            var early = await _preview.ProbeAsync();
            await Task.Delay(710);
            var late = await _preview.ProbeAsync();
            Check(_preview.RenderError is null && late.Blue > early.Blue+16 && Math.Abs(gain.Amount-.5) < .001,
                "The clip clock renders an eased effect change without writing the authored amount", new { early, late });
            _engine.ReplaceEffects(clipAddress,[]);
            var baseline = await _preview.ProbeAtAsync(.72,.5);
            var polygon = new OutputPolygonMask([new(.08,.14), new(.48,.14), new(.48,.86), new(.08,.86), new(.17,.5)]);
            var existing = _engine.Project.Outputs;
            var profile = existing.Profiles[0] with { Slices = [existing.Profiles[0].Slices[0] with { Mask = polygon }] };
            Check(_engine.ApplyOutputs(_engine.Project, existing, existing with { Enabled = true, Profiles = [profile] }),
                "A concave polygon applies as output slice geometry");
            _preview.OutputProfileId = profile.Id;
            var masked = await _preview.ProbeAtAsync(.72,.5);
            var visible = await _preview.ProbeAtAsync(.33,.5);
            Check(_preview.RenderError is null && baseline.Blue > 150 && masked.Brightness < .1 && visible.Blue > 150,
                "Mapped GPU output clips the slice to its polygon", new { baseline, masked, visible });
        }
        finally { _preview.OutputProfileId = previousProfile; _engine.Load(previous); }
    }
}
