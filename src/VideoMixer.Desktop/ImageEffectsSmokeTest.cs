using System.Diagnostics;
using Avalonia.Controls;
using SkiaSharp;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyImageEffects(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("Image effects: " + name);
            checks[name] = true;
        }

        var time = new BeatTestClock();
        var engine = new MixerEngine(new(2, 2), time);
        var preview = new MixerSurface(engine, null, Stopwatch.StartNew()) { Width = 320, Height = 180 };
        var output = new MixerSurface(engine, null, Stopwatch.StartNew()) { Width = 640, Height = 360 };
        var window = new Window { Width = 1000, Height = 395, Content = Ui.Row(preview, output) };
        var layer = engine.Project.Layers[0];
        var address = new EffectAddress(EffectScope.Layer, layer.Id);
        var shaderPath = Path.Combine(directory, "image-effects-source.frag");
        await File.WriteAllTextAsync(shaderPath, """
            void mainImage(out vec4 c, in vec2 p) {
                vec2 uv = p/iResolution.xy;
                float bands = smoothstep(.16,.42,fract(uv.x*9.0+.25*sin(uv.y*8.0)));
                c = vec4(.12+.72*bands, .16+.67*uv.y, .16+.53*uv.x, uv.y<.12 ? 0.0 : .65);
            }
            """);
        engine.SetClip(layer.Id, 0, MediaImport.FromFile(shaderPath));
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        layer.AttachMediaTime(new MediaTimeline(0, time));
        var anchor = engine.AddEffect(address, EffectKind.Invert)!;
        anchor.Enabled = false;
        EffectDefinition Insert(EffectKind kind)
        {
            var effect = engine.AddEffect(address, kind)!;
            engine.MoveEffect(address, effect.Id, -1);
            return effect;
        }
        bool Passes(int expected) => preview.RenderError is null && output.RenderError is null &&
            preview.LastEffectPasses == expected && output.LastEffectPasses == expected;
        Task<ThumbnailPixels> Snapshot() => output.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
        async Task<(ulong Preview, ulong Output)> Pixels() => (
            (await preview.ProbeAsync()).Fingerprint, (await output.ProbeAsync()).Fingerprint);
        static int At(ThumbnailPixels image, double x, double y, int channel) =>
            image.Rgba[((int)(y * image.Height) * image.Width + (int)(x * image.Width)) * 4 + channel];

        window.Show(this);
        try
        {
            var dry = await Pixels();
            var warp = Insert(EffectKind.FluidWarp);
            var fluid = await Pixels();
            Check(fluid.Preview != dry.Preview && fluid.Output != dry.Output && Passes(1),
                "Fluid warp deforms both render surfaces in one pass");
            EffectParameters.Set(warp, "structureSize", .95);
            var large = await Pixels();
            Check(large.Preview != fluid.Preview && large.Output != fluid.Output, "Fluid warp structure size reshapes the flow");
            time.Seconds = .67;
            var moving = await Pixels();
            Check(moving.Preview != large.Preview && moving.Output != large.Output, "Fluid warp animates on the source clock");
            EffectParameters.Set(warp, "speed", 0);
            Check(await Pixels() == large, "Fluid warp at zero speed returns to a static field");
            time.Seconds = 2.45;
            Check(await Pixels() == large, "Fluid warp at zero speed stays still as time advances");
            warp.Amount = 0;
            Check(await Pixels() == dry && Passes(0), "Fluid warp at zero strength is an exact bypass");
            engine.RemoveEffect(address, warp.Id);

            var raw = await Snapshot();
            var light = Insert(EffectKind.ReliefLight);
            EffectParameters.Set(light, "direction", 0);
            var right = await Pixels();
            Check(right.Preview != dry.Preview && right.Output != dry.Output && Passes(1),
                "Relief light shades local luminance gradients in one pass");
            EffectParameters.Set(light, "direction", .5);
            var left = await Pixels();
            Check(left.Preview != right.Preview && left.Output != right.Output, "Relief light direction moves the highlights");
            EffectParameters.Set(light, "sharpness", 0);
            var broad = await Pixels();
            Check(broad.Preview != left.Preview && broad.Output != left.Output, "Relief light sharpness changes the highlights");
            var lit = await Snapshot();
            Check(Enumerable.Range(0, raw.Width * raw.Height).All(i => raw.Rgba[i * 4 + 3] == lit.Rgba[i * 4 + 3]),
                "Relief light preserves per-pixel input alpha");
            engine.RemoveEffect(address, light.Id);

            var maskPath = Path.Combine(directory, "image-mask-fixture.png");
            using (var image = new SKBitmap(121, 81, isOpaque: false))
            {
                for (var y = 0; y < image.Height; y++)
                    for (var x = 0; x < image.Width; x++)
                        image.SetPixel(x, y, (x < 60, y < 40) switch
                        {
                            (true, true) => SKColors.White,
                            (false, true) => SKColors.Black,
                            (true, false) => new SKColor(255, 255, 255, 128),
                            _ => SKColors.Transparent
                        });
                using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                using var file = File.Create(maskPath);
                png.SaveTo(file);
            }
            var data = await Task.Run(() => PngMaskImporter.Read(maskPath, CancellationToken.None));
            var mask = Insert(EffectKind.ImageMask);
            Check(await Pixels() == dry && Passes(0), "Image mask without a PNG leaves its input visible");
            Check(engine.SetEffectImageMask(address, mask, null, data), "Local PNG becomes one undoable mask edit");
            await Pixels();
            var alpha = await Snapshot();
            Check(Passes(1) && preview.ResidentMaskTextures == 1 && output.ResidentMaskTextures == 1 &&
                At(alpha, .21, .24, 3) is >= 165 and <= 167 && At(alpha, .79, .24, 3) is >= 165 and <= 167 &&
                At(alpha, .21, .74, 3) is >= 82 and <= 84 && At(alpha, .79, .74, 3) == 0 && At(alpha, .03, .24, 3) == 0,
                "PNG alpha masks orientation, fit, transparency and partial coverage");
            EffectParameters.Set(mask, "channel", 1);
            var luma = await Snapshot();
            Check(At(luma, .21, .24, 3) == At(alpha, .21, .24, 3) && At(luma, .79, .24, 3) == 0,
                "PNG luminance masks opaque dark regions");
            EffectParameters.Set(mask, "softness", 1);
            var feathered = await Snapshot();
            Check(!feathered.Rgba.SequenceEqual(luma.Rgba), "Image mask feather softens a hard edge");
            EffectParameters.Set(mask, "invert", 1);
            var inverted = await Snapshot();
            Check(At(inverted, .21, .24, 3) == 0 && At(inverted, .79, .24, 3) is >= 165 and <= 167,
                "Inverting the mask exchanges visible and hidden regions");
            mask.Mix = 0;
            Check(await Pixels() == dry && Passes(0) && preview.ResidentMaskTextures == 0 && output.ResidentMaskTextures == 0,
                "Image mask bypass immediately releases both context textures");
            engine.RemoveEffect(address, mask.Id);

            var hud = engine.Project.Layers[1];
            engine.SetClip(hud.Id, 0, new() { Name = GeneratorCatalog.HudScanner, Source = GeneratorCatalog.HudScanner, Kind = SourceKind.Generator });
            engine.Execute(new(ControlAction.LaunchClip, hud.Id));
            var hudAnchor = engine.AddEffect(new(EffectScope.Layer, hud.Id), EffectKind.Invert)!;
            hudAnchor.Enabled = false;
            time.Seconds = 4;
            var hud0 = await output.CaptureEffectInputAsync(hudAnchor.Id, CancellationToken.None);
            var overlay = await Pixels();
            time.Seconds = 4.75;
            var hud1 = await output.CaptureEffectInputAsync(hudAnchor.Id, CancellationToken.None);
            var scanned = await Pixels();
            Check(Passes(0) && overlay.Preview != dry.Preview && overlay.Output != dry.Output &&
                scanned.Preview != overlay.Preview && scanned.Output != overlay.Output &&
                At(hud0, .05, .5, 3) == 0 && At(hud1, .95, .5, 3) == 0,
                "HUD Scanner composites as a transparent generator and follows session beats");
        }
        finally { engine.StopAll(); window.Close(); }
    }
}
