using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>The fields of one plan. The set and each layer with a plan of its own use the same ones.</summary>
internal sealed class AutopilotPlanFields : StackPanel
{
    private static readonly string[] Clocks = ["After a number of beats", "After a time", "At the end of the clip", "After N passes"];
    private static readonly string[] Orders = ["Shuffle · each clip once", "Random", "Left to right", "Right to left"];
    private readonly ComboBox _clock = Choice("Change", Clocks), _order = Choice("Order", Orders);
    private readonly NumericUpDown _length = new() { Minimum = 1, FormatString = "0", MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _lengthLabel = Ui.Text("", 12, StudioColors.Muted);
    private readonly TextBlock _passHelp = Ui.Text(
        $"Each direction counts once. One-shots play once. Stills and unknown lengths use {AutopilotPlan.PassFallbackSeconds} s.",
        12, StudioColors.Muted);
    private AutopilotPlan _plan = new();
    private bool _showing;

    internal event Action<AutopilotPlan>? Changed;

    internal AutopilotPlanFields()
    {
        Spacing = 6;
        _clock.Name = "AutopilotClock";
        _length.Name = "AutopilotLength";
        _passHelp.TextWrapping = TextWrapping.Wrap;
        _passHelp.IsVisible = false;
        Children.Add(Row(Ui.Text("Change", 12, StudioColors.Muted), _clock));
        Children.Add(Row(_lengthLabel, _length));
        Children.Add(_passHelp);
        Children.Add(Row(Ui.Text("Order", 12, StudioColors.Muted), _order));
        _clock.SelectionChanged += (_, _) =>
        {
            if (_showing || _clock.SelectedIndex < 0 || (AutopilotClock)_clock.SelectedIndex == _plan.Clock) return;
            // Beats and seconds are different things, so a new unit starts with a value that makes sense for it.
            var clock = (AutopilotClock)_clock.SelectedIndex;
            Apply(_plan with { Clock = clock, Length = clock switch
            {
                AutopilotClock.Beats => 16,
                AutopilotClock.Seconds => 30,
                AutopilotClock.Passes => 2,
                _ => 1
            } });
        };
        _order.SelectionChanged += (_, _) => { if (!_showing && _order.SelectedIndex >= 0) Apply(_plan with { Order = (AutopilotOrder)_order.SelectedIndex }); };
        _length.ValueChanged += (_, _) => { if (!_showing && _length.Value is { } value) Apply(_plan with { Length = Math.Floor((double)value) }); };
    }

    internal void Show(AutopilotPlan plan, bool columns)
    {
        _showing = true;
        try
        {
            _plan = plan;
            // The clips of a column end at different times.
            var clocks = columns ? Clocks[..2] : Clocks;
            if (_clock.ItemCount != clocks.Length) _clock.ItemsSource = clocks;
            _clock.SelectedIndex = (int)plan.Clock;
            _order.SelectedIndex = (int)plan.Order;
            var label = plan.Clock switch
            {
                AutopilotClock.Beats => "Beats",
                AutopilotClock.Seconds => "Seconds",
                AutopilotClock.Passes => "Passes",
                _ => "Shortest time (s)"
            };
            _passHelp.IsVisible = plan.Clock == AutopilotClock.Passes;
            _lengthLabel.Text = label;
            AutomationProperties.SetName(_length, label);
            _length.Maximum = (decimal)AutopilotPlan.MaximumFor(plan.Clock);
            _length.Increment = plan.Clock switch { AutopilotClock.Beats => 4, AutopilotClock.Seconds => 5, _ => 1 };
            _length.Value = (decimal)plan.Length;
        }
        finally { _showing = false; }
    }

    private void Apply(AutopilotPlan plan)
    {
        if (plan != _plan) Changed?.Invoke(plan);
    }

    private static ComboBox Choice(string name, string[] items)
    {
        var box = new ComboBox { ItemsSource = items, MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static Grid Row(TextBlock label, Control input) => Ui.Columns("98,*", label, input);
}

public sealed partial class MainWindow
{
    private readonly ToggleButton _autopilotButton = new() { Content = "Autopilot", Classes = { "booth" }, MinHeight = 36, FontWeight = FontWeight.Normal };
    private readonly AutopilotPlanFields _autopilotPlan = new() { Name = "AutopilotPlan" };
    private readonly CheckBox _autopilotColumns = new() { Content = "Change whole columns together", MinHeight = 36 };
    private Button _autopilotNext = null!, _autopilotSettings = null!;
    private long _nextAutopilotRefresh;

    private Control BuildAutopilotControls()
    {
        AutomationProperties.SetName(_autopilotButton, "Autopilot");
        ToolTip.SetTip(_autopilotButton, "Changes the clips by itself. A launch by hand always wins.");
        ToolTip.SetShowOnDisabled(_autopilotButton, true);
        _autopilotButton.IsCheckedChanged += (_, _) =>
        {
            if (_updating) return;
            var on = _autopilotButton.IsChecked == true;
            SetStatus(!_engine.SetAutopilotRunning(on) ? "The autopilot needs at least two clips on a layer."
                : on ? "Autopilot on · launch, pause or stop a layer at any time" : "Autopilot off · running clips continue");
        };
        _autopilotNext = Ui.WithIcon(Ui.Button("Next", () => _engine.AdvanceAutopilotNow()), IconKind.Next, IconRoom.DropsLabel, 11);
        _autopilotNext.MinHeight = 36;
        _autopilotButton.Maps(new ControlTarget(ControlAction.Autopilot));
        _autopilotNext.Maps(new ControlTarget(ControlAction.AutopilotNext));
        ToolTip.SetTip(_autopilotNext, "Make the next change now, on the launch grid");
        AutomationProperties.SetName(_autopilotNext, "Next autopilot change");

        _autopilotPlan.Changed += plan => _engine.SetAutopilot(_engine.Project.Autopilot with { Plan = plan });
        _autopilotColumns.IsCheckedChanged += (_, _) =>
        {
            if (_updating) return;
            var columns = _autopilotColumns.IsChecked == true;
            var plan = _engine.Project.Autopilot.Plan;
            if (columns && plan.Clock is AutopilotClock.ClipEnd or AutopilotClock.Passes) plan = new(plan.Order);
            _engine.SetAutopilot(new(plan, columns));
        };
        var help = Ui.Help("Whole columns use beats or seconds. Select the Set tab to give a layer its own plan. Use a clip’s menu to leave it out.");
        var form = Ui.Stack(Ui.Text("Autopilot", 15, bold: true), EditOnly(_autopilotPlan), EditOnly(_autopilotColumns), help);
        form.Width = 316;
        _autopilotSettings = new Button { Content = "•••", MinHeight = 36, MinWidth = 36, Padding = new Thickness(6), Flyout = new Flyout { Content = form } };
        ToolTip.SetTip(_autopilotSettings, "Autopilot settings");
        AutomationProperties.SetName(_autopilotSettings, "Autopilot settings");
        var row = Ui.Row(_autopilotButton, _autopilotNext, _autopilotSettings);
        row.Spacing = 4;
        return row;
    }

    private void RefreshAutopilotControls()
    {
        var running = _engine.AutopilotRunning;
        _autopilotButton.IsChecked = running;
        _autopilotButton.IsEnabled = running || _engine.CanRunAutopilot;
        _autopilotNext.IsEnabled = running;
        var settings = _engine.Project.Autopilot;
        _autopilotColumns.IsChecked = settings.WholeColumns;
        _autopilotPlan.Show(settings.Plan, settings.WholeColumns);
    }

    /// <summary>The countdown of each row. Called by the transport timer, far less often than the timer ticks.</summary>
    private void RefreshAutopilotRows()
    {
        if (!_engine.AutopilotRunning || _clock.ElapsedMilliseconds < _nextAutopilotRefresh) return;
        _nextAutopilotRefresh = _clock.ElapsedMilliseconds + 100;
        foreach (var row in _rowViews.Values) row.RefreshAutopilot();
    }

    internal static (string Text, string? Tip) AutopilotNote(AutopilotStatus status) => status switch
    {
        { Active: false } => ("AUTOPILOT OFF", "This layer is left out of the autopilot. Change it in the Set tab."),
        { Note: { } note } => (status.Next is null ? "STAYS" : "AUTOPILOT WAITS", note),
        { Next: null } => ("", null),
        { TotalPasses: > 0, Pass: > 0 } => ($"PASS {status.Pass}/{status.TotalPasses}",
            $"Next · {status.Next.Name} after pass {status.TotalPasses}"),
        { TotalPasses: > 0, Remaining: { } delay } => ($"NEXT IN {Math.Ceiling(delay)} s",
            $"Next · {status.Next.Name} · No measured pass length. Using {AutopilotPlan.PassFallbackSeconds} seconds."),
        { Remaining: { } left } => ("NEXT IN " + Math.Ceiling(left).ToString(CultureInfo.InvariantCulture) + (status.InBeats ? "" : " s"), "Next · " + status.Next.Name),
        _ => ("NEXT AT CLIP END", "Next · " + status.Next.Name)
    };
}
