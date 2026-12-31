using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyCueReview(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Cue review · " + name);
            checks.Add("Cue review · " + name, true);
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var project = _engine.Project;
        var state = (_dirty, _selectedLayer, _selectedSlot, _engine.PerformanceLocked);
        var fixture = new MixerEngine();
        var rows = fixture.Project.Layers;
        void Set(int row, int slot, string name)
        {
            fixture.SetClip(rows[row].Id, slot, GeneratorClip(name));
        }
        var names = new[] { "Back wall", "Light beams", "Side screens", "Confetti", "Ceiling" };
        for (var i = 0; i < names.Length; i++) rows[i].Name = names[i];
        Set(0, 0, "Aurora");
        Set(0, 1, GeneratorCatalog.NightDrive);
        Set(1, 0, GeneratorCatalog.LightFan);
        Set(2, 0, GeneratorCatalog.SeaGlass);
        Set(3, 2, GeneratorCatalog.PaperRain);
        Set(4, 0, GeneratorCatalog.Rosette);
        Set(4, 3, GeneratorCatalog.StarFlight);
        CueClip Target(int row, int slot) => new(rows[row].Id, rows[row].Clips[slot]!.Id);
        var next = new ShowCue(Guid.NewGuid(), "City lights", "Bring up the ceiling on the downbeat",
            [Target(0, 1), Target(1, 0), Target(3, 2), Target(4, 3)], Follow: new(CueFollowMode.Next, 16, CueFollowClock.Beats));
        var later = new ShowCue(Guid.NewGuid(), "Skyline", "Return to the opening colors", [Target(0, 0)]);
        fixture.SaveCue(next);
        fixture.SaveCue(later);
        try
        {
            _engine.SetPerformanceLocked(false);
            _engine.Load(fixture.Project);
            Select(rows[0].Id, 0, true);
            foreach (var index in new[] { 1, 2, 4 }) _engine.Execute(new(ControlAction.LaunchClip, rows[index].Id));
            _engine.ToggleMute(rows[4].Id);
            _engine.SelectCue(next.Id);
            _engine.SetPerformanceLocked(true);
            _dirty = false;
            var revisions = rows.Select(row => row.PlaybackRevision).ToArray();
            OpenShow();
            var show = _showWindow!;
            await AwaitGroupLayout(() => show.ReviewButton.IsEnabled && FitsIn(show.ReviewButton, show), "review button in Play");
            Check(!show.SaveCueButton.IsEnabled && show.ReviewButton.IsEnabled,
                "The locked desk permits review before Prepare");
            Click(show.ReviewButton);
            await AwaitGroupLayout(() => _cueReview is { IsVisible: true, VisibleRows: 5 }, "the selected cue and skipped layer");
            var review = _cueReview!;
            Check(_engine.PreparedCue is null && review.Readiness == "Not prepared", "Opening does not initiate Prepare");
            Check(review.Snapshot!.Rows.Select(row => row.Change).SequenceEqual(
                [CueChange.Switch, CueChange.Restart, CueChange.Keep, CueChange.Start, CueChange.Switch]) &&
                review.Snapshot.Rows[4].HiddenBy == "Muted", "Summary distinguishes changes, restarts and hidden targets");
            review.TargetsOnly.IsChecked = true;
            Check(review.VisibleRows == 4, "Targets only hides the omitted layer");
            review.TargetsOnly.IsChecked = false;
            Check(_engine.UndoCount == 0 && !_dirty && revisions.SequenceEqual(rows.Select(row => row.PlaybackRevision)),
                "Inspecting the plan preserves playheads, Undo and saved status");
            Click(show.PrepareButton);
            await AwaitGroupLayout(() => review.Readiness == "Ready" && show.VisiblePosters.Any() &&
                show.VisiblePosters.All(c => _thumbnails.Get(c.Id) is not null), "the local prepared cue and posters");
            var plan = _engine.PreparedCue;
            await SmokeCapture(show, Path.Combine(directory, "show-review.png"));
            await SmokeCapture(review, Path.Combine(directory, "cue-review.png"));
            (review.Width, review.Height) = (review.MinWidth, review.MinHeight);
            _engine.Execute(new(ControlAction.Blackout));
            await AwaitGroupLayout(() => review.Warning == "Blackout on" && review.ClientSize.Width <= review.MinWidth + 2,
                "the compact warning during blackout");
            Check(FitsIn(review.TargetsOnly, review) && FitsIn(SmokeButton(review, "Close"), review),
                "Compact review keeps filtering and Close in view");
            _engine.Execute(new(ControlAction.Blackout));
            _engine.SelectCue(later.Id);
            await AwaitGroupLayout(() => review.Snapshot?.Cue.Id == later.Id, "follow the desk selection");
            Check(plan is not null && ReferenceEquals(plan, _engine.PreparedCue) &&
                review.Readiness?.Contains(next.Name) == true && revisions.SequenceEqual(rows.Select(row => row.PlaybackRevision)),
                "Selecting another cue labels the armed plan without replacing it");
            review.Close();
            show.Close();
            _engine.SetPerformanceLocked(false);
            _engine.SetClip(rows[0].Id, 0, null);
            OpenCommandSearch();
            _commandSearch.Query.Text = "review next cue";
            SmokeKey(_commandSearch.Query, Key.Enter);
            await AwaitGroupLayout(() => _cueReview is { IsVisible: true, Readiness: "Check targets" }, "command search opens the affected cue");
            Check(_cueReview!.Snapshot!.Rows.Any(r => r.Change == CueChange.Missing),
                "Removed clip is shown as missing before Prepare");
            _engine.Load(ProjectStorage.CreateSnapshot(_engine.Project));
            Check(_cueReview is null, "Replacing the set closes the old review even when IDs match");
        }
        finally
        {
            _cueReview?.Close();
            _showWindow?.Close();
            _engine.SetPerformanceLocked(false);
            _engine.Load(project);
            if (_engine.Find(state._selectedLayer) is not null) Select(state._selectedLayer, state._selectedSlot, false);
            _engine.SetPerformanceLocked(state.PerformanceLocked);
            _dirty = state._dirty;
        }
    }
}
