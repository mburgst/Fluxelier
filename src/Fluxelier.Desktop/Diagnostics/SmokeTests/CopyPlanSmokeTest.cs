using Avalonia.Controls;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyCopyPlan(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string label)
        {
            if (!success) throw new IOException("Playback copy review · " + label);
            checks.Add("Playback copy review · " + label, true);
        }
        // Fixed lengths and drive capacities keep the screenshot independent of the test computer.
        const long gib = 1024L * 1024 * 1024;
        static MediaResource Video(string name) => new() { Name = name, Kind = SourceKind.Video, Source = name + ".mov" };
        static VideoCopyItem Work(string name, int seconds, string format)
        {
            var info = new MediaMetadata("h264", 1920, 1080, 30, seconds, format, 150_000_000);
            var (label, bytes) = VideoProxyBatch.Estimate(info, VideoCopyKind.Hap);
            return new(Video(name), (info.Bytes, 1), CopyAction.Encode, label, info, bytes);
        }
        var plan = new VideoCopyPlan(@"C:\Shows\Playback copies", VideoCopyKind.Hap,
            [Work("Opening skyline", 100, "yuv420p"), Work("Festival titles", 15, "rgba"),
             new(Video("Closing lights"), (200, 1), CopyAction.UseExisting, "Existing copy"),
             new(Video("Pulse loop"), (450, 1), CopyAction.AlreadyHap, "Already Hap")], 18 * gib);
        var window = new PlaybackCopyPlanWindow(plan);
        var task = window.ShowToolDialog<bool>(this);
        try
        {
            await AwaitGroupLayout(() => window.IsVisible && window.Files.Bounds.Height > 100, "copy review");
            Check(window.Start.IsEnabled && window.Start.Content is "Make 2 copies" && window.Files.ItemCount == 4,
                "Only new files count toward the action");
            Check(window.Space.Text!.Contains("GiB") && window.Cancel.IsCancel, "The review shows size and offers Escape");
            await SmokeCapture(window, Path.Combine(directory, "copy-plan.png"));
            (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
            await Task.Delay(150);
            Check(FitsIn(window.Cancel, window) && FitsIn(window.Start, window) && window.Files.Bounds.Height > 70,
                "Review and actions fit at minimum size");
            SmokeClick(window.Cancel);
            Check(!await task, "Cancel rejects the plan");
        }
        finally { if (window.IsVisible) window.Close(false); }

        var blocked = new PlaybackCopyPlanWindow(new(plan.Directory, plan.Kind, plan.Items, 4 * gib));
        var refused = blocked.ShowToolDialog<bool>(this);
        await AwaitGroupLayout(() => blocked.IsVisible, "blocked copy review");
        Check(!blocked.Start.IsEnabled && blocked.Advice.Text!.Contains("2 GiB"), "The batch must leave a reserve");
        blocked.Close(false);
        await refused;
        var unknown = new PlaybackCopyPlanWindow(new(plan.Directory, plan.Kind, plan.Items, null));
        var pending = unknown.ShowToolDialog<bool>(this);
        await AwaitGroupLayout(() => unknown.IsVisible, "unknown disk capacity");
        Check(unknown.Start.IsEnabled && unknown.Advice.Text!.Contains("unavailable"), "Unknown capacity is explicit");
        SmokeClick(unknown.Start);
        Check(await pending, "Only the start button accepts the plan");
    }
}
