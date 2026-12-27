using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Weekdays, times and dates of a feed or slide, with a sentence that says what they mean.</summary>
internal sealed class ScheduleFields : Expander
{
    private static readonly string[] TimeFormats = ["H:mm", "H.mm", "Hmm", "HHmm", "%H"];
    private readonly ToggleButton[] _days = Enumerable.Range(0, 7).Select(index => Day((ScheduleDays)(1 << index))).ToArray();
    private readonly TextBox _start = Time("Start"), _end = Time("End");
    private readonly CalendarDatePicker _from = Date("First day"), _until = Date("Last day");
    private readonly TextBlock _summary = Ui.Help("");
    private bool _showing;

    /// <summary>A day, a date or a finished time was changed by hand. Half a time never counts.</summary>
    internal event Action? Edited;

    protected override Type StyleKeyOverride => typeof(Expander);
    internal ToggleButton[] Days => _days;
    internal TextBox Start => _start;
    internal TextBox End => _end;

    internal ScheduleFields(string name)
    {
        Name = name;
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        var days = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        foreach (var day in _days)
        {
            day.IsCheckedChanged += (_, _) => Change();
            days.Children.Add(day);
        }
        foreach (var time in new[] { _start, _end })
        {
            time.TextChanged += (_, _) => Refresh();
            time.LostFocus += (_, _) => Change();
            time.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                Change();
                e.Handled = true;
            };
        }
        _from.SelectedDateChanged += (_, _) => Change();
        _until.SelectedDateChanged += (_, _) => Change();
        var clear = Ui.Button("Always", () => { Show(null); Change(); });
        clear.MinHeight = 36;
        ToolTip.SetTip(clear, "Remove all limits");
        var body = Ui.Stack(days, Ui.Columns("*,*", Ui.Field("From time", _start), Ui.Field("Until time", _end)),
            Ui.Columns("*,*", Ui.Field("From date", _from), Ui.Field("Until date", _until)), Ui.Columns("*,Auto", _summary, clear));
        body.Spacing = 8;
        Content = body;
        Show(null);
    }

    /// <summary>Null without any limit. An entry that makes no sense returns false.</summary>
    internal bool TryRead(out PlaySchedule? schedule)
    {
        schedule = null;
        if (!TryTime(_start.Text, out var start) || !TryTime(_end.Text, out var end)) return false;
        var days = ScheduleDays.None;
        for (var i = 0; i < _days.Length; i++) if (_days[i].IsChecked == true) days |= (ScheduleDays)(1 << i);
        var read = new PlaySchedule(ToDate(_from.SelectedDate), ToDate(_until.SelectedDate), days, start, end);
        if (!read.IsValid) return false;
        schedule = read.IsAlways ? null : read;
        return true;
    }

    internal void Show(PlaySchedule? schedule)
    {
        _showing = true;
        var value = schedule ?? new();
        for (var i = 0; i < _days.Length; i++) _days[i].IsChecked = value.Days.HasFlag((ScheduleDays)(1 << i));
        _start.Text = Format(value.Start);
        _end.Text = Format(value.End);
        _from.SelectedDate = value.From?.ToDateTime(TimeOnly.MinValue);
        _until.SelectedDate = value.Until?.ToDateTime(TimeOnly.MinValue);
        _showing = false;
        Refresh();
    }

    private void Change()
    {
        if (_showing) return;
        Refresh();
        Edited?.Invoke();
    }

    private void Refresh()
    {
        if (_showing) return;
        var valid = TryRead(out var schedule);
        var summary = valid ? schedule?.Summary ?? "Always" : null;
        Header = new TextBlock { Text = "Schedule · " + (summary ?? "check the entries"), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
        _summary.Text = summary is not null ? "" : _days.All(day => day.IsChecked != true) ? "Choose at least one day." : "Write times like 17:00. The last date must not be before the first.";
        _summary.Foreground = Ui.Brush(StudioColors.Danger);
    }

    private static bool TryTime(string? text, out TimeOnly? time)
    {
        time = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!TimeOnly.TryParseExact(text.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var read)) return false;
        time = read;
        return true;
    }

    private static string Format(TimeOnly? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
    private static DateOnly? ToDate(DateTime? value) => value is { } date ? DateOnly.FromDateTime(date) : null;

    private static ToggleButton Day(ScheduleDays day)
    {
        var name = day.ToString();
        var button = new ToggleButton { Content = name[..2], Classes = { "booth" }, Width = 38, MinHeight = 36, Padding = new Thickness(0), FontWeight = FontWeight.Normal };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static TextBox Time(string name)
    {
        var box = new TextBox { PlaceholderText = "any time", MinHeight = 36 };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static CalendarDatePicker Date(string name)
    {
        var picker = new CalendarDatePicker { PlaceholderText = "any date", MinHeight = 36, FirstDayOfWeek = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek };
        AutomationProperties.SetName(picker, name);
        return picker;
    }
}
