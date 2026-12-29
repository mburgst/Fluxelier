using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyToolWindowPlacement(Dictionary<string,object> checks)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Tool window layout: " + name);
            checks[name] = true;
        }

        // A 1280 × 720 logical display at 125%, with an offset monitor and a taskbar.
        var area = new PixelRect(-1600, 0, 1600, 850);
        var frame = new PixelSize(1200,810);
        var position = ToolWindowPlacement.FitPosition(new PixelPoint(-520,100),frame,area);
        Check(area.Contains(new PixelRect(position,frame)),"Tool placement keeps its frame inside an offset monitor work area");

        var before = _engine.Project.Blackout;
        var tools = new (Action Open, Func<Window?> Window, string[] Actions)[]
        {
            (OpenShow, () => _showWindow, ["Prepare", "Go", "Rehearse…"]),
            (OpenLayerGroups, () => _layerGroupsWindow, ["Create group", "Group selected layer", "Close"]),
            (OpenOutputMapping, () => _outputEditor, ["Reload / discard draft", "Apply outputs"]),
            (() => OpenPerformance(), () => _performanceWindow, ["Close"])
        };
        foreach (var tool in tools)
        {
            tool.Open();
            var window = tool.Window() ?? throw new IOException("Tool window did not open.");
            try
            {
                ToolWindowPlacement.ConstrainInitialSize(window, area, 1.25);
                // The native resize and the first layout can arrive on separate dispatcher passes.
                bool FitsArea() => window.Bounds.Height is > 0 and <= 632 && window.Bounds.Width is > 0 and <= 1264;
                for (var attempt = 0; attempt < 100 && !FitsArea(); ++attempt) await Task.Delay(20);
                if (!FitsArea()) throw new IOException($"{window.Title} has bounds {window.Bounds}, client {window.ClientSize}, target {window.Width} × {window.Height} at {window.DesktopScaling}×.");
                Check(window.Owner == this && FitsArea(), window.Title + " fits a small, scaled working area");
                var buttons = window.GetVisualDescendants().OfType<Button>().ToArray();
                Check(tool.Actions.All(label => buttons.Any(button => Equals(button.Content,label) && FitsIn(button,window))),
                    window.Title + " keeps primary actions visible at the reduced height");
            }
            finally { window.Close(); }
        }
        Check(_engine.Project.Blackout == before,"Opening and closing the compact tool windows preserves Blackout");

        var rename = RenameSelection(true);
        var dialog = OwnedWindows.Single(window => window.Title == "Rename layer");
        try
        {
            var input = dialog.GetVisualDescendants().OfType<TextBox>().Single();
            Check(AutomationProperties.GetLabeledBy(input) is TextBlock { Text: "Layer name" },
                "Rename input exposes its visible caption to assistive technology");
            input.Text = " ";
            var apply = dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content,"Apply"));
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(dialog.IsVisible && dialog.GetVisualDescendants().OfType<TextBlock>()
                .Any(label => label.IsVisible && label.Text == "Enter a name on one line."),
                "An empty name leaves the rename dialog open with an inline error");
        }
        finally { dialog.Close(); await rename; }
    }

    private async Task VerifyDialogControls(Dictionary<string,object> checks)
    {
        var standard = new CheckBox { Content = "Fullscreen", IsChecked = true };
        var tall = new CheckBox { Content = Ui.Text("Enabled",12), MinHeight = 56 };
        var wrapped = new CheckBox { Content = "Allow output preview images for the paired controller", Width = 185, IsEnabled = false };
        var picker = new ComboBox { ItemsSource = new[] { "Loop", "Hold last frame", "Clear layer" }, SelectedIndex = 0 };
        var close = Ui.Button("Close",() => { });
        var dialog = new Window { Title = "Dialog controls", Width = 345, Height = 330,
            Content = new Border { Padding = new Thickness(20), Child = Ui.Stack(standard,tall,wrapped,picker,Ui.DialogFooter(close)) } };
        var opened = dialog.ShowDialog(this);
        try
        {
            await Task.Delay(100);
            Check(standard.Bounds is { Width: >= 40, Height: >= 40 },"Dialog checkboxes offer a 40 DIP target");
            foreach (var (box,label) in new[] { (standard,"standard"),(tall,"tall with custom text"),(wrapped,"wrapped and disabled") })
            {
                var mark = box.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "NormalRectangle");
                var caption = box.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
                var markY = mark.TranslatePoint(new Point(0,mark.Bounds.Height/2),box)!.Value.Y;
                var captionY = caption.TranslatePoint(new Point(0,caption.Bounds.Height/2),box)!.Value.Y;
                Check(Math.Abs(markY-captionY) <= 1,$"Checkbox indicator and {label} label are vertically centered ({markY:F1}, {captionY:F1})",
                    $"Checkbox indicator and {label} label are vertically centered");
            }
            Check(close.Bounds is { Width: >= 96, Height: >= 44 },"Dialog footer actions reserve a 44 DIP height");
            picker.IsDropDownOpen = true;
            await Task.Delay(80);
            var items = Enumerable.Range(0,picker.ItemCount).Select(picker.ContainerFromIndex).ToArray();
            Check(items.Length == 3 && items.All(item => item?.Bounds.Height >= 44),"Dropdown choices reserve 44 DIP touch targets");
        }
        finally { dialog.Close(); await opened; }

        void Check(bool ok,string message,string? key = null)
        {
            if (!ok) throw new IOException("Dialog layout regression: " + message);
            checks[key ?? message] = true;
        }
    }

    private async Task VerifyLayoutCorrections(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("Layout regression: "+name); checks[name] = true; }
        async Task Capture(Window window,string file)
        {
            await Task.Delay(60);
            using var image = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96));
            image.Render(window); image.Save(Path.Combine(directory,file),PngBitmapEncoderOptions.Default);
        }
        var scroll = this.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "MatrixScroll");
        var bar = scroll.GetVisualDescendants().OfType<ScrollBar>().Single(s => s.Name == "PART_VerticalScrollBar");
        var state = WindowState; var width = Width; var height = Height;
        WindowState = WindowState.Normal;
        foreach (var (w,h) in new[] { (1600,960),(1100,720) })
        {
            Width = w; Height = h; await Task.Delay(100);
            foreach (var offset in new[] { 0d,240d,10000d })
            {
                scroll.Offset = new Vector(0,offset); await Task.Delay(30);
                var barLeft = bar.TranslatePoint(default,this)!.Value.X;
                var tileHeights = _rowViews.Values.SelectMany(row => row.Container.GetVisualDescendants().OfType<ClipTile>())
                    .Where(tile => tile.IsVisible)
                    .Select(tile => tile.Bounds.Height).ToArray();
                Check(tileHeights.Length > 0 && tileHeights.Min() >= 88 && tileHeights.Max()-tileHeights.Min() < 1,
                    $"Empty and occupied clip tiles share a fixed height · {w} · {offset}");
                foreach (var row in _rowViews.Values)
                {
                    var slider = row.Container.GetVisualDescendants().OfType<Slider>().Single();
                    var right = slider.TranslatePoint(new Point(slider.Bounds.Width,0),this)!.Value.X;
                    Check(right+8 <= barLeft && bar.Bounds.Width == 16 && !scroll.AllowAutoHide,
                        $"Matrix fader cannot intersect scrollbar · {w} · {offset} · {row.Container.GetHashCode()}");
                    var tiles = row.Container.GetVisualDescendants().OfType<ClipTile>().Where(tile => tile.IsVisible).ToArray();
                    for (var i=0;i<tiles.Length;i++)
                        Check(Math.Abs(tiles[i].TranslatePoint(default,this)!.Value.X-_slotHeaders[i].TranslatePoint(default,this)!.Value.X)<1 &&
                            Math.Abs(tiles[i].Bounds.Width-_slotHeaders[i].Bounds.Width)<1,$"Column header matches tile · {w} · {i}");
                }
            }
            scroll.Offset = default; await Capture(this,$"matrix-scroll-{w}.png");
            _boothButton.IsChecked = true;
            await Capture(this, $"matrix-booth-{w}.png");
            Check(_preview.Bounds.Height > 0 && _programDimmer.Bounds == _preview.Bounds,
                $"Booth dimmer covers the Program preview · {w}");
            _boothButton.IsChecked = false;
        }
        var previousPreviewHeight = _preview.Bounds.Height;
        foreach (var formerBreakpoint in new[] { 800, 880 })
        {
            Height = formerBreakpoint - 1; await Task.Delay(80);
            var beforeResize = _preview.Bounds.Height;
            Height = formerBreakpoint + 1; await Task.Delay(80);
            var afterResize = _preview.Bounds.Height;
            Check(beforeResize > previousPreviewHeight + 10 && afterResize >= beforeResize && afterResize - beforeResize <= 2,
                $"Program preview scales with the window near {formerBreakpoint} DIP");
            previousPreviewHeight = afterResize;
        }
        Width = 2200; Height = 1000; await Capture(this,"matrix-uniform-2200.png");
        await VerifyProgramPreviewCap(checks);
        var wideTiles = _rowViews.Values.SelectMany(row => row.Container.GetVisualDescendants().OfType<ClipTile>())
            .Where(tile => tile.IsVisible).ToArray();
        Check(wideTiles.Length > 0 && wideTiles.Max(t => t.Bounds.Height)-wideTiles.Min(t => t.Bounds.Height) < 1,
            "Wide matrix keeps empty slots and large posters the same height");
        var blackoutBefore = _engine.Project.Blackout;
        _boothButton.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyUpEvent, Key = Key.F12 });
        Check(_engine.Project.Blackout != blackoutBefore &&
            _programHeading.Text == (_engine.Project.Blackout ? "Program · Blackout" : "Program"),
            "F12 toggles Blackout from a main-window control and updates Program status");
        _boothButton.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyUpEvent, Key = Key.F12 });
        Check(_engine.Project.Blackout == blackoutBefore, "F12 restores the previous Blackout state on the next release");
        await VerifyHorizontalMatrixScroll(directory, Check, Capture);
        await VerifyExtendedMatrixGroups(directory, Check, Capture);
        await VerifyDirectMatrixGroups(directory, Check, Capture);
        await VerifyMatrixClipFinder(directory, Check, Capture);
        Width = width; Height = height; WindowState = state;
        _dirty = true; var before = _engine.Project; var revision = _revision;
        var pending = ConfirmDiscard(); await Task.Delay(80);
        var dialog = OwnedWindows.OfType<UnsavedChangesWindow>().Single();
        var buttons = dialog.GetVisualDescendants().OfType<Button>().Where(b => b.Content is string text && new[] { "Save","Discard","Cancel" }.Contains(text)).ToArray();
        Check(buttons.Length == 3 && buttons.All(b => b.Bounds.Height >= 44),"Unsaved dialog has three touch-sized actions");
        var bottoms = buttons.Select(b => b.TranslatePoint(new Point(0,b.Bounds.Height),dialog)!.Value.Y).ToArray();
        Check(bottoms.Max()-bottoms.Min()<1 && dialog.Bounds.Height-bottoms.Max() is >= 23 and <= 25,
            "Unsaved dialog aligns actions with compact bottom padding");
        Check(buttons.Single(b => b.Content as string == "Save").IsDefault && buttons.Single(b => b.Content as string == "Cancel").IsCancel,
            "Unsaved dialog supplies Save default and Escape cancel");
        await Capture(dialog,"unsaved-changes.png"); dialog.Close();
        Check(!await pending && ReferenceEquals(before,_engine.Project) && _dirty && _revision == revision,
            "Closing save prompt keeps current unsaved session and playback");
    }

    private async Task VerifyProgramPreviewCap(Dictionary<string,object> checks)
    {
        var (width,height) = (Width,Height);
        var programCard = _preview.GetVisualAncestors().OfType<Border>().First();
        var programGrid = (Grid)programCard.Parent!;
        var configuredCap = programGrid.RowDefinitions[Grid.GetRow(programCard)].MaxHeight;
        var pixel = 1 / RenderScaling;
        const int plateauStart = 1080, plateauEnd = 1160;
        try
        {
            Width = 2200;
            Height = plateauStart;
            await Task.Delay(80);
            var firstHeight = ClientSize.Height;
            var previewAtLimit = _preview.Bounds.Height;
            var initialCardHeight = programCard.Bounds.Height;
            Height = plateauEnd;
            await Task.Delay(80);
            var previewAfterResize = _preview.Bounds.Height;
            var cardHeight = programCard.Bounds.Height;
            var reachedPlateau = firstHeight >= plateauStart - pixel && ClientSize.Height >= plateauEnd - pixel;
            if (configuredCap != ProgramCardHeight || cardHeight > configuredCap + pixel || !FitsIn(_preview,programCard) ||
                reachedPlateau && (Math.Abs(cardHeight - configuredCap) > pixel + .01 || previewAtLimit < 145 ||
                    Math.Abs(previewAfterResize - previewAtLimit) > pixel + .01))
                throw new IOException($"Large windows must keep Program capped. Client {firstHeight:F2} → {ClientSize.Height:F2}, " +
                    $"card {initialCardHeight:F2} → {cardHeight:F2}, " +
                    $"preview {previewAtLimit:F2} → {previewAfterResize:F2}, DPI {RenderScaling:P0}.");
            checks["Large windows keep the Program preview capped"] = true;
            checks["Program cap resize measurements"] = new { FirstClientHeight = firstHeight, FinalClientHeight = ClientSize.Height,
                CardHeight = cardHeight, PlateauMeasured = reachedPlateau };
        }
        finally
        {
            Width = width;
            Height = height;
            await Task.Delay(80);
        }
    }

    private async Task VerifyHorizontalMatrixScroll(string directory, Action<bool,string> check, Func<Window,string,Task> capture)
    {
        var original = _engine.Project;
        var originalSelection = (Layer: _selectedLayer, Slot: _selectedSlot);
        var originalOffset = _matrixHorizontalScroll.Value;
        var originalDirty = _dirty;
        var fixture = new MixerEngine();
        var layer = fixture.Project.Layers[0];
        var poster = MediaImport.FromFile(Path.Combine(directory,"demo-image.png"));
        var lastClip = new ClipDefinition { Name = "Slot 64 fixture", Source = "Rings", Kind = SourceKind.Generator };
        fixture.SetClip(layer.Id, 0, poster);
        check(fixture.InsertClips(layer.Id, 63, [lastClip]).Success, "Horizontal layout fixture reaches slot 64");
        var midiBank = new MidiMessage("Matrix scroll fixture", MidiMessageKind.Note, 0, 64, 127);
        check(fixture.Bind(midiBank, new(ControlAction.NextBank)), "Horizontal layout fixture binds the next MIDI bank");

        try
        {
            Width = 1100; Height = 720;
            _engine.Load(fixture.Project);
            _matrixHorizontalScroll.Value = 0;
            Select(layer.Id, 0, true);
            for (var tries = 0; tries < 100 && (_media.FrameFor(layer.Id)?.Version ?? 0) == 0; tries++) await Task.Delay(25);
            var frame = _media.FrameFor(layer.Id);
            check(frame?.Version > 0, "Horizontal scrolling starts with decoded live media outside the final viewport");
            await Task.Delay(80);

            var bar = _matrixHorizontalScroll;
            check(bar.IsVisible && !bar.AllowAutoHide && bar.Maximum == 56 && bar.Value == 0 && bar.Bounds.Height > 0,
                "The persistent horizontal bar spans the viewport across all 64 allocated slots");
            var first = FindTile(layer.Id,0)!;
            var firstLeft = Left(first);
            var tileWidth = first.Bounds.Width;
            var faderLeft = Left(Fader());
            var labelLeft = Left(Label());
            var sourceVersion = layer.PlaybackRevision;
            var historyCount = _engine.UndoCount;
            var revision = _revision;
            _dirty = false;
            Refresh();
            var storedProject = ProjectStorage.Serialize(_engine.Project);

            check(new[] { _previousColumns,_nextColumns }.All(button => button.Bounds.Width >= 44 && button.Bounds.Height >= 36) &&
                !_previousColumns.IsEnabled && _nextColumns.IsEnabled,"Matrix paging buttons reserve wider tap targets and stop at the left edge");
            for (var i = 0; i < 7; i++) _nextColumns.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(bar.Value == bar.Maximum && _previousColumns.IsEnabled && !_nextColumns.IsEnabled &&
                _engine.Project.SlotBank == 0 && ReferenceEquals(_media.FrameFor(layer.Id),frame),
                "Matrix paging reaches slot 64 without switching the MIDI bank or restarting playback");
            _previousColumns.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(bar.Value == 48,"Matrix pages backward by eight columns from the right edge");

            bar.Value = .5;
            await Task.Delay(80);
            var shift = firstLeft - Left(FindTile(layer.Id,0)!);
            var visibleHeaders = _slotHeaders.Where(header => header.IsVisible).ToArray();
            check(bar.Value == .5 && shift > 1 && shift < tileWidth && visibleHeaders.Length == 9 && FindTile(layer.Id,8) is { IsVisible: true },
                "A fractional scroll moves by less than a slot and shows both clipped edge columns");
            var tiles = _rowViews[layer.Id].Container.GetVisualDescendants().OfType<ClipTile>().Where(tile => tile.IsVisible).ToArray();
            check(tiles.Length == 9 && tiles.Zip(visibleHeaders).All(parts => Math.Abs(Left(parts.First) - Left(parts.Second)) < 1 &&
                Math.Abs(parts.First.Bounds.Width - parts.Second.Bounds.Width) < 1) &&
                tiles.Max(tile => tile.Bounds.Height) - tiles.Min(tile => tile.Bounds.Height) < 1,
                "Fractional matrix headers and tiles move together and share a fixed row height");
            check(Math.Abs(Left(Fader()) - faderLeft) < 1 && Math.Abs(Left(Label()) - labelLeft) < 1,
                "Horizontal scrolling pins layer labels and opacity faders");
            await capture(this, "matrix-horizontal-fractional.png");

            bar.Value = bar.Maximum;
            await Task.Delay(80);
            var last = FindTile(layer.Id,63);
            check(last is { IsVisible: true } && FindTile(layer.Id,55) is not { IsVisible: true } &&
                _slotHeaders.Any(header => header.IsVisible && AutomationProperties.GetName(header) == "Launch column 64"),
                "Dragging to the end exposes the real slot 64 tile and column header");
            check(!_dirty && _revision == revision && _engine.UndoCount == historyCount && _engine.Project.SlotBank == 0 &&
                storedProject.SequenceEqual(ProjectStorage.Serialize(_engine.Project)) &&
                ReferenceEquals(layer.ActiveClip, poster) && layer.PlaybackRevision == sourceVersion && ReferenceEquals(_media.FrameFor(layer.Id), frame),
                "Desktop scrolling leaves the saved project, MIDI bank, history, and running source intact");
            await capture(this, "matrix-horizontal-slot-64.png");

            bar.Value = 0;
            await Task.Delay(60);
            var edge = FindTile(layer.Id,7)!;
            check(edge.Focus(NavigationMethod.Tab), "The rightmost full tile accepts focus at the start of the matrix");
            edge.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right });
            await Task.Delay(60);
            check(FindTile(layer.Id,8) is { IsFocused: true } && bar.Value > 0 && _selectedSlot == 8 &&
                _engine.Project.SlotBank == 0 && layer.PlaybackRevision == sourceVersion && _engine.QueuedLaunches.Count == 0,
                "Right arrow reveals and focuses the next absolute slot without changing the MIDI bank or launching");

            check(_engine.ApplyMappedMidi(midiBank) && _engine.Project.SlotBank == 1 && Math.Abs(bar.Value - 8) < .001 &&
                layer.PlaybackRevision == sourceVersion && ReferenceEquals(_media.FrameFor(layer.Id), frame),
                "Mapped MIDI bank navigation still jumps to its physical eight-pad span without retriggering");

            bar.Value = bar.Maximum;
            await Task.Delay(60);
            last = FindTile(layer.Id,63)!;
            last.Focus(NavigationMethod.Tab);
            last.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            last.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Enter });
            check(ReferenceEquals(layer.ActiveClip,lastClip) && layer.ActiveSlot == 63,
                "Slot 64 launches its own clip through the normal matrix controls");
            await VerifyMatrixColumnGroups(directory, layer, check, capture);
        }
        finally
        {
            _engine.Load(original);
            Select(originalSelection.Layer, originalSelection.Slot, false);
            _matrixHorizontalScroll.Value = originalOffset;
            _dirty = originalDirty;
            Refresh();
        }

        double Left(Control control) => control.TranslatePoint(default,this)!.Value.X;
        Slider Fader() => _rowViews[layer.Id].Container.GetVisualDescendants().OfType<Slider>().Single();
        Button Label() => _rowViews[layer.Id].Container.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == layer.Name);
    }
}
