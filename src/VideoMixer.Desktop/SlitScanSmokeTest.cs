using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifySlitScan(Dictionary<string, object> checks, string directory)
    {
        var time = new BeatTestClock();
        var engine = new MixerEngine(new(1, 2), time);
        using var media = new MediaPool();
        var preview = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 320, Height = 180 };
        var output = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 640, Height = 360 };
        var contexts = new[] { (Surface: preview, Label: "preview"), (Surface: output, Label: "output") };
        var window = new Window { Width = 1000, Height = 400, Content = Ui.Row(preview, output) };
        var layer = engine.Project.Layers[0];
        var address = new EffectAddress(EffectScope.Layer, layer.Id);

        async Task<ClipDefinition> Shader(string name, string body)
        {
            var path = Path.Combine(directory, name + ".frag");
            await File.WriteAllTextAsync(path, "void mainImage(out vec4 c, in vec2 point) { " + body + " }");
            return new() { Name = name, Kind = SourceKind.Shader, Source = path };
        }

        engine.SetClip(layer.Id, 0, await Shader("slit-scan-timestamp", """
            vec2 uv = point / iResolution.xy;
            float alpha = uv.y > .9 ? (uv.x > .8 ? 0.0 : .25 + .125 * iTime) : 1.0;
            c = vec4(.25 * iTime, .2 + .5 * uv.x, .1 + .5 * uv.y, alpha);
            """));
        engine.SetClip(layer.Id, 1, await Shader("slit-scan-new-source", "c = vec4(0.0, 0.0, 1.0, 1.0);"));
        var scan = engine.AddEffect(address, EffectKind.SlitScan)!;
        var marker = engine.AddEffect(address, EffectKind.Invert)!;
        marker.Enabled = false;
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        layer.AttachMediaTime(new MediaTimeline(0, time));
        var playback = layer.PlaybackRevision;

        void Check(bool condition, string name, object? measured = null)
        {
            if (!condition) throw new IOException("Slit Scan: " + name + (measured is null ? "" : $" ({measured})"));
            checks[name] = measured ?? true;
        }

        void Set(string? key, double value) =>
            engine.Execute(new(ControlAction.EffectParameter, EffectId: scan.Id, ParameterKey: key), value);

        Task<ThumbnailPixels[]> Capture(Guid? before = null) => Task.WhenAll(contexts.Select(c =>
            c.Surface.CaptureEffectInputAsync(before ?? marker.Id, CancellationToken.None)));

        Task<FrameProbe[]> Probe() => Task.WhenAll(contexts.Select(c => c.Surface.ProbeAsync()));

        static (int Red, int Green, int Blue, int Alpha) At(ThumbnailPixels frame, double x, double y)
        {
            var offset = ((int)(y * frame.Height) * frame.Width + (int)(x * frame.Width)) * 4;
            return (frame.Rgba[offset], frame.Rgba[offset + 1], frame.Rgba[offset + 2], frame.Rgba[offset + 3]);
        }

        static bool SamePixels(ThumbnailPixels[] a, ThumbnailPixels[] b) =>
            Enumerable.Range(0, a.Length).All(i => a[i].Rgba.AsSpan().SequenceEqual(b[i].Rgba));

        window.Show(this);
        try
        {
            var first = await Capture();
            Check(SamePixels(first, await Capture(scan.Id)), "Slit Scan warms up with the current input");
            // Wrap the 25-tile atlas and leave two gaps in the capture cadence.
            for (var sample = 1; sample <= 27; sample++)
            {
                if (sample is 21 or 25) continue;
                time.Seconds = .125 * sample;
                await Probe();
            }

            var dry = await Capture(scan.Id);
            var leftToRight = await Capture();
            Set("timeSpan", 1);
            var longSpan = await Capture();
            Set("timeSpan", .5);
            Set("direction", 1d / 3);
            var rightToLeft = await Capture();
            Set("direction", 2d / 3);
            var topToBottom = await Capture();
            Set("direction", 1);
            var bottomToTop = await Capture();
            Set("direction", 0);
            Set(null, .5);
            var half = await Capture();
            Set(null, 1);

            for (var i = 0; i < contexts.Length; i++)
            {
                var label = contexts[i].Label;
                var left = At(leftToRight[i], .1, .5);
                var center = At(leftToRight[i], .5, .5);
                var right = At(leftToRight[i], .9, .5);
                Check(left.Red is >= 206 and <= 213 && center.Red is >= 179 and <= 187 && right.Red is >= 154 and <= 162 &&
                    Math.Abs(right.Red - At(leftToRight[i], .9, .8).Red) <= 2 &&
                    Math.Abs(right.Green - At(dry[i], .9, .5).Green) <= 3,
                    "Slit Scan selects progressively older images across vertical strips after atlas wrap · " + label,
                    new { LeftRed = left.Red, CenterRed = center.Red, RightRed = right.Red });
                var longer = At(longSpan[i], .9, .5).Red;
                Check(longer is >= 96 and <= 104 && layer.PlaybackRevision == playback,
                    "Slit Scan extends the lookback to two seconds immediately · " + label, longer);
                Check(Math.Abs(At(rightToLeft[i], .1, .5).Red - right.Red) <= 3 &&
                    Math.Abs(At(rightToLeft[i], .9, .5).Red - left.Red) <= 3 &&
                    At(topToBottom[i], .5, .12).Red > At(topToBottom[i], .5, .88).Red + 40 &&
                    At(bottomToTop[i], .5, .88).Red > At(bottomToTop[i], .5, .12).Red + 40,
                    "Slit Scan switches axis and reverses the order of the strips · " + label);
                var partial = At(leftToRight[i], .5, .05);
                Check(leftToRight[i].Rgba.Chunk(4).All(p => p[0] <= p[3] && p[1] <= p[3] && p[2] <= p[3]) &&
                    partial.Alpha < At(dry[i], .5, .05).Alpha - 10 && At(leftToRight[i], .9, .05).Alpha == 0 &&
                    Enumerable.Range(0, dry[i].Rgba.Length).All(j =>
                        Math.Abs(2 * half[i].Rgba[j] - dry[i].Rgba[j] - leftToRight[i].Rgba[j]) <= 3),
                    "Slit Scan carries historical alpha and interpolates the whole effect by Strength · " + label);
            }
            Check(contexts.All(c => c.Surface.ResidentTemporalTargets == 1 && c.Surface.LastEffectPasses == 1 &&
                c.Surface.RenderError is null), "Slit Scan retains one atlas per context with one pass between samples");

            engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            time.Seconds += 3;
            var paused = await Capture();
            Check(layer.Paused && SamePixels(leftToRight, paused), "Slit Scan freezes the strip history on source pause");

            engine.SetLayerTransition(layer.Id, .5);
            engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
            var incoming = await Capture();
            Check(incoming.All(f => At(f, .9, .5) == (0, 0, 255, 255)) &&
                contexts.All(c => c.Surface.ResidentTemporalTargets == 2),
                "Slit Scan starts the incoming fade branch with its own clean history");
            time.Seconds += 1;
            engine.AdvanceShow();
            await Probe();
            Check(contexts.All(c => c.Surface.ResidentTemporalTargets == 1),
                "Slit Scan retires the outgoing atlas after the fade");

            Set(null, 0);
            var zeroStrength = await Capture();
            Check(SamePixels(incoming, zeroStrength) &&
                contexts.All(c => c.Surface.ResidentTemporalTargets == 0 && c.Surface.LastEffectPasses == 0),
                "Slit Scan frees its targets at zero Strength");
            Set(null, 1);
            await Probe();
            Set("timeSpan", 0);
            var zeroSpan = await Capture();
            Check(SamePixels(incoming, zeroSpan) &&
                contexts.All(c => c.Surface.ResidentTemporalTargets == 0 && c.Surface.LastEffectPasses == 0),
                "Slit Scan frees its targets at zero Time span");
            Set("timeSpan", .5);
            await Probe();
            engine.Execute(new(ControlAction.Blackout));
            Check((await Probe()).All(p => p.Brightness < .1) && contexts.All(c => c.Surface.ResidentTemporalTargets == 0),
                "Slit Scan discards history at Blackout");
        }
        finally { engine.StopAll(); window.Close(); }
    }
}
