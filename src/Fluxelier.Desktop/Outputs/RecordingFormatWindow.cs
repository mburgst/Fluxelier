using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

/// <summary>Plan the next Program recording without opening a device, reading the disk or probing an encoder.</summary>
internal sealed class RecordingFormatWindow : Window
{
    internal RadioButton Mp4 { get; } = new() { Content = "MP4", MinHeight = 38 };
    internal RadioButton ProRes { get; } = new() { Content = "ProRes 422", MinHeight = 38 };
    internal RadioButton Alpha { get; } = new() { Content = "ProRes 4444", MinHeight = 38 };
    internal ComboBox Resolution { get; } = new() { ItemsSource = new[] { "1280 × 720", "1920 × 1080" }, MinHeight = 40 };
    internal ComboBox FrameRate { get; } = new() { ItemsSource = new[] { "30 fps", "60 fps" }, MinHeight = 40 };
    internal TextBlock Estimate { get; } = Ui.Text("", 19, StudioColors.Accent, true);
    internal Button Apply { get; }

    private RecordingFormat Draft => new(Resolution.SelectedIndex == 1 ? 1080 : 720, FrameRate.SelectedIndex == 1 ? 60 : 30,
        ProRes.IsChecked == true || Alpha.IsChecked == true, Alpha.IsChecked == true);

    internal RecordingFormatWindow(RecordingFormat saved, bool soundRequested, bool hasInput, string? alphaIssue,
        Action<RecordingFormat> apply)
    {
        Title = $"{Program.ProductName} · Recording format";
        (Width, Height, MinWidth, MinHeight) = (660, 506, 558, 360);
        Background = Ui.Brush(StudioColors.Background);
        Alpha.GroupName = ProRes.GroupName = Mp4.GroupName = "Recording format";
        Mp4.IsChecked = !saved.ProRes;
        ProRes.IsChecked = saved.ProRes && !saved.Alpha;
        Alpha.IsChecked = saved.Alpha;
        Resolution.SelectedIndex = saved.Height == 1080 ? 1 : 0;
        FrameRate.SelectedIndex = saved.Rate == 60 ? 1 : 0;
        var compact = Option(Mp4, "Compact · optional sound");
        var editing = Option(ProRes, "MOV · opaque video");
        var alpha = Option(Alpha, "MOV · straight alpha");
        var size = Ui.Columns("*,*", Ui.Field("Resolution", Resolution), Ui.Field("Frame rate", FrameRate));
        var sound = Ui.Help("");
        var load = Ui.Help("");
        var warning = Ui.Help(alphaIssue ?? "VJ only. Master FX, A/B bus FX or adjustment clips end alpha recording.");
        warning.Foreground = Ui.Brush(StudioColors.Pending);
        var summary = Ui.Card(Ui.Stack(Ui.Columns("*,Auto", Ui.Text("Estimated video size", 13, bold: true), Estimate), load, warning, sound), 12);
        var cancel = Ui.Button("Cancel", Close);
        cancel.IsCancel = true;
        Apply = Ui.Button("Apply", () => { apply(Draft); Close(); }, "primary");
        var heading = Ui.Columns("*,Auto", Ui.Text("Recording format", 22, bold: true), Ui.Text("This computer", 12, StudioColors.Muted));
        var body = Ui.Stack(Ui.Columns("*,*,*", compact, editing, alpha), size, summary);
        body.Spacing = 14;
        var layout = new Grid { Margin = new Thickness(18), RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14 };
        Ui.Place(layout, heading, 0);
        Ui.Place(layout, Ui.InspectorScroll(body), 0, 1);
        Ui.Place(layout, Ui.DialogFooter(cancel, Apply), 0, 2);
        Content = layout;

        Mp4.IsCheckedChanged += (_, _) => Refresh();
        ProRes.IsCheckedChanged += (_, _) => Refresh();
        Alpha.IsCheckedChanged += (_, _) => Refresh();
        Resolution.SelectionChanged += (_, _) => Refresh();
        FrameRate.SelectionChanged += (_, _) => Refresh();
        Opened += (_, _) => (saved.Alpha ? Alpha : saved.ProRes ? ProRes : Mp4).Focus();
        Refresh();

        void Refresh()
        {
            var format = Draft;
            compact.BorderBrush = Ui.Brush(format.ProRes ? StudioColors.Border : StudioColors.Accent);
            editing.BorderBrush = Ui.Brush(format.ProRes && !format.Alpha ? StudioColors.Accent : StudioColors.Border);
            alpha.BorderBrush = Ui.Brush(format.Alpha ? StudioColors.Accent : StudioColors.Border);
            Estimate.Text = $"≈ {format.GigabytesPerHour:0.#} GB / hour" + (format.Alpha ? " + alpha" : "");
            warning.IsVisible = format.Alpha;
            Apply.IsEnabled = !format.Alpha || alphaIssue is null;
            load.Text = format.Alpha
                ? "Stop background clips for transparent areas. Alpha adds data. Use a fast drive and test CPU load first."
                : format.ProRes
                ? "Each frame is encoded separately on the CPU. Use a fast drive. File size varies with the picture."
                : "Hardware encoding when available. File size varies with the picture and encoder.";
            sound.Text = format.ProRes
                ? soundRequested ? "Video only. Your sound setting is kept for MP4." : "Choose MP4 to include sound."
                : !soundRequested ? "Video only. Enable Record sound in Program to add audio."
                : hasInput ? "Sound on · stereo AAC" : "No sound input selected. Choose one in the Audio tab before recording.";
            sound.Foreground = Ui.Brush(soundRequested && (format.ProRes || !hasInput) ? StudioColors.Pending : StudioColors.Muted);
            Apply.Content = format.ProRes && soundRequested ? "Apply without sound" : "Apply";
        }
    }

    private static Border Option(RadioButton radio, string detail)
    {
        radio.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetHelpText(radio, detail);
        var content = Ui.Stack(radio, Ui.Help(detail));
        content.Spacing = 3;
        return Ui.Card(content, 10);
    }
}
