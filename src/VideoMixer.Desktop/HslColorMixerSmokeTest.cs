using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyHslColorMixer(Dictionary<string, object> checks, string directory)
    {
        var engine = new MixerEngine(new(1, 1));
        using var media = new MediaPool();
        var preview = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 320, Height = 180 };
        var output = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 640, Height = 360 };
        var surfaces = new[] { (Surface: preview, Label: "preview"), (Surface: output, Label: "output") };
        var window = new Window { Width = 1000, Height = 400, Content = Ui.Row(preview, output) };
        var layer = engine.Project.Layers[0];
        var path = Path.Combine(directory, "hsl-color-swatches.frag");
        await File.WriteAllTextAsync(path, """
            void mainImage(out vec4 c, in vec2 point) {
                vec2 uv = point / iResolution.xy;
                const vec3 swatches[12] = vec3[12](
                    vec3(.80,.51,.22), vec3(.12,.76,.12), vec3(.18,.18,.82), vec3(.13,.67,.67),
                    vec3(.52), vec3(.89,.89,.11), vec3(.50,.89,.11),
                    vec3(.76,.22,.26), vec3(.76,.22,.22), vec3(.76,.26,.22),
                    vec3(.58,.33,.13), vec3(.52,.52,.535));
                c = vec4(swatches[min(11, int(uv.x * 12.0))], uv.y < .2 ? 0.0 : uv.y > .8 ? .5 : 1.0);
            }
            """);
        engine.SetClip(layer.Id, 0, new() { Name = "HSL swatches", Kind = SourceKind.Shader, Source = path });
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        var address = new EffectAddress(EffectScope.Clip, layer.Id, layer.ActiveClip!.Id);
        var mixer = engine.AddEffect(address, EffectKind.HslColorMixer)!;
        var marker = engine.AddEffect(address, EffectKind.Invert)!;
        marker.Enabled = false;

        void Check(bool condition, string name, object? measured = null)
        {
            if (!condition) throw new IOException("HSL color mixer: " + name + (measured is null ? "" : $" ({measured})"));
            checks[name] = measured ?? true;
        }

        void Set(string? key, double value) => engine.Execute(new(ControlAction.EffectParameter,
            EffectId: mixer.Id, ParameterKey: key), value);

        Task<ThumbnailPixels[]> Capture() => Task.WhenAll(surfaces.Select(s =>
            s.Surface.CaptureEffectInputAsync(marker.Id, CancellationToken.None)));

        static (int Red, int Green, int Blue) At(ThumbnailPixels frame, int swatch)
        {
            var x = (int)((swatch + .5) * frame.Width / 12);
            var offset = (frame.Height / 2 * frame.Width + x) * 4;
            return (frame.Rgba[offset], frame.Rgba[offset + 1], frame.Rgba[offset + 2]);
        }

        static int Chroma((int Red, int Green, int Blue) p) =>
            Math.Max(p.Red, Math.Max(p.Green, p.Blue)) - Math.Min(p.Red, Math.Min(p.Green, p.Blue));

        window.Show(this);
        try
        {
            var before = await Capture();
            Check(surfaces.All(s => s.Surface.LastEffectPasses == 0), "Neutral HSL controls skip the color pass");
            Set("greenSaturation", 0);
            Set("blueLightness", .25);
            var selective = await Capture();
            Check(surfaces.All(s => s.Surface.LastEffectPasses == 1 && s.Surface.RenderError is null &&
                s.Surface.ReducedEffectBufferSize.Width == 0), "HSL correction uses one pass and existing targets");

            engine.ResetEffect(mixer.Id);
            Set("greenHue", 1);
            Set("cyanLightness", .25);
            var rotated = await Capture();

            engine.ResetEffect(mixer.Id);
            Set("orangeLightness", 0);
            Set("blueLightness", .25);
            var warmGrade = await Capture();
            Set("skinProtection", 1);
            var protectedGrade = await Capture();

            engine.ResetEffect(mixer.Id);
            Set("redSaturation", 0);
            var redBand = await Capture();
            Set(null, 0);
            var zeroStrength = await Capture();

            for (var i = 0; i < surfaces.Length; i++)
            {
                var label = surfaces[i].Label;
                var source = before[i];
                var graded = selective[i];
                var green = At(graded, 1);
                var blue = At(graded, 2);
                Check(Chroma(green) <= 2 && green.Green is >= 109 and <= 115 &&
                    blue.Blue is >= 101 and <= 109 && blue.Red is >= 21 and <= 26 && blue.Red == blue.Green,
                    "HSL desaturates green and darkens blue independently · " + label, new { Green = green.Green, Blue = blue.Blue });
                Check(At(graded, 0) == At(source, 0) && At(graded, 10) == At(source, 10) &&
                    At(graded, 4) == At(source, 4) && At(graded, 11).Blue >= At(source, 11).Blue - 2,
                    "Cool-range corrections retain warm and neutral swatches · " + label);
                var boundary = Chroma(At(graded, 6));
                Check(Math.Abs(2 * boundary - Chroma(At(source, 6))) <= 4 && At(graded, 5) == At(source, 5) &&
                    At(graded, 3) == At(source, 3), "Adjacent HSL ranges blend smoothly between their centers · " + label);

                var changedHue = At(rotated[i], 1);
                Check(Math.Abs(changedHue.Blue - changedHue.Green) <= 2 &&
                    Math.Abs(changedHue.Green - At(source, 1).Green) <= 2 && At(rotated[i], 3).Blue < At(source, 3).Blue - 40,
                    "Hue rotation uses the original range before the cyan grade · " + label);
                Check(At(warmGrade[i], 0).Red < 10 && At(protectedGrade[i], 0) == At(source, 0) &&
                    At(protectedGrade[i], 10) == At(source, 10) && At(protectedGrade[i], 2) == blue,
                    "Skin-tone protection attenuates warm corrections while retaining blue correction · " + label);
                Check(Enumerable.Range(7, 3).All(swatch => Chroma(At(redBand[i], swatch)) <= 10),
                    "The red correction wraps past zero degrees · " + label);
                Check(graded.Rgba.Chunk(4).All(p => p[0] <= p[3] && p[1] <= p[3] && p[2] <= p[3]) &&
                    Enumerable.Range(0, graded.Rgba.Length / 4).All(p => graded.Rgba[4 * p + 3] == source.Rgba[4 * p + 3]),
                    "HSL retains alpha, including transparent and half-coverage pixels · " + label);
                Check(zeroStrength[i].Rgba.AsSpan().SequenceEqual(source.Rgba) && surfaces[i].Surface.LastEffectPasses == 0,
                    "HSL at zero Strength returns the original and skips the pass · " + label);
            }
        }
        finally { window.Close(); engine.StopAll(); }
    }
}
