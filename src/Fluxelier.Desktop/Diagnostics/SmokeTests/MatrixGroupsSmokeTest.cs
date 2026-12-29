using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyMatrixColumnGroups(string directory, LayerState layer, Action<bool, string> check, Func<Window, string, Task> capture)
    {
        var project = _engine.Project;
        var bar = _matrixHorizontalScroll;
        var groupColor = Color.Parse("#40B9A9");
        const string firstName = "Night Drive", secondName = "Finale";
        Select(layer.Id, 0, true);
        await Wait(() => _media.FrameFor(layer.Id)?.Version > 0, "native poster frame");
        var liveFrame = _media.FrameFor(layer.Id);
        var liveClip = layer.ActiveClip;
        var playbackRevision = layer.PlaybackRevision;
        var originalHistory = _engine.UndoCount;
        var originalBank = project.SlotBank;

        try
        {
            bar.Value = 5;
            var editor = await OpenEditor(_matrixGroupsButton);
            SetDraft(editor, firstName, 7, 10, "#40B9A9");
            Click(editor.ApplyButton);
            await Wait(() => !editor.IsVisible && project.MatrixGroups.Length == 1, "first group");
            var first = project.MatrixGroups[0];
            check(first.Name == firstName && first.Color == "#40B9A9" && first.FirstSlot == 6 && first.LastSlot == 9 &&
                _engine.UndoCount == originalHistory + 1 && _dirty,
                "Matrix Groups editor commits a named, colored range across the APC bank boundary");

            editor = await OpenEditor(_matrixGroupsButton);
            SetDraft(editor, secondName, 10, 13, "#D79234");
            Click(editor.ApplyButton);
            check(editor.IsVisible && editor.Validation.Text?.Contains("overlap", StringComparison.OrdinalIgnoreCase) == true &&
                project.MatrixGroups.SequenceEqual([first]) && _engine.UndoCount == originalHistory + 1,
                "An overlapping range leaves the group editor open without altering the set");
            editor.FirstColumn.Value = 11;
            Click(editor.ApplyButton);
            await Wait(() => !editor.IsVisible && project.MatrixGroups.Length == 2, "second group");
            var groups = project.MatrixGroups;
            var second = groups[1];

            check(_engine.Undo() && project.MatrixGroups.SequenceEqual([first]) && _engine.Redo() && project.MatrixGroups.SequenceEqual(groups) &&
                ReferenceEquals(_media.FrameFor(layer.Id), liveFrame) && ReferenceEquals(layer.ActiveClip, liveClip) &&
                layer.PlaybackRevision == playbackRevision && project.SlotBank == originalBank,
                "Undo and redo of matrix groups preserve the live decoder, clip and APC bank");

            await Wait(() => Marker(first.Id)?.Bounds.Width > 1 && Marker(second.Id)?.Bounds.Width > 1, "group band layout");
            var integral = await CheckFullSpan(first);
            var firstMarker = Marker(first.Id)!;
            var stripe = firstMarker.GetVisualDescendants().OfType<Border>().Single(item => item.Name == "MatrixGroupStripe");
            check(stripe.Background is ISolidColorBrush brush && brush.Color == groupColor &&
                firstMarker.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == firstName),
                "The scrolling group band renders the authored name and exact stripe color");
            check(Right(firstMarker) <= Left(Marker(second.Id)!),
                "Adjacent color groups keep their independent slot boundaries");
            var fader = _rowViews[layer.Id].Container.GetVisualDescendants().OfType<Slider>().Single();
            var faderLeft = Left(fader);
            await capture(this, "matrix-column-groups.png");

            bar.Value = 5.25;
            var quarter = await CheckFullSpan(first, integral);
            bar.Value = 5.5;
            await CheckFullSpan(first, quarter);
            check(Math.Abs(Left(fader) - faderLeft) < 1,
                "Group boundaries move at each fractional scroll offset while the fader stays pinned");
            await capture(this, "matrix-column-groups-scrolled.png");

            bar.Value = 8.5;
            await Wait(() => Marker(first.Id) is { } clipped && FindTile(layer.Id, first.LastSlot) is { } last &&
                Math.Abs(Right(clipped) - Right(last)) < 1 && Math.Abs(Left(clipped) - Left(_matrixGroupsBand)) < 1,
                "clipped group layout");
            check(_matrixGroupsBand.ClipToBounds,
                "A group clipped by the viewport keeps its label out of the pinned controls");
            bar.Value = 10;
            await Wait(() => Marker(first.Id) is null && Marker(second.Id) is not null, "offscreen group");
            check(Marker(first.Id) is null && Marker(second.Id) is not null, "An offscreen group leaves the visible band");

            var path = Path.Combine(directory, "matrix-column-groups.mix.json");
            await ProjectStorage.SaveAsync(path, project);
            var saved = await ProjectStorage.LoadAsync(path, _engine.Limits);
            check(saved.MatrixGroups.SequenceEqual(groups), "Names, colors, ranges and IDs of matrix groups roundtrip on disk");
            _engine.Load(saved);
            layer = saved.Layers.Single(item => item.Id == layer.Id);
            bar.Value = 5.5;
            await CheckFullSpan(first);
            check(Marker(first.Id)?.Tag is MatrixColumnGroup restored && restored == first,
                "Reopening a set restores its matrix group band");

            editor = await OpenEditor(Marker(first.Id)!);
            check(editor.NameField.Text == firstName && editor.ColorField.Text == first.Color &&
                editor.FirstColumn.Value == 7 && editor.LastColumn.Value == 10 &&
                editor.GroupList.SelectedItem is MatrixColumnGroup selected && selected.Id == first.Id,
                "Clicking a matrix group opens its saved fields for editing");
            await capture(editor, "matrix-column-groups-editor.png");
            editor.NameField.Text = "After Hours";
            Click(editor.ApplyButton);
            await Wait(() => !editor.IsVisible && Marker(first.Id)?.Tag is MatrixColumnGroup { Name: "After Hours" }, "updated group");
            editor = await OpenEditor(Marker(first.Id)!);
            Click(editor.RemoveButton);
            await Wait(() => !editor.IsVisible && saved.MatrixGroups.Length == 1, "removed group");
            check(saved.MatrixGroups.SequenceEqual([second]) && Marker(first.Id) is null && Marker(second.Id) is not null,
                "Removing an edited matrix group clears its stripe and leaves the other group");
        }
        finally
        {
            foreach (var editor in OwnedWindows.OfType<MatrixGroupsWindow>().ToArray()) editor.Close();
        }

        Button? Marker(Guid id) => _matrixGroupsBand.Children.OfType<Button>()
            .SingleOrDefault(button => button.IsVisible && button.Tag is MatrixColumnGroup group && group.Id == id);

        async Task<double> CheckFullSpan(MatrixColumnGroup group, double? previousLeft = null)
        {
            var firstTile = FindTile(layer.Id, group.FirstSlot)!;
            var lastTile = FindTile(layer.Id, group.LastSlot)!;
            await Wait(() => Marker(group.Id) is { } marker && Math.Abs(Left(marker) - Left(firstTile)) < 1 &&
                Math.Abs(Right(marker) - Right(lastTile)) < 1 && (previousLeft is null || previousLeft - Left(marker) > 1),
                "group span aligned with its tiles");
            return Left(Marker(group.Id)!);
        }

        async Task<MatrixGroupsWindow> OpenEditor(Control opener)
        {
            await Task.Yield();
            if (opener is Button button) Click(button);
            else opener.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Wait(() => OwnedWindows.OfType<MatrixGroupsWindow>().Any(window => window.IsVisible), "matrix group editor");
            return OwnedWindows.OfType<MatrixGroupsWindow>().Single(window => window.IsVisible);
        }

        static void SetDraft(MatrixGroupsWindow window, string name, int firstColumn, int lastColumn, string color)
        {
            window.NameField.Text = name;
            window.LastColumn.Value = lastColumn;
            window.FirstColumn.Value = firstColumn;
            window.ColorField.Text = color;
        }

        static async Task Wait(Func<bool> condition, string description)
        {
            for (var attempt = 0; attempt < 150; attempt++)
            {
                if (condition()) return;
                await Task.Delay(20);
            }
            throw new IOException("Matrix groups test timed out waiting for " + description + ".");
        }

        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        double Left(Control control) => control.TranslatePoint(default, this)!.Value.X;
        double Right(Control control) => control.TranslatePoint(new Point(control.Bounds.Width, 0), this)!.Value.X;
    }
}
