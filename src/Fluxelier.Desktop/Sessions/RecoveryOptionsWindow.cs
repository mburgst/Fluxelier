using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private RecoveryOptionsWindow? _recoveryOptions;

    private void OpenRecoveryOptions()
    {
        if (_recoveryOptions is { } existing) { existing.Activate(); return; }
        var window = _recoveryOptions = new RecoveryOptionsWindow(ReadRecovery, SaveRecoveryNow,
            _settings.RecoveryIntervalSeconds, seconds =>
            {
                _settings.RecoveryIntervalSeconds = seconds;
                return _settings.SaveAsync();
            });
        window.Closed += (_, _) => _recoveryOptions = null;
        window.ShowTool(this);
    }

    private RecoveryStatus ReadRecovery()
    {
        var stamp = CurrentRecovery ? _recoverySavedAt : null;
        if (_recovery is null)
            return new("Recovery unavailable", _recoveryError ?? "Waiting for local recovery storage.", StudioColors.Pending, null, false);
        if (_recoveryBusy || _confirmingClose || _closing)
            return new("Updating recovery", "Waiting for the current set operation to finish.", StudioColors.Muted, stamp, false);
        if (!_recoveryWrite.IsCompleted)
            return new("Saving snapshot…", "Playback continues while the copy is written.", StudioColors.Selection, stamp, false);
        if (CurrentRecovery && _recoveryError is { } error)
            return new("Snapshot failed", error, StudioColors.Danger, stamp, CanSaveRecoveryNow);
        if (stamp.HasValue && _revision == _recoveryRevision)
            return new("Snapshot up to date", "All current changes are in the recovery copy.", StudioColors.Live, stamp, CanSaveRecoveryNow);
        if (!_dirty)
            return new("No unsaved changes", "Automatic recovery starts with your first change.", StudioColors.Muted, stamp, CanSaveRecoveryNow);
        var delay = RecoveryDelay;
        return new("Changes pending", delay > 0
            ? $"Next automatic snapshot in about {delay} s."
            : "The next automatic snapshot is due now.", StudioColors.Pending, stamp, CanSaveRecoveryNow);
    }
}

internal sealed record RecoveryStatus(string Title, string Detail, string Color, DateTimeOffset? SavedAt, bool CanSave);

internal sealed class RecoveryOptionsWindow : Window
{
    internal TextBlock State { get; } = Ui.Text("", 17, bold: true);
    internal TextBlock Last { get; } = Ui.Help("");
    internal TextBox Interval { get; } = new() { MinHeight = 38, VerticalContentAlignment = VerticalAlignment.Center };
    internal Button SaveNow { get; }
    internal Button Apply { get; }
    private readonly TextBlock _detail = Ui.Help("");
    private readonly TextBlock _setting = Ui.Help("");
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly Func<RecoveryStatus> _read;
    private readonly Func<int, Task<bool>> _save;
    private RecoveryStatus? _shown;
    private int _seconds;
    private bool _saving;
    private bool? _stored;

    internal RecoveryOptionsWindow(Func<RecoveryStatus> read, Action saveNow, int interval, Func<int, Task<bool>> save)
    {
        _read = read;
        _seconds = interval;
        _save = save;
        Title = $"{Program.ProductName} · Recovery options";
        (Width, Height, MinWidth, MinHeight) = (520, 510, 396, 370);
        Background = Ui.Brush(StudioColors.Background);
        AutomationProperties.SetName(Interval, "Minimum time between automatic snapshots in seconds");
        Interval.Text = interval.ToString();
        Apply = Ui.Button("Apply", () => _ = ApplyInterval());
        var reset = Ui.Button("Default", () => Interval.Text = UserSettings.DefaultRecoveryInterval.ToString());
        ToolTip.SetTip(reset, $"Set the interval to {UserSettings.DefaultRecoveryInterval} seconds");
        Interval.TextChanged += (_, _) => CheckInterval();
        Interval.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            _ = ApplyInterval();
        }, RoutingStrategies.Tunnel);
        var controls = Ui.Columns("*,Auto,Auto,Auto", Interval, Ui.Text("seconds"), reset, Apply);
        var timing = Ui.Card(Ui.Stack(Ui.Text("Automatic snapshots", 16, bold: true),
            Ui.Help("The first change triggers a copy. Choose how long to wait between further copies, from 5 to 300 seconds."),
            controls, _setting), 14);

        SaveNow = Ui.Button("Save recovery snapshot now", () => { saveNow(); RefreshStatus(); }, "primary");
        SaveNow.MinHeight = 40;
        SaveNow.HorizontalAlignment = HorizontalAlignment.Stretch;
        var current = Ui.Card(Ui.Stack(State, Last, _detail, SaveNow), 14);
        var explanation = Ui.Help("Snapshots keep set data only. Your original file stays untouched. Saving the set or closing normally clears the copy. After a crash, choose Save → Recovery…");
        var heading = Ui.Columns("*,Auto", Ui.Text("Recovery options", 22, bold: true), Ui.Text("This computer", 12, StudioColors.Muted));
        var layout = new Grid { Margin = new Thickness(18), RowDefinitions = new("Auto,*,Auto"), RowSpacing = 12 };
        Ui.Place(layout, heading, 0);
        Ui.Place(layout, Ui.InspectorScroll(Ui.Stack(current, timing)), 0, 1);
        Ui.Place(layout, Ui.Columns("*,Auto", explanation, Ui.Button("Close", Close)), 0, 2);
        Content = layout;

        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape || e.KeyModifiers != KeyModifiers.None) return;
            e.Handled = true;
            Close();
        }, RoutingStrategies.Tunnel);
        _timer.Tick += (_, _) => RefreshStatus();
        Opened += (_, _) => { CheckInterval(); RefreshStatus(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }

    private void RefreshStatus()
    {
        var next = _read();
        if (next == _shown) return;
        _shown = next;
        State.Text = next.Title;
        State.Foreground = Ui.Brush(next.Color);
        Last.Text = next.SavedAt is { } saved
            ? $"Last snapshot · {saved.ToLocalTime():d} · {saved.ToLocalTime():T}"
            : "No snapshot for this set yet.";
        _detail.Text = next.Detail;
        SaveNow.IsEnabled = next.CanSave;
    }

    private bool ValidInterval(out int seconds) => int.TryParse(Interval.Text, out seconds)
        && seconds is >= UserSettings.MinimumRecoveryInterval and <= UserSettings.MaximumRecoveryInterval;

    private void CheckInterval()
    {
        var valid = ValidInterval(out var seconds);
        Apply.IsEnabled = !_saving && valid && (seconds != _seconds || _stored == false);
        _setting.Text = !valid ? "Enter a whole number from 5 to 300."
            : _saving ? "Saving preference…"
            : _stored == false ? $"Using {_seconds} s for this session. Could not save the preference."
            : seconds != _seconds ? $"Currently {_seconds} s · Apply to use {seconds} s."
            : _stored == true ? $"Saved on this computer · {_seconds} s"
            : $"Current interval · {_seconds} s";
        _setting.Foreground = Ui.Brush(!valid || _stored == false ? StudioColors.Danger :
            seconds != _seconds ? StudioColors.Pending : _stored == true ? StudioColors.Live : StudioColors.Muted);
    }

    private async Task ApplyInterval()
    {
        if (_saving || !ValidInterval(out var seconds) || seconds == _seconds && _stored != false) return;
        _seconds = seconds;
        _saving = true;
        CheckInterval();
        try { _stored = await _save(seconds); }
        catch (Exception) { _stored = false; }
        finally { _saving = false; CheckInterval(); RefreshStatus(); }
    }
}
