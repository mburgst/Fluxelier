using Avalonia;
using Avalonia.Controls;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private IReadOnlyList<ReadinessItem> ReadOutputReadiness()
    {
        var result = new List<ReadinessItem>();
        var windows = OpenOutputs().ToArray();
        if (windows.Length == 0) result.Add(new("Local outputs", ReadinessState.Unused, "No local output window open"));
        else
        {
            var screens = Screens.All.ToArray();
            var placements = windows.Select(output =>
            {
                var (window, surface) = output;
                var visible = window.IsVisible && window.WindowState != WindowState.Minimized &&
                    surface.IsEffectivelyVisible && surface.Bounds is { Width: > 0, Height: > 0 };
                var full = window.WindowState == WindowState.FullScreen;
                var index = -1;
                if (visible && Screens.ScreenFromWindow(window) is { } screen)
                {
                    // The platform can return the nearest display even for an off-screen window.
                    var size = PixelSize.FromSize(window.FrameSize ?? window.ClientSize, window.DesktopScaling);
                    var bounds = screen.Bounds;
                    var position = window.Position;
                    if (position.X < bounds.Right && position.Y < bounds.Bottom &&
                        position.X + size.Width > bounds.X && position.Y + size.Height > bounds.Y)
                        index = Array.FindIndex(screens, candidate => candidate.Bounds == bounds);
                }
                return (surface, visible, full, index);
            }).ToArray();
            foreach (var (surface, visible, full, index) in placements)
            {
                var screen = index < 0 ? null : screens[index];
                var display = screen is null ? null : $"Display {index + 1} · {screen.Bounds.Width} × {screen.Bounds.Height}";
                var report = new LocalOutputReport(display, visible, full, surface.OutputFrameCount,
                    surface.RenderFrameAgeMs, surface.FramesPerSecond)
                {
                    ProfileId = surface.OutputProfileId,
                    FeedId = surface.ActivePlaylistFeed,
                    Draft = surface.OutputOverride,
                    Pattern = surface.TestPattern == OutputTestPattern.Off ? null : surface.TestPattern.ToString(),
                    Error = ShortHealth(surface.RenderError ?? surface.ModelDepthError),
                    SharesFullScreen = full && index >= 0 && placements.Count(other => other.full && other.index == index) > 1
                };
                result.Add(report.Inspect(_engine.Project));
            }
        }
        if (_missingOutputs.Count > 0)
            result.Add(new("Unattended start", ReadinessState.Attention,
                "Waiting for a display · " + string.Join(", ", _missingOutputs.Select(DescribeOutput))));
        var mapping = _outputDraft ?? _engine.Project.Outputs;
        if (mapping.Enabled)
        {
            var unused = mapping.Profiles.Where(p => !windows.Any(w => w.Surface.OutputProfileId == p.Id)).Select(p => p.Name).ToArray();
            if (unused.Length > 0) result.Add(new("Profiles without a local window", ReadinessState.Unused, string.Join(", ", unused)));
        }
        return result;
    }
}
