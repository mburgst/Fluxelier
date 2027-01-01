using Avalonia.Input;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyColumnReview(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string label)
        {
            if (!success) throw new IOException("Column review · " + label);
            checks.Add("Column review · " + label, true);
        }
        var original = _engine.Project;
        var state = (_dirty, _selectedLayer, _selectedSlot, _matrixOffset, _engine.PerformanceLocked);
        var fixture = new MixerEngine();
        fixture.AddClipBank(false);
        var rows = fixture.Project.Layers;
        var names = new[] { "Back wall", "Light beams", "Side screens", "Patterns", "Ceiling", "Confetti", "Brand", "Finale" };
        for (var i = 0; i < names.Length; i++) rows[i].Name = names[i];
        void Set(int row, int slot, string source) => fixture.SetClip(rows[row].Id, slot, GeneratorClip(source));
        Set(0, 0, "Aurora");
        Set(0, 8, GeneratorCatalog.MoonBay);
        Set(1, 8, GeneratorCatalog.LightFan);
        Set(2, 0, GeneratorCatalog.SeaGlass);
        Set(2, 8, GeneratorCatalog.NightDrive);
        Set(3, 0, GeneratorCatalog.Contours);
        Set(3, 1, GeneratorCatalog.CubeWave);
        Set(4, 8, GeneratorCatalog.StarFlight);
        Set(5, 0, GeneratorCatalog.PaperRain);
        Set(5, 8, GeneratorCatalog.Blank);
        Set(6, 8, GeneratorCatalog.Rosette);
        fixture.SetIgnoreColumnLaunch(rows[2].Id, true);
        fixture.SetClipColumnProtection(rows[6].Id, [rows[6].Clips[8]!.Id], true);
        fixture.Project.MatrixGroups = [new(Guid.NewGuid(), "Ocean lights", 8, 11, "#7996B5")];
        // This fixture inspects a pending start. Keep its deadline independent of screenshot and window creation time.
        var running = _transportTimer?.IsEnabled == true;
        _transportTimer?.Stop();
        try
        {
            _engine.SetPerformanceLocked(false);
            _engine.Load(fixture.Project);
            Select(rows[0].Id, 0, true);
            foreach (var i in new[] { 1, 2, 3, 5 }) _engine.Execute(new(ControlAction.LaunchClip, rows[i].Id, i == 1 ? 8 : 0));
            _engine.ToggleMute(rows[4].Id);
            _engine.SetTempo(60);
            _engine.SetLaunchQuantization(LaunchQuantization.FourBars);
            _engine.SynchronizeBeat();
            _engine.Execute(new(ControlAction.LaunchClip, rows[3].Id, 1));
            _engine.SetPerformanceLocked(true);
            _dirty = false;
            var queue = _engine.QueuedFor(rows[3].Id);
            var revisions = rows.Select(r => r.PlaybackRevision).ToArray();
            var before = (_selectedLayer, _selectedSlot, _matrixOffset, _engine.Project.SlotBank, _engine.UndoCount);
            Check(Commands().Any(c => c.Name == "Review column…"), "Review available under edit lock");
            OpenMatrixOverview();
            var overview = _overview!;
            SmokeClick(overview.Bank(1));
            SmokeClick(overview.ReviewButtons[0]);
            await AwaitGroupLayout(() => _columnReview is { IsVisible: true, VisibleRows: 8 }, "column review from another bank");
            var window = _columnReview!;
            Check(!window.Draft.IsEnabled && window.Snapshot.Slot == 8 && window.Snapshot.Rows[3].QueueChange == ColumnQueueChange.Remove,
                "The pending clip in an empty cell would be cleared");
            Check(window.Snapshot.Rows.Count(r => r.Target.HasValue) == 4 && window.Snapshot.Rows[4].HiddenBy == "Muted",
                "Protection and visibility are separate");
            overview.Close();
            window.ChangesOnly.IsChecked = true;
            Check(window.VisibleRows == 5, "Changes include a cleared queue");
            window.ChangesOnly.IsChecked = false;
            SmokeKey(window.ChangesOnly, Key.Left);
            Check(window.Snapshot.Slot == 7 && !window.Snapshot.Rows.Any(r => r.Changes), "Arrow across banks to a no-op");
            SmokeKey(window.ChangesOnly, Key.Right);
            Check(queue is not null && queue == _engine.QueuedFor(rows[3].Id) && !_dirty &&
                before == (_selectedLayer, _selectedSlot, _matrixOffset, _engine.Project.SlotBank, _engine.UndoCount) &&
                revisions.SequenceEqual(rows.Select(r => r.PlaybackRevision)), "Review leaves playback, selection, queue, APC and history alone");
            _engine.SetPerformanceLocked(false);
            await AwaitGroupLayout(() => window.Draft.IsEnabled && FitsIn(window.Draft, window), "the unlocked draft command");
            await SmokeCapture(window, Path.Combine(directory, "column-review.png"));
            (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
            await Task.Delay(150);
            Check(FitsIn(window.Draft, window) && FitsIn(window.ChangesOnly, window), "Controls fit at the minimum size");
            SmokeClick(window.Draft);
            await AwaitGroupLayout(() => _showWindow is { IsVisible: true, HasPendingCueEdits: true }, "column as a cue draft");
            var editor = _showWindow!;
            Check(editor.CueName.Text == "Column 09" && _engine.Project.Show.Cues.IsEmpty && !_dirty &&
                queue == _engine.QueuedFor(rows[3].Id),
                "Draft opens in Show without saving");
            editor.CueName.Text = "Keep this draft";
            OpenColumnReview(0);
            await AwaitGroupLayout(() => _columnReview is { IsVisible: true, VisibleRows: 8 }, "review with pending draft");
            Check(!_columnReview!.Draft.IsEnabled && editor.CueName.Text == "Keep this draft", "Pending cue edits are protected");
            SmokeClick(editor.SaveCueButton);
            var targets = _engine.Project.Show.Cues.Single().Clips;
            Check(targets.Select(t => t.LayerId).SequenceEqual(new[] { 0, 1, 4, 5 }.Select(i => rows[i].Id)) &&
                revisions.SequenceEqual(rows.Select(r => r.PlaybackRevision)), "Only eligible targets enter the saved cue");
            Check(_engine.Undo() && _engine.Project.Show.Cues.IsEmpty, "Save is one undo step");
            editor.Close();
            _engine.Load(ProjectStorage.CreateSnapshot(_engine.Project));
            Check(_columnReview is null, "Project replacement closes the old review");
        }
        finally
        {
            _overview?.Close();
            _columnReview?.Close();
            _showWindow?.Close();
            _engine.SetPerformanceLocked(false);
            _engine.Load(original);
            if (_engine.Find(state._selectedLayer) is not null) Select(state._selectedLayer, state._selectedSlot, false);
            ScrollMatrixTo(state._matrixOffset);
            _engine.SetPerformanceLocked(state.PerformanceLocked);
            _dirty = state._dirty;
            if (running) _transportTimer?.Start();
        }
    }
}
