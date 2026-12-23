using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifySystemInfo(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name) { if (!condition) throw new IOException("System info test failed: " + name); checks[name] = true; }
        var project = _engine.Project; var dirty = _dirty; var active = project.Layers.Select(l => l.ActiveClip).ToArray();
        var showing = OpenSystemInfo(); await Task.Delay(60);
        var window = _systemInfoWindow!;
        Check(Application.Current?.Name == Program.ProductName && Title!.StartsWith(Program.ProductName + " ") &&
            _outputWindow!.Title!.StartsWith(Program.ProductName + " · ") && window.Title == Program.ProductName + " · System info" &&
            this.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == Program.ProductName) &&
            window.Details.Text!.Contains("\"Product\": \"" + Program.ProductName + "\""),
            "Product name is consistent across application header windows and diagnostics");
        Check(Icon is not null && _outputWindow?.Icon is not null && window.Icon is not null,
            "Brand icon is applied to main output and derived dialog windows");
        Check(BrandAssets.Mark.PixelSize == new PixelSize(256, 256), "Project artwork loads from the embedded PNG resource");
        Check(window.Details.Text!.Contains("\"Version\": \"" + Program.Version + "\"") && window.Details.Text.Contains(".NET 10."),
            "System info displays assembly version and actual runtime");
        Check(window.Details.Text.Contains(_preview.DeviceDescription) && window.Details.Text.Contains("ffmpeg"),
            "System info includes current GPU and media tool locations");
        using (var image = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96)))
        { image.Render(window); image.Save(Path.Combine(directory, "system-info.png"), PngBitmapEncoderOptions.Default); }
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Close").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await showing;
        Check(_systemInfoWindow is null && ReferenceEquals(project, _engine.Project) && dirty == _dirty && active.SequenceEqual(project.Layers.Select(l => l.ActiveClip)),
            "System info closes without editing the session or restarting clips");
        var missing = new SystemInfoWindow(SystemInfoReport.Capture() with { Ffmpeg = null, Ffprobe = null }, "Fixture GPU", null);
        Check(missing.ToolsStatus.Text!.Contains("needs FFmpeg") && missing.ToolsStatus.Text.Contains("Generators and shaders"),
            "System info gives actionable missing-decoder guidance");
        checks["System info screenshot"] = "system-info.png";
    }
}
