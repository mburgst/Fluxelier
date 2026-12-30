using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private VideoDecodingWindow? _videoDecoding;

    private void OpenVideoDecoding()
    {
        if (_videoDecoding is { } existing) { existing.Activate(); return; }
        var window = _videoDecoding = new VideoDecodingWindow(
            _media.Diagnostics, _media.FfmpegPath is not null, _media.PreferHardwareDecoding, prefer =>
            {
                _media.PreferHardwareDecoding = _settings.PreferHardwareDecoding = prefer;
                return _settings.Save();
            });
        window.Closed += (_, _) => _videoDecoding = null;
        window.ShowTool(this);
    }
}

/// <summary>Show the path each active decoder is using independently of the preference for its successor.</summary>
internal sealed class VideoDecodingWindow : Window
{
    private readonly Func<IReadOnlyList<DecoderDiagnostic>> _read;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly StackPanel _rows = new() { Spacing = 6 };
    private readonly TextBlock _count = Ui.Text("", 13, StudioColors.Muted);
    private readonly TextBlock _saved = Ui.Text("This computer", 12, StudioColors.Muted);
    private readonly TextBlock _empty = Ui.Help("");
    private readonly Grid _headings;
    private const string Columns = "*,114,78,82";
    internal CheckBox Prefer { get; } = new() { Content = "Prefer D3D11", MinHeight = 36 };
    internal CheckBox Issues { get; } = new() { Content = "Fallbacks and errors only", MinHeight = 36 };

