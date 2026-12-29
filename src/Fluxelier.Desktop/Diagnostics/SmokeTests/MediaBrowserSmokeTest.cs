using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyMediaBrowser(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string name, string? detail = null)
        {
            if (!ok) throw new IOException($"Media browser: {name} {detail}");
            checks[name] = true;
        }
        async Task Wait(Func<bool> ready, string name)
        {
            for (var tries = 0; tries < 400 && !ready(); tries++) await Task.Delay(25);
            if (!ready())
            {
                var pending = _browser.VisiblePosters.Where(clip => _thumbnails.Get(clip.Id) is null)
                    .Select(clip => $"{clip.Name} ({_thumbnails.ErrorFor(clip.Id) ?? "pending"})");
                Check(false, name, $"{_browser.Sources.Tiles.Count} tiles, {_browser.Notice}, {_status.Text}, waiting for {string.Join(", ", pending)}");
            }
            checks[name] = true;
        }
        async Task Capture(string file)
        {
            await Task.Delay(150);
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96));
            bitmap.Render(this);
            bitmap.Save(Path.Combine(directory, file), PngBitmapEncoderOptions.Default);
            checks[file] = file;
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        string[] Names() => [.. _browser.Sources.Tiles.Select(tile => tile.Name)];

        var demos = DemoLibrary.Load(DemoLibrary.FindDirectory()!);
        var root = Directory.CreateDirectory(Path.Combine(directory, "browser")).FullName;
        var stills = Directory.CreateDirectory(Path.Combine(root, "Stills")).FullName;
        string Copy(SourceKind kind, string folder, string name, int skip = 0)
        {
            var source = demos.Where(clip => clip.Kind == kind).Skip(skip).First().Source;
            var path = Path.Combine(folder, name + Path.GetExtension(source));
            File.Copy(source, path, overwrite: true);
            return path;
        }
        var ten = Copy(SourceKind.Video, root, "Loop 10");
        var two = Copy(SourceKind.Video, root, "Loop 2", 1);
        Copy(SourceKind.Gif, root, "Spin");
        var logo = Copy(SourceKind.Image, stills, "Logo");
        var cover = Copy(SourceKind.Image, stills, "Cover", 1);
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "not a clip");

        var state = (WindowState, Width, Height);
        try
        {
            var fixture = new MixerEngine();
            fixture.SeedDemo();
            _engine.Load(fixture.Project);
            WindowState = WindowState.Normal;
            (Width, Height) = (1100, 720);
            await Task.Delay(120);
            ShowInspector(MediaTab);
            _browser.Open(root);
            await Wait(() => !_browser.IsReading && _browser.Sources.Tiles.Count == 4, "A folder opens in the Media tab");
            Check(Names().SequenceEqual(["Stills", "Loop 2", "Loop 10", "Spin"]), "Folders come first and numbers count", string.Join(", ", Names()));
            Check(FitsIn(_browser.AddButton, this) && FitsIn(_browser.SearchBox, _inspector) && _browser.Sources.Columns == 3 && !_browser.AddButton.IsEnabled,
                "The browser fits beside the matrix at 1100 by 720", _browser.Sources.Columns.ToString());
            await Wait(() => _browser.VisiblePosters.Count() == 3 && _browser.VisiblePosters.All(clip => _thumbnails.Get(clip.Id) is not null), "Every file shows its picture");
            var video = _browser.Sources.Tiles[1].Clip!;
            Check(_thumbnails.LengthOf(video.Id) is > .2 && video.Source == two, "A video shows its length", _thumbnails.LengthOf(video.Id)?.ToString());

            var layer = _engine.Project.Layers[0];
            var active = layer.ActiveClip;
            Select(layer.Id, 0, launch: false);
            var before = layer.Clips.ToArray();
            _browser.Sources.Select(1);
            _browser.Sources.Select(2, KeyModifiers.Control);
            Check(_browser.Selection.Count == 2 && _browser.AddButton.IsEnabled, "Ctrl adds a second file to the selection");
            Click(_browser.AddButton);
            await Wait(() => !_importing && layer.Clips.Any(clip => clip?.Source == ten), "Add puts the selected files into the matrix");
            var first = layer.Clips.FindIndex(clip => clip?.Source == two);
            Check(first >= 0 && layer.Clips[first + 1]?.Source == ten && before.Zip(layer.Clips).All(pair => pair.First is null || ReferenceEquals(pair.First, pair.Second)) && ReferenceEquals(layer.ActiveClip, active),
                "New clips take the next free slots, keep their order and start nothing", first.ToString());
            Check(_browser.Sources.IsFocused, "The browser keeps the focus for the next file");
            var live = _engine.Project.Layers.Select(row => row.ActiveClip).ToArray();
            var blackout = _engine.Project.Blackout;
            Check(_engine.Bind(KeyboardControl.Message((int)Key.B, false, false, false, true), new(ControlAction.Blackout)),
                "The browser fixture has a learned key");
            foreach (var (key, physical) in new[] { (Key.B, PhysicalKey.B), (Key.Q, PhysicalKey.Q), (Key.D3, PhysicalKey.Digit3) })
            {
                SmokeKey(_browser.Sources, key, physical);
                SmokeKey(_browser.Sources, key, physical, down: false);
            }
            Check(_browser.Sources.IsFocused && _engine.Project.Blackout == blackout &&
                _engine.Project.Layers.Select(row => row.ActiveClip).SequenceEqual(live),
                "Keys in the source list trigger neither learned controls nor clips or columns");
            _browser.Sources.Select(0);
            SmokeKey(_browser.Sources, Key.A, modifiers: KeyModifiers.Control);
            Check(_browser.Sources.Selection.Count == 3 && _browser.Sources.Selection.All(tile => tile.Folder is null),
                "Ctrl+A selects only the files even if a folder was selected first");

            var target = _rowViews[_engine.Project.Layers[1].Id].Container.GetVisualDescendants().OfType<ClipTile>().First(tile => tile.Slot == 1);
            var goal = _engine.Project.Layers[1];
            _browser.Sources.Select(0);
            using (var transfer = new DataTransfer())
            {
                transfer.Add(DataTransferItem.Create(MediaDragFormat, PackMedia(_browser.Sources.Selection)));
                var over = new DragEventArgs(DragDrop.DragOverEvent, transfer, target, new Point(10, 10), KeyModifiers.None);
                target.RaiseEvent(over);
                Check(over.DragEffects == DragDropEffects.Copy, "A folder can be dragged onto a slot");
                target.RaiseEvent(new DragEventArgs(DragDrop.DropEvent, transfer, target, new Point(10, 10), KeyModifiers.None));
                await Wait(() => !_importing && goal.Clips.Any(clip => clip?.Source == cover), "The files of a dropped folder become clips");
                Check(goal.Clips[1]?.Source == cover && goal.Clips[2]?.Source == logo, "They start at the slot under the pointer in the order of the folder");
            }

            _browser.SearchBox.Text = "log";
            await Wait(() => !_browser.IsReading && Names().SequenceEqual(["Logo"]), "The search looks into the folders below");
            _browser.SearchBox.Text = "nothing like this";
            await Wait(() => !_browser.IsReading && _browser.Notice == "Nothing found.", "An empty search says so");
            _browser.SearchBox.Text = "";
            await Wait(() => !_browser.IsReading && _browser.Sources.Tiles.Count == 4, "Without words the folder comes back");
            await Capture("media-browser-compact.png");

            _browser.Open(Path.Combine(root, "gone"));
            await Wait(() => _browser.Notice?.StartsWith("This folder cannot be read.", StringComparison.Ordinal) == true, "A missing folder is reported");
            _browser.Open(stills);
            await Wait(() => !_browser.IsReading && Names().SequenceEqual(["Cover", "Logo"]), "A folder can be opened directly");
            _browser.Sources.Focus();
            _browser.Sources.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Back });
            await Wait(() => !_browser.IsReading && _browser.Folder == root && _browser.Sources.Tiles.Count == 4, "Backspace leads to the folder above");

            _browser.ShowPlace(MediaPanel.Place.Generators);
            Check(Names().SequenceEqual(GeneratorCatalog.Names), "The generators are listed");
            await Wait(() => _browser.VisiblePosters.Any() && _browser.VisiblePosters.Where(clip => !GeneratorCatalog.IsAdjustment(clip)).All(clip => _thumbnails.Get(clip.Id) is not null), "Generators show their pictures");
            Select(goal.Id, 1, launch: false);
            var generator = _browser.Sources.Tiles[4];
            var free = FreeSlot();
            _browser.Sources.Select(0);
            _browser.SearchBox.Focus();
            _browser.SearchBox.Text = generator.Name;
            SmokeKey(_browser.SearchBox, Key.Down);
            Check(_browser.Sources.IsFocused && _browser.Sources.Tiles[0].Name == generator.Name && _browser.Selection.Count == 0,
                "Down applies the latest search before moving focus to its results");
            SmokeKey(_browser.Sources, Key.Enter);
            await Wait(() => goal.Clips.ElementAtOrDefault(free) is { Kind: SourceKind.Generator } clip && clip.Source == generator.Name, "Enter adds the matching generator");
            _browser.ShowPlace(MediaPanel.Place.Generators);
            var pair = FreeSlot(2);
            _browser.Sources.Select(0);
            SmokeKey(_browser.Sources, Key.Right, modifiers: KeyModifiers.Shift);
            SmokeKey(_browser.Sources, Key.Enter);
            Check(goal.Clips.Skip(pair).Take(2).Select(clip => clip?.Source).SequenceEqual(_browser.Sources.Tiles.Take(2).Select(tile => tile.Clip?.Source)),
                "Shift and Enter add both selected generators in browser order");

            _browser.ShowPlace(MediaPanel.Place.Set);
            Check(_browser.Sources.Tiles.Count == _engine.Project.Resources.Count && _browser.Sources.Tiles.All(tile => tile.Resource is not null), "The sources of the set are listed");
            var known = _browser.Sources.Tiles.Select((tile, index) => (tile, index)).First(entry => entry.tile.Clip!.Source == logo);
            _browser.Sources.Select(known.index);
            var uses = ResourceCatalog.EnumerateUses(_engine.Project).Count(use => use.ResourceId == known.tile.Resource);
            Click(_browser.AddButton);
            Check(ResourceCatalog.EnumerateUses(_engine.Project).Count(use => use.ResourceId == known.tile.Resource) == uses + 1, "A source of the set can be used again");

            _browser.Sources.Select(known.index);
            _collapseInspector.IsChecked = true;
            _engine.SetPerformanceLocked(true);
            _collapseInspector.IsChecked = false;
            Check(!_browser.AddButton.IsEnabled && _browser.Selection.Count == 1, "Opening the inspector reflects a lock applied while it was hidden");
            _browser.Sources.Select(known.index);
            Check(!_browser.AddButton.IsEnabled, "Locked edits keep the matrix as it is");
            var findUses = Commands().Single(command => command.Name == "Find placements…");
            findUses.Run();
            await Wait(() => _matrixClipFinder is { IsVisible: true } finder && finder.Results.ItemCount == uses + 1,
                "Command search finds every placement of a selected source with edits locked");
            _matrixClipFinder!.Close();
            await Wait(() => _matrixClipFinder is null && _browser.Selection.Count == 1,
                "Closing the placement list keeps the selected source");
            _engine.SetPerformanceLocked(false);

            (Width, Height) = (1600, 900);
            await Task.Delay(150);
            SetInspectorWidth(560);
            _browser.ShowPlace(MediaPanel.Place.Files);
            Check(!Commands().Any(command => command.Name == "Find placements…"),
                "The placement command requires selected sources from this set");
            await Wait(() => !_browser.IsReading && _browser.Sources.Tiles.Count == 4, "The files come back");
            await Task.Delay(150);
            Check(Math.Abs(_inspector.Bounds.Width - 560) < 1 && _browser.Sources.Columns == 5 && _matrixScroll.Bounds.Width >= SmallestMatrix - 40, "A wider inspector shows more columns", $"{_inspector.Bounds.Width} {_browser.Sources.Columns}");
            await Wait(() => _browser.VisiblePosters.All(clip => _thumbnails.Get(clip.Id) is not null), "The pictures follow");
            await Capture("media-browser-wide.png");
            Width = 1100;
            await Task.Delay(150);
            Check(_matrixScroll.Bounds.Width >= SmallestMatrix - 40, "A narrow window takes the room back from the inspector", _matrixScroll.Bounds.Width.ToString("0"));
        }
        finally
        {
            _engine.SetPerformanceLocked(false);
            SetInspectorWidth(NarrowInspector);
            (WindowState, Width, Height) = state;
            _inspector.SelectedIndex = ClipTab;
        }
    }
}
