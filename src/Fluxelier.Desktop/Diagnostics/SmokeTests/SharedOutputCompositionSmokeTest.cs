using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyBatchedVideoComposition(Dictionary<string, object> checks, string directory)
    {
        var engine = new MixerEngine();
        engine.SetResolution(MediaResolution.Preview360);
        var back = engine.Project.Layers[0];
        var front = engine.Project.Layers[1];
        engine.SetClip(back.Id, 0, MediaImport.FromFile(Path.Combine(directory, "clip-ranges.mkv")) with
        {
            Playback = new(.1, .35, ClipPlayMode.OnceHold)
        });
        engine.SetClip(front.Id, 0, MediaImport.FromFile(Path.Combine(directory, "media-composite-alpha.mkv")) with
        {
            Playback = new(0, null, ClipPlayMode.OnceHold)
        });
        var effect = engine.AddEffect(new(EffectScope.Layer, front.Id), EffectKind.Saturation)!;
        engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id), .31);
        engine.Execute(new(ControlAction.EffectMix, EffectId: effect.Id), .72);
        engine.Execute(new(ControlAction.LayerOpacity, front.Id), .64);
        var profile = new OutputProfile { Width = 320, Height = 180 };
        var configuration = new OutputConfiguration { Enabled = true, CanvasWidth = 640, CanvasHeight = 360, Profiles = [profile] };
        Check(engine.ApplyOutputs(engine.Project, engine.Project.Outputs, configuration), "Mapped output fixture is valid");

        await using var media = new MediaPool();
        engine.Changed += _ => media.Synchronize(engine.Project);
        var clock = Stopwatch.StartNew();
        var (batchedWindow, batched) = Open(legacy: false, index: 0);
        var (referenceWindow, reference) = Open(legacy: true, index: 1);
        try
        {
            var start = Stopwatch.GetTimestamp();
            while ((batched.TotalFrames == 0 || reference.TotalFrames == 0) && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5))
                await Task.Delay(20);
            Check(batched.TotalFrames > 0 && reference.TotalFrames > 0, "Both outputs draw before video playback");
            if (!batched.ReadyVjHandoffActive || !reference.ReadyVjHandoffActive)
            {
                checks["Batched videos · platform fallback"] = batched.ReadyVjFallback ?? reference.ReadyVjFallback ?? "DXGI output unavailable";
                return;
            }
            Check(batched.BatchedVideoProgramWarmed && batched.BatchedVideoDraws == 0 && !reference.BatchedVideoProgramWarmed,
                "The optimized shader is warmed before the first live mix");
            engine.LaunchColumn(0);
            start = Stopwatch.GetTimestamp();
            bool Ready() => media.Diagnostics() is [{ Ended: true }, { Ended: true }] && batched.BatchedVideoDraws > 0;
            while (!Ready() && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5)) await Task.Delay(20);
            Check(Ready(), "Two independently textured video layers reached their held frames");

            var drawsBeforeCapture = batched.BatchedVideoDraws;
            var pixels = await Task.WhenAll(batched.CaptureOutputAsync(160, 90, default), reference.CaptureOutputAsync(160, 90, default));
            var actual = pixels[0];
            var expected = pixels[1];
            var center = ((actual.Height / 2) * actual.Width + actual.Width / 2) * 3;
            Check(batched.BatchedVideoDraws > drawsBeforeCapture && reference.BatchedVideoDraws == 0 &&
                batched.LastEffectPasses == 1 && reference.LastEffectPasses == 1 && batched.RenderError is null && reference.RenderError is null,
                "Only the optimized output batches both layers and evaluates the mixed Saturation stage");
            Check(actual.Rgb[center] > 100 && actual.Rgb[center + 1] > 12 &&
                actual.Rgb.Zip(expected.Rgb, (a, b) => Math.Abs(a - b)).Max() <= 2,
                "Batched output preserves partial alpha and matches the legacy RGBA8 pixels");

            var (previewWindow, preview) = Open(legacy: false, index: 2, programPreview: true);
            try
            {
                preview.RenderPixelLimit = reference.RenderPixelLimit = 320 * 180;
                start = Stopwatch.GetTimestamp();
                while (preview.TotalFrames == 0 && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5)) await Task.Delay(20);
                var scaled = await Task.WhenAll(preview.CaptureOutputAsync(160, 90, default), reference.CaptureOutputAsync(160, 90, default));
                Check(preview.BatchedVideoDraws > 0 && !preview.ReadyVjHandoffActive &&
                    preview.CompositionPixels == (320, 180) && reference.CompositionPixels == preview.CompositionPixels &&
                    scaled[0].Rgb.Zip(scaled[1].Rgb, (a, b) => Math.Abs(a - b)).Max() <= 2,
                    "Scaled program preview batches the held videos with the same pixels as the multipass reference");
            }
            finally { previewWindow.Close(); }
        }
        finally
        {
            batchedWindow.Close();
            referenceWindow.Close();
            engine.StopAll();
        }

        (Window Window, MixerSurface Surface) Open(bool legacy, int index, bool programPreview = false)
        {
            var surface = new MixerSurface(engine, media, clock)
            {
                OutputProfileId = profile.Id, UseReadyVjHandoff = !programPreview, PaceVjOutputHandoffs = !programPreview,
                OptimizeProgramPreview = programPreview,
                PaceReadyOutputProduction = true, PreferDirectOutput = true, UseLegacyGlSubmission = legacy
            };
            var area = Screens.Primary?.WorkingArea ?? new PixelRect(0, 0, 800, 600);
            var window = new Window
            {
                Title = "Fluxelier · Batched video test", Content = surface, Width = 256, Height = 144,
                Background = Brushes.Black, ShowActivated = false, ShowInTaskbar = false,
                Position = new(area.X + 32 + index * 267, area.Y + 40)
            };
            window.Show(this);
            return (window, surface);
        }

        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Batched videos: " + name);
            checks["Batched videos · " + name] = true;
        }
    }

    private async Task VerifySharedOutputComposition(Dictionary<string, object> checks, string directory)
    {
        var engine = new MixerEngine();
        engine.SetResolution(MediaResolution.Preview360);
        var back = engine.Project.Layers[0];
        var front = engine.Project.Layers[1];
        engine.SetClip(back.Id, 0, MediaImport.FromFile(Path.Combine(directory, "clip-ranges.mkv")) with
        {
            Playback = new(.1, .35, ClipPlayMode.OnceHold)
        });
        engine.SetClip(front.Id, 0, MediaImport.FromFile(Path.Combine(directory, "media-composite-alpha.mkv")) with
        {
            Playback = new(0, null, ClipPlayMode.OnceHold)
        });
        var left = new OutputProfile { Name = "Full canvas", Width = 320, Height = 180 };
        var rightNeutral = new OutputProfile { Name = "Second output", Width = 320, Height = 180 };
        var right = rightNeutral with { Calibration = new() { Red = .5 } };
        var config = new OutputConfiguration { Enabled = true, CanvasWidth = 640, CanvasHeight = 360, Profiles = [left, rightNeutral] };
        Check(engine.ApplyOutputs(engine.Project, engine.Project.Outputs, config), "The test profiles share a canvas");
        await using var media = new MediaPool();
        engine.Changed += _ => media.Synchronize(engine.Project);
        var sharing = new D3d11MediaSharing();
        var skipAnimationTake = false;
        var clock = Stopwatch.StartNew();
        var (leftWindow, leftSurface) = Open(left, 0);
        var (rightWindow, rightSurface) = Open(rightNeutral, 1);
        try
        {
            engine.LaunchColumn(0);
            await WaitFor(() => media.Diagnostics() is [{ Ended: true }, { Ended: true }] &&
                rightSurface.TotalFrames + rightSurface.ReadyVjMirroredPublications > 2 &&
                leftSurface.TotalFrames + leftSurface.ReadyVjMirroredPublications > 2, "Two held file layers render in both windows");
            if (sharing.ReadDiagnostics().ActiveContexts != 2)
            {
                checks["Shared output canvas · platform fallback"] = sharing.ReadDiagnostics().FallbackReason ?? "Unavailable";
                return;
            }
            await WaitFor(() => sharing.CanvasReads > 0, "Both outputs consume one composition per eligible batch");
            Check(sharing.ResidentCanvases is > 0 and <= 2 && sharing.CanvasReads <= sharing.CanvasCopies + sharing.CanvasDirectRenders,
                "Two outputs use a bounded pool and at most one peer reads each canvas write");
            checks["Shared output canvas · GL producer"] = sharing.CanvasDirectRenders > 0 ? "direct" : "copy";

            var readyOnBoth = leftSurface.ReadyVjHandoffActive && rightSurface.ReadyVjHandoffActive;
            if (readyOnBoth)
                await WaitFor(() => leftSurface.ReadyVjMirroredPublications + rightSurface.ReadyVjMirroredPublications > 4,
                    "Identical neutral windows share Avalonia's snapshot");
            var normal = await CaptureCompositedPixel(leftSurface, .5);
            Check(normal == await CaptureCompositedPixel(rightSurface, .5), "Both neutral windows draw the same color");
            if (leftSurface.ReadyVjDirectOutput && rightSurface.ReadyVjDirectOutput)
                Check(leftSurface.ReadyVjDirectDraws > 0 && rightSurface.ReadyVjDirectDraws > 0,
                    "Both output visuals draw the shared direct texture");
            if (readyOnBoth)
            {
                var follower = leftSurface.ReadyVjSkippedProduction > 0 ? leftSurface : rightSurface;
                var glFrames = follower.TotalFrames;
                var writes = sharing.CanvasCopies + sharing.CanvasDirectRenders;
                var mirrored = follower.ReadyVjMirroredPublications;
                await WaitFor(() => follower.ReadyVjMirroredPublications > mirrored + 3,
                    "The observing output receives new frames");
                Check(follower.TotalFrames == glFrames && sharing.CanvasCopies + sharing.CanvasDirectRenders == writes,
                    "The observing output draws with no GL callback or second shared canvas write");
                var localProbe = await follower.ProbeAtAsync(.5, .5);
                Check(follower.TotalFrames == glFrames + 1 && Math.Abs(localProbe.Red - normal.R) <= 2,
                    "A mirrored window renders a local sample on request");
                await WaitFor(() => follower.ReadyVjMirroredPublications > mirrored + 5 && follower.TotalFrames == glFrames + 1,
                    "The local sample keeps the visible mirror attached");
                await WaitFor(() => follower.FramesPerSecond > 0 && follower.OutputFrameCount > glFrames + mirrored + 6,
                    "Mirrored output maintains its cadence and output counters");
                Check(follower.TotalFrames == glFrames + 1,
                    "Output status includes mirrored publications without counting them as GL callbacks");

                if (follower.ReadyVjMailboxOutput)
                {
                    if (leftSurface.ReadyVjDirectTextureTransport == "fence" && rightSurface.ReadyVjDirectTextureTransport == "fence")
                    {
                        var directProducer = ReferenceEquals(follower, leftSurface) ? rightSurface : leftSurface;
                        var nativeOffers = directProducer.ReadyVjNativeMailboxPublications;
                        var writesAfterReadback = sharing.CanvasCopies + sharing.CanvasDirectRenders;
                        await WaitFor(() => directProducer.ReadyVjNativeMailboxPublications >= nativeOffers + 3 &&
                            follower.TotalFrames == glFrames + 1 && sharing.CanvasCopies + sharing.CanvasDirectRenders == writesAfterReadback,
                            "The mirrored producer publishes from its fence waiter without another shared canvas write");
                        await VerifyChangingMirrorFrames(follower, normal);
                    }
                    await VerifyLateMirrorFrames(follower, normal);
                    var resumes = leftSurface.ReadyVjMirroredPublications + rightSurface.ReadyVjMirroredPublications;
                    Apply(rightNeutral with { Name = "Renamed second output" });
                    await WaitFor(() => leftSurface.ReadyVjMirroredPublications + rightSurface.ReadyVjMirroredPublications > resumes + 3,
                        "Identical outputs resume mirroring after a profile edit");
                    Check(normal == await CaptureCompositedPixel(leftSurface, .5) && normal == await CaptureCompositedPixel(rightSurface, .5),
                        "Both visuals display the shared image after rebinding");
                }
            }

            var reuseCount = leftSurface.ReadyVjImageReuses + rightSurface.ReadyVjImageReuses;
            var rightFrames = rightSurface.TotalFrames;
            Apply(right);
            await WaitFor(() => rightSurface.TotalFrames > rightFrames + 3, "The changed calibration is processed");
            var corrected = await CaptureCompositedPixel(rightSurface, .5);
            Check(normal.R > 100 && Math.Abs(normal.R / 2d - corrected.R) <= 2 &&
                Math.Abs(normal.G - corrected.G) <= 2 && Math.Abs(normal.B - corrected.B) <= 2,
                "The follower still applies its own output calibration");
            Check(leftSurface.ReadyVjImageReuses + rightSurface.ReadyVjImageReuses == reuseCount,
                "Different color corrections keep separate Avalonia snapshots");

            var onlyFront = right with { UseSelectedLayers = true, LayerIds = [front.Id] };
            Apply(onlyFront);
            var before = rightSurface.TotalFrames;
            await WaitFor(() => rightSurface.TotalFrames > before + 4 &&
                leftSurface.RenderError is null && rightSurface.RenderError is null, "A differently routed output renders locally");
            var reads = sharing.CanvasReads;
            var singleLayer = await CaptureCompositedPixel(rightSurface, .5);
            Check(sharing.CanvasReads == reads && singleLayer.R < corrected.R - 20,
                "A layer selection cannot sample the other window's canvas");

            var slice = new OutputSlice { Input = OutputSliceSource.Layer, InputId = front.Id };
            Apply(right with { Slices = [slice] });
            before = rightSurface.TotalFrames;
            await WaitFor(() => rightSurface.TotalFrames > before + 4, "A routed full-screen slice renders locally");
            var singleSlice = await CaptureCompositedPixel(rightSurface, .5);
            Check(sharing.CanvasReads == reads && Math.Abs(singleSlice.R - singleLayer.R) <= 2,
                "A full-screen layer slice cannot borrow a different composition");

            Apply(right);
            await WaitFor(() => sharing.CanvasReads > reads + 3, "Matching routing resumes sharing");
            engine.Execute(new(ControlAction.Blackout));
            await WaitFor(() => (leftSurface.TotalFrames - before) > 8, "Blackout is processed on the output owner");
            var black = await CaptureCompositedPixel(rightSurface, .5);
            Check(black is (0, 0, 0), "Blackout remains the final output operation");
            engine.Execute(new(ControlAction.Blackout));
            var initialLeftReuse = leftSurface.ReadyVjMirroredPublications;
            var initialRightReuse = rightSurface.ReadyVjMirroredPublications;
            Apply(rightNeutral);
            if (readyOnBoth)
                await WaitFor(() => leftSurface.ReadyVjMirroredPublications > initialLeftReuse + 3 ||
                    rightSurface.ReadyVjMirroredPublications > initialRightReuse + 3, "Neutral routing resumes sharing the snapshot");
            var leftIsFollower = leftSurface.ReadyVjMirroredPublications > initialLeftReuse;
            var (publisher, remaining) = leftIsFollower ? (rightWindow, leftSurface) : (leftWindow, rightSurface);
            var exportsBeforePeerClosed = remaining.ReadyVjExports;
            publisher.Close();
            await WaitFor(() => sharing.ResidentCanvases == 0 && sharing.ReadDiagnostics().RegisteredContexts == 1,
                "Closing the peer retires the shared composition resources");
            var survivor = await CaptureCompositedPixel(remaining, .5);
            Check(survivor == normal || (await remaining.ProbeAtAsync(.5, .5)).Red > 100,
                "The surviving output keeps its video composition");
            if (remaining.ReadyVjDirectOutput)
            {
                await WaitFor(() => remaining.ReadyVjExports > exportsBeforePeerClosed + 1,
                    "The surviving direct visual reuses local slots after the publisher closes");
                Check(await CaptureCompositedPixel(remaining, .5) == normal,
                    "The surviving direct visual displays its own published image");
            }
        }
        finally
        {
            if (rightWindow.IsVisible) rightWindow.Close();
            if (leftWindow.IsVisible) leftWindow.Close();
            engine.StopAll();
        }

        async Task VerifyChangingMirrorFrames(MixerSurface follower, (int R, int G, int B) expected)
        {
            var followerFrames = follower.TotalFrames;
            var backOpacity = new ControlTarget(ControlAction.LayerOpacity, back.Id);
            var frontOpacity = new ControlTarget(ControlAction.LayerOpacity, front.Id);
            var previousRed = 0;
            try
            {
                foreach (var opacity in new[] { .12, .4, 1d })
                {
                    var leftDraws = leftSurface.ReadyVjDirectDraws;
                    var rightDraws = rightSurface.ReadyVjDirectDraws;
                    var published = follower.ReadyVjMirroredPublications;
                    engine.Execute(backOpacity, opacity);
                    engine.Execute(frontOpacity, opacity);
                    // Render more images than the pool can hold to exercise reuse at each level.
                    await WaitFor(() => leftSurface.ReadyVjDirectDraws >= leftDraws + 5 &&
                        rightSurface.ReadyVjDirectDraws >= rightDraws + 5 && follower.ReadyVjMirroredPublications >= published + 5,
                        $"Both reader-fenced mirrors cycle the texture pool at opacity {opacity:0.00}");
                    var pixels = await Task.WhenAll(CaptureCompositedPixel(leftSurface, .5), CaptureCompositedPixel(rightSurface, .5));
                    var first = pixels[0];
                    Check(first == pixels[1] && first.R > previousRed + 5 &&
                        (opacity == 1d ? first == expected : first.R < expected.R - 20),
                        $"Both reader-fenced mirrors show the expected pixels at opacity {opacity:0.00}");
                    previousRed = first.R;
                }
                Check(follower.TotalFrames == followerFrames && leftSurface.ReadyVjPeakSlots <= 4 && rightSurface.ReadyVjPeakSlots <= 4,
                    "Changing mirror contents recycles bounded textures with one producer");
            }
            finally
            {
                engine.Execute(backOpacity);
                engine.Execute(frontOpacity);
            }
        }

        async Task VerifyLateMirrorFrames(MixerSurface follower, (int R, int G, int B) expected)
        {
            var lateTakes = leftSurface.ReadyVjLateMailboxTakes + rightSurface.ReadyVjLateMailboxTakes;
            var leftDraws = leftSurface.ReadyVjDirectDraws;
            var rightDraws = rightSurface.ReadyVjDirectDraws;
            var followerFrames = follower.TotalFrames;
            try
            {
                Volatile.Write(ref skipAnimationTake, true);
                await WaitFor(() => leftSurface.ReadyVjLateMailboxTakes + rightSurface.ReadyVjLateMailboxTakes >= lateTakes + 4 &&
                    leftSurface.ReadyVjDirectDraws >= leftDraws + 3 && rightSurface.ReadyVjDirectDraws >= rightDraws + 3,
                    "Both output visuals draw successive frames offered only at draw time");
                Check(follower.TotalFrames == followerFrames && leftSurface.ReadyVjPeakSlots <= 4 && rightSurface.ReadyVjPeakSlots <= 4,
                    "Draw-time takes reuse the shared producer and stay within the output buffer budget");
                var pixels = await Task.WhenAll(CaptureCompositedPixel(leftSurface, .5), CaptureCompositedPixel(rightSurface, .5));
                Check(pixels[0] == expected && pixels[1] == expected, "Both mirrors keep the expected source pixels during draw-time takes");
            }
            finally { Volatile.Write(ref skipAnimationTake, false); }

            var published = follower.ReadyVjMirroredPublications;
            await WaitFor(() => follower.ReadyVjMirroredPublications >= published + 3 && follower.TotalFrames == followerFrames,
                "The mirrored producer resumes normal takes without an explicit request");
        }

        void Apply(OutputProfile profile)
        {
            config = config with { Profiles = [left, profile] };
            if (!engine.ApplyOutputs(engine.Project, engine.Project.Outputs, config)) throw new IOException("Cannot change the test profile.");
        }

        (Window Window, MixerSurface Surface) Open(OutputProfile profile, int index)
        {
            var surface = new MixerSurface(engine, media, clock)
            {
                OutputProfileId = profile.Id, MediaSharing = sharing, UseReadyVjHandoff = true,
                PaceVjOutputHandoffs = true, ShareVjComposition = true, ShareIdenticalAvaloniaImages = true,
                PaceReadyOutputProduction = true, PreferDirectOutput = true,
                ReadyVjSkipAnimationTakeForTest = () => Volatile.Read(ref skipAnimationTake)
            };
            var area = Screens.Primary?.WorkingArea ?? new PixelRect(0, 0, 800, 600);
            var window = new Window
            {
                Title = "Fluxelier · Shared canvas test", Content = surface, Width = 256, Height = 144, Background = Brushes.Black,
                ShowActivated = false, ShowInTaskbar = false, Position = new(area.X + 32 + index * 267, area.Y + 40)
            };
            window.Show(this);
            return (window, surface);
        }

        async Task WaitFor(Func<bool> ready, string name)
        {
            var start = Stopwatch.GetTimestamp();
            while (!ready() && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5)) await Task.Delay(10);
            Check(ready(), name);
        }

        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Shared output canvas: " + name);
            checks["Shared output canvas · " + name] = true;
        }
    }
}
