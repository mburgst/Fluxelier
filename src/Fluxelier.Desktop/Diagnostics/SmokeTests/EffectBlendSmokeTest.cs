using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyEffectBlends(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string name)
        {
            if (!ok) throw new IOException("Effect blend test failed: " + name);
            checks["Effect blend · " + name] = true;
        }

        async Task Expect(string name, int red, int green, int blue)
        {
            var sample = await ProbeProgramPicture(_preview, .5);
            if (_preview.RenderError is not null || Math.Abs(sample.Red - red) > 4 ||
                Math.Abs(sample.Green - green) > 4 || Math.Abs(sample.Blue - blue) > 4)
                throw new IOException($"Effect blend {name}: expected RGB {red}/{green}/{blue}, " +
                    $"got {sample.Red}/{sample.Green}/{sample.Blue}. {_preview.RenderError}");
            checks["Effect blend · " + name] = true;
        }

        async Task<ClipDefinition> Solid(string name, string rgba)
        {
            var path = Path.Combine(directory, "effect-blend-" + name + ".frag");
            await File.WriteAllTextAsync(path, "void mainImage(out vec4 c,in vec2 p){c=vec4(" + rgba + ");}");
            return MediaImport.FromFile(path);
        }

        void Set(EffectDefinition fx, string? key, double value) =>
            _engine.Execute(new(ControlAction.EffectParameter, EffectId: fx.Id, ParameterKey: key), value);

        var fixture = new MixerEngine();
        fixture.StopAll();
        var backId = fixture.Project.Layers[0].Id;
        var frontId = fixture.Project.Layers[1].Id;
        fixture.SetClip(backId, 0, await Solid("back", ".8,.2,.4,1.0"));
        fixture.SetClip(frontId, 0, await Solid("dry", ".2,.8,.6,1.0"));
        fixture.SetClip(frontId, 1, await Solid("alpha", ".2,.8,.6,.5"));
        fixture.SetClip(frontId, 2, await Solid("clear", "1.0,1.0,1.0,0.0"));
        if (_media.FfmpegPath is not null)
            fixture.SetClip(frontId, 3, await SmokeStill(directory, "effect-blend-red", "red"));

        _engine.Load(fixture.Project);
        try
        {
            Select(frontId, 0, true);
            var front = _engine.Project.Layers[1];
            var clip = new EffectAddress(EffectScope.Clip, frontId, front.ActiveClip!.Id);
            var invert = _engine.AddEffect(clip, EffectKind.Invert)!;
            Set(invert, null, .75);

            // Dry RGB (.2,.8,.6), wet RGB (.65,.35,.45) after 75% inversion. Independent 8-bit references.
            var expected = new Dictionary<BlendMode, (int R, int G, int B)>
            {
                [BlendMode.Normal] = (166, 89, 115), [BlendMode.Add] = (217, 255, 255),
                [BlendMode.Multiply] = (33, 71, 69), [BlendMode.Screen] = (184, 222, 199),
                [BlendMode.Darken] = (51, 89, 115), [BlendMode.Lighten] = (166, 204, 153),
                [BlendMode.Overlay] = (66, 189, 143), [BlendMode.SoftLight] = (70, 192, 147),
                [BlendMode.HardLight] = (112, 143, 138), [BlendMode.ColorDodge] = (146, 255, 255),
                [BlendMode.ColorBurn] = (0, 109, 28), [BlendMode.LinearBurn] = (0, 38, 13),
                [BlendMode.LinearLight] = (128, 128, 128), [BlendMode.VividLight] = (73, 182, 142),
                [BlendMode.PinLight] = (77, 179, 153), [BlendMode.HardMix] = (0, 255, 255),
                [BlendMode.Difference] = (115, 115, 38), [BlendMode.Exclusion] = (150, 150, 130),
                [BlendMode.Subtract] = (0, 115, 38), [BlendMode.Divide] = (78, 255, 255),
                [BlendMode.Hue] = (254, 101, 152), [BlendMode.Saturation] = (102, 178, 153),
                [BlendMode.Color] = (203, 127, 152), [BlendMode.Luminosity] = (14, 167, 116)
            };
            foreach (var (mode, rgb) in expected)
            {
                _engine.SetEffectMixBlend(invert.Id, mode);
                await Expect("Clip " + mode, rgb.R, rgb.G, rgb.B);
            }

            _engine.SetEffectMixBlend(invert.Id, BlendMode.Normal);
            OpenEffectInspector(EffectScope.Clip);
            _effectRack.Expand(invert.Id);
            ComboBox? Picker() => _effectRack.GetVisualDescendants().OfType<ComboBox>()
                .SingleOrDefault(box => AutomationProperties.GetName(box) == "Invert mix blend");
            await AwaitGroupLayout(() => Picker() is { Bounds.Height: > 0 }, "the effect blend selector");
            var picker = Picker()!;
            Check(picker.ItemCount == expected.Count && picker.Focus(NavigationMethod.Tab),
                "The selector offers the color modes and accepts keyboard focus");
            var revision = front.PlaybackRevision;
            var edits = _engine.UndoCount;
            picker.SelectedItem = BlendCatalog.Get(BlendMode.Multiply);
            Check(invert.MixBlend == BlendMode.Multiply && _engine.UndoCount == edits + 1 &&
                front.PlaybackRevision == revision, "Selecting Multiply records one edit without restarting playback");
            await Expect("Inspector Multiply", 33, 71, 69);
            var heading = _effectRack.GetVisualDescendants().OfType<TextBlock>().Single(label => label.Text == "Invert · Multiply");
            var card = heading.GetVisualAncestors().OfType<Border>().First();
            await SmokeCapture(card, Path.Combine(directory, "effect-blend.png"));
            checks["effect-blend.png"] = "effect-blend.png";
            _engine.Undo();
            await Expect("Undo restores Normal", 166, 89, 115);
            Check(Picker()?.SelectedItem is BlendDescriptor { Mode: BlendMode.Normal } && heading.Text == "Invert",
                "Undo refreshes both the card title and the selection");

            _engine.SetEffectMixBlend(invert.Id, BlendMode.Multiply);
            _engine.Execute(new(ControlAction.EffectMix, EffectId: invert.Id), .5);
            await Expect("Half mix follows the blend", 42, 138, 111);
            _engine.Execute(new(ControlAction.EffectMix, EffectId: invert.Id), 0);
            await Expect("Zero mix passes the dry source", 51, 204, 153);
            _engine.Execute(new(ControlAction.EffectMix, EffectId: invert.Id), 1);
            _engine.SetChainEnabled(clip, false);
            await Expect("Chain bypass", 51, 204, 153);
            _engine.SetChainEnabled(clip, true);
            _engine.RemoveEffect(clip, invert.Id);

            // A half-covered layer mixes straight colors once and retains its coverage over a distinct backdrop.
            _engine.Execute(new(ControlAction.LaunchClip, backId, 0));
            Select(frontId, 1, true);
            var layer = new EffectAddress(EffectScope.Layer, frontId);
            var alpha = _engine.AddEffect(layer, EffectKind.Invert)!;
            Set(alpha, null, .75);
            _engine.SetEffectMixBlend(alpha.Id, BlendMode.Multiply);
            await Expect("Layer at half alpha", 119, 61, 85);
            Select(frontId, 2, true);
            _engine.SetEffectMixBlend(alpha.Id, BlendMode.Screen);
            await Expect("Clear pixels preserve the backdrop", 204, 51, 102);
            _engine.RemoveEffect(layer, alpha.Id);

            // The input has luminance .658. At the center of the soft key the wet coverage is exactly half.
            Select(frontId, 0, true);
            var key = _engine.AddEffect(layer, EffectKind.LumaKey)!;
            Set(key, null, .658);
            Set(key, "softness", .5);
            _engine.SetEffectMixBlend(key.Id, BlendMode.Multiply);
            await Expect("Multiply retains the soft key's coverage", 107, 107, 97);
            Set(key, "softness", 0);
            Set(key, null, .9);
            await Expect("A complete key removes the dry input", 204, 51, 102);
            _engine.Execute(new(ControlAction.EffectMix, EffectId: key.Id), .5);
            await Expect("Half mix interpolates premultiplied color and coverage", 128, 128, 128);
            _engine.RemoveEffect(layer, key.Id);
            _engine.StopAll();

            if (_media.FfmpegPath is not null)
            {
                Select(frontId, 3, true);
                await AwaitGroupLayout(() => _media.FrameFor(frontId)?.Version > 0, "the red image for effect blending");
                await Expect("Image input", 255, 0, 0);
                var image = new EffectAddress(EffectScope.Clip, frontId, front.ActiveClip!.Id);
                var fused = _engine.AddEffect(image, EffectKind.Invert)!;
                _engine.SetEffectMixBlend(fused.Id, BlendMode.Multiply);
                await Expect("Image multiplied by its inverse", 0, 0, 0);
                _engine.RemoveEffect(image, fused.Id);
            }

            Select(frontId, 0, true);
            var master = new EffectAddress(EffectScope.Master);
            var bloom = _engine.AddEffect(master, EffectKind.Bloom)!;
            Set(bloom, null, .5);
            Set(bloom, "threshold", 0);
            Set(bloom, "softness", 0);
            _engine.SetEffectMixBlend(bloom.Id, BlendMode.Multiply);
            await Expect("Master Bloom blends the final glow", 15, 204, 138);
            Check(_preview.LastEffectPasses == 4, "Bloom still uses four passes");
            _engine.RemoveEffect(master, bloom.Id);

            var freeze = _engine.AddEffect(master, EffectKind.Freeze)!;
            _engine.SetEffectMixBlend(freeze.Id, BlendMode.Difference);
            await Expect("Freeze captures the dry frame", 0, 0, 0);
            _engine.Execute(new(ControlAction.LayerOpacity, frontId), .25);
            await Expect("Freeze compares the new input with the held frame", 38, 153, 115);
            _engine.SetEffectMixBlend(freeze.Id, BlendMode.Normal);
            await Expect("Changing the blend preserves the held frame", 51, 204, 153);
            Check(_preview.ResidentTemporalTargets == 1, "Freeze retains one target");
            _engine.Execute(new(ControlAction.MasterOpacity), .5);
            await Expect("Master gain follows the effect", 26, 102, 77);
            _engine.Execute(new(ControlAction.Blackout));
            await Expect("Blackout stays final", 0, 0, 0);
            Check(_preview.ResidentTemporalTargets == 0, "Blackout releases the held frame");
        }
        finally
        {
            _engine.Load(new MixerEngine().Project);
        }
    }
}
