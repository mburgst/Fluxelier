using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private MatrixGroupKind? _directGroupKind;
    private MixerProject? _directGroupProject;
    private long _directGroupLockRevision;
    private long _matrixStructureRevision;
    private IPointer? _groupPointer;
    private (int Row, int Slot) _groupAnchor, _groupEnd;
    private readonly HashSet<Guid> _matrixGroupPicks = [];
    private MatrixAreaGroup? _matrixAreaDraft;
    private MenuItem _drawMatrixAreaItem = null!, _pickMatrixClipsItem = null!;
    private Button _newMatrixGroupButton = null!, _finishMatrixGroupButton = null!, _cancelMatrixGroupButton = null!;
    private readonly TextBlock _matrixGroupPrompt = Ui.Text("", 12, StudioColors.Text);
    private Grid _matrixGroupTools = null!;

    private void BuildMatrixGroupTools(Grid captions)
    {
        _drawMatrixAreaItem = new MenuItem { Header = "Draw area" };
        _pickMatrixClipsItem = new MenuItem { Header = "Pick clips" };
        _drawMatrixAreaItem.Click += (_, _) => BeginMatrixGrouping(MatrixGroupKind.Area);
        _pickMatrixClipsItem.Click += (_, _) => BeginMatrixGrouping(MatrixGroupKind.Clips);
        _newMatrixGroupButton = EditOnly(new Button { Content = "New group…", HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center, Classes = { "small" } });
        _newMatrixGroupButton.Flyout = new MenuFlyout { Items = { _drawMatrixAreaItem, _pickMatrixClipsItem } };
        _cancelMatrixGroupButton = Ui.Button("Cancel", CancelMatrixGrouping, "small");
        _cancelMatrixGroupButton.HorizontalAlignment = HorizontalAlignment.Left;
        _cancelMatrixGroupButton.IsVisible = false;
        ToolTip.SetTip(_cancelMatrixGroupButton, "Discard the group selection (Esc)");
        Ui.Place(captions, new Grid { Children = { _newMatrixGroupButton, _cancelMatrixGroupButton } }, 2);

        _finishMatrixGroupButton = Ui.Button("Name group…", FinishMatrixClipSelection, "small");
        _matrixGroupTools = Ui.Columns("*,Auto", _matrixGroupPrompt, _finishMatrixGroupButton);
        _matrixGroupTools.IsVisible = false;
        AutomationProperties.SetName(_matrixGroupPrompt, "Matrix group selection");
        Ui.Place(captions, _matrixGroupTools, 1);
    }

    private void BeginMatrixGrouping(MatrixGroupKind kind)
    {
        if (_directGroupKind is not null || _matrixGroupsWindow is not null || !CanEdit()) return;
        if (kind == MatrixGroupKind.Clips && !_engine.Project.Layers.Any(layer =>
            layer.Clips.Any(clip => clip is not null && !_clipGroupsById.ContainsKey(clip.Id))))
        {
            SetStatus("There are no ungrouped clips in the matrix.");
            return;
        }
        _directGroupProject = _engine.Project;
        _directGroupLockRevision = _engine.PerformanceLockRevision;
        _directGroupKind = kind;
        RefreshMatrixGroupTools();
        RefreshMatrixColumns();
        _cancelMatrixGroupButton.Focus();
    }

    private bool GroupDraftIsCurrent() => ReferenceEquals(_directGroupProject, _engine.Project) &&
        !_engine.PerformanceLocked && _directGroupLockRevision == _engine.PerformanceLockRevision;

    private void RefreshMatrixGroupTools()
    {
        var active = _directGroupKind is not null;
        _findMatrixClipButton.IsEnabled = !active;
        _drawMatrixAreaItem.IsEnabled = _pickMatrixClipsItem.IsEnabled = !active && !_engine.PerformanceLocked;
        _matrixGroupsButton.IsEnabled = !active && !_engine.PerformanceLocked;
        _matrixGroupsBand.IsVisible = !active;
        _newMatrixGroupButton.IsVisible = !active;
        _cancelMatrixGroupButton.IsVisible = active;
        _matrixGroupTools.IsVisible = active;
        _finishMatrixGroupButton.IsVisible = _directGroupKind == MatrixGroupKind.Clips;
        _finishMatrixGroupButton.IsEnabled = _matrixGroupPicks.Count > 0;
        _matrixGroupPrompt.Text = _directGroupKind == MatrixGroupKind.Clips
            ? $"Pick clips across layers · {_matrixGroupPicks.Count} selected"
            : _matrixAreaDraft is { } area ? MatrixGroupsWindow.Describe(area) : "Drag from one corner cell to the other.";
    }

    private void CancelMatrixGrouping()
    {
        if (_directGroupKind is null) return;
        _directGroupKind = null;
        _directGroupProject = null;
        ReleaseGroupCapture();
        _matrixAreaDraft = null;
        _matrixAreaOverlay.SetDraft(null);
        var hadPicks = _matrixGroupPicks.Count != 0;
        _matrixGroupPicks.Clear();
        RefreshMatrixGroupTools();
        RefreshMatrixColumns();
        if (hadPicks)
            foreach (var row in _rowViews.Values) row.RefreshSlots();
    }

    private bool PressGroupPointer(ClipTile tile, PointerPressedEventArgs e)
    {
        if (_directGroupKind is null) return false;
        e.Handled = true;
        if (!GroupDraftIsCurrent()) { CancelMatrixGrouping(); return true; }
        var point = e.GetCurrentPoint(tile);
        if (point.Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
        {
            CancelMatrixGrouping();
            return true;
        }
        if (_groupPointer is not null || !point.Properties.IsLeftButtonPressed && e.Pointer.Type != PointerType.Touch) return true;
        var row = _engine.Project.Layers.FindIndex(layer => layer.Id == tile.LayerId);
        if (row < 0) return true;
        _groupAnchor = _groupEnd = (row, tile.Slot);
        _groupPointer = e.Pointer;
        e.Pointer.Capture(_matrixBody);
        if (_directGroupKind == MatrixGroupKind.Area) DrawAreaDraft(_groupEnd);
        return true;
    }

    private void MoveGroupPointer(PointerEventArgs e)
    {
        if (!ReferenceEquals(e.Pointer, _groupPointer)) return;
        e.Handled = true;
        if (_directGroupKind != MatrixGroupKind.Area || HitGroupCell(e) is not { } cell || cell == _groupEnd) return;
        DrawAreaDraft(cell);
    }

    private void ReleaseGroupPointer(PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(e.Pointer, _groupPointer) || e.InitialPressMouseButton != MouseButton.Left && e.Pointer.Type != PointerType.Touch)
            return;
        e.Handled = true;
        var hit = HitGroupCell(e);
        ReleaseGroupCapture();
        if (!GroupDraftIsCurrent()) { CancelMatrixGrouping(); return; }
        if (_directGroupKind == MatrixGroupKind.Area)
        {
            if (hit is { } end && end != _groupEnd) DrawAreaDraft(end);
            if (_matrixAreaDraft is { } area) FinishMatrixArea(area);
        }
        else if (hit == _groupAnchor)
            ToggleMatrixGroupClip(_groupAnchor.Row, _groupAnchor.Slot);
    }

    private void ReleaseGroupCapture()
    {
        var pointer = _groupPointer;
        _groupPointer = null;
        if (pointer?.Captured == _matrixBody) pointer.Capture(null);
    }

    private (int Row, int Slot)? HitGroupCell(PointerEventArgs e)
    {
        var y = e.GetPosition(_matrixBody).Y - _matrixScroll.Offset.Y;
        if (y < 0 || y >= _matrixScroll.Viewport.Height) return null;
        for (var row = 0; row < _engine.Project.Layers.Count; row++)
        {
            var view = _rowViews[_engine.Project.Layers[row].Id];
            if (view.TileAt(e.GetPosition(view.ClipStrip)) is { } tile) return (row, tile.Slot);
        }
        return null;
    }

    private void DrawAreaDraft((int Row, int Slot) end)
    {
        _groupEnd = end;
        _matrixAreaDraft = new MatrixAreaGroup(Guid.Empty, "", Math.Min(_groupAnchor.Row, end.Row), Math.Max(_groupAnchor.Row, end.Row),
            Math.Min(_groupAnchor.Slot, end.Slot), Math.Max(_groupAnchor.Slot, end.Slot), StudioColors.Accent);
        _matrixAreaOverlay.SetDraft(_matrixAreaDraft);
        RefreshMatrixGroupTools();
    }

    private void FinishMatrixArea(MatrixAreaGroup area)
    {
        if (_engine.Project.MatrixAreaGroups.Any(other => area.FirstRow <= other.LastRow && other.FirstRow <= area.LastRow &&
            area.FirstSlot <= other.LastSlot && other.FirstSlot <= area.LastSlot))
        {
            _matrixAreaDraft = null;
            _matrixAreaOverlay.SetDraft(null);
            RefreshMatrixGroupTools();
            SetStatus("That rectangle overlaps an area group. Draw a different rectangle.");
            return;
        }
        CancelMatrixGrouping();
        _ = OpenMatrixGroups(kind: MatrixGroupKind.Area, draft: area);
    }

    private void ToggleMatrixGroupClip(int row, int slot)
    {
        var layer = _engine.Project.Layers[row];
        if (layer.Clips.ElementAtOrDefault(slot) is not { } clip) return;
        if (_clipGroupsById.TryGetValue(clip.Id, out var group))
        {
            SetStatus($"{clip.Name} already belongs to {group.Name}.");
            return;
        }
        if (!_matrixGroupPicks.Remove(clip.Id)) _matrixGroupPicks.Add(clip.Id);
        _rowViews[layer.Id].RefreshSlots();
        RefreshMatrixGroupTools();
    }

    private void FinishMatrixClipSelection()
    {
        if (_directGroupKind != MatrixGroupKind.Clips) return;
        if (!GroupDraftIsCurrent()) { CancelMatrixGrouping(); return; }
        if (_matrixGroupPicks.Count == 0) return;
        var clips = _engine.Project.Layers.SelectMany(layer => layer.Clips.OfType<ClipDefinition>())
            .Where(clip => _matrixGroupPicks.Contains(clip.Id)).Select(clip => clip.Id).ToImmutableArray();
        CancelMatrixGrouping();
        _ = OpenMatrixGroups(kind: MatrixGroupKind.Clips, draft: new MatrixClipGroup(Guid.Empty, "", clips, "#6D9B94"));
    }

    private bool ActivateGroupTile(ClipTile tile)
    {
        if (_directGroupKind is null) return false;
        if (!GroupDraftIsCurrent()) { CancelMatrixGrouping(); return true; }
        var row = _engine.Project.Layers.FindIndex(layer => layer.Id == tile.LayerId);
        if (row < 0 || _groupPointer is not null) return true;
        if (_directGroupKind == MatrixGroupKind.Clips) ToggleMatrixGroupClip(row, tile.Slot);
        else FinishMatrixArea(new MatrixAreaGroup(Guid.Empty, "", row, row, tile.Slot, tile.Slot, StudioColors.Accent));
        return true;
    }
}
