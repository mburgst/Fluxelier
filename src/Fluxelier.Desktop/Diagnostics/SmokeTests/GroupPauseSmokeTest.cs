using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyGroupPause(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            checks.Add(name, true);
        }
        var locked = _engine.PerformanceLocked;
        try
        {
            _engine.SetPerformanceLocked(false);
            var fixture = new MixerEngine();
            var first = fixture.Project.Layers[0];
            var second = fixture.Project.Layers[1];
            fixture.SetClip(first.Id, 0, await SmokeStill(directory, "Moon", "blue"));
            fixture.SetClip(second.Id, 0, new() { Name = "Pulse", Kind = SourceKind.Generator, Source = "Rings" });
            _engine.Load(fixture.Project);
            Select(first.Id, 0, true);
            _engine.Execute(new(ControlAction.LaunchClip, second.Id));
            _engine.SetPerformanceLocked(true);
            WindowState = WindowState.Normal;
            (Width, Height) = (1100, 720);
            await AwaitGroupLayout(() => WindowState == WindowState.Normal && Math.Abs(ClientSize.Width - 1100) < 1, "the compact clip pause window");
            await AwaitGroupLayout(() => _media.FrameFor(first.Id)?.Version > 0, "the running clip before group pause");
            var picture = _media.FrameFor(first.Id);
            var before = (_revision, _dirty, _engine.UndoCount, first.PlaybackRevision, second.PlaybackRevision);
            Check(_groupPause.IsEnabled && FitsIn(_groupPause, this) && FitsIn(_readinessButton, this),
                "Group pause and readiness fit at minimum width");
            _groupPause.Focus();
            SmokeKey(_groupPause, Key.Space, modifiers: KeyModifiers.Control);
            SmokeKey(_groupPause, Key.Space, modifiers: KeyModifiers.Control);
            SmokeKey(_groupPause, Key.Space, down: false);
            Check(_engine.GroupPausedCount == 2 && first.Paused && second.Paused &&
                AutomationProperties.GetName(_groupPause) == "Resume 2 paused clips",
                "Ctrl+Space under lock pauses once across auto-repeat and displays the resume count");
            Check(ReadReadiness().Outputs.Any(row => row.State == ReadinessState.Attention && row.Detail.Contains("Ctrl+Space")),
                "Readiness distinguishes a deliberate clip pause from an output failure");
            await SmokeCapture(this, Path.Combine(directory, "clip-pause.png"));
            checks["clip-pause.png"] = "clip-pause.png";
            OpenCommandSearch();
            SmokeKey(_commandSearch.Query, Key.Space, modifiers: KeyModifiers.Control);
            SmokeKey(_commandSearch.Query, Key.Space, down: false);
            Check(_engine.GroupPausedCount == 2, "Ctrl+Space stays in the command search field");
            _commandSearch.Close();
            var resume = Commands().Single(c => c.Keys == "Ctrl+Space");
            resume.Run();
            Check(!first.Paused && !second.Paused && ReferenceEquals(picture, _media.FrameFor(first.Id)) &&
                before == (_revision, _dirty, _engine.UndoCount, first.PlaybackRevision, second.PlaybackRevision),
                "Resume keeps playback identity, the decoded frame, revision and history");
            resume.Run();
            Check(!first.Paused, "A stale Resume command cannot pause the mix");
            SmokeClick(_groupPause);
            _engine.Execute(new(ControlAction.StopLayer, second.Id));
            Check(_engine.GroupPausedCount == 1, "The resume count drops when a paused clip stops");
            SmokeClick(_groupPause);
            Check(!first.Paused && second.ActiveClip is null, "A button resume never restarts stopped layers");
            _engine.SetPerformanceLocked(false);
            _engine.Load(new MixerEngine().Project);
            Check(!_groupPause.IsEnabled, "An empty VJ set has no group pause to resume");
        }
        finally { _engine.SetPerformanceLocked(locked); }
    }
}
