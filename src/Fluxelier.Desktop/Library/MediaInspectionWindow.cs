using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed class MediaInspectionWindow : Window
{
    public MediaInspectionWindow(MediaResource resource, MediaMetadata? metadata, string? error)
    {
        Title = $"{Program.ProductName} · Media details"; Width = 650; Height = 520; MinWidth = 480; MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new Grid { Margin = new Thickness(20), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 12 };
        Ui.Place(root,Ui.Text(resource.Name,21,bold:true),0);
        var summary = Ui.Text(metadata?.Summary ?? "Inspection unavailable",14,metadata is null ? StudioColors.Danger : StudioColors.Accent);
        summary.TextWrapping = Avalonia.Media.TextWrapping.Wrap; Ui.Place(root,summary,0,1);
        var type = resource.Kind.IsAnimatedPng(resource.Source) ? "APNG" : resource.Kind.ToString();
        var detail = $"Type: {type}\nSource: {resource.Source}\n";
        if (metadata is not null)
            detail += $"\nCodec: {metadata.Codec}\nDimensions: {metadata.Width?.ToString() ?? "—"} × {metadata.Height?.ToString() ?? "—"}\n"+
                $"Frame rate: {metadata.FrameRate?.ToString("0.###") ?? "—"} fps\nDuration: {metadata.DurationSeconds?.ToString("0.###") ?? "—"} s\n"+
                $"Pixel format: {metadata.PixelFormat ?? "—"}\nFile size: {metadata.Bytes:N0} bytes\n";
        if (error is not null) detail += "\n"+error+"\n";
        if (resource.OriginUrl is { } origin) detail += "\nOrigin: "+origin+"\n";
        if (resource.Attribution is { } attribution) detail += "\nAttribution: "+attribution+"\n";
        detail += resource.Kind is SourceKind.Shader ? "\nSource contract checked; GPU compilation happens on preview/playback." :
            resource.Kind is SourceKind.Generator ? "\nProcedural source; no media file." : "\nStream metadata only. This does not validate every frame in the file.";
        Ui.Place(root,new TextBox { Text = detail, IsReadOnly = true, AcceptsReturn = true,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top },0,2);
        var close = Ui.Button("Close",Close,"primary"); close.MinHeight = 38; close.HorizontalAlignment = HorizontalAlignment.Right;
        Ui.Place(root,close,0,3); Content = root;
        KeyDown += (_,e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
    }
}
