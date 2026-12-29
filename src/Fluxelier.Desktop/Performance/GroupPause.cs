using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private Button _groupPause = null!;
    private int _shownPauseCount = -1;
    private bool _pauseKeyDown;

    private Button BuildGroupPauseButton()
    {
        _groupPause = Ui.Button("Pause clips", ToggleGroupPause, "quiet");
        _groupPause.Padding = new Thickness(7, 3);
        _groupPause.MinHeight = 32;
        _groupPause.MinWidth = 110;
        return _groupPause;
    }

    private void RefreshGroupPause()
    {
        _groupPause.IsVisible = !IsPresentationSet;
        if (IsPresentationSet) return;
        var count = _engine.GroupPausedCount;
        _groupPause.IsEnabled = count > 0 || _engine.CanPauseClips;
        if (count == _shownPauseCount) return;
        _shownPauseCount = count;
        var resume = count > 0;
        _groupPause.Content = new IconLabel(resume ? IconKind.Play : IconKind.Pause,
            resume ? $"Resume · {count}" : "Pause clips", IconRoom.KeepsBoth, 13);
        _groupPause.Foreground = Ui.Brush(resume ? StudioColors.Pending : StudioColors.Text);
        AutomationProperties.SetName(_groupPause, resume ? $"Resume {count} paused clips" : "Pause local clips");
        ToolTip.SetTip(_groupPause, resume
            ? "Ctrl+Space · Resume only the clips still paused together."
            : "Ctrl+Space · Pause local clips and hold autopilot. Cancels queued starts and Follow. Live inputs, shared timelines and beat keep running.");
    }

    private void ToggleGroupPause()
    {
        var resume = _engine.GroupPausedCount > 0;
        var cancel = !resume && (_engine.QueuedLaunches.Count > 0 || _engine.CueQueued || _engine.FollowActive);
        var count = _engine.ToggleGroupPause();
        if (count == 0) { SetStatus("No local clips to pause."); return; }
        var state = resume ? "Resumed" : "Paused";
        var detail = cancel ? " · Scheduled starts cancelled" : "";
        SetStatus($"{state} {count} local {(count == 1 ? "clip" : "clips")}{detail}");
    }

    private void BindGroupPause()
    {
        // Intercept before focused buttons interpret Space as a click.
        AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key != Key.Space) return;
            if (_pauseKeyDown) { args.Handled = true; return; }
            if (args.KeyModifiers != KeyModifiers.Control || IsPresentationSet || _commandSearch.IsVisible ||
                IsMapping || _learnTarget is not null || _directGroupKind is not null) return;
            var focus = FocusManager?.GetFocusedElement();
            if (TakesText(focus) || focus is Control control && control.GetVisualAncestors().OfType<Control>().Any(TakesText)) return;
            args.Handled = _pauseKeyDown = true;
            ToggleGroupPause();
        }, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, args) =>
        {
            if (args.Key != Key.Space || !_pauseKeyDown) return;
            _pauseKeyDown = false;
            args.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) => _pauseKeyDown = false;
    }
}
