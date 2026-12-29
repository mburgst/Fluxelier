using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyMatrixClipFinder(string directory, Action<bool, string> check, Func<Window, string, Task> capture)
    {
        var original = _engine.Project;
        var originalSelection = (_selectedLayer, _selectedSlot);
        var originalDirty = _dirty;
        var originalLock = _engine.PerformanceLocked;
        var originalOffsets = (_matrixHorizontalScroll.Value, _matrixScroll.Offset);
        var fixture = new MixerEngine();
        while (fixture.AddClipBank(selectNewBank: false)) { }
        var upper = fixture.Project.Layers[0];
        var lower = fixture.Project.Layers[^1];
        lower.Name = "Encore";
        var live = MediaImport.FromFile(Path.Combine(directory, "demo-image.png"));
        var target = new ClipDefinition { Name = "Night bloom", Kind = SourceKind.Generator, Source = "Rings" };
        var duplicate = new ClipDefinition { Name = target.Name, Kind = SourceKind.Generator, Source = "Prism" };
        fixture.SetClip(upper.Id, 0, live);
        fixture.SetClip(upper.Id, 63, duplicate);
        fixture.SetClip(lower.Id, 63, target);
        live.Name = "House logo";
        var imageId = live.ResourceId!.Value;
        var input = new PatchNode(PatchNodeKind.Input, 10, 10) { ResourceId = imageId };
        var repeat = new PatchNode(PatchNodeKind.Input, 10, 110) { ResourceId = imageId };
        var rings = new PatchNode(PatchNodeKind.Input, 10, 210) { ResourceId = target.ResourceId };
        var mix = new PatchNode(PatchNodeKind.Mix, 250, 10) { Inputs = [new(input.Id), new(repeat.Id), new(rings.Id)] };
        var output = new PatchNode(PatchNodeKind.Output, 550, 10) { Inputs = [new(mix.Id)] };
        check(fixture.InsertPatch(upper.Id, 1, "Opening mix", new([input, repeat, rings, mix, output])).Success,
            "Matrix search fixture includes repeated patch inputs and a second source");
        var patch = upper.Clips[1]!;
        fixture.Project.MatrixGroups = [new(Guid.NewGuid(), "Finale", 63, 63, "#7996B5")];
        fixture.Project.MatrixAreaGroups = [new(Guid.NewGuid(), "Deep blue", fixture.Project.Layers.Count - 1,
            fixture.Project.Layers.Count - 1, 63, 63, "#40B9A9")];
        fixture.Project.MatrixClipGroups = [new(Guid.NewGuid(), "Backdrop", [target.Id], "#899C77")];

        try
        {
            Width = 1100; Height = 720;
            _engine.Load(fixture.Project);
            _matrixHorizontalScroll.Value = 0;
            _matrixScroll.Offset = default;
            Select(upper.Id, 0, true);
            await AwaitGroupLayout(() => _media.FrameFor(upper.Id)?.Version > 0, "the live image before searching");
            var liveFrame = _media.FrameFor(upper.Id);
            var playbackRevision = upper.PlaybackRevision;
            _engine.SetPerformanceLocked(true);
            var revision = _revision;
            var dirty = _dirty;
            var undo = _engine.UndoCount;
            var snapshot = ProjectStorage.Serialize(fixture.Project);

            var shortcut = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F, KeyModifiers = KeyModifiers.Control };
            _findMatrixClipButton.RaiseEvent(shortcut);
            await AwaitGroupLayout(() => _matrixClipFinder is { IsVisible: true }, "the Ctrl+F clip finder");
            var finder = _matrixClipFinder!;
            check(shortcut.Handled && _findMatrixClipButton.IsEnabled && finder.Results.ItemCount == 4,
                "Matrix search opens in performance lock and lists placements with duplicate names");
            finder.Query.Text = "demo-image.png";
            check(finder.Results.ItemCount == 2 && finder.Results.SelectedItem is MatrixClipHit { ClipName: "House logo" },
                "The original filename finds a renamed clip and the patch using the same image");
            finder.Query.Text = "PATCH demo-image.png rings";
            check(finder.Results.ItemCount == 1 && finder.Results.SelectedItem is MatrixClipHit { IsPatch: true, Sources.Length: 2 },
                "Matrix search combines clip type and source terms without counting repeated patch inputs");
            finder.Query.Text = "mismatch";
            check(finder.Results.ItemCount == 0 && !finder.Reveal.IsEnabled, "No matches immediately disable matrix reveal");
            finder.Width = finder.MinWidth; finder.Height = finder.MinHeight;
            finder.Query.Text = "  NIGHT EnCoRe final deep BACKDROP ";
            await AwaitGroupLayout(() => finder.Results.SelectedItem is MatrixClipHit hit && hit.ClipId == target.Id &&
                finder.Results.GetVisualDescendants().OfType<ListBoxItem>().Any(i => i.Bounds.Height >= 48),
                "the compact grouped matrix search result");
            check(finder.Results.ItemCount == 1 && finder.Reveal.Bounds.Height >= 44 &&
                finder.Results.SelectedItem is MatrixClipHit { Slot: 63 },
                "Matrix search matches case-insensitive terms across clip, layer, column, area and clip-group names");
            await capture(finder, "matrix-find-clips.png");
            finder.Reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await AwaitGroupLayout(() => _matrixClipFinder is null && _matrixScroll.Offset.Y > 0 &&
                FindTile(lower.Id, 63) is { IsFocused: true }, "the revealed and focused slot 64 on the last layer");
            check(_selectedLayer == lower.Id && _selectedSlot == 63 && _matrixHorizontalScroll.Value == 56 && lower.ActiveClip is null &&
                _engine.QueuedLaunches.Count == 0 && ReferenceEquals(upper.ActiveClip, live) &&
                ReferenceEquals(_media.FrameFor(upper.Id), liveFrame) && upper.PlaybackRevision == playbackRevision &&
                dirty == _dirty && revision == _revision && undo == _engine.UndoCount && snapshot.SequenceEqual(ProjectStorage.Serialize(fixture.Project)),
                "Matrix reveal scrolls and selects slot 64 without launching, changing APC bank or editing the project");

            var placements = SourceCommands([
                new MediaTile { Name = live.Name, Resource = imageId },
                new MediaTile { Name = target.Name, Resource = target.ResourceId }
            ]).OfType<MenuItem>().Single(item => item.Header as string == "Find placements…");
            placements.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await AwaitGroupLayout(() => _matrixClipFinder is { IsVisible: true, Results.ItemCount: 3 },
                "three placements of two selected sources");
            finder = _matrixClipFinder!;
            var previous = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up };
            finder.Query.RaiseEvent(previous);
            check(previous.Handled && finder.Results.SelectedIndex == 0,
                "Up in the search box stops at the first matching placement");
            var next = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down };
            finder.Query.RaiseEvent(next);
            check(next.Handled && finder.Results.SelectedItem is MatrixClipHit chosen && chosen.ClipId == patch.Id,
                "Down selects a patch once even when both selected sources are inputs");
            await capture(finder, "source-placements.png");
            finder.Query.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            await AwaitGroupLayout(() => _matrixClipFinder is null && ReferenceEquals(SelectedClip, patch),
                "a keyboard reveal of the patch");
            check(upper.PlaybackRevision == playbackRevision && ReferenceEquals(upper.ActiveClip, live) &&
                ReferenceEquals(_media.FrameFor(upper.Id), liveFrame) && _engine.UndoCount == undo &&
                _revision == revision && _dirty == dirty && snapshot.SequenceEqual(ProjectStorage.Serialize(fixture.Project)),
                "Locked placement lookup keeps the running image, set and history intact");

            _engine.SetPerformanceLocked(false);
            var pending = FindMatrixClip([imageId]);
            finder = _matrixClipFinder!;
            finder.Query.Text = "rings";
            check(finder.Results.ItemCount == 0, "Scoped placement search excludes other inputs of the same patch");
            finder.Query.Text = "Opening mix";
            await AwaitGroupLayout(() => finder.Results.SelectedItem is MatrixClipHit { IsPatch: true, Sources.Length: 1 },
                "a patch narrowed to the requested image");
            var onlyRings = new NodePatch([rings, output with { Inputs = [new(rings.Id)] }]);
            check(_engine.EditPatch(upper.Id, patch, patch.Patch!, patch.Name, onlyRings) is null,
                "The patch can drop the selected source while the finder is open");
            Select(upper.Id, 0, false);
            finder.Reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await pending;
            check(_selectedSlot == 0 && _status.Text?.Contains("no longer uses") == true,
                "Placement reveal rejects a patch that no longer uses the selected source");

            pending = FindMatrixClip();
            finder = _matrixClipFinder!;
            finder.Query.Text = "backdrop";
            await AwaitGroupLayout(() => finder.Results.SelectedItem is MatrixClipHit hit && hit.ClipId == target.Id,
                "the target before a same-project move");
            check(_engine.MoveClips(lower.Id, [target.Id], upper.Id, 10).Success, "Matrix search fixture relocates a matched clip");
            finder.Reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await pending;
            check(_selectedLayer == upper.Id && _selectedSlot == 10 && ReferenceEquals(SelectedClip, target),
                "Matrix reveal follows a matched clip to its new placement by ID");

            pending = FindMatrixClip();
            finder = _matrixClipFinder!;
            finder.Query.Text = "backdrop";
            await AwaitGroupLayout(() => finder.Results.SelectedItem is MatrixClipHit hit && hit.ClipId == target.Id,
                "the match before a replacement set");
            _engine.Load(ProjectStorage.CreateSnapshot(_engine.Project));
            Select(upper.Id, 0, false);
            finder.Reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await pending;
            check(_selectedSlot == 0 && _status.Text?.Contains("previous set") == true,
                "Matrix reveal refuses a result from a replaced project even when its IDs match");
        }
        finally
        {
            _matrixClipFinder?.Close();
            _engine.SetPerformanceLocked(false);
            _engine.Load(original);
            Select(originalSelection._selectedLayer, originalSelection._selectedSlot, false);
            _matrixHorizontalScroll.Value = originalOffsets.Value;
            _matrixScroll.Offset = originalOffsets.Offset;
            _dirty = originalDirty;
            _engine.SetPerformanceLocked(originalLock);
            Refresh();
        }
    }
}
