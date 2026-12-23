using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyLensEffects(Dictionary<string, object> checks, string directory)
    {
        var engine = new MixerEngine(new(1, 2));
        using var media = new MediaPool();
        var preview = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 320, Height = 180 };
        var output = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 640, Height = 360 };
        var surfaces = new[] { (Surface: preview, Label: "preview"), (Surface: output, Label: "output") };
        var window = new Window { Width = 1000, Height = 400, Content = Ui.Row(preview, output) };
        var layer = engine.Project.Layers[0];

        void Check(bool condition, string name, object? measured = null)
        {
            if (!condition) throw new IOException("Lens effects: " + name + (measured is null ? "" : $" ({measured})"));
            checks[name] = measured ?? true;
        }

        async Task<ClipDefinition> Shader(string name, string body)
        {
            var path = Path.Combine(directory, name + ".frag");
            await File.WriteAllTextAsync(path, "void mainImage(out vec4 c, in vec2 p) { vec2 uv=p/iResolution.xy; " + body + " }");
            return new() { Kind = SourceKind.Shader, Name = name, Source = path };
        }

        engine.SetClip(layer.Id, 0, await Shader("lens-edge-test", """
            float gray = uv.x>=.47 && uv.x<.90 ? .84 : .08;
            float alpha = uv.y<.14 ? 0. : uv.y>.86 ? .5 : 1.;
            c = vec4(vec3(gray), alpha);
            """));
        engine.SetClip(layer.Id, 1, await Shader("lens-highlight-test", """
            vec2 scale = vec2(iResolution.x/iResolution.y, 1.);
            if (length((uv-vec2(.5,.5))*scale) < .02) c = vec4(1.);
            else if (length((uv-vec2(.5,.26))*scale) < .02) c = vec4(.47,.47,.47,1.);
            else c = vec4(0.);
            """));

        Task<ThumbnailPixels[]> Capture(Guid marker) => Task.WhenAll(surfaces.Select(s =>
            s.Surface.CaptureEffectInputAsync(marker, CancellationToken.None)));

        static (int Red, int Green, int Blue, int Alpha) Pixel(ThumbnailPixels frame, int x, int y)
        {
            var offset = (y * frame.Width + x) * 4;
            return (frame.Rgba[offset], frame.Rgba[offset + 1], frame.Rgba[offset + 2], frame.Rgba[offset + 3]);
        }

        static (int Red, int Green, int Blue, int Alpha) At(ThumbnailPixels frame, double x, double y) =>
            Pixel(frame, (int)(x * frame.Width), (int)(y * frame.Height));

        void CheckVintage(ThumbnailPixels dry, ThumbnailPixels full, string label)
        {
            var y = full.Height / 2;
            var center = Enumerable.Range((int)(full.Width * .45), (int)(full.Width * .05));
            Check(center.All(x => Pixel(dry, x, y) == Pixel(full, x, y)),
                "Vintage Glass keeps the central edge sharp · " + label);
            Check(At(dry, .84, .5).Green - At(full, .84, .5).Green > 10,
                "Vintage Glass darkens the periphery · " + label);

            var edge = Enumerable.Range((int)(full.Width * .88), (int)(full.Width * .05));
            var blur = edge.Where(x => Pixel(dry, x, y).Green < 30)
                .Select(x => Pixel(full, x, y).Green - Pixel(dry, x, y).Green).DefaultIfEmpty().Max();
            var fringe = edge.Select(x => Pixel(full, x, y)).Max(p => Math.Abs(p.Red - p.Blue));
            Check(blur > 3 && fringe > 8, "Vintage Glass softens and separates colors around a peripheral edge · " + label,
                new { blur, fringe });
            Check(Enumerable.Range(0, full.Rgba.Length / 4).All(p => dry.Rgba[4 * p + 3] == full.Rgba[4 * p + 3]),
                "Vintage Glass preserves input alpha · " + label);
        }

        void CheckStreaks(ThumbnailPixels dry, ThumbnailPixels full, string label)
        {
            var near = At(full, .60, .5);
            var right = At(full, .67, .5);
            var left = At(full, .33, .5);
            Check(near.Blue > near.Green + 6 && near.Green > near.Red + 3 && right.Blue >= 8 &&
                right.Blue < near.Blue && Math.Abs(right.Blue - left.Blue) <= 4,
                "Anamorphic Streaks fade in both directions with a blue tint · " + label, new { near, left, right });
            var row = Enumerable.Range((int)(full.Width * .33), (int)(full.Width * .34));
            Check(row.All(x => Pixel(full, x, full.Height / 2).Alpha >= 8),
                "Anamorphic Streaks draw a continuous horizontal line · " + label);
            Check(At(full, .61, .4).Alpha == 0 && At(full, .61, .26).Alpha == 0 && At(full, .61, .74).Alpha == 0
                && At(full, .5, .5) == At(dry, .5, .5),
                "Anamorphic Streaks keep the bright core and skip vertical and below-threshold spread · " + label);
        }

        async Task VerifyLook(int slot, string name, int passes, Action<ThumbnailPixels, ThumbnailPixels, string> checkLook)
        {
            engine.Execute(new(ControlAction.LaunchClip, layer.Id, slot));
            var address = new EffectAddress(EffectScope.Clip, layer.Id, layer.ActiveClip!.Id);
            var preset = EffectPresetCatalog.All.Single(p => p.Name == name);
            Check(engine.ApplyEffectPreset(address, preset), "Apply lens preset " + name);
            var effect = layer.ActiveClip.Effects.Single();
            var marker = engine.AddEffect(address, EffectKind.Invert)!;
            marker.Enabled = false;
            var strength = new ControlTarget(ControlAction.EffectParameter, EffectId: effect.Id);

            engine.Execute(strength, 0);
            var dry = await Capture(marker.Id);
            Check(surfaces.All(s => s.Surface.LastEffectPasses == 0 && s.Surface.ReducedEffectBufferSize.Width == 0),
                name + " skips work and releases any unused reduced targets at zero strength");
            engine.Execute(strength, 1);
            var full = await Capture(marker.Id);
            Check(surfaces.All(s => s.Surface.RenderError is null && s.Surface.LastEffectPasses == passes),
                name + " uses its bounded GPU passes on both surfaces");
            engine.Execute(strength, .5);
            var half = await Capture(marker.Id);
            for (var i = 0; i < surfaces.Length; i++)
            {
                var label = surfaces[i].Label;
                checkLook(dry[i], full[i], label);
                var (original, middle, graded) = (dry[i].Rgba, half[i].Rgba, full[i].Rgba);
                Check(Enumerable.Range(0, graded.Length).All(j => Math.Abs(2 * middle[j] - original[j] - graded[j]) <= 3),
                    name + " interpolates the whole look at half strength · " + label);
                Check(graded.Chunk(4).All(p => p[0] <= p[3] && p[1] <= p[3] && p[2] <= p[3]),
                    name + " keeps its output premultiplied · " + label);
            }

            if (effect.Kind == EffectKind.AnamorphicStreaks)
            {
                var allocations = surfaces.Select(s => s.Surface.ReducedEffectTargetAllocationCount).ToArray();
                var bloom = engine.AddEffect(address, EffectKind.Bloom)!;
                await Task.WhenAll(surfaces.Select(s => s.Surface.ProbeAsync()));
                Check(surfaces.All(s => s.Surface.LastEffectPasses == passes + 4)
                    && surfaces.Select(s => s.Surface.ReducedEffectTargetAllocationCount).SequenceEqual(allocations),
                    "Anamorphic Streaks and Bloom share the two existing reduced targets");
                engine.RemoveEffect(address, bloom.Id);
            }
            engine.Execute(new(ControlAction.EffectMix, EffectId: effect.Id), 0);
            var bypass = await Capture(marker.Id);
            for (var i = 0; i < surfaces.Length; i++)
                Check(dry[i].Rgba.AsSpan().SequenceEqual(bypass[i].Rgba) && surfaces[i].Surface.LastEffectPasses == 0
                    && surfaces[i].Surface.ReducedEffectBufferSize.Width == 0,
                    name + " at zero Wet / dry returns the original and releases unused targets · " + surfaces[i].Label);
        }

        window.Show(this);
        try
        {
            await VerifyLook(0, "Vintage Glass", 1, CheckVintage);
            await VerifyLook(1, "Anamorphic Streaks", 5, CheckStreaks);
        }
        finally { window.Close(); engine.StopAll(); }
    }
}
