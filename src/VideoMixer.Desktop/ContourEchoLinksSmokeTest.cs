using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyContourEchoLinks(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("Contour, echo and links: " + name);
            checks[name] = true;
        }

        var time = new BeatTestClock();
        var engine = new MixerEngine(new(1, 3), time);
        var preview = new MixerSurface(engine, null, Stopwatch.StartNew()) { Width = 320, Height = 180 };
        var output = new MixerSurface(engine, null, Stopwatch.StartNew()) { Width = 640, Height = 360 };
        var contexts = new[] { (Surface: preview, Label: "preview"), (Surface: output, Label: "output") };
        var window = new Window { Width = 1000, Height = 400, Content = Ui.Row(preview, output) };
        var layer = engine.Project.Layers[0];
        var address = new EffectAddress(EffectScope.Layer, layer.Id);
        async Task<ClipDefinition> Source(string name, string body)
        {
            var path = Path.Combine(directory, name + ".frag");
            await File.WriteAllTextAsync(path, "void mainImage(out vec4 c, in vec2 p) { vec2 uv=p/iResolution.xy; " + body + " }");
            return new() { Name = name, Kind = SourceKind.Shader, Source = path };
        }
        void Launch(int slot, double seconds)
        {
            time.Seconds = seconds;
            engine.Execute(new(ControlAction.LaunchClip, layer.Id, slot));
            layer.AttachMediaTime(new MediaTimeline(0, time));
        }
        async Task<(ulong Preview, ulong Output)> Pixels() => ((await preview.ProbeAsync()).Fingerprint, (await output.ProbeAsync()).Fingerprint);
        static int At(ThumbnailPixels pixels, double x, double y, int channel) =>
            pixels.Rgba[((int)(y * pixels.Height) * pixels.Width + (int)(x * pixels.Width)) * 4 + channel];

        engine.SetClip(layer.Id, 0, await Source("contour-height-field", """
            float elevation=.17+.63*uv.x+.14*sin(uv.x*10.0+uv.y*5.0)*cos(uv.y*8.0);
            c=vec4(vec3(elevation),abs(uv.y-.5)<.37 ? .65 : 0.0);
            """));
        engine.SetClip(layer.Id, 1, await Source("beat-echo-sprite", """
            vec3 tint=iTime<.10 ? vec3(1,0,0) : iTime<.23 ? vec3(0,1,0) : iTime<.35 ? vec3(0,0,1) : vec3(1);
            c=vec4(tint,all(lessThan(abs(uv-vec2(.21,.5)),vec2(.041,.15))) ? .8 : 0.0);
            """));
        engine.SetClip(layer.Id, 2, await Source("link-alpha-patch", """
            vec3 tint=uv.x<.5 ? vec3(1,.48,.21) : vec3(.24,.74,1);
            c=vec4(tint,all(lessThan(abs(uv-.5),vec2(.18,.23))) ? .65 : 0.0);
            """));

        window.Show(this);
        try
        {
            var contour = engine.AddEffect(address, EffectKind.ContourLines)!;
            var anchor = engine.AddEffect(address, EffectKind.Invert)!;
            anchor.Enabled = false;
            Launch(0, 0);
            EffectParameters.Set(contour, "scanStrength", 0);
            EffectParameters.Set(contour, "density", .12);
            var sparse = await Pixels();
            EffectParameters.Set(contour, "density", .68);
            var dense = await Pixels();
            Check(dense.Preview != sparse.Preview && dense.Output != sparse.Output &&
                contexts.All(c => c.Surface.LastEffectPasses == 1), "Contour density changes both render surfaces in one pass");
            EffectParameters.Set(contour, "lineWidth", 1);
            var bold = await Pixels();
            Check(bold.Preview != dense.Preview && bold.Output != dense.Output, "Contour line width changes independently of density");

            EffectParameters.Set(contour, "scanStrength", 1);
            EffectParameters.Set(contour, "scanRate", .65);
            var center = await output.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
            time.Seconds = .3;
            var shifted = await output.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
            Check(At(center, .5, .5, 2) > At(shifted, .5, .5, 2) + 10 &&
                At(shifted, .85, .5, 2) > At(center, .85, .5, 2) + 10, "Contour scan strip travels across the image");
            Check(At(shifted, .5, .05, 3) == 0 && At(shifted, .5, .5, 3) is >= 165 and <= 167,
                "Contour lines and scan preserve source alpha");
            SaveEffectPixels(shifted, Path.Combine(directory, "topographic-contours.png"));
            EffectParameters.Set(contour, "scanStrength", 0);
            Check(await Pixels() == bold, "Contour scan strength zero leaves fixed lines");
            engine.RemoveEffect(address, contour.Id);

            var echo = engine.AddEffect(address, EffectKind.BeatMultiEcho)!;
            echo.Amount = 1;
            EffectParameters.Set(echo, "stepOffset", .9);
            engine.MoveEffect(address, echo.Id, -1);
            Launch(1, 4);
            await Pixels();
            for (var index = 1; index <= 3; index++)
            {
                time.Seconds = 4 + index * .125;
                await Pixels();
            }
            foreach (var (surface, label) in contexts)
            {
                var frame = await surface.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
                var youngest = At(frame, .33, .5, 2);
                var middle = At(frame, .45, .5, 1);
                var oldest = At(frame, .57, .5, 0);
                Check(youngest is > 114 and < 140 && middle is > 65 and < 90 && oldest is > 37 and < 61 &&
                    At(frame, .21, .5, 0) > 195 && At(frame, .33, .5, 0) == 0 && At(frame, .65, .5, 3) == 0 &&
                    surface.ResidentTemporalTargets == 1, "Three beat samples are stepped and faded in one atlas · " + label);
                if (surface == output) SaveEffectPixels(frame, Path.Combine(directory, "beat-multi-echo.png"));
            }

            time.Seconds = 4.5;
            await Pixels();
            var wrapped = await output.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
            Check(At(wrapped, .57, .5, 1) > 37 && At(wrapped, .57, .5, 0) == 0,
                "Beat echo replaces the oldest sample when the atlas wraps");
            engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            var held = await Pixels();
            time.Seconds = 5.5;
            Check(await Pixels() == held, "Beat echo holds its samples while paused");
            engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            var resumed = await output.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
            Check(At(resumed, .57, .5, 3) == 0, "A skipped beat subdivision clears old echoes without catch-up");
            echo.Mix = 0;
            await Pixels();
            Check(contexts.All(c => c.Surface.ResidentTemporalTargets == 0), "Disabling beat echo releases its atlas on both surfaces");
            engine.RemoveEffect(address, echo.Id);

            var particles = engine.AddEffect(address, EffectKind.ImageParticles)!;
            particles.Amount = .8;
            EffectParameters.Set(particles, "motion", 0);
            EffectParameters.Set(particles, "density", .26);
            engine.MoveEffect(address, particles.Id, -1);
            Launch(2, 6);
            foreach (var (surface, label) in contexts)
            {
                EffectParameters.Set(particles, "linkStrength", 0);
                var dots = await surface.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
                Check(surface.LastEffectPasses == 2, "Unlinked Image to particles uses its original two passes · " + label);
                var allocations = surface.ReducedEffectTargetAllocationCount;
                EffectParameters.Set(particles, "linkReach", 1);
                EffectParameters.Set(particles, "linkStrength", .85);
                var linked = await surface.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
                var added = linked.Rgba.Where((alpha, index) => index % 4 == 3 && alpha > 8 && dots.Rgba[index] < 2).Count();
                Check(added > 20 && linked.Rgba.Chunk(4).All(pixel => pixel.Take(3).All(channel => channel <= pixel[3])) &&
                    At(linked, .05, .05, 3) == 0 && surface.LastEffectPasses == 3 &&
                    surface.ReducedEffectTargetAllocationCount == allocations,
                    "Particle links add premultiplied lines and share the dot target · " + label);
                if (surface == output) SaveEffectPixels(linked, Path.Combine(directory, "connected-particles.png"));
                EffectParameters.Set(particles, "linkReach", 0);
                var shortLinks = await surface.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
                var remaining = shortLinks.Rgba.Where((alpha, index) => index % 4 == 3 && alpha > 8 && dots.Rgba[index] < 2).Count();
                Check(remaining < added, "Shorter reach removes distant particle links · " + label);
                EffectParameters.Set(particles, "linkStrength", 0);
                var restored = await surface.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
                Check(restored.Rgba.SequenceEqual(dots.Rgba), "Turning off links restores the same dots · " + label);
            }
        }
        finally
        {
            window.Close();
            engine.StopAll();
        }
    }
}
