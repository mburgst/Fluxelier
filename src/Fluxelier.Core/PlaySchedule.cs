using System.Globalization;
using System.Text.Json.Serialization;

namespace Fluxelier.Core;

[Flags]
public enum ScheduleDays
{
    None = 0, Monday = 1, Tuesday = 2, Wednesday = 4, Thursday = 8, Friday = 16, Saturday = 32, Sunday = 64,
    Weekdays = Monday | Tuesday | Wednesday | Thursday | Friday, Weekend = Saturday | Sunday, All = Weekdays | Weekend
}

/// <summary>
/// When something may be shown, in the local time of the computer. All parts that are set have to match.
/// A time window that ends after midnight belongs to the day on which it starts.
/// </summary>
public sealed record PlaySchedule(DateOnly? From = null, DateOnly? Until = null, ScheduleDays Days = ScheduleDays.All,
    TimeOnly? Start = null, TimeOnly? End = null)
{
    [JsonIgnore] public bool IsValid => (Days & ~ScheduleDays.All) == 0 && Days != ScheduleDays.None && !(From > Until);
    [JsonIgnore] public bool IsAlways => this == new PlaySchedule();
    private bool EndsNextDay => Start is { } start && End <= start;

    public bool IsActive(DateTime local)
    {
        var day = DateOnly.FromDateTime(local);
        var time = TimeOnly.FromDateTime(local);
        if (EndsNextDay) return time >= Start && IsDay(day) || time < End && day > DateOnly.MinValue && IsDay(day.AddDays(-1));
        return IsDay(day) && !(time < Start) && !(time >= End);
    }

    /// <summary>The next moment after the given one at which a window begins. Null if there is none.</summary>
    public DateTime? NextStart(DateTime after)
    {
        var day = DateOnly.FromDateTime(after);
        if (From > day) day = From.Value;
        var start = Start ?? TimeOnly.MinValue;
        // Every weekday comes up within a week, and the first day can already be over.
        for (var step = 0; step <= 7 && !(day > Until); step++)
        {
            if (IsDay(day) && day.ToDateTime(start) is var moment && moment > after) return moment;
            if (day == DateOnly.MaxValue) break;
            day = day.AddDays(1);
        }
        return null;
    }

    private bool IsDay(DateOnly day) => !(day < From) && !(day > Until) && Days.HasFlag(Flag(day.DayOfWeek));
    public static ScheduleDays Flag(DayOfWeek day) => (ScheduleDays)(1 << ((int)day + 6) % 7);

    /// <summary>For example "Mon–Fri · 17:00–19:00 · until 6 Jan 2027".</summary>
    [JsonIgnore] public string Summary
    {
        get
        {
            static string Date(DateOnly date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
            static string Time(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
            var parts = new List<string> { DaySummary(Days) };
            if (Start is { } start && End is { } end) parts.Add($"{Time(start)}–{Time(end)}{(EndsNextDay ? " the next day" : "")}");
            else if (Start is { } from) parts.Add("from " + Time(from));
            else if (End is { } until) parts.Add("until " + Time(until));
            if (From is { } first && Until is { } last) parts.Add(first == last ? "only " + Date(first) : $"{Date(first)} – {Date(last)}");
            else if (From is { } begin) parts.Add("from " + Date(begin));
            else if (Until is { } finish) parts.Add("until " + Date(finish));
            return string.Join(" · ", parts);
        }
    }

    private static string DaySummary(ScheduleDays days)
    {
        if (days == ScheduleDays.All) return "Every day";
        var names = new List<string>();
        for (var first = 0; first < 7; first++)
        {
            if (!days.HasFlag((ScheduleDays)(1 << first))) continue;
            var last = first;
            while (last < 6 && days.HasFlag((ScheduleDays)(1 << last + 1))) last++;
            var (from, to) = (Name(first), Name(last));
            names.Add(first == last ? from : last == first + 1 ? $"{from}, {to}" : $"{from}–{to}");
            first = last;
        }
        return string.Join(", ", names);
        static string Name(int day) => ((ScheduleDays)(1 << day)).ToString()[..3];
    }
}
