using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyExtendedMatrixGroups(string directory, Action<bool, string> check, Func<Window, string, Task> capture)
    {
        const string areaName = "Bridge", areaColor = "#D79234";
        const string clipName = "Atmosphere", clipColor = "#40B9A9";
        var original = _engine.Project;
        var originalSelection = (Layer: _selectedLayer, Slot: _selectedSlot);
        var originalDirty = _dirty;
        var bar = _matrixHorizontalScroll;
        var scroll = this.GetVisualDescendants().OfType<ScrollViewer>().Single(viewer => viewer.Name == "MatrixScroll");
        var originalOffset = bar.Value;
        var originalScrollOffset = scroll.Offset;
        var fixture = new MixerEngine();
        while (fixture.AddClipBank(selectNewBank: false)) { }
        var upper = fixture.Project.Layers[0];
        var lower = fixture.Project.Layers[1];
        var poster = MediaImport.FromFile(Path.Combine(directory, "demo-image.png"));
        var first = Generator("Accent A", "Rings");
        var second = Generator("Accent B", "Prism");
        var gap = Generator("Ungrouped", "Grid");
        fixture.SetClip(upper.Id, 0, poster);
        fixture.SetClip(upper.Id, 6, first);
        fixture.SetClip(upper.Id, 7, gap);
        fixture.SetClip(lower.Id, 10, second);

        try
        {
            Width = 1400;
            Height = 850;
            _engine.Load(fixture.Project);
            Select(upper.Id, 0, true);
            await AwaitGroupLayout(() => _media.FrameFor(upper.Id)?.Version > 0, "the unrelated live image");
            var frame = _media.FrameFor(upper.Id);
            var playbackRevision = upper.PlaybackRevision;
            var history = _engine.UndoCount;
            scroll.Offset = default;
            bar.Value = 4.25;

            var editor = await OpenEditor(MatrixGroupKind.Area);
            editor.NameField.Text = areaName;
            editor.ColorField.Text = areaColor;
            editor.LastLayer.Value = 2;
            editor.FirstLayer.Value = 1;
            editor.LastColumn.Value = 10;
            editor.FirstColumn.Value = 7;
            await Commit(editor);
            var area = _engine.Project.MatrixAreaGroups.Single();
            check(area.Name == areaName && area.Color == areaColor && area.FirstRow == 0 && area.LastRow == 1 &&
                area.FirstSlot == 6 && area.LastSlot == 9 && _engine.UndoCount == history + 1,
                "Matrix groups editor saves the inclusive two-layer area across columns 7–10");

            editor = await OpenEditor(MatrixGroupKind.Clips);
            editor.NameField.Text = clipName;
            editor.ColorField.Text = clipColor;
            var choices = editor.ClipList.Items.OfType<MatrixGroupClipChoice>().ToArray();
            editor.ClipList.SelectedItems!.Clear();
            editor.ClipList.SelectedItems.Add(choices.Single(choice => choice.ClipId == first.Id));
            editor.ClipList.SelectedItems.Add(choices.Single(choice => choice.ClipId == second.Id));
            await capture(editor, "matrix-clip-group-editor.png");
            editor.Width = editor.MinWidth; editor.Height = editor.MinHeight;
            await AwaitGroupLayout(() => Math.Abs(editor.Bounds.Height - editor.MinHeight) < 2, "the compact group editor layout");
            var memberList = editor.ClipList.GetVisualDescendants().OfType<ScrollViewer>().First();
            check(editor.ClipList.Bounds.Height >= 44 && memberList.Extent.Height > memberList.Viewport.Height &&
                editor.ClipList.GetVisualDescendants().OfType<ListBoxItem>().Any(item => item.Bounds.Height >= 44) &&
                editor.ApplyButton.Bounds.Height >= 44 &&
                editor.ApplyButton.TranslatePoint(new Point(editor.ApplyButton.Bounds.Width, editor.ApplyButton.Bounds.Height), editor) is { } actionBottom &&
                actionBottom.X <= editor.Bounds.Width && actionBottom.Y <= editor.Bounds.Height,
                "Compact clip group editor keeps a scrollable list with touch-sized rows and a visible Save action");
            await Commit(editor);
            var clipGroup = _engine.Project.MatrixClipGroups.Single();
            check(clipGroup.Name == clipName && clipGroup.Color == clipColor &&
                clipGroup.ClipIds.ToHashSet().SetEquals([first.Id, second.Id]) && _engine.UndoCount == history + 2,
                "Matrix groups editor saves sparse member clips from separate layers");

            await AwaitGroupLayout(() => AreaFitsTiles(area.Id), "the area border over its corner tiles");
            var outline = AreaMarker(area.Id)!;
            check(BrushMatches(outline, areaColor) && outline.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == areaName),
                "The matrix rectangle renders the authored area name and outline color");
            check(ClipMarker(upper.Id, 6) is { Tag: MatrixClipGroup firstMarker } member && firstMarker.Id == clipGroup.Id &&
                BrushMatches(member, clipColor) && member.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == clipName) &&
                ClipMarker(lower.Id, 10)?.Tag is MatrixClipGroup secondMarker && secondMarker.Id == clipGroup.Id &&
                ClipMarker(upper.Id, 7) is null && ClipMarker(lower.Id, 8) is null,
                "Clip group markers show names and color on both members and leave occupied and empty gaps clear");
            check(_engine.Undo() && _engine.Project.MatrixClipGroups.IsEmpty && ClipMarker(upper.Id, 6) is null &&
                _engine.Redo() && ClipMarker(upper.Id, 6)?.Tag is MatrixClipGroup restored && restored.Id == clipGroup.Id &&
                ReferenceEquals(upper.ActiveClip, poster) && ReferenceEquals(_media.FrameFor(upper.Id), frame) && upper.PlaybackRevision == playbackRevision,
                "Group Undo and Redo update the tile markers while preserving the unrelated live frame and playback revision");

            await AwaitGroupLayout(() => AreaFitsTiles(area.Id), "the area layout after Undo and Redo");
            var originalLeft = BoundsInWindow(AreaMarker(area.Id)!).X;
            bar.Value = 5.5;
            await AwaitGroupLayout(() => AreaFitsTiles(area.Id) && BoundsInWindow(AreaMarker(area.Id)!).X < originalLeft - 1,
                "the same rectangle following fractional horizontal scroll");
            var originalTop = BoundsInWindow(FindTile(upper.Id, 6)!).Y;
            scroll.Offset = new Vector(0, 54);
            await AwaitGroupLayout(() => AreaFitsTiles(area.Id) && BoundsInWindow(FindTile(upper.Id, 6)!).Y < originalTop - 25,
                "the same rectangle following vertical scroll");
            check(AreaFitsTiles(area.Id), "The range outline follows both matrix scroll axes and stays aligned to its corner tiles");
            scroll.Offset = default;
            await capture(this, "matrix-area-clip-groups.png");

            MoveSelection(new ClipDrag(_engine.Project, upper.Id, [first.Id], _engine.PerformanceLockRevision), lower.Id, 12);
            await AwaitGroupLayout(() => AreaFitsTiles(area.Id) && ClipMarker(lower.Id, 12)?.Tag is MatrixClipGroup moved && moved.Id == clipGroup.Id,
                "the member marker after a cross-layer move");
            check(upper.Clips[6] is null && ReferenceEquals(lower.Clips[12], first) && ClipMarker(upper.Id, 6) is null &&
                ClipMarker(lower.Id, 10)?.Tag is MatrixClipGroup unmoved && unmoved.Id == clipGroup.Id &&
                _engine.Project.MatrixAreaGroups.Single() == area && ReferenceEquals(_media.FrameFor(upper.Id), frame) &&
                upper.PlaybackRevision == playbackRevision,
                "Cross-layer move carries the clip accent to the destination while the area still covers the empty source cell");

            var session = Path.Combine(directory, "matrix-area-clip-groups.mix.json");
            await ProjectStorage.SaveAsync(session, _engine.Project);
            var reopened = await ProjectStorage.LoadAsync(session, _engine.Limits);
            _engine.Load(reopened);
            scroll.Offset = default;
            bar.Value = 5.5;
            var savedClips = reopened.MatrixClipGroups.Single();
            await AwaitGroupLayout(() => AreaFitsTiles(area.Id) && ClipMarker(lower.Id, 12)?.Tag is MatrixClipGroup found && found.Id == clipGroup.Id,
                "both saved group markings in the reopened matrix");
            check(reopened.MatrixAreaGroups.Single() == area && savedClips.Id == clipGroup.Id && savedClips.Name == clipName &&
                savedClips.Color == clipColor && savedClips.ClipIds.SequenceEqual(clipGroup.ClipIds) &&
                reopened.Layers[1].Clips[12]?.Id == first.Id && ClipMarker(upper.Id, 7) is null,
                "Session roundtrip restores the area, sparse clip IDs, colors and moved marker locations");

            editor = await OpenEditor(MatrixGroupKind.Area);
            editor.GroupList.SelectedItem = reopened.MatrixAreaGroups.Single();
            check(editor.NameField.Text == areaName && editor.ColorField.Text == areaColor && editor.FirstLayer.Value == 1 &&
                editor.LastLayer.Value == 2 && editor.FirstColumn.Value == 7 && editor.LastColumn.Value == 10,
                "Reopened editor shows the saved area name, color and four boundaries");
            editor.Close();
            editor = await OpenEditor(MatrixGroupKind.Clips);
            editor.GroupList.SelectedItem = savedClips;
            check(editor.NameField.Text == clipName && editor.ColorField.Text == clipColor &&
                editor.ClipList.SelectedItems!.OfType<MatrixGroupClipChoice>().Select(choice => choice.ClipId).ToHashSet().SetEquals([first.Id, second.Id]),
                "Reopened editor checks the two saved clip members and keeps their gap clear");
            editor.Close();
            await capture(this, "matrix-area-clip-groups-reopened.png");
        }
        finally
        {
            foreach (var editor in OwnedWindows.OfType<MatrixGroupsWindow>().ToArray()) editor.Close();
            _engine.Load(original);
            Select(originalSelection.Layer, originalSelection.Slot, false);
            bar.Value = originalOffset;
            scroll.Offset = originalScrollOffset;
            _dirty = originalDirty;
            Refresh();
        }

        Border? AreaMarker(Guid id) => _matrixAreaOverlay.Children.OfType<Border>().SingleOrDefault(marker =>
            marker.IsVisible && marker.Name == "MatrixAreaMarker" && marker.Tag is MatrixAreaGroup group && group.Id == id);

        Border? ClipMarker(Guid layerId, int slot) => FindTile(layerId, slot)?.GetVisualDescendants().OfType<Border>()
            .SingleOrDefault(marker => marker.IsVisible && marker.Name == "MatrixClipGroupMarker");

        bool AreaFitsTiles(Guid id)
        {
            if (AreaMarker(id) is not { } marker || FindTile(upper.Id, 6) is not { } topLeft || FindTile(lower.Id, 9) is not { } bottomRight)
                return false;
            var bounds = BoundsInWindow(marker);
            var left = BoundsInWindow(topLeft);
            var right = BoundsInWindow(bottomRight);
            return bounds.Width > 1 && bounds.Height > 1 && Math.Abs(bounds.X - left.X) < 1 && Math.Abs(bounds.Y - left.Y) < 1 &&
                Math.Abs(bounds.Right - right.Right) < 1 && Math.Abs(bounds.Bottom - right.Bottom) < 1;
        }

        Rect BoundsInWindow(Control control)
        {
            var position = control.TranslatePoint(default, this);
            return position is { } topLeft ? new Rect(topLeft, control.Bounds.Size) : default;
        }

        async Task<MatrixGroupsWindow> OpenEditor(MatrixGroupKind groupKind)
        {
            await AwaitGroupLayout(() => _matrixGroupsWindow is null, "the previous group editor to close");
            _matrixGroupsButton.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await AwaitGroupLayout(() => _matrixGroupsWindow is { IsVisible: true }, "the group editor");
            var editor = _matrixGroupsWindow!;
            editor.GroupType.SelectedIndex = (int)groupKind;
            return editor;
        }

        async Task Commit(MatrixGroupsWindow editor)
        {
            check(editor.ApplyButton.IsEnabled, "The completed matrix " + (editor.GroupType.SelectedIndex == (int)MatrixGroupKind.Area ? "area" : "clip") + " group draft can be applied");
            Click(editor.ApplyButton);
            await AwaitGroupLayout(() => _matrixGroupsWindow is null, "the group draft to save");
        }

        static ClipDefinition Generator(string name, string source) => new() { Name = name, Source = source, Kind = SourceKind.Generator };
        static bool BrushMatches(Border marker, string color) => marker.BorderBrush is ISolidColorBrush brush && brush.Color == Color.Parse(color);
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task AwaitGroupLayout(Func<bool> condition, string description)
    {
        for (var attempt = 0; attempt < 150; attempt++)
        {
            if (condition()) return;
            await Task.Delay(20);
        }
        throw new IOException("Timed out waiting for " + description + ".");
    }
}