    internal VideoDecodingWindow(Func<IReadOnlyList<DecoderDiagnostic>> read, bool hasFfmpeg, bool prefer, Func<bool, bool> save)
    {
        _read = read;
        Title = $"{Program.ProductName} · Video decoding";
        (Width, Height, MinWidth, MinHeight) = (700, 590, 540, 460);
        Background = Ui.Brush(StudioColors.Background);
        Prefer.IsChecked = prefer;
        Prefer.IsEnabled = hasFfmpeg && OperatingSystem.IsWindows();
        AutomationProperties.SetHelpText(Prefer, "Use hardware decoding for compatible video files on this computer.");
        Prefer.IsCheckedChanged += (_, _) =>
        {
            var stored = save(Prefer.IsChecked == true);
            _saved.Text = stored ? "Saved on this computer" : "Could not save · this session only";
            _saved.Foreground = Ui.Brush(stored ? StudioColors.Live : StudioColors.Danger);
        };
        var description = Ui.Help(!hasFfmpeg
            ? "FFmpeg is missing. Install FFmpeg and ffprobe, then restart Fluxelier."
            : !OperatingSystem.IsWindows() ? "D3D11 video decoding requires Windows."
            : "Try hardware decoding for H.264, HEVC and AV1 files in 8-bit or 10-bit 4:2:0. If the first frame fails, FFmpeg retries on the CPU.");
        if (!Prefer.IsEnabled) description.Foreground = Ui.Brush(StudioColors.Pending);
        var scope = Ui.Help("New decoders use this choice. Playing and prepared clips keep their current decoder.");
        var preference = Ui.Card(Ui.Stack(Ui.Columns("*,Auto", Prefer, _saved), description, scope), 12);

        Issues.IsCheckedChanged += (_, _) => RefreshRows();
        var summary = Ui.Columns("Auto,*,Auto", Ui.Text("Active sources", 16, bold: true), _count, Issues);
        _headings = Ui.Columns(Columns, Heading("Clip / Layer"), Heading("Decoder"), Heading("State"), Heading("First frame"));
        _headings.Margin = new Thickness(13, 0, 13, 2);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.Margin = new Thickness(6, 18);
        var list = Ui.InspectorScroll(Ui.Stack(_headings, _rows, _empty));
        var explanation = Ui.Help("First frame measures time from request to decoded image. D3D11 still transfers frames to the CPU for conversion. Compatible Hap files use a separate texture path.");
        var close = Ui.Button("Close", Close);
        var layout = new Grid { Margin = new Thickness(20), RowDefinitions = new("Auto,Auto,Auto,*,Auto"), RowSpacing = 10 };
        Ui.Place(layout, Ui.Text("Video decoding", 23, bold: true), 0);
        Ui.Place(layout, preference, 0, 1);
        Ui.Place(layout, summary, 0, 2);
        Ui.Place(layout, list, 0, 3);
        Ui.Place(layout, Ui.Columns("*,Auto", explanation, close), 0, 4);
        Content = layout;

        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape || e.KeyModifiers != KeyModifiers.None) return;
            e.Handled = true;
            Close();
        }, RoutingStrategies.Tunnel);
        _timer.Tick += (_, _) => RefreshRows();
        Opened += (_, _) => { RefreshRows(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }

    private static TextBlock Heading(string text) => Ui.Text(text, 12, StudioColors.Muted, true);

    // Keep the displayed row when only the frame counter or pipe wait changed.
    private sealed record SourceRow(string Clip, string Layer, string Decoder, string State, string First, string? Note, bool Error)
    {
        public bool Warning => Error || Decoder == "CPU fallback";

        public static SourceRow Read(DecoderDiagnostic d) => new(d.Clip, d.Layer, d.Decoder,
            d.Error is not null ? "Error" : d.Ended ? "Ended" : d.Paused ? "Paused" : d.Frames == 0 ? "Opening" : "Playing",
            d.FirstFrameMilliseconds is { } ms ? $"{ms:0} ms" : "—",
            d.Error ?? d.DecodeNote, d.Error is not null);

        public Border Card()
        {
            var color = Error ? StudioColors.Danger : Warning ? StudioColors.Pending :
                Decoder == "D3D11" ? StudioColors.Live : StudioColors.Selection;
            var identity = Ui.Stack(Ui.Text(Clip, 14, bold: true), Ui.Text(Layer, 12, StudioColors.Muted));
            identity.Spacing = 2;
            ToolTip.SetTip(identity, $"{Clip} · {Layer}");
            var line = Ui.Columns(Columns, identity, Ui.Text(Decoder, 13, color, true),
                Ui.Text(State, 13, Error ? StudioColors.Danger : StudioColors.Text), Ui.Text(First, 13));
            var content = Ui.Stack(line);
            if (!string.IsNullOrWhiteSpace(Note))
            {
                var note = Ui.Help(Note);
                if (Warning) note.Foreground = Ui.Brush(color);
                content.Children.Add(note);
            }
            var card = Ui.Card(content, 12);
            card.Tag = this;
            if (Warning) card.BorderBrush = Ui.Brush(color);
            AutomationProperties.SetName(card, $"{Layer}, {Clip}, {Decoder}, {State}, first frame {First}. {Note}");
            return card;
        }
    }

    private void RefreshRows()
    {
        var sources = _read();
        int visible = 0, issues = 0;
        foreach (var source in sources)
        {
            var row = SourceRow.Read(source);
            if (row.Warning) issues++;
            else if (Issues.IsChecked == true) continue;

            if (_rows.Children.Count <= visible) _rows.Children.Add(row.Card());
            else if (_rows.Children[visible].Tag is not SourceRow current || current != row)
                _rows.Children[visible] = row.Card();
            visible++;
        }
        while (_rows.Children.Count > visible) _rows.Children.RemoveAt(_rows.Children.Count - 1);
        _count.Text = issues == 0 ? $"{sources.Count}" : $"{sources.Count} · {issues} to review";
        _count.Foreground = Ui.Brush(issues == 0 ? StudioColors.Muted : StudioColors.Pending);
        _headings.IsVisible = visible > 0;
        _empty.IsVisible = visible == 0;
        _empty.Text = sources.Count == 0 ? "Play a file to see its decoder and first frame time." : "No fallbacks or errors.";
    }
}
