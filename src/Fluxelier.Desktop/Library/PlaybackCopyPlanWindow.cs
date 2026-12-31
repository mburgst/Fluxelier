using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

/// <summary>A frozen, read-only view. No disk or media requests originate in this window.</summary>
internal sealed class PlaybackCopyPlanWindow : Window
{
    internal Button Start { get; }
    internal Button Cancel { get; }
    internal ListBox Files { get; } = new();
    internal TextBlock Space { get; }
    internal TextBlock Advice { get; }

    internal PlaybackCopyPlanWindow(VideoCopyPlan plan)
    {
        Title = $"{Program.ProductName} · Review playback copies";
        (Width, Height, MinWidth, MinHeight) = (734, 540, 594, 450);
        Background = Ui.Brush(StudioColors.Background);
        var format = plan.Kind switch { VideoCopyKind.Hap => "Hap", VideoCopyKind.HapQ => "Hap Q", _ => "Small" };
        var heading = Ui.Columns("*,Auto", Ui.Text("Review playback copies", 22, bold: true),
            Ui.Text(format + "  ·  This computer", 13, StudioColors.Accent, true));
        var creating = plan.NewCount == 1 ? "1 new copy" : $"{plan.NewCount} new copies";
        var totals = Ui.Text($"{creating}   ·   {plan.Existing} existing   ·   {plan.AlreadyHap} already Hap", 13, bold: true);
        var duration = Ui.Text($"{Length(plan.Seconds)} of video   ·   {Size(plan.InputBytes)} input", 12, StudioColors.Muted);
        var count = Ui.Columns("*,Auto", totals, duration);
        Space = Ui.Text(plan.Estimate is { } bytes ? "≈ " + Size(bytes) : "Variable", 19, StudioColors.Accent, true);
        var free = Ui.Text(plan.FreeBytes is { } available ? Size(available) : "Unknown", 19, bold: true);
        var remaining = plan.FreeBytes is { } before && plan.Estimate is { } cost ? before - cost : (long?)null;
        var after = Ui.Text(remaining is { } rest ? "≈ " + Size(rest) : "Unknown", 19,
            plan.ShortOnSpace ? StudioColors.Danger : StudioColors.Text, true);
        var amounts = Ui.Columns("*,*,*", Ui.Field("New files", Space), Ui.Field("Free now", free), Ui.Field("Free after", after));
        var destination = Ui.Text(plan.Directory, 12, StudioColors.Muted);
        ToolTip.SetTip(destination, plan.Directory);
        var storage = Ui.Card(Ui.Stack(amounts, destination), 12);
        Files.ItemsSource = plan.Items;
        Files.ItemTemplate = new FuncDataTemplate<VideoCopyItem>((item, _) => item is null ? null : Row(item));
        AutomationProperties.SetName(Files, "Videos and planned copies");
        Advice = Ui.Help(plan.ShortOnSpace
            ? "Not enough space. Leave 2 GiB free. Cancel and select fewer videos or free space on the destination drive."
            : (plan.FreeBytes is null ? "Free space unavailable. Check this drive before starting. " : "") +
                (plan.Kind == VideoCopyKind.Small
                    ? "Size depends on the images. Small copies can exceed the originals."
                    : "Estimates use texture size before compression. Actual file sizes vary.") +
                " Keep 2 GiB free.");
        if (plan.ShortOnSpace || plan.FreeBytes is null) Advice.Foreground = Ui.Brush(StudioColors.Pending);
        Start = Ui.Button(plan.NewCount == 1 ? "Make 1 copy" : $"Make {plan.NewCount} copies", () => Close(true), "primary");
        Start.IsEnabled = plan.NewCount > 0 && !plan.ShortOnSpace;
        Cancel = Ui.Button("Cancel", () => Close(false));
        Cancel.IsCancel = true;
        var layout = new Grid { Margin = new Thickness(18), RowDefinitions = new("Auto,Auto,Auto,*,Auto,Auto"), RowSpacing = 12 };
        Ui.Place(layout, heading, 0);
        Ui.Place(layout, count, 0, 1);
        Ui.Place(layout, storage, 0, 2);
        Ui.Place(layout, Files, 0, 3);
        Ui.Place(layout, Advice, 0, 4);
        Ui.Place(layout, Ui.DialogFooter(Cancel, Start), 0, 5);
        Content = layout;
        Opened += (_, _) => Cancel.Focus();
    }

    private static Grid Row(VideoCopyItem item)
    {
        var name = Ui.Text(item.Source.Name, 13, bold: true);
        var time = item.Metadata?.DurationSeconds is { } seconds ? Length(seconds) : "";
        var estimate = item.Action != CopyAction.Encode ? "No new file" :
            item.EstimatedBytes is { } bytes ? "≈ " + Size(bytes) : "Variable";
        var row = Ui.Columns("*,90,110,110", name, Ui.Text(time, 12, StudioColors.Muted), Ui.Text(item.Description, 12),
            Ui.Text(estimate, 12, item.Action == CopyAction.Encode ? StudioColors.Accent : StudioColors.Muted, true));
        row.MinHeight = 32;
        ToolTip.SetTip(row, item.Source.Source);
        return row;
    }

    private static string Length(double seconds)
    {
        var total = (long)Math.Ceiling(seconds);
        return $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}";
    }

    private static string Size(double bytes)
    {
        if (bytes < 0) return "−" + Size(-bytes);
        if (bytes == 0) return "0 B";
        if (bytes < 1024 * 1024) return $"{Math.Max(1, bytes / 1024):N0} KiB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024 * 1024):N1} MiB";
        return $"{bytes / (1024L * 1024 * 1024):N1} GiB";
    }
}
