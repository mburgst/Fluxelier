using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyGroupFolding(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string label)
        {
            if (!success) throw new IOException("Group folding · " + label);
            checks.Add("Group folding · " + label, true);
        }
        var original = _engine.Project;
        var state = (_selectedLayer, _selectedSlot, _matrixOffset, _dirty, _engine.PerformanceLocked);
        var fixture = new MixerEngine();
        var rows = fixture.Project.Layers;
        var names = new[] { "Back wall", "Rhythm", "Shapes", "Textures", "Pulse", "Accents", "Overlays", "Titles" };
        for (var i = 0; i < rows.Count; i++)
        {
            rows[i].Name = names[i];
            var slot = 0;
            foreach (var visual in (i == 0 ? GeneratorCatalog.MotionNames : GeneratorCatalog.StageNames))
                fixture.SetClip(rows[i].Id, slot++, GeneratorClip(visual));
        }
        var stage = fixture.CreateLayerGroup("Stage", firstLayer: rows[1].Id)!;
        var shapes = fixture.CreateLayerGroup("Lines", stage.Id, rows[2].Id)!;
        fixture.AssignLayerGroup(rows[4].Id, shapes.Id);
        var titles = fixture.CreateLayerGroup("Foreground", firstLayer: rows[5].Id)!;
        fixture.AssignLayerGroup(rows[6].Id, titles.Id);
        fixture.AssignLayerGroup(rows[7].Id, titles.Id);
        fixture.Project.MatrixAreaGroups = [new(Guid.NewGuid(), "Break", 0, 3, 0, 2, "#7996B5")];
        bool Visible(int index) => _rowViews[rows[index].Id].Container.IsVisible;
        bool AreaShown() => _matrixAreaOverlay.Children.Any(child => child.Name == "MatrixAreaMarker" && child.IsVisible);
        // Keep a pending launch in the summary even on a slow rendering host.
        var running = _transportTimer?.IsEnabled == true;
        _transportTimer?.Stop();
        try
        {
            _engine.SetPerformanceLocked(false);
            _engine.Load(fixture.Project);
            Select(rows[1].Id, 0, true);
            _engine.Execute(new(ControlAction.LaunchClip, rows[2].Id, 2));
            _engine.Execute(new(ControlAction.PauseLayer, rows[2].Id));
            _engine.Execute(new(ControlAction.LaunchClip, rows[3].Id, 4));
            _engine.SetTempo(60);
            _engine.SetLaunchQuantization(LaunchQuantization.FourBars);
            _engine.SynchronizeBeat();
            _engine.Execute(new(ControlAction.LaunchClip, rows[4].Id, 1));
            _engine.SetPerformanceLocked(true);
            var queued = _engine.QueuedFor(rows[4].Id);
            var before = (_revision, _dirty, _engine.UndoCount, _engine.Project.SlotBank, rows[1].PlaybackRevision);
            Check(AreaShown() && queued is not null && rows[2].Paused, "The fixture has a paused layer and a pending launch");
            SmokeClick(_rowViews[rows[2].Id].Collapse);
            Check(Visible(1) && !Visible(2) && Visible(3) && !Visible(4) && !AreaShown(),
                "The layer number folds noncontiguous members and suppresses crossing outlines");
            Commands().Single(c => c.Name == "Collapse group · Stage").Run();
            SmokeClick(_rowViews[rows[6].Id].Collapse);
            var top = _groupSummaries[stage.Id];
            await AwaitGroupLayout(() => top.Expand.Bounds.Height >= 44 && _groupSummaries[titles.Id].Expand.Bounds.Height >= 44,
                "the two folded layer groups");
            Check(_groupSummaries.Count == 2 && top.Members.Count == 3 && !Visible(1) && !Visible(2) && Visible(3),
                "A parent covers its child but leaves unrelated rows available");
            var description = AutomationProperties.GetName(top.Expand)!;
            Check(description.Contains("1 queued") && description.Contains("1 paused") && description.Contains("1 playing")
                && description.Contains(rows[1].Name), "The accessible summary reports playback, the queue and the selection");
            await AwaitGroupLayout(() => rows[0].Clips.Concat(rows[3].Clips).OfType<ClipDefinition>()
                .All(c => _thumbnails.Get(c.Id) is not null), "the visible group posters");
            var alignment = _rows.VerticalAlignment;
            try
            {
                _rows.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
                await SmokeCapture(_rows, Path.Combine(directory, "matrix-folding.png"));
            }
            finally { _rows.VerticalAlignment = alignment; }
            checks["matrix-folding.png"] = "matrix-folding.png";
            Check(_selectedLayer == rows[1].Id && queued == _engine.QueuedFor(rows[4].Id) &&
                before == (_revision, _dirty, _engine.UndoCount, _engine.Project.SlotBank, rows[1].PlaybackRevision),
                "Folding under edit lock preserves selection, history, playback, bank and pending launches");
            var first = FindTile(rows[0].Id, 1)!;
            first.Focus(NavigationMethod.Directional);
            SmokeKey(first, Key.Down);
            Check(FindTile(rows[3].Id, 1)!.IsFocused && _selectedLayer == rows[3].Id, "Down skips folded rows");
            SmokeClick(top.Expand);
            Check(Visible(1) && !Visible(2) && _groupSummaries.ContainsKey(shapes.Id), "Opening a parent preserves its child fold");
            RevealMatrixClip(rows[2].Id, 2);
            Check(Visible(2) && AreaShown() && !Visible(6) && rows[2].Paused && _selectedLayer == rows[2].Id,
                "A search result reveals only the requested branch without starting the clip");
            _engine.SetPerformanceLocked(false);
            _engine.AssignLayerGroup(rows[5].Id, null);
            Check(Visible(5) && !Visible(6) && _groupSummaries[titles.Id].Members.Count == 2,
                "Changing membership moves a folded branch to its next anchor");
            _engine.RenameLayerGroup(titles.Id, "Titles");
            Commands().Single(c => c.Name == "Expand group · Titles").Run();
            Check(Visible(6) && _foldedGroups.Count == 0, "Renaming a group retains its identity");
            SetGroupFold(stage.Id, true);
            Commands().Single(c => c.Name == "Expand all layer groups").Run();
            Check(_rowViews.Values.All(view => view.Container.IsVisible), "Expand all restores the matrix");
            SetGroupFold(stage.Id, true);
            _engine.DissolveLayerGroup(stage.Id);
            Check(_groupSummaries.Count == 0 && Visible(1) && Visible(2), "Dissolving a folded parent reveals all members");
            SetGroupFold(titles.Id, true);
            _engine.SetProjectMode(SetMode.Presentation);
            Check(_foldedGroups.Count == 0 && _rowViews.Values.All(view => view.Container.IsVisible && !view.Collapse.IsVisible),
                "Presentation shows every feed without fold controls");
            _engine.SetProjectMode(SetMode.Vj);
            SetGroupFold(titles.Id, true);
            _engine.Load(new MixerEngine().Project);
            Check(_foldedGroups.Count == 0 && _groupSummaries.Count == 0, "A new set opens with all rows expanded");
        }
        finally
        {
            _engine.SetPerformanceLocked(false);
            _engine.Load(original);
            Select(state._selectedLayer, state._selectedSlot, false);
            ScrollMatrixTo(state._matrixOffset);
            _dirty = state._dirty;
            if (running) _transportTimer?.Start();
            _engine.SetPerformanceLocked(state.PerformanceLocked);
            Refresh();
        }
    }
}
