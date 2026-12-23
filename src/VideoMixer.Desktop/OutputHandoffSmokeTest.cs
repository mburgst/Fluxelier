using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private static void VerifyProgramPreviewPressure(Dictionary<string, object> checks)
    {
        var pressure = new OutputFramePressure();
        long At(int milliseconds) => Stopwatch.Frequency + milliseconds * Stopwatch.Frequency / 1000;
        pressure.Record(At(0));
        pressure.Record(At(25));
        pressure.Record(At(55));
        Check(!pressure.IsActive(At(55)), "One long interval leaves preview at full rate");
        pressure.Record(At(1100));
        Check(!pressure.IsActive(At(1100)), "Widely separated gaps leave preview at full rate");
        pressure.Record(At(1130));
        Check(!pressure.IsActive(At(1130)), "Two close gaps still leave preview at full rate");
        pressure.Record(At(1160));
        Check(pressure.IsActive(At(1160)), "A burst of output gaps enables preview pacing");
        pressure.Record(At(3000));
        Check(pressure.IsActive(At(4159)) && !pressure.IsActive(At(4160)), "An isolated gap during recovery does not prolong pacing");
        pressure.Reset();
        pressure.Record(At(4170));
        pressure.Record(At(4200));
        Check(!pressure.IsActive(At(4200)), "A replacement output starts with fresh timing");

        void Check(bool success, string name)
        {
            if (!success) throw new InvalidOperationException(name);
            checks["Program preview · " + name] = true;
        }
    }

    private async Task VerifyVjOutputHandoffs(Dictionary<string, object> checks)
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, new ClipDefinition { Kind = SourceKind.Generator, Source = "Aurora", Name = "Handoff test" });
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        var clock = Stopwatch.StartNew();
        var sharing = new D3d11MediaSharing();
        var windows = new Window?[2];
        var surfaces = new MixerSurface?[2];
        TaskCompletionSource? hold = null, waiting = null;
        var handoffs = 0;
        try
        {
            var underLoad = true;
            Open(1, previewPressure: _ => underLoad);
            var preview = surfaces[1]!;
            await WaitFor(() => preview.TotalFrames >= 3, "The single-layer preview starts at its ordinary cadence");
            Check(!preview.IsPreviewPaced, "A single visible layer keeps its preview rate under output pressure");
            var secondLayer = engine.Project.Layers[1];
            engine.SetClip(secondLayer.Id, 0, new ClipDefinition { Kind = SourceKind.Generator, Source = "Aurora", Name = "Preview test" });
            engine.Execute(new(ControlAction.LaunchClip, secondLayer.Id));
            await WaitFor(() => preview.IsPreviewPaced && preview.TotalFrames >= 3, "The preview keeps rendering under output load");
            Check((await preview.ProbeAsync()).Brightness > 0, "A paced preview serves on-demand pixels");
            underLoad = false;
            await WaitFor(() => !preview.IsPreviewPaced, "Preview resumes its ordinary cadence when output load clears");
            underLoad = true;
            await WaitFor(() => preview.IsPreviewPaced, "New output pressure can pace the preview again");
            engine.Execute(new(ControlAction.LayerOpacity, secondLayer.Id), 0);
            await WaitFor(() => !preview.IsPreviewPaced, "Fading down to one visible layer restores the preview rate");
            engine.Execute(new(ControlAction.LayerOpacity, secondLayer.Id), 1);
            await WaitFor(() => preview.IsPreviewPaced, "Fading the second layer back in restores output priority");
            Close(1);
            Check(!preview.IsPreviewPaced, "Closing the preview releases its pending timer");

            Open(0, rendered =>
            {
                handoffs++;
                if (hold is not { } pending) return rendered;
                waiting?.TrySetResult();
                return pending.Task;
            });
            Open(1);
            await WaitFor(() => surfaces.All(surface => surface!.TotalFrames >= 3), "Both local VJ windows render");
            if (handoffs == 0)
            {
                checks["VJ handoff · platform fallback"] = surfaces[0]!.DeviceDescription;
                return;
            }

            var first = surfaces[0]!;
            var peer = surfaces[1]!;
            var pending = await HoldNextHandoff();
            await WaitFor(() => first.IsVjOutputWaiting, "An overdue handoff applies backpressure");
            var frozenFrame = first.TotalFrames;
            var peerTarget = peer.TotalFrames + 3;
            var image = first.CaptureOutputAsync(160, 90, CancellationToken.None);
            var probe = first.ProbeAsync();
            await WaitFor(() => peer.TotalFrames >= peerTarget, "Another window can continue while one handoff waits");
            Check(first.TotalFrames == frozenFrame, "A waiting window has no second regular update in flight");
            Check(!image.IsCompleted && !probe.IsCompleted, "Monitor capture and probe join the waiting frame");

            hold = null;
            pending.TrySetResult();
            var captured = await image;
            var pixels = await probe;
            Check(captured.Frame > frozenFrame && captured.Rgb.Any(value => value > 20) && pixels.Brightness > 0,
                "Both readbacks complete on a fresh output frame after the handoff");

            pending = await HoldNextHandoff();
            await WaitFor(() => first.IsVjOutputWaiting, "A second overdue handoff pauses that output");
            var pausedFrame = first.TotalFrames;
            hold = null;
            pending.TrySetCanceled();
            await WaitFor(() => first.TotalFrames > pausedFrame, "A cancelled task releases the frame scheduler");

            pending = await HoldNextHandoff();
            await WaitFor(() => first.IsVjOutputWaiting, "Closing can interrupt a pending successor");
            var closedAt = first.TotalFrames;
            Close(0);
            hold = null;
            Open(0);
            await WaitFor(() => surfaces[0]!.TotalFrames >= 2, "A replacement window starts before the old handoff completes");
            pending.TrySetResult();
            peerTarget = peer.TotalFrames + 3;
            await WaitFor(() => peer.TotalFrames >= peerTarget, "A late handoff completion keeps the other window running");
            Check(first.TotalFrames == closedAt && surfaces[0]!.RenderError is null,
                "A late completion cannot submit work to the closed surface");
        }
        finally
        {
            var pending = hold;
            hold = null;
            Close(1);
            Close(0);
            pending?.TrySetResult();
            engine.StopAll();
        }

        async Task<TaskCompletionSource> HoldNextHandoff()
        {
            waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            hold = pending;
            await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
            return pending;
        }

        void Open(int index, Func<Task, Task>? waitFor = null, Func<long, bool>? previewPressure = null)
        {
            var surface = new MixerSurface(engine, null, clock)
            {
                MediaSharing = sharing,
                PaceVjOutputHandoffs = previewPressure is null,
                OutputNeedsRenderTime = previewPressure,
                OptimizeProgramPreview = previewPressure is not null,
                VjOutputBatchCompletionForTest = waitFor
            };
            var bounds = Screens.Primary?.WorkingArea ?? new PixelRect(0, 0, 800, 600);
            var window = new Window
            {
                Title = $"Fluxelier · Handoff test {index + 1}", Content = surface, Width = 320, Height = 180,
                Background = Brushes.Black, CanResize = false, ShowActivated = false, ShowInTaskbar = false,
                Position = new(bounds.X + 32 + index * 24, bounds.Y + 40 + index * 24)
            };
            windows[index] = window;
            surfaces[index] = surface;
            window.Show(this);
        }

        void Close(int index)
        {
            windows[index]?.Close();
            windows[index] = null;
            surfaces[index] = null;
        }

        async Task WaitFor(Func<bool> ready, string name)
        {
            var start = Stopwatch.GetTimestamp();
            while (!ready() && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5)) await Task.Delay(10);
            Check(ready(), name);
        }

        void Check(bool success, string name)
        {
            if (!success) throw new IOException("VJ output handoff: " + name);
            checks["VJ handoff · " + name] = true;
        }
    }
}
