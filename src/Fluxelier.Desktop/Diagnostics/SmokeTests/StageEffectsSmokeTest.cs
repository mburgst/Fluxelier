using System.Diagnostics;
using Avalonia.Controls;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyStageEffects(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new IOException("Stage effects: " + name);
            checks[name] = true;
        }

        var clock = new BeatTestClock();
        var engine = new MixerEngine(new(1, 1), clock);
        using var media = new MediaPool();
        var preview = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 320, Height = 180 };
        var window = new Window { Width = 340, Height = 210, Content = preview };
        var layer = engine.Project.Layers[0];
        var path = Path.Combine(directory, "stage-ramp.frag");
        await File.WriteAllTextAsync(path, """
            void mainImage(out vec4 c, in vec2 p) {
                vec2 uv = p / iResolution.xy;
                float band = .5 + .4 * cos(50.0 * uv.x + 15.0 * uv.y);
                c = vec4(uv.x, uv.y, band, uv.x < .25 ? 0.0 : uv.x < .5 ? .5 : 1.0);
            }
            """);
        engine.SetClip(layer.Id, 0, new() { Name = "Stage ramp", Kind = SourceKind.Shader, Source = path });
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        var address = new EffectAddress(EffectScope.Clip, layer.Id, layer.ActiveClip!.Id);
        var revision = layer.PlaybackRevision;

        static int At(ThumbnailPixels image, double x, int channel = 3) =>
            image.Rgba[(image.Height / 2 * image.Width + (int)(x * image.Width)) * 4 + channel];
        static bool Same(ThumbnailPixels left, ThumbnailPixels right) => left.Rgba.AsSpan().SequenceEqual(right.Rgba);
        static bool Premultiplied(byte[] pixels)
        {
            for (var i = 0; i < pixels.Length; i += 4)
                if (Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])) > pixels[i + 3] + 1) return false;
            return true;
        }

        window.Show(this);
        try
        {
            // Wait for this window's GL context before starting the bounded color capture.
            await preview.ProbeAsync().WaitAsync(TimeSpan.FromSeconds(15));
            EffectKind[] kinds = [EffectKind.AutoScroll, EffectKind.PolarWarp, EffectKind.CameraShake,
                EffectKind.Stipple, EffectKind.BlockShuffle];
            foreach (var kind in kinds)
            {
                layer.AttachMediaTime(new MediaTimeline(1, clock));
                var effect = engine.AddEffect(address, kind)!;
                var marker = engine.AddEffect(address, EffectKind.Invert)!;
                marker.Enabled = false;
                var history = engine.UndoCount;
                Task<ThumbnailPixels> Capture() => preview.CaptureEffectInputAsync(marker.Id, CancellationToken.None);
                void Set(string key, double value) =>
                    engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: key), value);

                effect.Enabled = false;
                var dry = await Capture();
                effect.Enabled = true;
                var wet = await Capture();
                Check(preview.RenderError is null && preview.LastEffectPasses == 1 && !Same(wet, dry) && Premultiplied(wet.Rgba),
                    $"{kind} transforms the premultiplied ramp in one pass");
                SaveEffectPixels(wet, Path.Combine(directory, $"stage-{kind}.png"));

                effect.Mix = 0;
                Check(Same(await Capture(), dry) && preview.LastEffectPasses == 0, $"{kind} zero mix skips the pass");
                effect.Mix = 1;
                var amount = effect.Amount;
                effect.Amount = 0;
                Check(Same(await Capture(), dry) && preview.LastEffectPasses == 0, $"{kind} zero amount skips the pass");
                effect.Amount = amount;

                if (kind is EffectKind.AutoScroll or EffectKind.CameraShake or EffectKind.BlockShuffle)
                {
                    if (kind == EffectKind.BlockShuffle)
                    {
                        clock.Seconds += .04;
                        Check(Same(await Capture(), wet), "Block shuffle holds between updates");
                    }
                    clock.Seconds += .4;
                    var later = await Capture();
                    Check(!Same(later, wet), $"{kind} advances with clip time");
                    engine.Execute(new(ControlAction.PauseLayer, layer.Id));
                    clock.Seconds += .25;
                    Check(Same(await Capture(), later), $"{kind} holds on pause");
                    engine.Execute(new(ControlAction.PauseLayer, layer.Id));
                    layer.AttachMediaTime(new MediaTimeline(1, clock));
                }

                switch (kind)
                {
                    case EffectKind.AutoScroll:
                        Check(At(wet, .125) == 255 && At(wet, .375) == 0 && Math.Abs(At(wet, .625) - 128) < 2,
                            "Auto scroll wraps a quarter of the picture in one second");
                        Set("edges", 1);
                        Check(At(await Capture(), .125) == 0, "Auto scroll mirrors the incoming edge on request");
                        Set("edges", 0);
                        Set("speed", 0);
                        Set("direction", .5);
                        Set("offset", .25);
                        Check(Math.Abs(At(await Capture(), .125) - 128) < 2, "Auto scroll can reverse and position a still tile");
                        Set("offset", 0);
                        Set("tiles", 1.0 / 7);
                        var tiles = await Capture();
                        Check(At(tiles, .1) == 0 && At(tiles, .35) == 255 && At(tiles, .6) == 0 && At(tiles, .85) == 255,
                            "Auto scroll repeats whole tiles across the canvas");
                        break;
                    case EffectKind.PolarWarp:
                        Set("rotation", .84);
                        var ring = await Capture();
                        Check(At(ring, .8) == 0 && At(ring, .2) == 255, "Polar warp maps opposite angles to opposite source halves");
                        Set("copies", 1.0 / 7);
                        var pair = await Capture();
                        Check(Math.Abs(At(pair, .8, 0) - At(pair, .2, 0)) <= 3,
                            "Polar warp repeats the picture twice around the center");
                        break;
                    case EffectKind.CameraShake:
                        Set("axis", 0);
                        Set("roll", 0);
                        var horizontal = await Capture();
                        Check(At(horizontal, .75, 0) != At(dry, .75, 0) && At(horizontal, .75, 1) == At(dry, .75, 1),
                            "Camera shake can move only along the horizontal axis");
                        break;
                    case EffectKind.Stipple:
                        Set("ground", 1);
                        var dots = await Capture();
                        var gaps = 0;
                        var ink = 0;
                        for (var i = 3; i < dots.Rgba.Length; i += 4)
                        {
                            if (dry.Rgba[i] != 255) continue;
                            if (dots.Rgba[i] == 0) gaps++;
                            if (dots.Rgba[i] > 128) ink++;
                        }
                        Check(gaps > 50 && ink > 50 && Premultiplied(dots.Rgba), "Stipple can cut transparent gaps between colored dots");
                        break;
                    case EffectKind.BlockShuffle:
                        Set("split", 0);
                        Check(!Same(await Capture(), wet), "Block shuffle can separate the color channels");
                        Set("density", 0);
                        Check(Same(await Capture(), dry), "Block shuffle leaves unselected cells unchanged");
                        break;
                }
                Check(engine.UndoCount == history && layer.PlaybackRevision == revision, $"{kind} live controls preserve history and playback");
                engine.ReplaceEffects(address, []);
            }
        }
        finally { window.Close(); engine.StopAll(); }
    }
}
