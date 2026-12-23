using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyDirectMatrixGroups(string directory, Action<bool, string> check, Func<Window, string, Task> capture)
    {
        var original = _engine.Project;
        var originalSelection = (Layer: _selectedLayer, Slot: _selectedSlot);
        var originalDirty = _dirty;
        var originalSelectionMode = _selectionMode;
        var bar = _matrixHorizontalScroll;
        var scroll = this.GetVisualDescendants().OfType<ScrollViewer>().Single(viewer => viewer.Name == "MatrixScroll");
        var originalOffset = (Horizontal: bar.Value, Vertical: scroll.Offset);
        var fixture = new MixerEngine();
        while (fixture.AddClipBank(selectNewBank: false)) { }
        var upper = fixture.Project.Layers[0];
        var lower = fixture.Project.Layers[1];
        var far = fixture.Project.Layers[2];
        var poster = MediaImport.FromFile(Path.Combine(directory, "demo-image.png"));
        var first = Generator("Near member", "Rings");
        var second = Generator("Lower member", "Prism");
        var third = Generator("Far member", "Grid");
        var gap = Generator("Unselected clip", "Plasma");
        fixture.SetClip(upper.Id, 0, poster);
        fixture.SetClip(upper.Id, 6, first);
        fixture.SetClip(upper.Id, 7, gap);
        fixture.SetClip(lower.Id, 10, second);
        fixture.SetClip(far.Id, 51, third);

        try
        {
            Width = 1400;
            Height = 850;
            _engine.Load(fixture.Project);
            _selectionMode = false;
            Select(upper.Id, 0, true);
            await AwaitGroupLayout(() => _media.FrameFor(upper.Id)?.Version > 0, "the live image for direct group editing");
            var liveFrame = _media.FrameFor(upper.Id);
            var playbackRevision = upper.PlaybackRevision;
            var history = _engine.UndoCount;
            var layoutRevision = _revision;
            var dirty = _dirty;
            var normalSelection = (_selectedLayer, _selectedSlot, _selection.LayerId, _selection.Anchor);
            var originalIds = _selection.Ids.ToHashSet();
            var blackout = _engine.Project.Blackout;
            scroll.Offset = default;
            await ShowSlot(4.25, upper, 6);

            Choose(_drawMatrixAreaItem);
            check(_directGroupKind == MatrixGroupKind.Area, "The matrix draw command arms area mode without opening an editor");
            using (var mouse = NewMouse())
            {
                var start = Tile(lower, 9);
                var end = Tile(upper, 6);
                Press(mouse, start);
                check(ReferenceEquals(mouse.Captured, _matrixBody), "Area drag captures the mouse on the stable matrix body");
                Move(mouse, start, end);
                await AwaitGroupLayout(() => this.GetVisualDescendants().OfType<Border>().Any(border =>
                    border.Name == "MatrixAreaDraft" && border.IsVisible && border.Bounds.Width > 1 && border.Bounds.Height > 1 &&
                    border.Tag is MatrixAreaGroup { FirstRow: 0, LastRow: 1, FirstSlot: 6, LastSlot: 9 }),
                    "the direct area preview over multiple rows and slots");
                check(_engine.Project.MatrixAreaGroups.IsEmpty && _matrixGroupsWindow is null && _engine.UndoCount == history &&
                    _revision == layoutRevision && _dirty == dirty && PreservesLiveAndSelection(),
                    "The reverse-drag preview changes neither saved groups, ordinary selection nor playback");
                await capture(this, "matrix-direct-area-draft.png");
                Release(mouse, start, end);
            }
            await AwaitGroupLayout(() => _matrixGroupsWindow is { IsVisible: true }, "the direct area group editor");
            var editor = _matrixGroupsWindow!;
            check(editor.GroupType.SelectedIndex == (int)MatrixGroupKind.Area && editor.FirstLayer.Value == 1 && editor.LastLayer.Value == 2 &&
                editor.FirstColumn.Value == 7 && editor.LastColumn.Value == 10 && _engine.Project.MatrixAreaGroups.IsEmpty,
                "Releasing a backwards drag transfers the normalized inclusive area to the existing editor");
            await Apply(editor, "Across the rows", "#D79234");
            var area = _engine.Project.MatrixAreaGroups.Single();
            check(area is { Name: "Across the rows", Color: "#D79234", FirstRow: 0, LastRow: 1, FirstSlot: 6, LastSlot: 9 } &&
                _engine.UndoCount == history + 1, "Direct area creation saves a named rectangle in one undo step");

            Choose(_pickMatrixClipsItem);
            MouseClick(Tile(upper, 6));
            MouseClick(Tile(lower, 10));
            MouseClick(Tile(upper, 7));
            MouseClick(Tile(upper, 7));
            MouseClick(Tile(lower, 8));
            check(PickMarker(upper, 6) && PickMarker(lower, 10) && !PickMarker(upper, 7) && !PickMarker(lower, 8) &&
                _engine.Project.MatrixClipGroups.IsEmpty && _engine.UndoCount == history + 1 && PreservesLiveAndSelection(),
                "Matrix clip picking toggles sparse members across layers while safeguarding ordinary clip interaction");
            await capture(this, "matrix-direct-clip-picks.png");
            await ShowSlot(46.5, far, 51);
            MouseClick(Tile(far, 51));
            check(PickMarker(far, 51) && _finishMatrixGroupButton.IsEnabled,
                "Previously picked clip IDs remain selectable across recycled horizontal slots");
            Click(_finishMatrixGroupButton);
            await AwaitGroupLayout(() => _matrixGroupsWindow is { IsVisible: true }, "the direct clip group editor");
            editor = _matrixGroupsWindow!;
            check(editor.GroupType.SelectedIndex == (int)MatrixGroupKind.Clips &&
                editor.ClipList.SelectedItems!.OfType<MatrixGroupClipChoice>().Select(choice => choice.ClipId).ToHashSet().SetEquals([first.Id, second.Id, third.Id]),
                "The clip group editor opens with only the three clips picked in the matrix");
            await Apply(editor, "Sparse across the bank", "#40B9A9");
            var group = _engine.Project.MatrixClipGroups.Single();
            check(group.Name == "Sparse across the bank" && group.Color == "#40B9A9" && group.ClipIds.ToHashSet().SetEquals([first.Id, second.Id, third.Id]) &&
                _engine.UndoCount == history + 2 && PreservesLiveAndSelection(),
                "Direct clip grouping saves a sparse group in one undo step and preserves the running decoder");

            await ShowSlot(4.25, upper, 7);
            Choose(_pickMatrixClipsItem);
            MouseClick(Tile(upper, 7));
            var escape = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape };
            RaiseEvent(escape);
            check(escape.Handled && _directGroupKind is null && _engine.Project.Blackout == blackout &&
                _engine.Project.MatrixClipGroups.Single() == group && _engine.UndoCount == history + 2,
                "Escape cancels direct clip picking without toggling the live blackout state");

            Choose(_drawMatrixAreaItem);
            MouseClick(Tile(upper, 10));
            await AwaitGroupLayout(() => _matrixGroupsWindow is { IsVisible: true }, "the direct area editor before an intervening layout change");
            editor = _matrixGroupsWindow!;
            editor.NameField.Text = "Stale selection";
            await AwaitGroupLayout(() => editor.ApplyButton.IsEnabled, "validating the direct area draft");
            _engine.SetClip(lower.Id, 8, Generator("Intervening placement", "Rings"));
            Click(editor.ApplyButton);
            check(editor.IsVisible && editor.Validation.Text?.Contains("matrix changed", StringComparison.OrdinalIgnoreCase) == true &&
                _engine.Project.MatrixAreaGroups.Single() == area && _engine.UndoCount == history + 3,
                "A matrix change while the prefilled editor is open rejects its stale direct draft");
            editor.Close();
            await AwaitGroupLayout(() => _matrixGroupsWindow is null, "closing the stale group draft");
            _engine.Undo();
            await ShowSlot(4.25, upper, 7);

            Choose(_drawMatrixAreaItem);
            using (var mouse = NewMouse())
            {
                var start = Tile(upper, 7);
                Press(mouse, start);
                _engine.SetPerformanceLocked(true);
                check(_directGroupKind is null && mouse.Captured is null && !_drawMatrixAreaItem.IsEnabled && !_pickMatrixClipsItem.IsEnabled &&
                    _engine.Project.MatrixAreaGroups.Single() == area && _engine.UndoCount == history + 2,
                    "Engaging performance lock cancels the drag and disables both direct grouping commands");
            }
            _engine.SetPerformanceLocked(false);
            Choose(_pickMatrixClipsItem);
            MouseClick(Tile(upper, 7));
            _engine.Load(ProjectStorage.CreateSnapshot(_engine.Project));
            check(_directGroupKind is null && _matrixGroupsWindow is null && !_finishMatrixGroupButton.IsEffectivelyVisible &&
                _engine.Project.MatrixClipGroups.Single().ClipIds.ToHashSet().SetEquals([first.Id, second.Id, third.Id]),
                "Replacing the project clears the uncommitted pick while preserving saved members");

            await ShowSlot(4.25, _engine.Project.Layers[0], 7);
            MouseClick(Tile(_engine.Project.Layers[0], 7));
            check(_engine.Project.Layers[0].ActiveClip?.Id == gap.Id && _selection.Ids.SetEquals([gap.Id]),
                "Ordinary mouse clicks launch and select clips again after direct grouping ends");

            bool PreservesLiveAndSelection() => ReferenceEquals(upper.ActiveClip, poster) && lower.ActiveClip is null && far.ActiveClip is null &&
                ReferenceEquals(_media.FrameFor(upper.Id), liveFrame) && upper.PlaybackRevision == playbackRevision &&
                (_selectedLayer, _selectedSlot, _selection.LayerId, _selection.Anchor) == normalSelection && _selection.Ids.SetEquals(originalIds);
        }
        finally
        {
            foreach (var editor in OwnedWindows.OfType<MatrixGroupsWindow>().ToArray()) editor.Close();
            _engine.SetPerformanceLocked(false);
            _engine.Load(original);
            _selectionMode = originalSelectionMode;
            Select(originalSelection.Layer, originalSelection.Slot, false);
            bar.Value = originalOffset.Horizontal;
            scroll.Offset = originalOffset.Vertical;
            _dirty = originalDirty;
            Refresh();
        }

        async Task ShowSlot(double offset, LayerState layer, int slot)
        {
            bar.Value = offset;
            await AwaitGroupLayout(() => FindTile(layer.Id, slot) is { IsArrangeValid: true, Bounds.Width: > 1, Bounds.Height: > 1 },
                "arranging the requested slot for pointer input");
        }

        async Task Apply(MatrixGroupsWindow editor, string name, string color)
        {
            editor.NameField.Text = name;
            editor.ColorField.Text = color;
            await AwaitGroupLayout(() => editor.ApplyButton.IsEnabled, $"validating the prefilled group '{name}'");
            Click(editor.ApplyButton);
            await AwaitGroupLayout(() => _matrixGroupsWindow is null && _directGroupKind is null, "committing the direct group");
        }

        ClipTile Tile(LayerState layer, int slot) => FindTile(layer.Id, slot)!;
        bool PickMarker(LayerState layer, int slot) => Tile(layer, slot).GetVisualDescendants().OfType<Border>()
            .Any(border => border.Name == "MatrixClipGroupDraft" && border.IsVisible);

        Point Center(Control tile) => tile.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), this)!.Value;
        static Pointer NewMouse() => new(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        static ulong Timestamp() => (ulong)Environment.TickCount64;
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void Choose(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        void MouseClick(Control tile)
        {
            using var mouse = NewMouse();
            Press(mouse, tile);
            Release(mouse, tile, tile);
        }
        void Press(Pointer mouse, Control tile) => tile.RaiseEvent(new PointerPressedEventArgs(tile, mouse, this, Center(tile), Timestamp(),
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        void Move(Pointer mouse, Control fallback, Control target)
        {
            var source = mouse.Captured as InputElement ?? fallback;
            source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, source, mouse, this, Center(target), Timestamp(),
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
        }
        void Release(Pointer mouse, Control fallback, Control target)
        {
            var source = mouse.Captured as InputElement ?? fallback;
            source.RaiseEvent(new PointerReleasedEventArgs(source, mouse, this, Center(target), Timestamp(),
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        }
        static ClipDefinition Generator(string name, string source) => new() { Name = name, Source = source, Kind = SourceKind.Generator };
    }
}
