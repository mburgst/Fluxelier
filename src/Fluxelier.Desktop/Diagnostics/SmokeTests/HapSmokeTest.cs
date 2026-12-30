using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    /// <summary>Hap videos go to the graphics card as they are and look the same as through the ordinary decoder.</summary>
    private async Task VerifyHapVideos(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string name, object? detail = null)
        {
            if (!ok) throw new IOException($"Hap: {name} {detail} {_preview.RenderError} {_media.ErrorFor(_engine.Project.Layers[0].Id)}");
            checks[name] = detail ?? true;
        }
        async Task Wait(Func<bool> ready, string name, Func<object>? detail = null)
        {
            for (var clock = Stopwatch.StartNew(); !ready() && clock.Elapsed.TotalSeconds < 15;) await Task.Delay(20);
            Check(ready(), name, ready() ? null : detail?.Invoke());
        }
        async Task<ClipDefinition> Encode(string name, params string[] arguments)
        {
            var path = Path.Combine(directory, name);
            await ExternalProcess.RunAsync(_media.FfmpegPath!, ["-hide_banner", "-loglevel", "error", "-nostdin", .. arguments, "-y", path], directory, TimeSpan.FromSeconds(40));
            return MediaImport.FromFile(path);
        }

        var encoders = await ExternalProcess.RunAsync(_media.FfmpegPath!, ["-hide_banner", "-encoders"], directory, TimeSpan.FromSeconds(20));
        Check(encoders.Contains(" hap "), "This FFmpeg writes Hap videos");
        var fixture = new MixerEngine();
        fixture.SetResolution(MediaResolution.HD720);
        var (below, layer) = (fixture.Project.Layers[0], fixture.Project.Layers[1]);
        fixture.SetClip(below.Id, 0, new() { Name = "Below", Kind = SourceKind.Generator, Source = GeneratorCatalog.Color, Fill = new(0x00C000) });
        const string picture = "testsrc2=size=640x360:rate=30:duration=1,format=rgba,geq=r='r(X,Y)':g='g(X,Y)':b='b(X,Y)':a='if(gt(X,480),0,255)'";
        var kinds = new[] { ("hap", "Hap"), ("hap_alpha", "Hap Alpha"), ("hap_q", "Hap Q") };
        for (var index = 0; index < kinds.Length; index++)
        {
            var (format, name) = kinds[index];
            var direct = await Encode(format + ".mov", "-f", "lavfi", "-i", picture, "-c:v", "hap", "-format", format, "-chunks", "2");
            // The same pictures in another container go through the ordinary decoder.
            var decoded = await Encode(format + ".mkv", "-i", direct.Source, "-c", "copy");
            if (index == 0) fixture.SetClip(below.Id, 1, MediaImport.FromFile(decoded.Source) with { Playback = new(0, null, ClipPlayMode.OnceHold) });
            fixture.SetClip(layer.Id, index, direct with { Name = name, Playback = new(0, null, ClipPlayMode.OnceHold) });
            fixture.SetClip(layer.Id, index + 4, decoded with { Name = name + " decoded", Playback = new(0, null, ClipPlayMode.OnceHold) });
        }
        // A fixed mark makes the geometry check independent of the current animation frame.
        const string square = "testsrc2=size=256x256:rate=60:duration=2,drawbox=x=88:y=88:w=80:h=80:color=red:t=fill";
        fixture.SetClip(layer.Id, 3, await Encode("fast.mov", "-f", "lavfi", "-i", square, "-c:v", "hap"));
        _engine.Load(fixture.Project);
        (below, layer) = (_engine.Project.Layers[0], _engine.Project.Layers[1]);
        void Launch(int slot) => _engine.Execute(new(ControlAction.LaunchClip, layer.Id, slot));
        VideoFrame? Frame() => _media.FrameFor(layer.Id);
        try
        {
            _engine.Execute(new(ControlAction.LaunchClip, below.Id, 0));
            Check(_preview.ReadsPackedTextures, "The graphics card takes packed textures");
            (double X, double Y)[] places = [(.07, .1), (.21, .33), (.35, .62), (.5, .5), (.63, .2), (.7, .8), (.82, .4), (.95, .9)];
            for (var index = 0; index < kinds.Length; index++)
            {
                async Task<List<FrameProbe>> Look(int slot)
                {
                    Launch(slot);
                    await Wait(() => _media.Ended(layer.Id) && Frame() is { Version: > 0 }, $"{layer.Clips[slot]!.Name} plays to its end");
                    await Task.Delay(120);
                    var seen = new List<FrameProbe>();
                    foreach (var (x, y) in places) seen.Add(await _preview.ProbeAtAsync(x, y));
                    return seen;
                }
                var name = kinds[index].Item2;
                var uploads = _preview.PackedTextureUploads;
                var direct = await Look(index);
                Check(Frame() is { Format: not FrameFormat.Rgba, Width: 640, Height: 360 } && _preview.PackedTextureUploads > uploads, name + " stays packed on its way to the graphics card", Frame()!.Format);
                if (name == "Hap Q")
                {
                    // A second video makes the ordinary RGBA batch eligible. The opaque Hap Q image must keep its colors.
                    _engine.SetLayerTransition(below.Id, 0);
                    _engine.Execute(new(ControlAction.LaunchClip, below.Id, 1));
                    await Wait(() => _media.Ended(below.Id), "The second video reaches its held frame");
                    var draws = _preview.BatchedVideoDraws;
                    var sample = await _preview.ProbeAtAsync(places[0].X, places[0].Y);
                    Check(_preview.BatchedVideoDraws == draws && Math.Abs(sample.Red - direct[0].Red) <= 2 &&
                        Math.Abs(sample.Green - direct[0].Green) <= 2 && Math.Abs(sample.Blue - direct[0].Blue) <= 2,
                        "A second video preserves the Hap Q color conversion", sample);
                    _engine.Execute(new(ControlAction.LaunchClip, below.Id, 0));
                }
                uploads = _preview.PackedTextureUploads;
                var decoded = await Look(index + 4);
                Check(Frame() is { Format: FrameFormat.Rgba, Width: 1280 } && _preview.PackedTextureUploads == uploads, name + " in another container is decoded");
                var difference = direct.Zip(decoded).Max(pair => Math.Max(Math.Abs(pair.First.Red - pair.Second.Red), Math.Max(Math.Abs(pair.First.Green - pair.Second.Green), Math.Abs(pair.First.Blue - pair.Second.Blue))));
                Check(_preview.RenderError is null && difference < 14, name + " shows the same picture on both ways", difference);
                if (name == "Hap Alpha") Check(direct[^1].Green > 185 && direct[^1].Red < 6, "The transparent part shows the layer below", direct[^1]);
            }

            _engine.SetLayerTransition(layer.Id, 0);
            Launch(3);
            await Wait(() => Frame() is { Version: > 0 }, "A square video starts");
            await Task.Delay(100);
            var left = await _preview.ProbeAtAsync(.1, .5);
            var middle = await _preview.ProbeAtAsync(.5, .5);
            var right = await _preview.ProbeAtAsync(.9, .5);
            static bool Background(FrameProbe pixel) => pixel.Green is > 185 and < 200 && pixel.Red < 6 && pixel.Blue < 6;
            Check(Background(left) && Background(right) && middle.Red > 235 && middle.Green < 15 && middle.Blue < 15,
                "It keeps its shape and leaves the sides free", new { left, middle, right });
            var (published, clock) = (_media.Diagnostics().Single().Frames, Stopwatch.StartNew());
            await Task.Delay(1000);
            var rate = (_media.Diagnostics().Single().Frames - published) / clock.Elapsed.TotalSeconds;
            Check(rate is > 40 and < 75, "It plays with the 60 pictures per second of its file", rate);
            // Fingerprint covers the entire frame, regardless of the probe position.
            Check((await _preview.ProbeAtAsync(.5, .5)).Fingerprint != middle.Fingerprint,
                "The square Hap animation changes on screen across the rate measurement");

            var clip = layer.Clips[3]!;
            _engine.SetClipPlayback(layer.Id, clip.Id, new(.2, 1.2, ClipPlayMode.Loop) { Direction = ClipDirection.Reverse });
            await Wait(() => _media.SourceSeconds(layer.Id) is > .9, "It runs backwards");
            var before = _media.SourceSeconds(layer.Id);
            await Task.Delay(200);
            Check(_media.SourceSeconds(layer.Id) < before && Frame()!.Format == FrameFormat.Dxt1, "Backwards needs no decoder either", _media.SourceSeconds(layer.Id));

            _engine.SetClipPlayback(layer.Id, clip.Id, new(0, 1, ClipPlayMode.Loop) { LoopFadeSeconds = .4 });
            await Wait(() => _media.LoopFor(layer.Id) is not null, "The end of a loop fades into its beginning");
            var faded = await _preview.ProbeAsync();
            Check(_preview.RenderError is null && _media.LoopFor(layer.Id) is not { Frame.Format: FrameFormat.Rgba }, "Both pictures of the fade are packed", faded);

            _engine.SetLayerTransition(layer.Id, .5);
            Launch(0);
            await Task.Delay(200);
            await _preview.ProbeAsync();
            Check(_preview.RenderError is null, "Two packed videos mix in a transition");
            await Wait(() => layer.Transition is null, "The transition ends");
            await SmokeCapture(this, Path.Combine(directory, "hap.png"));
            checks["Hap screenshot"] = "hap.png";

            Launch(3);
            await Wait(() => layer.Transition is null && Frame() is { Format: FrameFormat.Dxt1 }, "It starts again");
            var effect = _engine.AddEffect(new(EffectScope.Clip, layer.Id, clip.Id), EffectKind.FrameDifference)!;
            foreach (var parameter in new[] { "output", "handFill", "reference" })
                _engine.Execute(new(ControlAction.EffectParameter, layer.Id, EffectId: effect.Id, ParameterKey: parameter), 1);
            await Wait(() => Frame() is { Format: FrameFormat.Rgba }, "An effect that looks for people gets ordinary pixels", () => Frame()!.Format);
            Check(_media.ErrorFor(layer.Id) is null, "The clip goes on");
        }
        finally { _engine.StopAll(); }
    }
}
