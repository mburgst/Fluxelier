using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private Button _stopAllButton = null!;
    private Button _keepPlaying = null!;
    private Border _stopConfirmation = null!;
    private readonly TextBlock _stopCountdown = Ui.Text("", 13, StudioColors.Muted);
    private readonly DispatcherTimer _stopTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private MixerProject? _stopProject;
    private long _stopDeadline;

    // An in-window card keeps Blackout and the rest of the desk directly clickable.
    private Border BuildStopConfirmation()
    {
        _keepPlaying = Ui.Button("Keep playing", CancelStopConfirmation);
        ToolTip.SetTip(_keepPlaying, "Cancel this stop request (Esc)");
        var confirm = Ui.WithIcon(Ui.Button("Stop all now", ConfirmStopAll), IconKind.Stop);
        _keepPlaying.MinHeight = confirm.MinHeight = 44;
        _keepPlaying.HorizontalAlignment = confirm.HorizontalAlignment = HorizontalAlignment.Stretch;
        confirm.BorderBrush = confirm.Foreground = Ui.Brush(StudioColors.Danger);
        _stopConfirmation = Ui.Card(Ui.Stack(
            Ui.Columns("*,Auto", Ui.Text("Stop all playback?", 17, StudioColors.Danger, true), _stopCountdown),
            Ui.Help("Stops every layer, cancels queued starts and turns off autopilot."),
            Ui.Columns("*,*", _keepPlaying, confirm)));
        _stopConfirmation.IsVisible = false;
        _stopConfirmation.Width = 388;
        _stopConfirmation.VerticalAlignment = VerticalAlignment.Center;
        _stopConfirmation.HorizontalAlignment = HorizontalAlignment.Center;
        _stopConfirmation.BorderBrush = Ui.Brush(StudioColors.Danger);
        AutomationProperties.SetName(_stopConfirmation, "Confirm stop all playback");
        _stopTimer.Tick += (_, _) => RefreshStopCountdown();
        _engine.PerformanceLockChanged += CancelStopConfirmation;
        Deactivated += (_, _) => CancelStopConfirmation();
        Closed += (_, _) => CancelStopConfirmation();
        return _stopConfirmation;
    }

    private void RequestStopAll()
    {
        if (!_engine.PerformanceLocked)
        {
            _engine.StopAll();
            return;
        }
        // A double-click or a repeated key cannot confirm the first request.
        if (_stopProject is not null) return;
        _stopProject = _engine.Project;
        _stopDeadline = Environment.TickCount64 + 5000;
        _stopConfirmation.IsVisible = true;
        RefreshStopCountdown();
        _stopTimer.Start();
        _keepPlaying.Focus();
    }

    private void RefreshStopCountdown()
    {
        var left = _stopDeadline - Environment.TickCount64;
        if (left <= 0) CancelStopConfirmation();
        else _stopCountdown.Text = $"Closes in {(left + 999) / 1000} s";
    }

    private void ConfirmStopAll()
    {
        // The dispatcher may still have the expiry tick queued behind this click.
        var valid = ReferenceEquals(_stopProject, _engine.Project) && _engine.PerformanceLocked &&
            Environment.TickCount64 < _stopDeadline;
        CancelStopConfirmation();
        if (valid) _engine.StopAll();
    }

    private void CancelStopConfirmation()
    {
        if (_stopProject is null) return;
        _stopProject = null;
        _stopTimer.Stop();
        var returnFocus = _stopConfirmation.IsKeyboardFocusWithin;
        _stopConfirmation.IsVisible = false;
        if (returnFocus && IsActive && !_closing) _stopAllButton.Focus();
    }
}
