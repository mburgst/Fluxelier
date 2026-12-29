using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Inspect the saved rules at one local wall-clock time without taking control of a feed.</summary>
internal sealed class SchedulePreviewWindow : Window
{
    private sealed record Line(string Text, string Color, bool Heading = false)
    {
        public override string ToString() => Text;
    }

    private readonly MixerEngine _engine;
    private readonly TextBox _date = new() { Name = "ScheduleDate", MaxLength = 10, MinHeight = 38 };
    private readonly TextBox _time = new() { Name = "ScheduleTime", MaxLength = 5, MinHeight = 38 };
    private readonly TextBlock _summary = Ui.Help("");
    private readonly ListBox _results = new() { Name = "ScheduleResults", Background = Ui.Brush(StudioColors.Recessed) };

    internal SchedulePreviewWindow(MixerEngine engine)
    {
        _engine = engine;
        Title = "Fluxelier · Check time";
        (Width, Height, MinWidth, MinHeight) = (600, 560, 420, 360);
        var now = Ui.Button("Now", UseNow);
        now.MinHeight = 38;
        var inputs = Ui.Columns("3*,2*,Auto", Ui.Field("Date · YYYY-MM-DD", _date), Ui.Field("Local time · HH:mm", _time), now);
        now.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom;
        AutomationProperties.SetName(_results, "Feed and slide eligibility");
        ScrollViewer.SetHorizontalScrollBarVisibility(_results, ScrollBarVisibility.Disabled);
        _results.ItemTemplate = new FuncDataTemplate<Line>((line, _) =>
        {
            if (line is null) return null;
            var label = Ui.Text(line.Text, line.Heading ? 14 : 13, line.Color, bold: line.Heading);
            label.TextWrapping = TextWrapping.Wrap;
            label.Margin = line.Heading ? new Thickness(0, 5, 0, 0) : new Thickness(12, 0, 0, 0);
            return label;
        });
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        var root = new Grid { Margin = new Thickness(16), RowDefinitions = new("Auto,Auto,Auto,*,Auto"), RowSpacing = 10 };
        Ui.Place(root, Ui.Text("Check schedules", 21, bold: true), 0);
        Ui.Place(root, inputs, 0, 1);
        Ui.Place(root, _summary, 0, 2);
        Ui.Place(root, _results, 0, 3);
        Ui.Place(root, Ui.Columns("*,Auto", Ui.Help("Schedule rules only. Playback continues. Files and screens are not checked."), close), 0, 4);
        Content = root;
        _date.TextChanged += (_, _) => RefreshSchedule();
        _time.TextChanged += (_, _) => RefreshSchedule();
        UseNow();
    }

    private void UseNow()
    {
        var now = DateTime.Now;
        _date.Text = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _time.Text = now.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    internal void RefreshSchedule()
    {
        if (!DateTime.TryParseExact($"{_date.Text} {_time.Text}", "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            _summary.Text = "Enter a date and a 24-hour time, for example 2027-03-05 and 17:30.";
            _summary.Foreground = Ui.Brush(StudioColors.Danger);
            _results.ItemsSource = null;
            return;
        }
        var lines = new List<Line>();
        var feeds = _engine.CheckPlaylistSchedules(local);
        var ready = 0;
        foreach (var feed in feeds)
        {
            var count = feed.Slides.Count(slide => slide.Eligible);
            if (count > 0) ready++;
            var status = feed.Slides.Count == 0 ? "No slides" : count > 0 ? $"{count} of {feed.Slides.Count} eligible"
                : feed.Resumes is { } next ? "No eligible slides · next " + Format(next) : "No eligible slides · no later start found";
            lines.Add(new($"{feed.Name} · {status}", count > 0 ? StudioColors.Text : StudioColors.Pending, true));
            if (feed.Schedule is { } rule)
                lines.Add(new((feed.Open ? "Feed hours · " : "Outside feed hours · ") + rule.Summary, StudioColors.Muted));
            foreach (var (slide, i) in feed.Slides.Select((slide, i) => (slide, i)))
            {
                var reason = slide.Eligible ? "Eligible" : !feed.Open ? "Feed closed" : "Outside slide hours";
                var hours = slide.Schedule is null ? "" : " · " + slide.Schedule.Summary;
                lines.Add(new($"{i + 1:00}  {slide.Name} · {reason}{hours}", slide.Eligible ? StudioColors.Live : StudioColors.Muted));
            }
        }
        _summary.Text = $"{Format(local)} · {ready} of {feeds.Count} feeds have eligible slides";
        _summary.Foreground = Ui.Brush(StudioColors.Text);
        _results.ItemsSource = lines;
    }

    private static string Format(DateTime local) => local.ToString("ddd d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
}
