using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace Fluxelier.Desktop;

internal sealed class SystemInfoWindow : Window
{
    internal TextBox Details { get; }
    internal TextBlock ToolsStatus { get; }
    internal SystemInfoWindow(SystemInfoReport info, string gpu, string? activeFfmpeg)
    {
        Title = $"{Program.ProductName} · System info"; Width = 680; Height = 610; MinWidth = 490; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ToolsStatus = Ui.Text(activeFfmpeg is null
            ? "Media playback needs FFmpeg. Generators and shaders are available."
            : "Media decoder available for this session.", 13, activeFfmpeg is null ? StudioColors.Pending : StudioColors.Accent);
        ToolsStatus.TextWrapping = TextWrapping.Wrap;
        var hint = Ui.Text("Install FFmpeg separately or set VIDEOMIXER_FFMPEG to ffmpeg.exe.\nKeep ffprobe.exe beside it for media details. Restart after changing tools.\nThe release needs .NET 10 x64 Runtime; no SDK is required.", 12, StudioColors.Muted);
        hint.TextWrapping = TextWrapping.Wrap;
        Details = new TextBox { Text = info.ToJson() + Environment.NewLine + Environment.NewLine + "GPU: " + gpu,
            IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 100 };
        var copyStatus = Ui.Text("Contains local paths; review before sharing.", 11, StudioColors.Muted);
        var copy = Ui.Button("Copy system info", () => _ = Copy());
        async Task Copy()
        {
            try { if (Clipboard is { } clipboard) { await clipboard.SetTextAsync(Details.Text); copyStatus.Text = "Copied system info."; } }
            catch (Exception error) { copyStatus.Text = "Copy unavailable: " + error.Message; }
        }
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto,Auto"), RowSpacing = 12, Margin = new Thickness(22) };
        Ui.Place(root, Ui.Text(info.Product + " " + info.Version, 23, bold: true), 0);
        Ui.Place(root, ToolsStatus, 0, 1); Ui.Place(root, hint, 0, 2); Ui.Place(root, Details, 0, 3);
        Ui.Place(root, copyStatus, 0, 4);
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        Ui.Place(root, Ui.DialogFooter(copy, close), 0, 5);
        Content = root;
    }
}

public sealed partial class MainWindow
{
    private SystemInfoWindow? _systemInfoWindow;
    private async Task OpenSystemInfo(Window? owner = null)
    {
        if (_systemInfoWindow is not null) { _systemInfoWindow.Activate(); return; }
        var window = new SystemInfoWindow(SystemInfoReport.Capture(), _preview.DeviceDescription, _media.FfmpegPath);
        _systemInfoWindow = window;
        try { await window.ShowToolDialog(owner ?? this); }
        finally { _systemInfoWindow = null; }
    }
}
