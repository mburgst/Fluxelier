using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private Window? _beatLooper;

    private void OpenBeatLooper()
    {
        if (_beatLooper is { } existing) { existing.Activate(); return; }
        if (IsPresentationSet || _engine.Find(_selectedLayer) is not { } layer || SelectedClip is not { } clip ||
            !_media.CanSliceBeatLoop(layer,clip))
        {
            SetStatus("Start the selected clip as a beat loop to use Beat Looper.");
            return;
        }
        var project = _engine.Project;
        var status = Ui.Help("");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        var window = new Window
        {
            Title = "Beat Looper · "+clip.Name, Width = 440, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var beatButtons = new[] { 1,2,4 }.Select(beats => Ui.Button($"{beats} {(beats == 1 ? "beat" : "beats")}", () =>
        {
            if (!ReferenceEquals(_engine.Project,project) || !_media.SetBeatSlice(layer,clip,beats)) return;
            if (_engine.CueQueued || _engine.FollowActive) _engine.CancelCue();
        })).ToArray();
        var release = Ui.Button("Leave looper", () => _media.ReleaseBeatSlice(layer), "primary");
        window.Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Stack(Ui.Help("Repeat a short section of the selected clip. Leaving returns to the phase of the full loop."),
                InspectorButtons(beatButtons), status, Ui.Columns("*,Auto",release,Ui.Button("Close",window.Close)))
        };
        timer.Tick += (_,_) =>
        {
            if (!ReferenceEquals(_engine.Project,project) || !ReferenceEquals(layer.ActiveClip,clip)) { window.Close(); return; }
            var active = _media.BeatSliceLength(layer.Id);
            for (var index = 0; index < beatButtons.Length; index++)
            {
                var beats = 1<<index;
                beatButtons[index].IsEnabled = _media.CanSliceBeatLoop(layer,clip) && clip.Playback.LoopBeats >= beats;
                beatButtons[index].Classes.Set("primary",active == beats);
            }
            release.IsEnabled = active is not null;
            status.Text = active is not null ? $"Repeating {active} beat(s)" : "Full loop";
        };
        window.Opened += (_,_) => timer.Start();
        window.Closed += (_,_) =>
        {
            timer.Stop();
            if (ReferenceEquals(_engine.Project,project)) _media.ReleaseBeatSlice(layer);
            _beatLooper = null;
        };
        AttachBlackoutShortcut(window);
        _beatLooper = window;
        window.ShowTool(this);
    }
}
