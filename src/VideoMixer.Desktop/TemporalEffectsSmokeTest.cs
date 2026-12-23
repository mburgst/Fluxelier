using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyTemporalEffects(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new IOException("Temporal effects: " + name);
            checks[name] = true;
        }

        var time = new BeatTestClock();
        var engine = new MixerEngine(new(2, 4), time);
        using var media = new MediaPool();
        var preview = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 320, Height = 180 };
        var output = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 640, Height = 360 };
        var contexts = new[] { (Surface: preview, Name: "preview"), (Surface: output, Name: "output") };
        var window = new Window { Width = 1000, Height = 400, Content = Ui.Row(preview, output) };
        var layer = engine.Project.Layers[0];

        async Task<ClipDefinition> Source(string name, string body)
        {
            var path = Path.Combine(directory, "temporal-" + name + ".frag");
            await File.WriteAllTextAsync(path, "void mainImage(out vec4 c,in vec2 p) { vec2 uv=p/iResolution.xy; " + body + " }");
            return new() { Name = name, Kind = SourceKind.Shader, Source = path };
        }
        void Launch(int slot)
        {
            engine.Execute(new(ControlAction.LaunchClip, layer.Id, slot));
            layer.AttachMediaTime(new MediaTimeline(0, time));
        }
        async Task Expect(Func<FrameProbe, bool> condition, string name)
        {
            foreach (var (surface, label) in contexts)
            {
                var probe = await surface.ProbeAsync();
                Check(condition(probe) && surface.RenderError is null, name + " · " + label);
            }
        }

        var tone = await Source("tone", "c=iTime<.2 ? vec4(1,0,0,1) : vec4(0,1,0,1);");
        var sprite = await Source("sprite", """
            float mask=iTime<.2 && all(lessThan(abs(uv-vec2(.25,.5)),vec2(.035,.12))) ? .5 : 0.;
            c=vec4(1.,0.,0.,mask);
            """);
        var blue = await Source("blue", "c=vec4(0,0,1,1);");
        var motion = await Source("motion", """
            vec3 color = fract(uv.x*80.) < .5 ? vec3(1,0,0) : vec3(0,0,1);
            if (uv.x>.6) color = iTime<.2 ? vec3(1,0,0) : vec3(0,1,0);
            c=vec4(color,.5);
            """);
        engine.SetClip(layer.Id, 0, tone);
        engine.SetClip(layer.Id, 1, sprite);
        engine.SetClip(layer.Id, 2, blue);
        engine.SetClip(layer.Id, 3, motion);
        var scope = new EffectAddress(EffectScope.Layer, layer.Id);
        window.Show(this);
        try
        {
            foreach (var kind in new[] { EffectKind.Trails, EffectKind.Echo, EffectKind.Feedback })
            {
                engine.ReplaceEffects(scope, []);
                var effect = engine.AddEffect(scope, kind)!;
                effect.Amount = .7;
                if (kind == EffectKind.Echo) EffectParameters.Set(effect, "interval", 0);
                Launch(0);
                await Expect(p => p.Red > 250 && p.Green < 2, $"{kind} seeds each GL context from its own initial frame");
                time.Seconds += .25;
                await Expect(p => p.Red > 90 && p.Green > 50, $"{kind} blends an earlier frame with the current input");
                var historyRevision = layer.PlaybackRevision;
                engine.Execute(new(ControlAction.PauseLayer, layer.Id));
                var paused = await preview.ProbeAsync();
                time.Seconds += 2;
                Check((await preview.ProbeAsync()).Fingerprint == paused.Fingerprint && layer.PlaybackRevision == historyRevision,
                    $"{kind} freezes history on clip pause");

                effect.Mix = 0;
                await Expect(p => p.Red < 2 && p.Green > 250, $"{kind} zero wet mix returns the current input");
                Check(contexts.All(c => c.Surface.ResidentTemporalTargets == 0 && c.Surface.LastEffectPasses == 0),
                    $"{kind} releases private history on bypass");
                effect.Mix = 1;
                await Expect(p => p.Red < 2 && p.Green > 250, $"{kind} re-enable starts with a clean history");
            }

            engine.ReplaceEffects(scope, []);
            var difference = engine.AddEffect(scope, EffectKind.FrameDifference)!;
            Launch(0);
            await Expect(p => p.Brightness < 2,"Frame difference starts with an empty matte in each context");
            time.Seconds += .25;
            await Expect(p => p.Red > 250 && p.Green > 250 && p.Blue > 250,"Frame difference identifies a change between equally opaque frames");
            time.Seconds += .25;
            await Expect(p => p.Brightness < 2,"Frame difference clears once the source is still");

            EffectParameters.Set(difference,"output",1);
            EffectParameters.Set(difference,"threshold",0);
            var inspection = engine.AddEffect(scope, EffectKind.Invert)!;
            inspection.Enabled = false;
            Launch(3);
            await Expect(p => p.Brightness < 2,"Switching sources does not borrow frame difference history");
            time.Seconds += .25;
            var motionInput = await preview.CaptureEffectInputAsync(inspection.Id,CancellationToken.None);
            int At(double x) => (motionInput.Height/2*motionInput.Width+(int)(motionInput.Width*x))*4;
            var staticDetail = At(.25);
            var movingDetail = At(.75);
            Check(motionInput.Rgba[staticDetail+3] == 0 && motionInput.Rgba[movingDetail+3] is >= 125 and <= 130 &&
                motionInput.Rgba[movingDetail+1] == motionInput.Rgba[movingDetail+3],
                "Motion cutout rejects static fine detail and preserves premultiplied alpha where the image changes");
            var savedDifference = ProjectStorage.CreateSnapshot(engine.Project).Layers[0].Effects.Single(e => e.Kind == EffectKind.FrameDifference);
            Check(savedDifference.Parameter("output") == 1 && savedDifference.Parameter("threshold") == 0,
                "Session roundtrip preserves the frame difference mode and threshold");
            difference.Mix = 0;
            await Expect(p => p.Brightness > 2,"Frame difference bypass restores the source");
            Check(contexts.All(c => c.Surface.ResidentTemporalTargets == 0),"Frame difference releases history on bypass");

            engine.ReplaceEffects(scope, []);
            var feedback = engine.AddEffect(scope, EffectKind.Feedback)!;
            feedback.Amount = 1;
            EffectParameters.Set(feedback, "zoom", .5);
            EffectParameters.Set(feedback, "rotation", .5);
            EffectParameters.Set(feedback, "shiftX", 1);
            var marker = engine.AddEffect(scope, EffectKind.Invert)!;
            marker.Enabled = false;
            Launch(1);
            await Expect(p => p.Brightness < 2, "Transparent sprite starts outside the central probe");
            time.Seconds += .25;
            var moved = await preview.ProbeAtAsync(.375, .5);
            var original = await preview.ProbeAtAsync(.25, .5);
            Check(moved.Red > 65 && original.Red < 4, "Feedback moves the earlier image by the configured drift");
            var capture = await preview.CaptureEffectInputAsync(marker.Id, CancellationToken.None);
            var offset = (capture.Height / 2 * capture.Width + (int)(capture.Width * .375)) * 4;
            var alpha = capture.Rgba[offset + 3];
            Check(alpha is > 65 and < 128 && capture.Rgba[offset] <= alpha + 1 &&
                capture.Rgba[offset + 1] == 0 && capture.Rgba[offset + 2] == 0,
                "Feedback preserves premultiplied alpha after historical content crosses transparent pixels");

            engine.Execute(new(ControlAction.Blackout));
            await Expect(p => p.Brightness < .1, "Blackout remains final over temporal effects");
            Check(contexts.All(c => c.Surface.ResidentTemporalTargets == 0), "Blackout clears temporal targets");
            engine.Execute(new(ControlAction.Blackout));
            Check((await preview.ProbeAtAsync(.375, .5)).Red < 4, "Blackout does not revive the prior sprite");

            engine.ReplaceEffects(scope, []);
            var trails = engine.AddEffect(scope, EffectKind.Trails)!;
            trails.Amount = 1;
            marker = engine.AddEffect(scope, EffectKind.Invert)!;
            marker.Enabled = false;
            Launch(0);
            await preview.ProbeAsync();
            time.Seconds += .25;
            Check((await preview.ProbeAsync()).Red > 140, "Layer history is warm before starting a transition");
            engine.SetLayerTransition(layer.Id, 2);
            Launch(2);
            Check((await preview.ProbeAsync()).Red > 140, "Outgoing fade keeps its original history");
            var incoming = await preview.CaptureEffectInputAsync(marker.Id, CancellationToken.None);
            var center = (incoming.Height / 2 * incoming.Width + incoming.Width / 2) * 4;
            Check(incoming.Rgba[center] == 0 && incoming.Rgba[center + 2] >= 253,
                "Incoming fade branch starts clean and does not sample the outgoing layer history");
            time.Seconds += 3;
            engine.AdvanceShow();
            await Expect(p => p.Blue > 250 && p.Red < 2, "Fade completion retires the outgoing history");
            Check(contexts.All(c => c.Surface.ResidentTemporalTargets == 2), "Only the incoming temporal history survives fade completion");

            engine.ReplaceEffects(scope, []);
            for (var index = 0; index < 9; index++) engine.AddEffect(scope, EffectKind.Trails);
            await preview.ProbeAsync();
            Check(preview.ResidentTemporalTargets <= 16 && preview.LastEffectPasses <= 16,
                "Replacing a temporal chain stays within the budget while the old history retires");
            // The first frame can still have a slot occupied by the old history until its cleanup.
            await preview.ProbeAsync();
            Check(preview.ResidentTemporalTargets == 16 && preview.LastEffectPasses <= 16 &&
                preview.RenderError?.Contains("limit reached", StringComparison.Ordinal) == true,
                "Temporal image memory and draw count are bounded with an explicit preview warning");
            engine.StopAll();
            await Expect(p => p.Brightness < .1, "Stopping playback removes temporal output");
            Check(contexts.All(c => c.Surface.ResidentTemporalTargets == 0), "Inactive layers release all temporal targets");

            await VerifyStaticFileCutout(engine, media, directory, contexts, Check);
        }
        finally { engine.StopAll(); window.Close(); }
    }

    private static async Task VerifyStaticFileCutout(MixerEngine engine, MediaPool media, string directory,
        (MixerSurface Surface, string Name)[] contexts, Action<bool, string> check)
    {
        var path = Path.Combine(directory, "temporal-static-background.mkv");
        var start = new ProcessStartInfo(media.FfmpegPath!)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        // Keep the 16×16 probe inside the shaded opening on the 320×180 preview, clear of the filtered edges.
        const string scene = "color=c=red:s=160x90:r=12:d=4.5," +
            "drawbox=x=0:y=0:w=20:h=90:color=yellow:t=fill," +
            "drawbox=x=36:y=18:w=47:h=54:color=lime:t=fill:enable='between(t,1,2.5)'," +
            "drawbox=x=92:y=18:w=47:h=54:color=lime:t=fill:enable='gt(t,2.5)'," +
            "drawbox=x=116:y=38:w=14:h=14:color=0xd00000:t=fill:enable='gt(t,2.5)'";
        foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-f", "lavfi", "-i", scene,
            "-an", "-c:v", "ffv1", "-threads", "1", "-y", path }) start.ArgumentList.Add(arg);
        using (var process = Process.Start(start)!)
        {
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var detail = await errors;
            if (process.ExitCode != 0) throw new IOException("Could not generate the static-background video fixture. " + detail);
        }

        var backdrop = engine.Project.Layers[0];
        var foreground = engine.Project.Layers[1];
        engine.ReplaceEffects(new(EffectScope.Layer, backdrop.Id), []);
        engine.SetLayerTransition(backdrop.Id, 0);
        engine.Execute(new(ControlAction.LaunchClip, backdrop.Id, 2)); // The blue shader reveals keyed areas.
        engine.SetClip(foreground.Id, 0, new() { Name = "Static background fixture", Source = path,
            Kind = SourceKind.Video, Playback = new(Mode: ClipPlayMode.OnceHold) });
        var clip = foreground.Clips[0]!;
        var preset = EffectPresetCatalog.All.Single(p => p.Name == "Motion cutout + hands");
        check(engine.ApplyEffectPreset(new(EffectScope.Clip, foreground.Id, clip.Id), preset),
            "The combined preset can key a video clip against a static reference");

        void TogglePause()
        {
            engine.Execute(new(ControlAction.PauseLayer, foreground.Id));
            media.Synchronize(engine.Project);
        }
        void LaunchHeld()
        {
            engine.Execute(new(ControlAction.LaunchClip, foreground.Id, 0));
            TogglePause(); // Let both GL contexts see the first decoded frame before the subject enters.
        }
        async Task Wait(Func<bool> ready, string message)
        {
            var timeout = Stopwatch.StartNew();
            while (!ready() && timeout.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(20);
            if (!ready()) throw new IOException(message + " " + media.ErrorFor(foreground.Id));
        }
        bool SourceIsGreen(double x)
        {
            if (media.FrameFor(foreground.Id) is not { } frame) return false;
            lock (frame.SyncRoot)
            {
                var pixel = (frame.Height / 2 * frame.Width + (int)(x * frame.Width)) * 4;
                return frame.Version > 0 && frame.Pixels[pixel + 1] > 200 && frame.Pixels[pixel] < 20;
            }
        }
        static bool Blue(FrameProbe sample) => sample.Blue > 240 && sample.Red < 10 && sample.Green < 10;
        static bool Green(FrameProbe sample) => sample.Green > 220 && sample.Red < 20 && sample.Blue < 20;
        async Task ExpectZones(string name, bool left = false, bool right = false)
        {
            foreach (var (surface, label) in contexts)
            {
                // Decoder publication precedes presentation. Allow an aligned effect frame to reach this context.
                var timer = Stopwatch.StartNew();
                bool expected;
                do
                {
                    var leftSample = await surface.ProbeAtAsync(.32, .5);
                    var rightSample = await surface.ProbeAtAsync(.7, .5);
                    var detail = await surface.ProbeAtAsync(.06, .5);
                    expected = (left ? Green(leftSample) : Blue(leftSample)) &&
                        (right ? Green(rightSample) : Blue(rightSample)) && Blue(detail);
                } while (!expected && surface.RenderError is null && timer.ElapsedMilliseconds < 250);
                check(expected && surface.RenderError is null, name + " · " + label);
            }
        }

        LaunchHeld();
        await Wait(() => media.FrameFor(foreground.Id)?.Version > 0, "Missing clean first video frame.");
        await ExpectZones("Static video cutout keys its first frame and keeps fixed detail transparent");
        TogglePause();
        await Wait(() => SourceIsGreen(.32), "Video fixture did not show the left foreground subject.");
        await ExpectZones("Static video cutout shows the subject entering on the left", left: true);
        await Wait(() => SourceIsGreen(.7), "Video fixture did not show the right foreground subject.");
        await ExpectZones("Static video cutout clears the former position as the subject moves", right: true);
        TogglePause();
        await ExpectZones("Pausing preserves the static video cutout", right: true);
        TogglePause();
        await Wait(() => media.Ended(foreground.Id), "Video fixture did not reach its final stationary frames.");
        await ExpectZones("Static video cutout retains the subject after it stops moving", right: true);
        foreach (var (surface, label) in contexts)
            check(Blue(await surface.ProbeAtAsync(123d / 160, .5)), "Static video cutout leaves a shaded background opening transparent · " + label);
        engine.Execute(new(ControlAction.StopLayer, foreground.Id));
        media.Synchronize(engine.Project);
        LaunchHeld();
        await Wait(() => media.FrameFor(foreground.Id)?.Version > 0, "Missing first video frame after restart.");
        await ExpectZones("Restarting the video starts from a fresh static reference");
    }
}
