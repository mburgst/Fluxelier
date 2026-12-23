using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyLumaMesh(Dictionary<string, object> checks, string directory)
    {
        var clock = new BeatTestClock();
        var engine = new MixerEngine(new(1, 3), clock);
        using var media = new MediaPool();
        var preview = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 320, Height = 180 };
        var output = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 640, Height = 360 };
        var surfaces = new[] { (Surface: preview, Label: "preview"), (Surface: output, Label: "output") };
        var window = new Window { Width = 1000, Height = 400, Content = Ui.Row(preview, output) };
        var layer = engine.Project.Layers[0];
        var address = new EffectAddress(EffectScope.Layer, layer.Id);
        var mesh = engine.AddEffect(address, EffectKind.LumaMesh)!;
        var marker = engine.AddEffect(address, EffectKind.Invert)!;
        marker.Enabled = false;

        async Task<ClipDefinition> Shader(string name, string body)
        {
            var path = Path.Combine(directory, name + ".frag");
            await File.WriteAllTextAsync(path, "void mainImage(out vec4 c, in vec2 point) { " + body + " }");
            return new() { Name = name, Kind = SourceKind.Shader, Source = path };
        }

        engine.SetClip(layer.Id, 0, await Shader("luma-mesh-steps", """
            vec2 uv = point / iResolution.xy;
            vec3 rgb = uv.x < .5 ? vec3(.38, .08, .10) : vec3(.20, .90, .76);
            bool gap = all(lessThan(abs(uv - .5), vec2(.12)));
            c = vec4(rgb, gap ? 0.0 : (uv.y < .16 ? .55 : 1.0));
            """));
        engine.SetClip(layer.Id, 1, await Shader("luma-mesh-terrain", """
            vec2 p = (point / iResolution.xy - .5) * vec2(2.0, 1.45);
            vec2 first = p - vec2(-.37 + .22 * sin(2.0 * iTime), .12);
            vec2 second = p - vec2(.41, -.15);
            float ridge = .5 + .5 * cos(10.0 * p.x + 5.0 * p.y);
            float relief = clamp(.06 + .83 * exp(-6.3 * dot(first, first))
                + .64 * exp(-9.0 * dot(second, second)) + .14 * ridge * exp(-3.0 * abs(p.y)), 0.0, 1.0);
            vec3 color = mix(vec3(.045, .17, .30), vec3(.99, .82, .46), relief);
            c = vec4(color, 1.0);
            """));
        engine.SetClip(layer.Id, 2, await Shader("luma-mesh-overlap", """
            vec2 uv = point / iResolution.xy;
            bool nearBand = abs(uv.y - .28) < .07 && abs(uv.x - .5) > .12;
            bool farBand = abs(uv.y - .72) < .07;
            c = nearBand ? vec4(.05, .70, .10, .55) : (farBand ? vec4(.68, 0.0, 0.0, 1.0) : vec4(0.0));
            """));

        void Check(bool condition, string name, object? measured = null)
        {
            if (!condition) throw new IOException("Luma Mesh: " + name + (measured is null ? "" : $" ({measured})"));
            checks[name] = measured ?? true;
        }

        void Set(string? key, double value) =>
            engine.Execute(new(ControlAction.EffectParameter, EffectId: mesh.Id, ParameterKey: key), value);

        Task<ThumbnailPixels[]> Capture(Guid? before = null) => Task.WhenAll(surfaces.Select(s =>
            s.Surface.CaptureEffectInputAsync(before ?? marker.Id, CancellationToken.None)));

        static bool SamePixels(ThumbnailPixels[] a, ThumbnailPixels[] b) =>
            Enumerable.Range(0, a.Length).All(i => a[i].Rgba.AsSpan().SequenceEqual(b[i].Rgba));

        static (int Red, int Green, int Blue, int Alpha) At(ThumbnailPixels frame, double x, double y)
        {
            var i = ((int)(y * frame.Height) * frame.Width + (int)(x * frame.Width)) * 4;
            return (frame.Rgba[i], frame.Rgba[i + 1], frame.Rgba[i + 2], frame.Rgba[i + 3]);
        }

        static bool Premultiplied(ThumbnailPixels frame) =>
            frame.Rgba.Chunk(4).All(p => p[0] <= p[3] && p[1] <= p[3] && p[2] <= p[3]);

        static bool HalfStrength(ThumbnailPixels dry, ThumbnailPixels half, ThumbnailPixels full) =>
            Enumerable.Range(0, dry.Rgba.Length).All(p => Math.Abs(2 * half.Rgba[p] - dry.Rgba[p] - full.Rgba[p]) <= 3);

        static (double Width, double Height) Bounds(ThumbnailPixels frame, double top = 0, double bottom = 1,
            double left = 0, double right = 1, int minimumAlpha = 24)
        {
            var minX = frame.Width;
            var minY = frame.Height;
            var maxX = -1;
            var maxY = -1;
            for (var y = (int)(top * frame.Height); y < (int)(bottom * frame.Height); y++)
                for (var x = (int)(left * frame.Width); x < (int)(right * frame.Width); x++)
                {
                    if (frame.Rgba[(y * frame.Width + x) * 4 + 3] < minimumAlpha) continue;
                    minX = Math.Min(x, minX);
                    minY = Math.Min(y, minY);
                    maxX = Math.Max(x, maxX);
                    maxY = Math.Max(y, maxY);
                }
            return (Math.Max(0, maxX - minX + 1) / (double)frame.Width,
                Math.Max(0, maxY - minY + 1) / (double)frame.Height);
        }

        static int HorizontalStrokes(ThumbnailPixels frame)
        {
            // Between horizontal lines the vertical strokes contribute a steady baseline.
            // Measure the peaks above that baseline, clear of the mask opening.
            var left = (int)(.15 * frame.Width);
            var right = (int)(.37 * frame.Width);
            var coverage = new double[frame.Height];
            for (var y = 0; y < frame.Height; y++)
            {
                var row = y * frame.Width;
                for (var x = left; x < right; x++) coverage[y] += frame.Rgba[4 * (row + x) + 3];
                coverage[y] /= right - left;
            }
            return Enumerable.Range(3, frame.Height - 6).Count(y =>
                coverage[y] > coverage[y - 1] && coverage[y] >= coverage[y + 1] &&
                coverage[y] - Math.Max(coverage[y - 3], coverage[y + 3]) > 12);
        }

        static (double Dark, double Bright) MeanHeight(ThumbnailPixels frame)
        {
            var dark = 0d;
            var bright = 0d;
            var darkCount = 0;
            var brightCount = 0;
            for (var y = 0; y < frame.Height; y++)
                for (var x = 0; x < frame.Width; x++)
                {
                    var i = (y * frame.Width + x) * 4;
                    if (frame.Rgba[i + 3] < 32) continue;
                    var chroma = frame.Rgba[i] - frame.Rgba[i + 1];
                    if (chroma > 15) { dark += y; darkCount++; }
                    if (chroma < -20) { bright += y; brightCount++; }
                }
            return (dark / Math.Max(1, darkCount) / frame.Height, bright / Math.Max(1, brightCount) / frame.Height);
        }

        window.Show(this);
        try
        {
            engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
            var playback = layer.PlaybackRevision;
            var dry = await Capture(mesh.Id);
            Set("density", 0);
            Set("height", 0);
            Set("tilt", 0);
            var flat = await Capture();
            Check(mesh.Parameter("mode") == 0 && surfaces.All(s => s.Surface.RenderError is null && s.Surface.LastEffectPasses == 2 &&
                s.Surface.ReducedEffectTargetAllocationCount == 2 && !s.Surface.HasLumaMeshDepth),
                "Luma Mesh defaults to the two-pass wireframe without depth allocation");
            Set("density", .5);
            var dense = await Capture();
            Set("density", .4);
            Set("tilt", .75);
            var tilted = await Capture();
            Set("height", 1);
            var raised = await Capture();
            Set(null, .5);
            var half = await Capture();
            Set(null, 1);

            for (var i = 0; i < surfaces.Length; i++)
            {
                var label = surfaces[i].Label;
                var coarseRows = HorizontalStrokes(flat[i]);
                var denseRows = HorizontalStrokes(dense[i]);
                Check(coarseRows >= 7 && denseRows > 2 * coarseRows && layer.PlaybackRevision == playback,
                    "Luma Mesh density changes the connected rows without restarting playback · " + label,
                    new { CoarseRows = coarseRows, DenseRows = denseRows });
                var far = Bounds(tilted[i], .31, .41).Width;
                var near = Bounds(tilted[i], .64, .75).Width;
                Check(Bounds(tilted[i]).Height < .62 * Bounds(flat[i]).Height && near > far + .10,
                    "Luma Mesh tilt foreshortens the grid in perspective · " + label, new { Near = near, Far = far });
                var baseline = MeanHeight(tilted[i]);
                var relief = MeanHeight(raised[i]);
                Check(relief.Dark > baseline.Dark + .08 && relief.Bright < baseline.Bright - .06,
                    "Luma Mesh height lifts bright knots relative to dark knots · " + label,
                    new { FlatDark = baseline.Dark, RaisedDark = relief.Dark, FlatBright = baseline.Bright, RaisedBright = relief.Bright });
                Check(Bounds(flat[i], .42, .58, .42, .58, minimumAlpha: 1) == (0d, 0d) &&
                    Premultiplied(raised[i]) && HalfStrength(dry[i], half[i], raised[i]),
                    "Luma Mesh respects holes and blends premultiplied pixels by Strength · " + label);
            }

            Set("mode", 1);
            var filled = await Capture();
            Check(surfaces.All(s => s.Surface.RenderError is null && s.Surface.LastEffectPasses == 2 &&
                s.Surface.HasLumaMeshDepth && s.Surface.ReducedEffectTargetAllocationCount == 2) &&
                layer.PlaybackRevision == playback && mesh.Parameter("density") == .4 &&
                mesh.Parameter("height") == 1 && mesh.Parameter("tilt") == .75 && mesh.Amount == 1,
                "Luma Mesh Surface uses the same controls and color targets with a depth buffer");
            Set("density", 0);
            Check(!SamePixels(filled, await Capture()), "Luma Mesh Surface density changes the visible relief");
            Set("density", .4);
            Set("height", 0);
            var tiltedSurface = await Capture();
            Set("tilt", 0);
            var flatSurface = await Capture();
            Set("height", 1);
            Set("tilt", .75);
            Set(null, .5);
            var halfSurface = await Capture();
            Set(null, 1);

            for (var i = 0; i < surfaces.Length; i++)
            {
                var label = surfaces[i].Label;
                var front = At(flatSurface[i], .28, .36);
                var translucent = At(flatSurface[i], .23, .84);
                Check(front.Alpha == 255 && translucent.Alpha is >= 138 and <= 142 &&
                    Bounds(flatSurface[i], .42, .58, .42, .58, minimumAlpha: 1) == (0d, 0d) &&
                    Premultiplied(filled[i]) && HalfStrength(dry[i], halfSurface[i], filled[i]),
                    "Luma Mesh Surface fills cells and preserves coverage at full and half strength · " + label);
                var baseline = MeanHeight(tiltedSurface[i]);
                var relief = MeanHeight(filled[i]);
                Check(relief.Dark > baseline.Dark + .08 && relief.Bright < baseline.Bright - .06 &&
                    Bounds(tiltedSurface[i]).Height < .62 * Bounds(flatSurface[i]).Height &&
                    Bounds(tiltedSurface[i], .64, .75).Width > Bounds(tiltedSurface[i], .31, .41).Width + .10,
                    "Luma Mesh Surface shares wireframe height and perspective · " + label);
            }

            var bloom = engine.AddEffect(address, EffectKind.Bloom)!;
            await Capture();
            Check(surfaces.All(s => s.Surface.LastEffectPasses == 6 && s.Surface.HasLumaMeshDepth &&
                s.Surface.ReducedEffectTargetAllocationCount == 2),
                "Luma Mesh Surface and Bloom reuse the same reduced targets");
            engine.RemoveEffect(address, bloom.Id);
            Set("mode", 0);
            Check(SamePixels(raised, await Capture()) &&
                surfaces.All(s => !s.Surface.HasLumaMeshDepth && s.Surface.ReducedEffectTargetAllocationCount == 2),
                "Returning to Luma Mesh Wireframe restores its pixels and releases just the depth buffer");
            Set("mode", 1);
            await Capture();
            Set(null, 0);
            Check(SamePixels(dry, await Capture()) &&
                surfaces.All(s => s.Surface.LastEffectPasses == 0 && s.Surface.ReducedEffectBufferSize.Width == 0 &&
                    !s.Surface.HasLumaMeshDepth),
                "Luma Mesh strength zero skips all passes and releases the shared targets");
            Set(null, 1);
            engine.Execute(new(ControlAction.EffectMix, EffectId: mesh.Id), 0);
            Check(SamePixels(dry, await Capture()) && surfaces.All(s => s.Surface.LastEffectPasses == 0),
                "Luma Mesh with zero wet mix returns the original pixels");

            engine.Execute(new(ControlAction.EffectMix, EffectId: mesh.Id), 1);
            engine.Execute(new(ControlAction.LaunchClip, layer.Id, 2));
            Set("density", 1);
            var overlap = await Capture();
            for (var i = 0; i < surfaces.Length; i++)
            {
                var foreground = At(overlap[i], .35, .584);
                var throughHole = At(overlap[i], .50, .584);
                Check(foreground.Green > foreground.Red + 20 && foreground.Alpha is >= 138 and <= 142 &&
                    throughHole.Red > throughHole.Green + 50 && throughHole.Alpha == 255,
                    "Luma Mesh Surface depth selects the near face and shows farther geometry through its hole · " + surfaces[i].Label,
                    new { NearGreen = foreground.Green, NearAlpha = foreground.Alpha, FarRed = throughHole.Red, FarAlpha = throughHole.Alpha });
            }

            engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
            layer.AttachMediaTime(new MediaTimeline(0, clock));
            Set("density", .4);
            Set("mode", 0);
            var terrain = await Capture();
            Set("mode", 1);
            var terrainSurface = await Capture();
            clock.Seconds = .75;
            Check(!SamePixels(terrainSurface, await Capture()), "Luma Mesh Surface follows the current moving source");
            SaveEffectPixels(terrain[1], Path.Combine(directory, "luma-mesh.png"));
            SaveEffectPixels(terrainSurface[1], Path.Combine(directory, "luma-mesh-surface.png"));
            checks["Luma Mesh terrain preview"] = "luma-mesh.png";
            checks["Luma Mesh filled terrain preview"] = "luma-mesh-surface.png";
        }
        finally { engine.StopAll(); window.Close(); }
    }
}
