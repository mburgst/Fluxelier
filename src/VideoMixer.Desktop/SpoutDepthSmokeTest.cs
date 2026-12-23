using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifySpoutAndDepth(Dictionary<string, object> checks, string directory)
    {
        var fixture = new MixerEngine();
        var backdrop = fixture.Project.Layers[0];
        var layer = fixture.Project.Layers[1];
        var other = fixture.Project.Layers[2];
        var green = Path.Combine(directory, "depth-mask-backdrop.frag");
        await File.WriteAllTextAsync(green, "void mainImage(out vec4 c, in vec2 p) { c = vec4(0.0, 1.0, 0.0, 1.0); }");
        var inputName = $"Fluxelier Spout fixture {Environment.ProcessId}";
        var outputName = $"Fluxelier Program probe {Environment.ProcessId}";
        var clip = new ClipDefinition { Name = "Spout fixture", Kind = SourceKind.Spout, Source = inputName };
        fixture.SetClip(backdrop.Id, 1, new() { Name = "Depth mask backdrop", Kind = SourceKind.Shader, Source = green });
        fixture.SetClip(layer.Id, 0, clip);
        fixture.SetClip(other.Id, 0, clip with { Id = Guid.NewGuid() });
        var original = _engine.Project;
        using var cancel = new CancellationTokenSource();
        var sender = Task.Run(() => SendDepthFixture(inputName, cancel.Token));
        SpoutInput? monitor = null;
        try
        {
            _engine.Load(fixture.Project);
            await Wait(() => SpoutNative.ListSenders().Contains(inputName), "Spout enumerates an SDK sender by its exact name");
            Check(_media.ActiveDecoderCount == 0, "Opening a set leaves Spout clips stopped");
            _engine.Execute(new(ControlAction.LaunchColumn, Slot: 0));
            await Wait(() => _media.FrameFor(layer.Id) is not null && _media.FrameFor(other.Id) is not null,
                "Spout publishes an SDK texture as a live clip");
            Check(ReferenceEquals(_media.FrameFor(layer.Id), _media.FrameFor(other.Id)) && _media.ActiveDecoderCount == 1,
                "Two placements reuse one Spout receiver");
            _engine.Execute(new(ControlAction.StopLayer, other.Id));

            var fileAddress = new EffectAddress(EffectScope.Clip, layer.Id, clip.Id);
            Check(StartSpoutOutput(outputName, 720) is null, "Program Spout output starts explicitly");
            await Wait(() => SpoutNative.ListSenders().Contains(outputName), "Program registers the requested Spout output");
            monitor = new(outputName, Task.CompletedTask);
            await Wait(() => Pixel(monitor.Frame, .5, .15) is { R: > 200, B: < 30 } &&
                Pixel(monitor.Frame, .5, .86) is { R: < 30, B: > 200 }, "Spout round trip preserves RGB and top/bottom orientation");
            Check(monitor.Frame is { Width: 1280, Height: 720 }, "Spout sends 720p independently of the Program panel size");
            _engine.Execute(new(ControlAction.MasterOpacity), .5);
            await Wait(() => Pixel(monitor.Frame, .5, .15) is { R: > 100 and < 130 }, "Spout includes the final master fader");
            _engine.Execute(new(ControlAction.MasterOpacity), 1);
            _preview.IsVisible = false;
            _engine.Execute(new(ControlAction.Blackout));
            await Wait(() => Pixel(monitor.Frame, .5, .15) is { R: 0, G: 0, B: 0, A: 255 },
                "Blackout reaches the shared Program texture while the Program GL surface is hidden");
            _engine.Execute(new(ControlAction.Blackout));
            _preview.IsVisible = true;
            await Wait(() => Pixel(monitor.Frame, .5, .15) is { R: > 200, B: < 30 }, "Program resumes after Blackout");

            Check(_engine.AddEffect(fileAddress, EffectKind.DepthMap) is not null, "Depth Map inserts on the Spout clip");
            await Wait(() => _preview.AppliedModelDepth, "Depth Anything runs on a live Spout clip and uploads a map");
            await Wait(() => Pixel(monitor.Frame, .5, .15) is { } top && Pixel(monitor.Frame, .5, .86) is { } bottom &&
                Gray(top) && Gray(bottom) && Math.Abs(top.R - bottom.R) > 18,
                "The modeled depth image reaches a Spout receiver with distinct distances");
            var frame = _media.FrameFor(layer.Id);
            var topDepth = Pixel(monitor.Frame, .5, .15)!.Value.R;
            var bottomDepth = Pixel(monitor.Frame, .5, .86)!.Value.R;
            var topIsFarther = topDepth < bottomDepth;
            _engine.ReplaceEffects(fileAddress, []);
            var fog = _engine.AddEffect(fileAddress, EffectKind.DepthFog)!;
            _engine.EditEffect(new(ControlAction.EffectParameter, EffectId: fog.Id, ParameterKey: "start"), 0);
            _engine.EditEffect(new(ControlAction.EffectParameter, EffectId: fog.Id, ParameterKey: "softness"), 0);
            await Wait(() => _preview.AppliedModelDepth && Pixel(monitor.Frame, .5, topIsFarther ? .15 : .86) is { G: > 75 },
                "Depth Fog uses the modeled distance to tint Program");
            _engine.ReplaceEffects(fileAddress, []);
            var focus = _engine.AddEffect(fileAddress, EffectKind.DepthFocus)!;
            _engine.EditEffect(new(ControlAction.EffectParameter, EffectId: focus.Id, ParameterKey: "focus"), 0);
            await Wait(() => _preview.AppliedModelDepth, "Depth Focus shader evaluates its model map");
            Check(_preview.RenderError is null && ReferenceEquals(frame, _media.FrameFor(layer.Id)),
                "Model effects preserve the Spout receiver and decoder frame identity");
            _engine.ReplaceEffects(fileAddress, []);
            await Wait(() => !_preview.AppliedModelDepth, "Bypassing depth returns to ordinary Program rendering");

            await VerifyDepthMask(fileAddress, topDepth, bottomDepth);
            Check(ReferenceEquals(frame, _media.FrameFor(layer.Id)), "Depth Mask keeps the active receiver frame through edits and Blackout");
            _engine.ReplaceEffects(fileAddress, []);

            await cancel.CancelAsync();
            await sender;
            await Wait(() => _media.ErrorFor(layer.Id)?.Contains("sender missing", StringComparison.OrdinalIgnoreCase) == true &&
                _media.FrameFor(layer.Id) is null, "Losing a Spout sender clears its picture and asks for a local retry");
            using (var retryStop = new CancellationTokenSource())
            {
                var retry = Task.Run(() => SendDepthFixture(inputName, retryStop.Token));
                try
                {
                    await Wait(() => SpoutNative.ListSenders().Contains(inputName), "The external sender can register again");
                    Check(_media.FrameFor(layer.Id) is null, "Spout stays offline until an explicit relaunch");
                    _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
                    await Wait(() => _media.FrameFor(layer.Id) is not null, "Explicit launch restores the same sender");
                    monitor.Stop(); await monitor.Completion; monitor = null;
                    await StopSpoutOutputAsync();
                    await Wait(() => !SpoutNative.ListSenders().Contains(outputName), "Stopping Program output unregisters the sender");
                    var hd = outputName + " HD";
                    Check(StartSpoutOutput(hd, 1080) is null, "Program Spout output can restart at 1080p");
                    await Wait(() => SpoutNative.ListSenders().Contains(hd), "Program registers the 1080p sender");
                    monitor = new(hd, Task.CompletedTask);
                    await Wait(() => monitor.Frame is { Width: 1920, Height: 1080 } &&
                        Pixel(monitor.Frame, .5, .15) is { R: > 200, B: < 30 }, "The 1080p receiver gets correctly oriented Program pixels");
                    _engine.AddEffect(new(EffectScope.Master), EffectKind.DepthMap);
                    await Wait(() => _preview.AppliedModelDepth, "The master chain applies modeled depth to Program");
                    _engine.StopAll();
                    await Wait(() => !_preview.AppliedModelDepth && Pixel(monitor.Frame, .5, .15) is { R: 0, G: 0, B: 0, A: 255 },
                        "Stopping all sources keeps Program black with a master depth effect enabled");
                }
                finally { await retryStop.CancelAsync(); await retry; }
            }
        }
        finally
        {
            _preview.IsVisible = true;
            if (monitor is not null) { monitor.Stop(); await monitor.Completion; }
            await cancel.CancelAsync();
            await sender;
            await StopSpoutOutputAsync();
            _engine.Load(original);
        }

        void Check(bool success, string label)
        {
            if (!success) throw new IOException("Spout/depth: " + label);
            checks[label] = true;
        }

        async Task VerifyDepthMask(EffectAddress address, byte topDepth, byte bottomDepth)
        {
            var nearY = topDepth > bottomDepth ? .15 : .86;
            var farY = nearY == .15 ? .86 : .15;
            var cutoff = 1 - (topDepth + bottomDepth) / 510d;
            var nearDistance = 1 - Math.Max(topDepth, bottomDepth) / 255d;
            _engine.Execute(new(ControlAction.LaunchClip, backdrop.Id, 1));
            var mask = _engine.AddEffect(address, EffectKind.DepthMask)!;
            void Set(string key, double value) => _engine.EditEffect(new(ControlAction.EffectParameter, EffectId: mask.Id, ParameterKey: key), value);
            (byte R, byte G, byte B, byte A)? At(double y) => Pixel(monitor?.Frame, .5, y);
            bool ShowsSource(double y) => y == .15 ? At(y) is { R: > 200, G: < 30, B: < 30 } : At(y) is { R: < 30, G: < 30, B: > 200 };
            bool ShowsBackdrop(double y) => At(y) is { R: < 20, G: > 230, B: < 20 };
            bool ShowsBlend(double y) => y == .15 ? At(y) is { R: > 40 and < 210, G: > 45 and < 215, B: < 30 }
                : At(y) is { R: < 30, G: > 45 and < 215, B: > 40 and < 210 };

            Set("cutoff", cutoff);
            Set("softness", 0);
            await Wait(() => _preview.AppliedModelDepth && ShowsSource(nearY) && ShowsBackdrop(farY),
                "Depth Mask keeps near pixels and reveals a lower layer through far pixels");
            Check(_preview.LastEffectPasses == 1, "Depth Mask uses one effect pass");
            Set("keep", 1);
            await Wait(() => ShowsBackdrop(nearY) && ShowsSource(farY), "Depth Mask switches to keeping far pixels");
            Set("keep", 0);
            Set("cutoff", nearDistance);
            Set("softness", .4);
            await Wait(() => ShowsBlend(nearY), "Feather mixes the foreground color and backdrop at the depth boundary");
            Set("softness", 0);
            Set("cutoff", cutoff);
            _engine.Execute(new(ControlAction.EffectMix, EffectId: mask.Id), .5);
            await Wait(() => ShowsSource(nearY) && ShowsBlend(farY), "Depth Mask Mix scales the premultiplied cutout");
            _engine.Execute(new(ControlAction.EffectMix, EffectId: mask.Id), 0);
            await Wait(() => !_preview.AppliedModelDepth && ShowsSource(nearY) && ShowsSource(farY), "Zero Mix bypasses Depth Mask");
            _engine.Execute(new(ControlAction.EffectMix, EffectId: mask.Id), 1);
            await Wait(() => _preview.AppliedModelDepth && ShowsBackdrop(farY), "Depth Mask resumes with its saved cutoff");
            _engine.Execute(new(ControlAction.Blackout));
            await Wait(() => !_preview.AppliedModelDepth && At(nearY) is { R: 0, G: 0, B: 0, A: 255 },
                "Blackout overrides Depth Mask and clears its active depth pass");
            _engine.Execute(new(ControlAction.Blackout));
            await Wait(() => ShowsSource(nearY) && ShowsBackdrop(farY), "Depth Mask recovers after Blackout");
            _engine.Execute(new(ControlAction.StopLayer, backdrop.Id));
        }

        async Task Wait(Func<bool> ready, string label)
        {
            for (var attempt = 0; attempt < 160; attempt++)
            {
                if (ready()) { Check(true, label); return; }
                await Task.Delay(45);
            }
            throw new IOException($"Spout/depth: {label}. Input={_media.ErrorFor(layer.Id)}, output={SpoutOutputStatus}, " +
                $"receiver={monitor?.Status}, depth={_media.Depth.Error}, GL={_preview.RenderError}");
        }
    }

    private static bool Gray((byte R, byte G, byte B, byte A) sample) =>
        sample.R == sample.G && sample.G == sample.B && sample.A == 255;

    private static (byte R, byte G, byte B, byte A)? Pixel(VideoFrame? frame, double x, double y)
    {
        if (frame is null) return null;
        lock (frame.SyncRoot)
        {
            var index = ((int)(y * frame.Height) * frame.Width + (int)(x * frame.Width)) * 4;
            return (frame.Pixels[index], frame.Pixels[index + 1], frame.Pixels[index + 2], frame.Pixels[index + 3]);
        }
    }

    private static async Task SendDepthFixture(string name, CancellationToken stop)
    {
        using var endpoint = SpoutNative.Open(name, send: true);
        const int width = 320, height = 180;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            // A colored ceiling and floor plus a receding checker perspective.
            var index = (y * width + x) * 4;
            var floor = y > height * .63;
            var ceiling = y < height * .28;
            var shade = (byte)(((x / 20 + y / 12) & 1) == 0 ? 85 : 130);
            pixels[index] = ceiling ? (byte)240 : floor ? (byte)12 : shade;
            pixels[index + 1] = ceiling || floor ? (byte)12 : (byte)(shade + 38);
            pixels[index + 2] = floor ? (byte)240 : ceiling ? (byte)12 : shade;
            pixels[index + 3] = 255;
        }
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(34));
        try
        {
            do
            {
                if (SpoutNative.Send(endpoint, pixels, width, height) != 1) throw new IOException("Spout fixture could not send.");
            } while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
}
