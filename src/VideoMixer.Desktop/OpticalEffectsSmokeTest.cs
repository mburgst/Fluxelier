using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyLightLeakAndTiltShift(Dictionary<string, object> checks, string directory)
    {
        var clock = new BeatTestClock();
        var engine = new MixerEngine(new(1, 1), clock);
        using var media = new MediaPool();
        var preview = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 320, Height = 180 };
        var output = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 640, Height = 360 };
        var surfaces = new[] { (Surface: preview, Label: "preview"), (Surface: output, Label: "output") };
        var window = new Window { Width = 1000, Height = 400, Content = Ui.Row(preview, output) };
        var layer = engine.Project.Layers[0];
        var path = Path.Combine(directory, "optical-effects-test.frag");
        await File.WriteAllTextAsync(path, """
            void mainImage(out vec4 c, in vec2 point) {
                vec2 uv = point / iResolution.xy;
                uv.y = 1.0 - uv.y;
                vec2 cell = floor(uv * vec2(64.0, 36.0));
                float gray = mix(.16, .68, mod(cell.x + cell.y, 2.0));
                float alpha = uv.y > .85 ? (uv.x < .45 ? 0.0 : .5) : 1.0;
                c = vec4(vec3(gray), alpha);
            }
            """);
        engine.SetClip(layer.Id, 0, new() { Name = "Optical test chart", Kind = SourceKind.Shader, Source = path });
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        var address = new EffectAddress(EffectScope.Clip, layer.Id, layer.ActiveClip!.Id);
        var leak = engine.AddEffect(address, EffectKind.LightLeak)!;
        var tilt = engine.AddEffect(address, EffectKind.TiltShift)!;
        var marker = engine.AddEffect(address, EffectKind.Invert)!;
        leak.Enabled = tilt.Enabled = marker.Enabled = false;

        void Check(bool condition, string name, object? measured = null)
        {
            if (!condition) throw new IOException("Optical effects: " + name + (measured is null ? "" : $" ({measured})"));
            checks[name] = measured ?? true;
        }

        void Set(EffectDefinition effect, string? key, double value) => engine.Execute(
            new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: key), value);

        Task<ThumbnailPixels[]> Capture() => Task.WhenAll(surfaces.Select(s =>
            s.Surface.CaptureEffectInputAsync(marker.Id, CancellationToken.None)));

        static (int Red, int Green, int Blue, int Alpha) At(ThumbnailPixels frame, double x, double y)
        {
            var offset = ((int)(y * frame.Height) * frame.Width + (int)(x * frame.Width)) * 4;
            return (frame.Rgba[offset], frame.Rgba[offset + 1], frame.Rgba[offset + 2], frame.Rgba[offset + 3]);
        }

        static bool Premultiplied(ThumbnailPixels frame) =>
            frame.Rgba.Chunk(4).All(p => p[0] <= p[3] && p[1] <= p[3] && p[2] <= p[3]);

        static bool HalfStrength(ThumbnailPixels dry, ThumbnailPixels half, ThumbnailPixels full) =>
            Enumerable.Range(0, dry.Rgba.Length).All(i => Math.Abs(2 * half.Rgba[i] - dry.Rgba[i] - full.Rgba[i]) <= 3);

        window.Show(this);
        try
        {
            var dry = await Capture();
            leak.Enabled = true;
            Set(leak, null, 1);
            var staticLeak = await Capture();
            Check(surfaces.All(s => s.Surface.LastEffectPasses == 1 && s.Surface.ReducedEffectBufferSize.Width == 0),
                "Light Leak uses one pass and no reduced targets");
            clock.Seconds = .25;
            var staticLater = await Capture();
            Set(leak, null, .5);
            var halfLeak = await Capture();
            Set(leak, null, 0);
            var zeroLeak = await Capture();
            Check(surfaces.All(s => s.Surface.LastEffectPasses == 0), "Light Leak skips its pass at zero Strength");

            clock.Seconds = 0;
            engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            Set(leak, null, 1);
            Set(leak, "beatAnimation", 1);
            var peak = await Capture();
            clock.Seconds = .25;
            var trough = await Capture();
            Set(leak, "rate", .6);
            var longerCycle = await Capture();

            for (var i = 0; i < surfaces.Length; i++)
            {
                var label = surfaces[i].Label;
                var warm = At(staticLeak[i], .085, .40);
                var tint = At(longerCycle[i], .085, .40);
                var source = At(dry[i], .085, .40);
                Check(warm.Red > warm.Green + 14 && warm.Green > warm.Blue + 10 &&
                    At(staticLeak[i], .84, .40) == At(dry[i], .84, .40),
                    "Light Leak concentrates warm light at the edge · " + label,
                    new { warm.Red, warm.Green, warm.Blue, SourceRed = source.Red });
                Check(staticLater[i].Rgba.AsSpan().SequenceEqual(staticLeak[i].Rgba) &&
                    zeroLeak[i].Rgba.AsSpan().SequenceEqual(dry[i].Rgba) && HalfStrength(dry[i], halfLeak[i], staticLeak[i]),
                    "Light Leak stays static with beat animation off and blends the full effect by Strength · " + label);
                Check(layer.Paused && peak[i].Rgba.AsSpan().SequenceEqual(staticLeak[i].Rgba) &&
                    trough[i].Rgba.AsSpan().SequenceEqual(dry[i].Rgba) && tint.Red > source.Red + 10 && tint.Red < warm.Red - 10,
                    "Light Leak follows the session beat and Cycle with a paused source · " + label,
                    new { PeakRed = warm.Red, HalfBeatRedWithTwoBeatCycle = tint.Red, SourceRed = source.Red });
                Check(Premultiplied(staticLeak[i]) && Enumerable.Range(0, dry[i].Rgba.Length / 4)
                    .All(p => dry[i].Rgba[4 * p + 3] == staticLeak[i].Rgba[4 * p + 3]),
                    "Light Leak preserves input alpha · " + label);
            }

            leak.Enabled = false;
            tilt.Enabled = true;
            var horizontal = await Capture();
            Check(surfaces.All(s => s.Surface.LastEffectPasses == 4 && s.Surface.ReducedEffectBufferSize.Width > 0),
                "Tilt-Shift uses four passes on the existing reduced targets");
            Set(tilt, null, .5);
            var halfTilt = await Capture();
            Set(tilt, null, 1);
            Set(tilt, "width", .62);
            var wider = await Capture();
            Set(tilt, "width", .28);
            Set(tilt, "centerY", .18);
            var movedUp = await Capture();
            Set(tilt, "centerY", .5);
            Set(tilt, "rotation", .75);
            var diagonal = await Capture();
            Set(tilt, "rotation", 1);
            Set(tilt, "centerX", .17);
            var movedLeft = await Capture();

            for (var i = 0; i < surfaces.Length; i++)
            {
                var label = surfaces[i].Label;
                const double centerX = 32.5 / 64, left = 10.5 / 64, diagonalX = 22.5 / 64, oppositeX = 41.5 / 64;
                const double centerY = 18.5 / 36, top = 6.5 / 36, nearBand = 10.5 / 36, diagonalY = 8.5 / 36;
                Check(At(horizontal[i], left, centerY) == At(dry[i], left, centerY) &&
                    Math.Abs(At(horizontal[i], centerX, top).Red - At(dry[i], centerX, top).Red) > 30 &&
                    Math.Abs(At(horizontal[i], centerX, nearBand).Red - At(dry[i], centerX, nearBand).Red) > 12 &&
                    At(wider[i], centerX, nearBand) == At(dry[i], centerX, nearBand),
                    "Tilt-Shift keeps the focus band sharp and adjusts its width · " + label);
                Check(At(movedUp[i], centerX, top) == At(dry[i], centerX, top) &&
                    Math.Abs(At(movedUp[i], left, centerY).Red - At(dry[i], left, centerY).Red) > 30 &&
                    At(movedLeft[i], left, centerY) == At(dry[i], left, centerY) &&
                    Math.Abs(At(movedLeft[i], centerX, centerY).Red - At(dry[i], centerX, centerY).Red) > 30,
                    "Tilt-Shift moves the band independently along both axes · " + label);
                Check(At(diagonal[i], diagonalX, diagonalY) == At(dry[i], diagonalX, diagonalY) &&
                    Math.Abs(At(diagonal[i], oppositeX, diagonalY).Red - At(dry[i], oppositeX, diagonalY).Red) > 30,
                    "Tilt-Shift rotates the band in pixel space · " + label);
                Check(Premultiplied(horizontal[i]) && HalfStrength(dry[i], halfTilt[i], horizontal[i]) &&
                    At(horizontal[i], centerX, .04).Alpha == 255, "Tilt-Shift blends by Strength with clean alpha and opaque borders · " + label);
            }

            var allocations = surfaces.Select(s => s.Surface.ReducedEffectTargetAllocationCount).ToArray();
            var bloom = engine.AddEffect(address, EffectKind.Bloom)!;
            await Task.WhenAll(surfaces.Select(s => s.Surface.ProbeAsync()));
            Check(surfaces.All(s => s.Surface.LastEffectPasses == 8) &&
                surfaces.Select(s => s.Surface.ReducedEffectTargetAllocationCount).SequenceEqual(allocations),
                "Tilt-Shift and Bloom reuse the same reduced targets");
            engine.RemoveEffect(address, bloom.Id);
            Set(tilt, null, 0);
            var zeroTilt = await Capture();
            engine.Execute(new(ControlAction.EffectMix, EffectId: tilt.Id), 0);
            Set(tilt, null, 1);
            var dryMix = await Capture();
            Check(surfaces.All(s => s.Surface.RenderError is null && s.Surface.LastEffectPasses == 0 &&
                s.Surface.ReducedEffectBufferSize.Width == 0) &&
                Enumerable.Range(0, dry.Length).All(i => dry[i].Rgba.AsSpan().SequenceEqual(zeroTilt[i].Rgba) &&
                    dry[i].Rgba.AsSpan().SequenceEqual(dryMix[i].Rgba)),
                "Tilt-Shift skips and releases unused reduced targets at zero Strength or Wet / dry");
        }
        finally { window.Close(); engine.StopAll(); }
    }
}
