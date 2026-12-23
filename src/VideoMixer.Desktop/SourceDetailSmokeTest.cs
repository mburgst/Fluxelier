using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifySourceDetail(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name, object? data = null)
        {
            if (!success) throw new IOException($"Source detail: {name} · {data}");
            checks[name] = data ?? true;
        }

        var ffmpeg = _media.FfmpegPath ?? throw new IOException("The source detail test needs FFmpeg.");
        var image = Path.Combine(directory, "camera-pan.png");
        var video = Path.Combine(directory, "camera-pan.mkv");
        var proxy = Path.Combine(directory, "camera-pan-proxy.mkv");
        var panorama = Path.Combine(directory, "native-panorama.png");
        var graphic = Path.Combine(directory, "native-graphic.png");
        await ExternalProcess.RunAsync(ffmpeg, ["-loglevel", "error", "-y", "-f", "lavfi", "-i", "color=yellow:s=320x480",
            "-frames:v", "1", graphic], null, TimeSpan.FromSeconds(30));
        await ExternalProcess.RunAsync(ffmpeg, ["-loglevel", "error", "-y", "-f", "lavfi", "-i",
            "color=red:s=5120x720,drawbox=x=0:y=0:w=640:h=ih:c=lime:t=fill,drawbox=x=4480:y=0:w=640:h=ih:c=blue:t=fill",
            "-frames:v", "1", panorama], null, TimeSpan.FromSeconds(30));
        // The red stripes expose the loss of source detail from scaling before the crop.
        const string pattern = "nullsrc=s=3840x2160,format=gbrp,geq=r='if(lt(X,1920),255*between(mod(X,4),1,2),0)':g='190*gte(X,1920)':b='if(lt(Y,1080),64,210)'";
        await ExternalProcess.RunAsync(ffmpeg, ["-loglevel", "error", "-y", "-filter_threads", "2", "-f", "lavfi", "-i", pattern,
            "-frames:v", "1", image], null, TimeSpan.FromSeconds(30));
        foreach (var (path, width) in new[] { (video, 3840), (proxy, 640) })
            await ExternalProcess.RunAsync(ffmpeg, ["-loglevel", "error", "-y", "-framerate", "30", "-i", image,
                "-vf", $"scale={width}:-1", "-frames:v", "1", "-c:v", "ffv1", "-pix_fmt", "bgr0", "-threads", "2", path],
                null, TimeSpan.FromSeconds(30));

        var fixture = new MixerEngine();
        var row = fixture.Project.Layers[0];
        fixture.SetClip(row.Id, 0, MediaImport.FromFile(image));
        fixture.SetClip(row.Id, 1, MediaImport.FromFile(video) with { Playback = new(0, null, ClipPlayMode.OnceHold) });
        var original = fixture.Project.Resources.Single(resource => resource.Source == video);
        var proxyLink = await VideoProxyInspector.InspectAsync(original, proxy, FfmpegLocator.FindProbe(), CancellationToken.None);
        Check(fixture.SetVideoProxy(original, proxyLink), "Attach a current proxy to the UHD video fixture");
        var profile = new OutputProfile { Width = 1920, Height = 1080 };
        fixture.ApplyOutputs(fixture.Project, fixture.Project.Outputs, new()
        {
            Enabled = true, CanvasWidth = 1920, CanvasHeight = 1080, Profiles = [profile]
        });
        fixture.SetResolution(MediaResolution.FullHD1080);
        _engine.Load(fixture.Project);
        _engine.StopAll();
        foreach (var clip in row.Clips.OfType<ClipDefinition>())
            _engine.AddEffect(new(EffectScope.Clip, row.Id, clip.Id), EffectKind.Transform)!.Amount = .75;
        _engine.SetClip(row.Id, 2, MediaImport.FromFile(panorama));
        _engine.SetClip(row.Id, 3, MediaImport.FromFile(graphic) with { Framing = new() });

        var surface = new MixerSurface(_engine, _media, _clock) { Width = 640, Height = 360, OutputProfileId = profile.Id };
        var window = new Window { Width = 700, Height = 415, Content = surface };
        window.Show(this);

        async Task<VideoFrame> WaitForFrame(int width)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (_media.ErrorFor(row.Id) is null && !(_media.FrameFor(row.Id) is { Version: > 0 } ready && ready.Width == width))
                await Task.Delay(25, timeout.Token);
            if (_media.ErrorFor(row.Id) is { } error) throw new IOException(error);
            return _media.FrameFor(row.Id)!;
        }

        async Task<(byte Red, byte Green, byte Blue)> ReadAt(int x, int y)
        {
            await surface.ProbeAsync();
            var sample = await surface.CaptureOutputAsync(160, 90, CancellationToken.None);
            var pixel = (y * sample.Width + x) * 3;
            return (sample.Rgb[pixel], sample.Rgb[pixel + 1], sample.Rgb[pixel + 2]);
        }

        try
        {
            Select(row.Id, 0, true);
            await WaitForFrame(1920);
            var scaled = await ReadAt(40, 20);
            _resolution.SelectedIndex = 3;
            Check(_engine.Project.Resolution == MediaResolution.UltraHD2160, "Decode quality menu selects 4K source detail");
            var still = await WaitForFrame(3840);
            var detailed = await ReadAt(40, 20);
            Check(still.Height == 2160 && surface.CompositionPixels == (1920, 1080) && detailed.Red > 235 && detailed.Red > scaled.Red + 55,
                "1080p output retains the original stripe detail at 200% zoom", new { fullHdRed = scaled.Red, sourceDetailRed = detailed.Red });

            var stillClip = row.ActiveClip!;
            var stillTransform = stillClip.Effects.Single();
            var mixTarget = new ControlTarget(ControlAction.EffectMix, EffectId: stillTransform.Id);
            _engine.Execute(mixTarget, 0);
            Check(_engine.AssignDriver(mixTarget, lfo: new(mixTarget, 1, 1)), "A driver activates Transform from a zero base mix");
            var drivenMix = await ReadAt(40, 20);
            Check(drivenMix == detailed, "Driven wet mix keeps the source-detail crop");
            var track = new ClipKeyframeTrack(stillTransform.Id, "y", false, [new(0, .75), new(.05, .25)]);
            Check(_engine.SetClipKeyframes(row.Id, stillClip, null, stillTransform.Id, "y", track), "Author position keyframes on the image");
            var animated = await ReadAt(80, 45);
            Check(animated.Blue is > 200 and < 220, "The UHD crop follows clip position keyframes");

            var xTarget = new ControlTarget(ControlAction.EffectParameter, EffectId: stillTransform.Id, ParameterKey: "x");
            async Task<byte> SampleLfo(double cyclePosition)
            {
                const double beats = 128;
                var phase = cyclePosition - _engine.SamplePerformance().Beat / beats;
                phase -= Math.Floor(phase);
                var driver = new ParameterDriver(xTarget, .25, .75, ModulationWave.Sine, ModulationClock.Beats, beats, phase);
                if (!_engine.AssignDriver(xTarget, lfo: driver)) throw new IOException("Could not assign the position LFO.");
                return (await ReadAt(80, 45)).Green;
            }
            var right = await SampleLfo(0);
            var left = await SampleLfo(.5);
            Check(right is > 180 and < 200 && left < 10, "The UHD crop follows both ends of a sine LFO", new { right, left });

            Select(row.Id, 1, true);
            var frame = await WaitForFrame(3840);
            Check(!_media.UsesProxy(row.Id), "4K quality decodes the original video with a proxy assigned");
            var effect = row.ActiveClip!.Effects.Single();
            _engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: "x"), .25);
            _engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: "y"), .25);
            var corner = await ReadAt(80, 45);
            Check(corner.Green is > 180 and < 200 && corner.Blue is > 200 and < 220 && ReferenceEquals(frame, _media.FrameFor(row.Id)),
                "Diagonal movement samples the bottom-right of the same video frame", new { corner.Red, corner.Green, corner.Blue });

            _resolution.SelectedIndex = 2;
            await WaitForFrame(1920);
            Check(_media.UsesProxy(row.Id), "Full HD quality resumes using the assigned proxy");

            var videoClip = row.ActiveClip!;
            _engine.ReplaceEffects(new(EffectScope.Clip, row.Id, videoClip.Id), []);
            _engine.SetClipFraming(row.Id, videoClip, new());
            await WaitForFrame(3840);
            Check(!_media.UsesProxy(row.Id) && (await ReadAt(40, 20)).Red > 235,
                "Original-size video shows a native Full HD crop without Transform");

            _resolution.SelectedIndex = 0;
            Select(row.Id, 2, true);
            await WaitForFrame(640);
            _sizeAndPosition.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(50);
            var dialog = OwnedWindows.OfType<ClipFramingWindow>().Single();
            dialog.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
            dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Apply"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var wide = await WaitForFrame(5120);
            var wideClip = row.ActiveClip!;
            var center = await ReadAt(80, 45);
            var above = await ReadAt(80, 5);
            Check(wide.Height == 720 && center.Red > 245 && above == (0, 0, 0), "Native panorama keeps its 720-pixel height on the 1080p canvas");
            _engine.SetClipFraming(row.Id, wideClip, new(X: 2080));
            var leftEdge = await ReadAt(80, 45);
            _engine.SetClipFraming(row.Id, wideClip, new(X: -2080));
            var rightEdge = await ReadAt(80, 45);
            Check(leftEdge.Green > 245 && rightEdge.Blue > 245, "X offsets reveal both ends of a 5120-pixel panorama");
            _engine.SetClipFraming(row.Id, wideClip, new(.25, 0, 240));
            var outside = await ReadAt(80, 45);
            var inside = await ReadAt(80, 65);
            Check(outside == (0, 0, 0) && inside.Red > 245, "Scale and vertical offset place the image inside the canvas");
            _engine.Undo();
            Check(ReferenceEquals(wide, _media.FrameFor(row.Id)) && (await ReadAt(80, 45)).Blue > 245,
                "Placement edits and Undo preserve the original frame and restore the visible crop");
            _engine.SetClipFraming(row.Id, wideClip, new());
            var pan = _engine.AddEffect(new(EffectScope.Clip, row.Id, wideClip.Id), EffectKind.Transform)!;
            _engine.Execute(new(ControlAction.EffectParameter, EffectId: pan.Id, ParameterKey: "x"), 1);
            Check((await ReadAt(40, 45)).Green > 245, "Transform can pan into original pixels beyond the initial canvas crop");
            _engine.SetClipFraming(row.Id, wideClip, new(2));
            _engine.Execute(new(ControlAction.EffectParameter, EffectId: pan.Id, ParameterKey: "travel"), 1);
            var panLeft = await ReadAt(5, 45);
            _engine.Execute(new(ControlAction.EffectParameter, EffectId: pan.Id, ParameterKey: "x"), 0);
            var panRight = await ReadAt(155, 45);
            Check(panLeft.Green > 245 && panRight.Blue > 245,
                "Source edges pans across a scaled panorama more than five canvas widths wide");
            _engine.SetClipFraming(row.Id, wideClip, new(2, 1700, 0));
            _engine.Execute(new(ControlAction.EffectParameter, EffectId: pan.Id), .75);
            _engine.Execute(new(ControlAction.EffectParameter, EffectId: pan.Id, ParameterKey: "pivotX"), .2);
            _engine.Execute(new(ControlAction.EffectParameter, EffectId: pan.Id, ParameterKey: "x"), 1);
            panLeft = await ReadAt(1, 45);
            _engine.Execute(new(ControlAction.EffectParameter, EffectId: pan.Id, ParameterKey: "x"), 0);
            panRight = await ReadAt(158, 45);
            Check(panLeft.Green > 245 && panRight.Blue > 245, "Edge travel aligns both ends with a source offset and an off-center pivot");
            _engine.Execute(new(ControlAction.EffectParameter, EffectId: pan.Id, ParameterKey: "x"), .5);
            var neutral = await ReadAt(80, 45);
            _engine.Execute(new(ControlAction.EffectParameter, EffectId: pan.Id, ParameterKey: "travel"), 0);
            Check(neutral == await ReadAt(80, 45), "Neutral edge travel retains the authored framing");

            Select(row.Id, 3, true);
            await WaitForFrame(320);
            var graphicCenter = await ReadAt(80, 45);
            Check(graphicCenter.Red > 245 && graphicCenter.Green > 245 && (await ReadAt(100, 45)) == (0, 0, 0),
                "A small graphic at 100% occupies its own pixel dimensions on the canvas");

            var outputs = _engine.Project.Outputs;
            _engine.ApplyOutputs(_engine.Project, outputs, outputs with { CanvasWidth = 1080, CanvasHeight = 1920 });
            var audition = new ClipAuditionWindow(ClipAudition.Capture(_engine, row.Id, row.ActiveClip!.Id)!);
            audition.Show(this);
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var layerId = audition.Engine.Project.Layers[0].Id;
                while (audition.Media.FrameFor(layerId) is not { Version: > 0 }) await Task.Delay(25, timeout.Token);
                var portrait = await audition.Surface.CaptureOutputAsync(320, 180, timeout.Token);
                var minX = portrait.Width; var minY = portrait.Height; var maxX = -1; var maxY = -1;
                for (var y = 0; y < portrait.Height; y++)
                    for (var x = 0; x < portrait.Width; x++)
                    {
                        if (portrait.Rgb[(y * portrait.Width + x) * 3] < 220) continue;
                        minX = Math.Min(x, minX); maxX = Math.Max(x, maxX);
                        minY = Math.Min(y, minY); maxY = Math.Max(y, maxY);
                    }
                var aspect = (maxX - minX + 1) / (double)(maxY - minY + 1);
                Check(maxY > minY && Math.Abs(aspect - 320d / 480) < .08,
                    "Audition preserves the graphic aspect on a portrait canvas", new { aspect });
            }
            finally { audition.Close(); await audition.Cleanup; }
            var portraitOutputs = _engine.Project.Outputs;
            _engine.ApplyOutputs(_engine.Project, portraitOutputs, portraitOutputs with { Enabled = false });
            Check((await ReadAt(80, 45)).Red > 245 && (await ReadAt(100, 45)) == (0, 0, 0),
                "Disabling portrait mapping restores the standard canvas for original-size media");
        }
        finally { _engine.StopAll(); window.Close(); }
        await VerifyCameraMoveEditor(checks, directory);
    }
}
