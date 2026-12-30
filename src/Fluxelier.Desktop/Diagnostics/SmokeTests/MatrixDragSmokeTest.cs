using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyMatrixDrag(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string label)
        {
            if (!success) throw new IOException("Matrix drag failed: " + label);
            checks["Matrix drag · " + label] = true;
        }

        static DataTransfer Transfer(ClipDrag drag)
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(ClipDragFormat, drag));
            return data;
        }

        static DragDropEffects Send(ClipTile tile, RoutedEvent<DragEventArgs> type, DataTransfer data, KeyModifiers modifiers)
        {
            var args = new DragEventArgs(type, data, tile, new Point(10, 10), modifiers);
            tile.RaiseEvent(args);
            return args.DragEffects;
        }

        var original = _engine.Project;
        var selection = (_selectedLayer, _selectedSlot);
        var offsets = (_matrixOffset, _matrixScroll.Offset);
        var size = (Width, Height, WindowState);
        var dirty = _dirty;
        var locked = _engine.PerformanceLocked;
        var clipboard = _copiedClips;
        var cut = _cutClips;
        try
        {
            WindowState = WindowState.Normal;
            Width = 1100;
            Height = 720;
            _engine.SetPerformanceLocked(false);
            _cutClips = null;
            var fixture = new MixerEngine();
            while (fixture.AddClipBank(selectNewBank: false)) { }
            var upper = fixture.Project.Layers[0];
            var lower = fixture.Project.Layers[1];
            fixture.SetClip(upper.Id, 0, new() { Name = "Pulse", Kind = SourceKind.Generator, Source = "Rings" });
            fixture.SetClip(upper.Id, 2, new() { Name = "Beam", Kind = SourceKind.Generator, Source = "Prism" });
            fixture.SetClip(lower.Id, 0, new() { Name = "Backdrop", Kind = SourceKind.Generator, Source = "Grid" });
            var first = upper.Clips[0]!;
            var last = upper.Clips[2]!;
            var backdrop = lower.Clips[0]!;
            var effect = fixture.AddEffect(new(EffectScope.Clip, upper.Id, first.Id), EffectKind.Invert)!;
            _engine.Load(fixture.Project);
            Select(lower.Id, 0, true);
            CopySelection();
            var beforeCopy = _copiedClips;
            var revision = lower.PlaybackRevision;
            Select(upper.Id, 2, false);
            SelectModified(upper.Id, 0, KeyModifiers.Control);
            _engine.ClearHistory();
            _matrixScroll.Offset = default;
            await AwaitGroupLayout(() => FindTile(lower.Id, 0)?.Bounds.Height > 0 &&
                _matrixScroll.Extent.Height > _matrixScroll.Viewport.Height, "a scrollable matrix at laptop size");
            using (var data = Transfer(SelectedDrag()!))
            {
                var target = FindTile(lower.Id, 0)!;
                Check(Send(target, DragDrop.DragOverEvent, data, KeyModifiers.None) == DragDropEffects.Move &&
                    _dropLabel == "MOVE", "A plain drag offers a move");
                Check(Send(target, DragDrop.DragOverEvent, data, KeyModifiers.Control) == DragDropEffects.Copy &&
                    target.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "COPY" && t.IsEffectivelyVisible),
                    "Ctrl updates the hint over the same occupied tile");
                Check(_engine.UndoCount == 0 && ReferenceEquals(lower.ActiveClip, backdrop) && lower.ActiveSlot == 0,
                    "Preview leaves history and live placement intact");
                await SmokeCapture(_matrixScroll, Path.Combine(directory, "matrix-copy-drag.png"));
                checks["matrix-copy-drag.png"] = "matrix-copy-drag.png";
                _engine.Execute(new(ControlAction.EffectMix, EffectId: effect.Id), .37);
                Check(Send(target, DragDrop.DropEvent, data, KeyModifiers.Control) == DragDropEffects.Copy &&
                    _engine.UndoCount == 1 && _dropLayer is null && ReferenceEquals(_copiedClips, beforeCopy),
                    "A copy is one edit and preserves the clipboard");
                var a = lower.Clips[0]!;
                var b = lower.Clips[1]!;
                Check(a.Id != first.Id && b.Id != last.Id && a.ResourceId == first.ResourceId &&
                    b.ResourceId == last.ResourceId && a.Effects.Single().Id != effect.Id && a.Effects[0].Mix == .37 &&
                    _selection.Ids.SetEquals([a.Id, b.Id]), "Copies use row order, fresh effect IDs and current values");
                Check(ReferenceEquals(upper.Clips[0], first) && ReferenceEquals(upper.Clips[2], last) &&
                    upper.ActiveClip is null && lower.ActiveSlot == 2 && ReferenceEquals(lower.ActiveClip, backdrop) &&
                    lower.PlaybackRevision == revision, "Both originals and playback survive rightward insertion");
                Check(_engine.Undo() && lower.ActiveSlot == 0 && ReferenceEquals(lower.ActiveClip, backdrop) &&
                    lower.PlaybackRevision == revision && lower.Clips[1] is null, "Undo keeps the original playback");
                Check(Send(FindTile(lower.Id, 0)!, DragDrop.DropEvent, data, KeyModifiers.Control) == DragDropEffects.None,
                    "Undo cannot revive an obsolete drag");
            }

            Select(upper.Id, 0, false);
            using (var data = Transfer(SelectedDrag()!))
            {
                var target = FindTile(lower.Id, 4)!;
                Check(Send(target, DragDrop.DragOverEvent, data, KeyModifiers.Control) == DragDropEffects.Copy &&
                    Send(target, DragDrop.DropEvent, data, KeyModifiers.None) == DragDropEffects.Move &&
                    ReferenceEquals(lower.Clips[4], first) && upper.Clips[0] is null, "Releasing Ctrl before dropping moves the original");
                _engine.Undo();
            }

            Select(upper.Id, 0, false);
            SelectModified(upper.Id, 2, KeyModifiers.Control);
            using (var data = Transfer(SelectedDrag()!))
            {
                ScrollMatrixTo(56);
                var target = FindTile(lower.Id, 63)!;
                Check(Send(target, DragDrop.DragOverEvent, data, KeyModifiers.Control) == DragDropEffects.None &&
                    Send(target, DragDrop.DropEvent, data, KeyModifiers.Control) == DragDropEffects.None &&
                    lower.Clips[63] is null && _engine.UndoCount == 0, "A pair cannot spill beyond slot 64");
                _engine.SetPerformanceLocked(true);
                _engine.SetPerformanceLocked(false);
                Check(Send(FindTile(lower.Id, 61)!, DragDrop.DropEvent, data, KeyModifiers.Control) == DragDropEffects.None &&
                    _engine.UndoCount == 0, "Locking and unlocking invalidates a pending copy");
            }

            _matrixScroll.Offset = default;
            _dragInProgress = true;
            var height = _matrixScroll.Viewport.Height;
            TrackMatrixDrag(new(50, height - 2));
            await AwaitGroupLayout(() => _matrixScroll.Offset.Y > 0, "the lower edge to scroll down");
            TrackMatrixDrag(new(50, height / 2));
            Check(!_matrixDragScroll.IsEnabled, "Leaving the edge stops vertical scrolling");
            TrackMatrixDrag(new(50, 1));
            await AwaitGroupLayout(() => _matrixScroll.Offset.Y == 0 && !_matrixDragScroll.IsEnabled, "the top scroll boundary");
            Check(_matrixOffset == 56 && _engine.Project.SlotBank == 0 && _engine.UndoCount == 0 &&
                lower.PlaybackRevision == revision, "Vertical navigation preserves view columns, APC, playback and edits");
        }
        finally
        {
            _matrixDragScroll.Stop();
            _dragInProgress = false;
            ClearDropHighlight();
            _engine.SetPerformanceLocked(false);
            _engine.Load(original);
            _copiedClips = clipboard;
            _cutClips = cut;
            Select(selection._selectedLayer, selection._selectedSlot, false);
            ScrollMatrixTo(offsets._matrixOffset);
            _matrixScroll.Offset = offsets.Offset;
            _dirty = dirty;
            _engine.SetPerformanceLocked(locked);
            Width = size.Width;
            Height = size.Height;
            WindowState = size.WindowState;
            Refresh();
        }
    }
}
