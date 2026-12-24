using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyNodePatches(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Node patch: " + name);
            checks[name] = true;
        }
        static async Task Wait(Func<bool> ready, string condition)
        {
            var start = Stopwatch.StartNew();
            while (!ready() && start.Elapsed < TimeSpan.FromSeconds(16)) await Task.Delay(25);
            if (!ready()) throw new TimeoutException(condition);
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void Escape(Window window) => window.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Escape });
        static Slider NumberControl(Window window, string label) => window.GetVisualDescendants().OfType<Slider>()
            .Single(slider => AutomationProperties.GetName(slider) == label);
        static async Task<(Flyout Popup, TextBox Input)> OpenNumber(Window window, string label, bool keyboard = false)
        {
            var readout = window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == $"Edit {label} value");
            if (keyboard)
            {
                var slider = NumberControl(window, label);
                slider.Focus();
                slider.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.F2 });
            }
            else Click(readout);
            var popup = (Flyout)FlyoutBase.GetAttachedFlyout(readout)!;
            var input = ((Control)popup.Content!).GetVisualDescendants().OfType<TextBox>().Single();
            await Wait(() => popup.IsOpen && input.IsFocused && input.SelectedText == input.Text, "Numeric entry did not select the value for " + label);
            return (popup, input);
        }
        static Button NumberAction(Flyout popup, string label) => ((Control)popup.Content!).GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, label));
        static void SubmitNumber(TextBox input, string text)
        {
            input.Text = text;
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Enter });
        }
        static bool RequestCableAt(Window window, Canvas canvas, Point point)
        {
            window.UpdateLayout();
            var location = canvas.TranslatePoint(point, window)!.Value;
            if (window.InputHitTest(location) is not Control target) return false;
            using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            var release = new PointerReleasedEventArgs(target, pointer, window, location, 1,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.RightButtonReleased), KeyModifiers.None, MouseButton.Right);
            var request = new ContextRequestedEventArgs(release) { RoutedEvent = ContextRequestedEvent };
            target.RaiseEvent(request);
            return request.Handled && target == canvas;
        }
        static Border NodeHeader(Window window, string name) => window.GetVisualDescendants().OfType<Border>()
            .Single(header => AutomationProperties.GetName(header) == $"Select {name}");
        static Border? PreviewMark(Window window) => window.GetVisualDescendants().OfType<Border>()
            .Where(header => AutomationProperties.GetName(header)?.StartsWith("Select ", StringComparison.Ordinal) == true)
            .SingleOrDefault(header => header.GetVisualDescendants().OfType<PathIcon>().Any(icon => icon.IsVisible));
        static void PreviewKey(Border header)
        {
            header.Focus();
            header.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.P });
        }
        static void DragHeader(Window window, Border header, params Vector[] moves)
        {
            using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            var start = header.TranslatePoint(new Point(18, 12), window)!.Value;
            header.RaiseEvent(new PointerPressedEventArgs(header, pointer, window, start, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
            foreach (var delta in moves)
                header.RaiseEvent(new PointerEventArgs(PointerMovedEvent, header, pointer, window, start + delta, 1,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
            header.RaiseEvent(new PointerReleasedEventArgs(header, pointer, window, start + moves[^1], 2,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        }
        static void Follow(Button socket, Key direction)
        {
            socket.Focus();
            socket.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = direction, KeyModifiers = KeyModifiers.Alt });
        }
        static bool OnlyCableHighlighted(Button outlet, Button traced, Button other)
        {
            var graph = outlet.GetVisualAncestors().OfType<Canvas>().Single(c => AutomationProperties.GetName(c) == "Patch graph");
            var wires = graph.Children[0];
            var size = PixelSize.FromSize(wires.Bounds.Size, 1);
            var dpi = new Vector(96, 96);
            using var snapshot = new RenderTargetBitmap(size, dpi);
            snapshot.Render(wires);
            using var pixels = new WriteableBitmap(size, dpi, PixelFormat.Rgba8888, AlphaFormat.Premul);
            using var buffer = pixels.Lock();
            snapshot.CopyPixels(buffer);
            Point Center(Button socket) => socket.TranslatePoint(new Rect(socket.Bounds.Size).Center, wires)!.Value;
            bool GoldAtMidpoint(Button inlet)
            {
                // The two horizontal control offsets cancel at the midpoint of the cable's Bézier curve.
                var middle = (Center(outlet) + Center(inlet)) / 2;
                for (var y = Math.Max(0, (int)middle.Y - 2); y < Math.Min(size.Height, (int)middle.Y + 3); y++)
                    for (var x = Math.Max(0, (int)middle.X - 2); x < Math.Min(size.Width, (int)middle.X + 3); x++)
                    {
                        var pixel = buffer.Address + y * buffer.RowBytes + x * 4;
                        var red = Marshal.ReadByte(pixel);
                        if (red > 145 && red - Marshal.ReadByte(pixel, 2) > 40) return true;
                    }
                return false;
            }
            return GoldAtMidpoint(traced) && !GoldAtMidpoint(other);
        }
        void CaptureEditor(Window window, string name)
        {
            window.UpdateLayout();
            using var snapshot = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
            snapshot.Render(window);
            snapshot.Save(Path.Combine(directory, name), PngBitmapEncoderOptions.Default);
        }
        static Button ButtonIn(Window window, string label) =>
            window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label));
        static ComboBox ComboIn(Window window, string label) =>
            window.GetVisualDescendants().OfType<ComboBox>()
                .Single(box => (AutomationProperties.GetLabeledBy(box) as TextBlock)?.Text == label);
        static TextBox PatchName(Window window) => window.GetVisualDescendants().OfType<TextBox>()
            .Single(box => (AutomationProperties.GetLabeledBy(box) as TextBlock)?.Text == "Patch name");
        static void Choose(ComboBox box, string choice) =>
            box.SelectedItem = box.ItemsSource!.Cast<object>().Single(item => item.ToString() == choice);
        static MenuItem InletAction(Button socket, string name) =>
            socket.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, name));
        static void UseInletAction(Button socket, string name)
        {
            socket.ContextMenu!.Open(socket);
            var action = InletAction(socket, name);
            if (!action.IsEnabled) throw new IOException(name + " is disabled.");
            action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        static async Task Pick(Button anchor, string query, string choice, bool tapResult = false)
        {
            var flyout = (Flyout)anchor.Flyout!;
            flyout.ShowAt(anchor);
            await ChooseFromPicker(flyout, query, choice, tapResult);
        }
        static async Task PickAtInlet(Button socket, string action, string query, string choice)
        {
            var menu = socket.ContextMenu!;
            menu.Open(socket);
            var item = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, action));
            if (!item.IsEnabled) throw new IOException(action + " is disabled.");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var flyout = (Flyout)FlyoutBase.GetAttachedFlyout(socket)!;
            await Wait(() => flyout.IsOpen && !menu.IsOpen, "The cable menu did not open its picker.");
            await ChooseFromPicker(flyout, query, choice);
        }
        static async Task ChooseFromPicker(Flyout flyout, string query, string choice, bool tapResult = false)
        {
            var form = (Control)flyout.Content!;
            await Wait(() => flyout.IsOpen && form.GetVisualDescendants().OfType<TextBox>().Any(), "Search did not open.");
            var search = form.GetVisualDescendants().OfType<TextBox>().Single();
            var list = form.GetVisualDescendants().OfType<ListBox>().Single();
            search.Text = query;
            await Wait(() => list.SelectedItem?.ToString() == choice, "Search did not find " + choice);
            if (!flyout.IsOpen) throw new IOException("Search closed before choosing " + choice);
            if (tapResult)
            {
                await Wait(() => list.ContainerFromIndex(list.SelectedIndex) is ListBoxItem, "Search row did not appear.");
                var row = (ListBoxItem)list.ContainerFromIndex(list.SelectedIndex)!;
                var label = row.GetVisualDescendants().OfType<TextBlock>().First();
                using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
                var root = TopLevel.GetTopLevel(form) ?? throw new IOException("Search popup lost its window.");
                var tap = new PointerReleasedEventArgs(label, pointer, root, default, 0,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left);
                label.RaiseEvent(new TappedEventArgs(InputElement.TappedEvent, tap));
            }
            else search.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Enter });
            await Wait(() => !flyout.IsOpen, "Choosing the search result did not close the picker.");
        }

        var executable = _media.FfmpegPath ?? throw new IOException("The patch smoke test requires FFmpeg.");
        async Task<ClipDefinition> Fixture(string color)
        {
            var path = Path.Combine(directory, $"{color}.mkv");
            await ExternalProcess.RunAsync(executable,
                ["-v", "error", "-f", "lavfi", "-i", $"color=c={color}:s=160x90:r=30:d=1", "-an", "-c:v", "ffv1", "-y", path],
                directory, TimeSpan.FromSeconds(15));
            return new() { Kind = SourceKind.Video, Source = path, Name = color };
        }
        var clips = await Task.WhenAll(Fixture("red"), Fixture("blue"));
        var fixture = new MixerEngine();
        var offline = Path.Combine(directory, $"offline-{Guid.NewGuid():N}.mkv");
        fixture.AddResources([.. clips, new() { Name = "offline", Kind = SourceKind.Video, Source = offline }]);
        var backdrop = fixture.Project.Layers[0];
        var layer = fixture.Project.Layers[1];
        var blue = fixture.Project.Resources.Single(resource => resource.Name == "blue");
        fixture.PlaceResources([blue.Id], backdrop.Id, 0);
        var profile = new OutputProfile { Width = 480, Height = 270 };
        fixture.ApplyOutputs(fixture.Project, fixture.Project.Outputs,
            new() { Enabled = true, CanvasWidth = 640, CanvasHeight = 360, Profiles = [profile] });
        _engine.Load(fixture.Project);
        Select(layer.Id, 0, true);

        var untouched = OpenPatchEditor(layer.Id, 0);
        await Wait(() => OwnedWindows.OfType<PatchEditorWindow>().Any(w => w.Bounds.Width > 0), "Initial draft did not open.");
        var initial = OwnedWindows.OfType<PatchEditorWindow>().Single();
        var initialHistory = _engine.UndoCount;
        var shortcutBox = ComboIn(initial, "Launch shortcut");
        for (var index = 0; index <= MixerEngine.HistoryLimit; index++)
            shortcutBox.SelectedIndex = index % 2 + 1;
        shortcutBox.SelectedIndex = 0;
        Click(ButtonIn(initial, "Fit graph"));
        Escape(initial);
        Check(!initial.IsVisible && layer.Clips[0] is null && _engine.UndoCount == initialHistory,
            "Restoring the opening draft after history eviction closes directly and leaves the slot empty");
        await untouched;

        var edit = OpenPatchEditor(layer.Id, 0);
        await Wait(() => OwnedWindows.OfType<PatchEditorWindow>().Any(window => window.Bounds.Width > 0), "Patch editor did not open.");
        var editor = OwnedWindows.OfType<PatchEditorWindow>().Single();
        Check(!ButtonIn(editor, "Undo").IsEnabled && !ButtonIn(editor, "Redo").IsEnabled,
            "Each draft opens with its own empty history");
        var privateSurface = editor.GetVisualDescendants().OfType<MixerSurface>().Single();
        static async Task<bool> IsIdle(MixerSurface surface)
        {
            await surface.ProbeAsync();
            await Task.Delay(100);
            var frames = surface.TotalFrames;
            await Task.Delay(220);
            return frames == surface.TotalFrames;
        }
        Check(await IsIdle(privateSurface), "The idle editor preview schedules no continuous GPU frames");
        await Pick(editor.GetVisualDescendants().OfType<Button>().Single(button =>
            (AutomationProperties.GetLabeledBy(button) as TextBlock)?.Text == "Media source"), "red video", "red  ·  Video");
        await Pick(ButtonIn(editor, "+ Input"), "video BLue", "blue  ·  Video", tapResult: true);
        var effectAnchor = ButtonIn(editor, "+ Effect");
        var effectPicker = (Flyout)effectAnchor.Flyout!;
        effectPicker.ShowAt(effectAnchor);
        var form = (Control)effectPicker.Content!;
        var query = form.GetVisualDescendants().OfType<TextBox>().Single();
        var results = form.GetVisualDescendants().OfType<ListBox>().Single();
        query.Text = "unknown-effect-fixture";
        await Wait(() => results.ItemCount == 0, "Empty search did not clear the result list.");
        query.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Enter });
        query.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Escape });
        await Wait(() => !effectPicker.IsOpen, "Escape did not dismiss the picker.");
        Check(editor.IsVisible && !editor.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "EFFECT"),
            "An empty search can be cancelled without inserting a node or closing the editor");
        await Pick(ButtonIn(editor, "+ Effect"), "invert", "Invert");
        Choose(ComboIn(editor, "Launch shortcut"), "Alt+1");
        ButtonIn(editor, "Undo").Focus();
        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
        Check(ComboIn(editor, "Launch shortcut").SelectedIndex == 0, "Ctrl+Z undoes the draft shortcut");
        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift });
        Check(ComboIn(editor, "Launch shortcut").SelectedIndex == 1, "Ctrl+Shift+Z redoes the draft shortcut");
        Check(ButtonIn(editor, "Apply patch").IsEnabled, "Input and Effect actions automatically wire valid branches");
        Button Socket(string label) => editor.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == label);
        Choose(ComboIn(editor, "Image input"), "Disconnected");
        var locate = ButtonIn(editor, "Show in graph");
        Check(!ButtonIn(editor, "Apply patch").IsEnabled && locate.IsVisible &&
            Equals(Socket("Invert input 1").Content, "!") && editor.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.Text == "Invert · input 1 · Connect a source to this input."),
            "An open effect input blocks Apply and identifies the exact socket on the graph");
        Click(Socket("Mix input 1"));
        for (var zoom = 0; zoom < 3; zoom++) Click(Socket("Zoom out"));
        Check(Equals(Socket("Invert input 1").Content, "!"), "The issue marker survives switching to the overview");
        Click(locate);
        Check(Socket("Invert input 1").IsFocused && ComboIn(editor, "Image input").SelectedItem?.ToString() == "Disconnected" &&
            editor.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "100%"),
            "Show in graph returns from the overview to the open inlet and its inspector");
        CaptureEditor(editor, "node-patch-repair.png");
        Click(ButtonIn(editor, "Undo"));
        Check(ButtonIn(editor, "Apply patch").IsEnabled && !locate.IsVisible && Equals(Socket("Invert input 1").Content, "●"),
            "Undo repairs the cable and clears its diagnostic");
        Click(ButtonIn(editor, "Redo"));
        Check(!ButtonIn(editor, "Apply patch").IsEnabled && locate.IsVisible && Equals(Socket("Invert input 1").Content, "!"),
            "Redo restores the disconnected draft and its diagnostic");
        Click(Socket("blue output"));
        Click(Socket("Invert input 1"));
        Check(ButtonIn(editor, "Apply patch").IsEnabled, "Selecting an output and then an input restores a cable");
        Click(Socket("Mix input 1"));
        Click(Socket("Move input 2 earlier"));
        var firstPin = editor.GetVisualDescendants().OfType<ComboBox>().Single(box =>
            AutomationProperties.GetName(box) == "Source for mix input 1");
        Check(firstPin.SelectedItem?.ToString() == "Invert · Effect" && editor.GetVisualDescendants().OfType<Slider>()
            .Single(slider => AutomationProperties.GetName(slider) == "Level for mix input 1").Value == .5,
            "Reordering a mix input moves its source and level together");
        Click(Socket("Move input 1 later"));
        var signalPicker = Socket("Choose preview signal");
        var locatePreview = Socket("Locate preview node");
        PreviewKey(NodeHeader(editor, "blue"));
        Check(!locatePreview.IsVisible && PreviewMark(editor) is null && !ButtonIn(editor, "Stop").IsEnabled,
            "The graph preview key leaves stopped sources parked and no card marked");
        var parkedInlet = Socket("Mix input 2");
        parkedInlet.ContextMenu!.Open(parkedInlet);
        Check(!signalPicker.IsEnabled && !InletAction(parkedInlet, "Preview input signal").IsEnabled,
            "The signal picker and mix input monitor are unavailable while preview is stopped");
        parkedInlet.ContextMenu.Close();
        async Task PickSignal(Button button, string name)
        {
            Click(button);
            var picker = (Flyout)FlyoutBase.GetAttachedFlyout(button)!;
            await ChooseFromPicker(picker, name, name);
        }
        Click(ButtonIn(editor, "Preview draft"));
        await Wait(() =>
        {
            if (privateSurface.RenderError is { } error) throw new InvalidOperationException(error);
            return editor.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Playing draft");
        }, "Draft video inputs did not start.");
        var draft = await privateSurface.ProbeAsync();
        Check(PreviewMark(editor) == NodeHeader(editor, "Layer Output") && locatePreview.IsEnabled,
            "Starting preview marks the full layer output in the graph");
        checks["Draft center pixel"] = draft;
        Check(privateSurface.LastPatchCopies == 2 && privateSurface.ResidentPatchTargets == 2,
            "The two-branch preview stores each mix input once and passes the result directly to the output");
        await Task.Delay(100);
        CaptureEditor(editor, "node-patch-editor.png");
        Check(draft.Red > 245 && draft.Green is > 118 and < 137 && draft.Blue < 8,
            "The isolated preview mixes red with an inverted blue branch");
        var oldUndo = ToolTip.GetTip(ButtonIn(editor, "Undo"));
        var oldRedo = ButtonIn(editor, "Redo").IsEnabled;
        UseInletAction(Socket("Mix input 2"), "Preview input signal");
        var tappedEffect = privateSurface.PreviewSignal!;
        var isolated = await privateSurface.ProbeAsync();
        Click(locatePreview);
        Check(PreviewMark(editor) == NodeHeader(editor, "Invert") && NodeHeader(editor, "Invert").IsFocused &&
            ReferenceEquals(tappedEffect, privateSurface.PreviewSignal),
            "Locating a monitored inlet focuses its upstream effect and preserves playback");
        var returnButton = ButtonIn(editor, "Full patch");
        var playbackControls = (Control)returnButton.Parent!;
        editor.UpdateLayout();
        checks["Preview control layout"] = new { Signal = AutomationProperties.GetHelpText(signalPicker), ReturnRight = returnButton.Bounds.Right, Available = playbackControls.Bounds.Width };
        CaptureEditor(editor, "node-patch-preview-signal.png");
        Check(AutomationProperties.GetHelpText(signalPicker)?.Contains("Invert") == true && returnButton.Bounds.Width > 0 &&
            returnButton.Bounds.Right <= playbackControls.Bounds.Width + .5,
            "The signal picker identifies the monitored effect and Full patch fits beside the playback controls");
        Check(isolated.Red > 245 && isolated.Green > 245 && isolated.Blue < 8 &&
            privateSurface.LastPatchCopies == 0 && privateSurface.ResidentPatchTargets == 2,
            "A monitored mix inlet shows full-strength inverted video before its half-level mix");
        await PickSignal(signalPicker, "blue");
        var tappedSource = privateSurface.PreviewSignal!;
        var inspectedDecoder = tappedSource.Playback.Input(tappedSource.NodeId).Decoder;
        var rawBlue = await privateSurface.ProbeAsync();
        PreviewKey(NodeHeader(editor, "Layer Output"));
        Check(PreviewMark(editor) == NodeHeader(editor, "Layer Output") && (await privateSurface.ProbeAsync()).Fingerprint == draft.Fingerprint,
            "P on the output restores the full mix");
        var blueHeader = NodeHeader(editor, "blue");
        blueHeader.ContextMenu!.Open(blueHeader);
        blueHeader.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Preview node output"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(PreviewMark(editor) == blueHeader && (await privateSurface.ProbeAsync()).Fingerprint == rawBlue.Fingerprint &&
            ReferenceEquals(inspectedDecoder, privateSurface.PreviewSignal!.Playback.Input(tappedSource.NodeId).Decoder),
            "The card menu monitors its own source with the original decoder");
        checks["Preview signal pixel probes"] = new { Source = rawBlue, Effect = isolated, Output = draft };
        Check(rawBlue.Blue > 245 && rawBlue.Green < 8 && rawBlue.Red < 8 && inspectedDecoder is not null && privateSurface.LastPatchCopies == 0 &&
            ReferenceEquals(tappedEffect.Playback, tappedSource.Playback), "Selecting the upstream input shows raw blue using the same playback");
        await PickSignal(signalPicker, "Mix");
        Check((await privateSurface.ProbeAsync()).Fingerprint == draft.Fingerprint && privateSurface.LastPatchCopies == 2,
            "Monitoring the Mix draws both input branches with their authored levels");
        Click(ButtonIn(editor, "Full patch"));
        Check(privateSurface.PreviewSignal is null && (await privateSurface.ProbeAsync()).Fingerprint == draft.Fingerprint &&
            Equals(oldUndo, ToolTip.GetTip(ButtonIn(editor, "Undo"))) && ButtonIn(editor, "Redo").IsEnabled == oldRedo,
            "Full patch restores the mix immediately and signal inspection leaves draft history untouched");
        const string removeTwo = "Remove branch here (2 nodes)";
        var twoInputInlet = Socket("Mix input 2");
        Check(AutomationProperties.GetHelpText(InletAction(twoInputInlet, removeTwo))?.Contains("needs a replacement input") == true,
            "The two-input mix describes its need for a replacement before branch removal");
        UseInletAction(twoInputInlet, removeTwo);
        Check(Socket("Mix input 2").IsFocused && Equals(Socket("Mix input 2").Content, "!") &&
            !ButtonIn(editor, "Apply patch").IsEnabled && (await privateSurface.ProbeAsync()).Fingerprint == draft.Fingerprint,
            "Removing an exclusive video branch leaves the open mix inlet focused and keeps the playing preview image");
        await PickSignal(signalPicker, "blue");
        Check((await privateSurface.ProbeAsync()).Fingerprint == rawBlue.Fingerprint && privateSurface.PreviewSignal is { } restoredSource &&
            restoredSource.NodeId == tappedSource.NodeId && ReferenceEquals(restoredSource.Playback, tappedSource.Playback) &&
            ReferenceEquals(restoredSource.Playback.Input(restoredSource.NodeId).Decoder, inspectedDecoder),
            "A removed draft node can still be inspected by identity in the running snapshot with its original decoder");
        var remainingInlet = Socket("Mix input 1");
        UseInletAction(remainingInlet, "Preview input signal");
        var survivingRed = await privateSurface.ProbeAsync();
        Check(survivingRed.Red > 245 && survivingRed.Green < 8 && survivingRed.Blue < 8,
            "An unchanged mix connection can still show its running input while another draft branch is incomplete");
        Click(ButtonIn(editor, "Full patch"));
        Click(ButtonIn(editor, "Undo"));
        Check(ButtonIn(editor, "Restart preview").IsEnabled && (await privateSurface.ProbeAsync()).Fingerprint == draft.Fingerprint,
            "Undo restores the two-input video patch without restarting its preview");
        Check(layer.ActiveClip is null && layer.Clips[0] is null, "Preview leaves the live set untouched");
        Click(ButtonIn(editor, "Fit graph"));
        VerifyPatchCableGestures(editor, Check, () => CaptureEditor(editor, "node-patch-swap.png"));
        await PickAtInlet(Socket("Mix input 2"), "Swap with input…", "input 1", "Input 1 · red");
        Check(Socket("Mix input 1").IsFocused && ButtonIn(editor, "Update preview").IsEnabled &&
            (await privateSurface.ProbeAsync()).Fingerprint == draft.Fingerprint, "A mix swap holds the playing preview until Update preview");
        var rewiredInlet = Socket("Mix input 2");
        rewiredInlet.ContextMenu!.Open(rewiredInlet);
        Check(!InletAction(rewiredInlet, "Preview input signal").IsEnabled, "A rewired inlet waits for Update preview before it can monitor its new source");
        rewiredInlet.ContextMenu.Close();
        await PickSignal(signalPicker, "blue");
        Click(ButtonIn(editor, "Update preview"));
        await Wait(() => editor.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Playing draft"), "Swapped preview did not start.");
        var reorderedPixel = await privateSurface.ProbeAsync();
        Check(privateSurface.PreviewSignal is null && !ButtonIn(editor, "Full patch").IsVisible &&
            reorderedPixel.Red > 245 && reorderedPixel.Green < 8 && reorderedPixel.Blue < 8,
            "The opaque red input renders on top after exchanging both mix inputs");
        Click(ButtonIn(editor, "Undo"));
        Click(ButtonIn(editor, "Update preview"));
        await Wait(() => editor.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Playing draft"), "Restored preview did not start.");
        Check((await privateSurface.ProbeAsync()).Fingerprint == draft.Fingerprint && layer.ActiveClip is null,
            "Updating the restored stack renders the original image with live playback stopped");
        Click(Socket("red output"));
        Click(Socket("Layer Output input 1"));
        Check(Equals(Socket("Mix output").Content, "!") && !ButtonIn(editor, "Update preview").IsEnabled,
            "Bypassing a branch locates the unused mix outlet and blocks updating an incomplete draft");
        Click(locate);
        var heldPreview = await privateSurface.ProbeAsync();
        Check(Socket("Mix output").IsFocused && heldPreview.Fingerprint == draft.Fingerprint && layer.ActiveClip is null &&
            editor.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Preview uses the last started signal path."),
            "Locating a detached branch leaves the running preview and the stopped live layer intact");
        editor.Close();
        var keep = ButtonIn(editor, "Keep editing");
        Check(editor.IsVisible && keep.IsFocused && !ButtonIn(editor, "Apply patch").IsEnabled &&
            (await privateSurface.ProbeAsync()).Fingerprint == draft.Fingerprint && _engine.UndoCount == initialHistory,
            "Closing an invalid draft focuses Keep editing and preserves its running preview and the set");
        CaptureEditor(editor, "node-patch-close.png");
        editor.Close();
        Escape(editor);
        Check(editor.IsVisible && !keep.IsVisible && Socket("Mix output").IsFocused,
            "A repeated close request followed by Escape returns focus to the unresolved cable");
        Click(Socket("Mix output"));
        Click(Socket("Layer Output input 1"));
        Check(ButtonIn(editor, "Apply patch").IsEnabled && !locate.IsVisible && ButtonIn(editor, "Restart preview").IsEnabled,
            "Manually restoring the detached branch also recognizes the playing preview without a restart");
        Click(ButtonIn(editor, "Undo"));
        Click(ButtonIn(editor, "Undo"));
        Check(ButtonIn(editor, "Restart preview").IsEnabled && (await privateSurface.ProbeAsync()).Green is > 118 and < 137 &&
            layer.ActiveClip is null, "Cable edits and Undo preserve the original preview and leave live playback stopped");
        Click(Socket("Invert input 1"));
        Click(ButtonIn(editor, "Remove node"));
        Check(ButtonIn(editor, "Update preview").IsEnabled, "Removing an effect marks its running preview as out of date");
        Click(ButtonIn(editor, "Undo"));
        Check(ButtonIn(editor, "Restart preview").IsEnabled && ComboIn(editor, "Image input").SelectedItem?.ToString() == "blue · Input",
            "Undo restores the effect, its wiring and the current preview revision");
        Border EffectHeader() => editor.GetVisualDescendants().OfType<Border>()
            .Single(border => AutomationProperties.GetName(border) == "Select Invert");
        Point CardPosition()
        {
            var card = EffectHeader().FindAncestorOfType<Border>()!;
            return new Point(Canvas.GetLeft(card), Canvas.GetTop(card));
        }
        var originalPosition = CardPosition();
        DragHeader(editor, EffectHeader(), new Vector(18, 12), new Vector(36, 24));
        Check(CardPosition() != originalPosition && ButtonIn(editor, "Restart preview").IsEnabled, "Moving a node preserves the preview");
        Click(ButtonIn(editor, "Undo"));
        Check(CardPosition() == originalPosition && ButtonIn(editor, "Restart preview").IsEnabled,
            "One Undo restores the original position after several drag events");
        Click(Socket("Zoom out"));
        Click(Socket("Zoom in"));
        Click(ButtonIn(editor, "Arrange"));
        Check(ButtonIn(editor, "Restart preview").IsEnabled, "Changing the graph view keeps the current preview valid");
        await PickSignal(signalPicker, "Invert");
        Click(Socket("Stop patch preview"));
        Check(privateSurface.PreviewSignal is null && !signalPicker.IsEnabled && !ButtonIn(editor, "Full patch").IsVisible,
            "Stopping clears the preview monitor and its playback binding");
        Check(!Socket("Stop patch preview").IsEnabled && ButtonIn(editor, "Preview draft").IsEnabled,
            "The preview can be stopped while the draft remains open");
        Check(await privateSurface.ProbeBrightnessAsync() < 1, "Stopping clears the preview image");
        Check(await IsIdle(privateSurface), "Stopping also parks preview rendering");
        Click(ButtonIn(editor, "Preview draft"));
        await Wait(() => editor.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Playing draft"),
            "The stopped preview did not restart.");
        var restarted = await privateSurface.ProbeAsync();
        Check(restarted.Red > 245 && restarted.Green is > 118 and < 137, "Restart wakes the isolated preview");
        Escape(editor);
        Check(keep.IsFocused && ButtonIn(editor, "Apply patch").IsEnabled, "A valid edited draft can apply from the close prompt");
        Click(ButtonIn(editor, "Apply patch"));
        await edit;
        Check(layer.Clips[0]?.Patch?.Nodes.Count(node => node.Kind == PatchNodeKind.Input) == 2, "Apply inserts a patch into the matrix");

        var redResource = fixture.Project.Resources.Single(resource => resource.Name == "red");
        OpenLibrary();
        var library = _libraryWindow!;
        try
        {
            library.SetSearch("red");
            library.SelectResources([redResource.Id]);
            await Wait(() => library.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text?.Contains("1 node patch") == true),
                "The library did not show the patch-only use.");
            Check(!ButtonIn(library, "Remove unused").IsEnabled, "A file used only by a patch shows its use and stays protected in the library");
            library.SetSearch("offline");
            library.SelectResources([fixture.Project.Resources.Single(resource => resource.Name == "offline").Id]);
            Check(ButtonIn(library, "Remove unused").IsEnabled, "An unused library source can still be removed");
        }
        finally { library.Close(); }

        Check(TryLaunchPatchShortcut(new KeyEventArgs { Key = Key.D1, KeyModifiers = KeyModifiers.Alt }),
            "Assigned keyboard shortcut launches the patch");
        await Wait(() => _media.PatchFor(layer.Id)?.IsReady == true, "Live patch inputs never became ready.");
        var output = new MixerSurface(_engine, _media, Stopwatch.StartNew())
        {
            Width = 480, Height = 270, OutputProfileId = profile.Id
        };
        var window = new Window { Width = 500, Height = 300, Content = output };
        window.Show(this);
        try
        {
            var mixed = await output.ProbeAsync();
            checks["Mapped center pixel"] = mixed;
            Check(mixed.Red > 245 && mixed.Green is > 118 and < 137 && mixed.Blue < 8,
                "The mapped output presents the same mix");
            _engine.Execute(new(ControlAction.MasterOpacity), .5);
            var dimmed = await output.ProbeAsync();
            Check(dimmed.Red is > 118 and < 137 && dimmed.Green is > 58 and < 72, "Master level follows the node output");
            _engine.Execute(new(ControlAction.Blackout));
            Check(await output.ProbeBrightnessAsync() < 1, "Blackout is final");
            _engine.Execute(new(ControlAction.Blackout));
            _engine.Execute(new(ControlAction.MasterOpacity), 1);
            var live = layer.ActiveClip!;
            var graph = live.Patch!;
            var mix = graph.Nodes.Single(node => node.Kind == PatchNodeKind.Mix);
            var translucent = graph with { Nodes = graph.Nodes.Replace(mix, mix with { Inputs = mix.Inputs.SetItem(0, mix.Inputs[0] with { Level = .5 }) }) };
            var running = _media.PatchFor(layer.Id);
            Check(_engine.EditPatch(layer.Id, live, graph, live.Name, translucent) is null && ReferenceEquals(running, _media.PatchFor(layer.Id)),
                "Editing a running patch preserves its current playback");
            _engine.Execute(new(ControlAction.LaunchClip, backdrop.Id));
            _engine.Execute(new(ControlAction.LaunchClip, layer.Id));
            await Wait(() => _media.PatchFor(layer.Id)?.IsReady == true && _media.FrameFor(backdrop.Id) is { Version: > 0 },
                "The translucent patch and its lower layer did not become ready.");
            var layered = await output.ProbeAsync();
            checks["Translucent output center pixel"] = layered;
            Check(layered.Red is > 184 and < 200 && layered.Green is > 118 and < 137 && layered.Blue is > 56 and < 72,
                "The patch output preserves alpha over a regular video layer");
            _engine.StopAll();
            Check(_media.PatchFor(layer.Id) is null, "Stop releases the running patch");
            Check(_engine.ApplyMidi(new("Patch fixture", MidiMessageKind.Note, 0, 36, 127),
                new(ControlAction.LaunchClip, layer.Id, 0)) && layer.ActiveClip?.Kind == SourceKind.Patch,
                "A MIDI profile uses the ordinary clip launch to start the patch");
            var nameDraft = OpenPatchEditor(layer.Id, 0);
            await Wait(() => OwnedWindows.OfType<PatchEditorWindow>().Any(w => w.Bounds.Width > 0), "Name draft did not open.");
            var renaming = OwnedWindows.OfType<PatchEditorWindow>().Single();
            var originalName = live.Name;
            var nameField = PatchName(renaming);
            nameField.Text = "Temporary name";
            Escape(renaming);
            Check(ButtonIn(renaming, "Keep editing").IsFocused && live.Name == originalName,
                "A name-only draft is protected immediately on Escape");
            Click(ButtonIn(renaming, "Discard draft"));
            await nameDraft;
            var editRunning = OpenPatchEditor(layer.Id, 0);
            await Wait(() => OwnedWindows.OfType<PatchEditorWindow>().Any(w => w.Bounds.Width > 0), "Existing patch did not open.");
            var reopened = OwnedWindows.OfType<PatchEditorWindow>().Single();
            var playback = _media.PatchFor(layer.Id);
            var liveUndo = _engine.UndoCount;
            Button ExistingSocket(string label) => reopened.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == label);
            Check(PatchName(reopened).Text == originalName &&
                ButtonIn(reopened, "Close").IsVisible, "Reopening after discard restores the saved patch name");
            await VerifyNumberEditing();
            async Task VerifyNumberEditing()
            {
                Click(ExistingSocket("Mix input 2"));
                const string label = "Level for mix input 2";
                var surface = reopened.GetVisualDescendants().OfType<MixerSurface>().Single();
                Click(ButtonIn(reopened, "Preview draft"));
                bool Playing() => reopened.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Playing draft");
                await Wait(Playing, "Initial numeric edit preview did not start.");
                var before = await surface.ProbeAsync();
                var (popup, input) = await OpenNumber(reopened, label, keyboard: true);
                Check(input.SelectedText == input.Text, "F2 selects the displayed value for replacement");
                foreach (var invalid in new[] { "", "100.01", "-1", "NaN", "1,2.3" })
                {
                    SubmitNumber(input, invalid);
                    await Wait(() => !NumberAction(popup, "Set value").IsEnabled, "An invalid level was accepted.");
                    Check(popup.IsOpen && NumberControl(reopened, label).Value == .5 && !ButtonIn(reopened, "Undo").IsEnabled,
                        $"Invalid numeric input '{invalid}' keeps the original level and history");
                }
                input.Text = "37.25";
                input.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Escape });
                Check(!popup.IsOpen && !ButtonIn(reopened, "Undo").IsEnabled, "Escape discards the typed number without an edit");
                (popup, input) = await OpenNumber(reopened, label);
                SubmitNumber(input, "37,25 %");
                Check(!popup.IsOpen && NumberControl(reopened, label).Value == .3725 &&
                    (await surface.ProbeAsync()).Fingerprint == before.Fingerprint, "Decimal comma and a pasted unit set only the authored mix level");
                Click(ButtonIn(reopened, "Update preview"));
                await Wait(Playing, "The exact mix level did not start.");
                var after = await surface.ProbeAsync();
                Check(after.Green is >= 93 and <= 97 && before.Green > after.Green + 25 &&
                    ReferenceEquals(playback, _media.PatchFor(layer.Id)) && _engine.UndoCount == liveUndo,
                    "The GPU renders 37.25 percent at the selected inlet after Update while the live tile continues");
                (popup, _) = await OpenNumber(reopened, label);
                Click(NumberAction(popup, "Full level"));
                Check(NumberControl(reopened, label).Value == 1, "Full level restores unity gain");
                Click(ButtonIn(reopened, "Undo"));
                Check(NumberControl(reopened, label).Value == .3725, "One Undo returns to the exact typed mix level");
                (popup, input) = await OpenNumber(reopened, label, keyboard: true);
                SubmitNumber(input, "37.250");
                Check(!popup.IsOpen && ButtonIn(reopened, "Redo").IsEnabled, "Submitting an equivalent value preserves redo");
                Click(ButtonIn(reopened, "Undo"));
                Click(ButtonIn(reopened, "Stop"));
                Click(ExistingSocket("Invert input 1"));
                await Pick(ButtonIn(reopened, "+ Effect"), "transform", "Transform");
                var (rotationPopup, rotationInput) = await OpenNumber(reopened, "Rotation");
                SubmitNumber(rotationInput, "−22,5°");
                Check(Math.Abs(NumberControl(reopened, "Rotation").Value - .4375) < 1e-12 && !rotationPopup.IsOpen,
                    "A pasted Unicode minus, decimal comma and degree sign use the Transform parameter range");
                (rotationPopup, _) = await OpenNumber(reopened, "Rotation");
                Click(NumberAction(rotationPopup, "Default"));
                var rotation = NumberControl(reopened, "Rotation");
                Check(rotation.Value == .5 && rotation.IsFocused, "Default restores zero degrees and returns to the edited slider");
                rotation.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
                rotation = NumberControl(reopened, "Rotation");
                Check(rotation.IsFocused && rotation.Value == .4375, "Keyboard Undo returns focus to the same named effect parameter");
                rotation.Value = .123456789012345;
                (rotationPopup, rotationInput) = await OpenNumber(reopened, "Rotation", keyboard: true);
                SubmitNumber(rotationInput, rotationInput.Text!);
                Check(rotation.Value == .123456789012345, "Confirming an untouched display preserves higher-precision authored data");
                (rotationPopup, rotationInput) = await OpenNumber(reopened, "Rotation");
                var oldToggle = reopened.GetVisualDescendants().OfType<CheckBox>().Single(box => Equals(box.Content, "Enabled"));
                var oldChoice = ComboIn(reopened, "Position range");
                Click(ExistingSocket("Invert input 1"));
                var undoLabel = ToolTip.GetTip(ButtonIn(reopened, "Undo"));
                rotation.Value = .91;
                oldToggle.IsChecked = false;
                oldChoice.SelectedIndex = 1;
                SubmitNumber(rotationInput, "90");
                Check(!rotationPopup.IsOpen && Equals(undoLabel, ToolTip.GetTip(ButtonIn(reopened, "Undo"))) &&
                    reopened.GetVisualDescendants().OfType<CheckBox>().Single(box => Equals(box.Content, "Enabled")).IsChecked == true,
                    "An old slider, choice, toggle and value editor cannot write into another effect");
                for (var step = 0; step < 3; step++) Click(ButtonIn(reopened, "Undo"));
                Check(!ButtonIn(reopened, "Undo").IsEnabled && ButtonIn(reopened, "Close").IsVisible &&
                    _engine.UndoCount == liveUndo && ReferenceEquals(playback, _media.PatchFor(layer.Id)),
                    "Undo restores the original patch after numeric edits without changing live playback");
            }
            UseInletAction(ExistingSocket("Mix input 2"), "Show source · Invert");
            Check(ExistingSocket("Invert output").IsFocused && ComboIn(reopened, "Image input").SelectedItem?.ToString() == "blue · Input",
                "Showing an input's source selects the upstream effect and focuses its output");
            Follow(ExistingSocket("Invert output"), Key.Left);
            Check(ExistingSocket("blue output").IsFocused, "A second upstream jump follows the effect to its media source");
            Follow(ExistingSocket("blue output"), Key.Right);
            Follow(ExistingSocket("Invert input 1"), Key.Right);
            Check(ExistingSocket("Mix input 2").IsFocused && ButtonIn(reopened, "Close").IsVisible &&
                !ButtonIn(reopened, "Undo").IsEnabled && _engine.UndoCount == liveUndo && ReferenceEquals(playback, _media.PatchFor(layer.Id)),
                "Following two downstream cables selects the exact mix inlet without changing the saved or playing patch");
            Click(ExistingSocket("Invert input 1"));
            Choose(ComboIn(reopened, "Image input"), "Disconnected");
            Click(ExistingSocket("blue output"));
            Click(ExistingSocket("Invert input 1"));
            Check(ButtonIn(reopened, "Close").IsVisible && ButtonIn(reopened, "Undo").IsEnabled &&
                ReferenceEquals(playback, _media.PatchFor(layer.Id)) && _engine.UndoCount == liveUndo,
                "Manually restoring a cable clears the change indicator while local Undo stays available");
            Click(ExistingSocket("Invert input 1"));
            await Pick(ButtonIn(reopened, "+ Effect"), "invert", "Invert");
            Check(ComboIn(reopened, "Image input").SelectedItem?.ToString() == "Invert (1) · Effect",
                "Repeated effects have distinct labels in the wiring menu");
            Choose(ComboIn(reopened, "Image input"), "Disconnected");
            Click(ButtonIn(reopened, "Show in graph"));
            Check(ExistingSocket("Invert (2) input 1").IsFocused && Equals(ExistingSocket("Invert (1) input 1").Content, "●") &&
                ReferenceEquals(playback, _media.PatchFor(layer.Id)) && _engine.UndoCount == liveUndo,
                "The diagnostic locates the correct instance of a repeated effect while the saved patch plays");
            Click(ButtonIn(reopened, "Undo"));
            Click(ExistingSocket("Mix input 1"));
            var mixSource = reopened.GetVisualDescendants().OfType<ComboBox>().Single(box =>
                AutomationProperties.GetName(box) == "Source for mix input 2");
            Check(mixSource.SelectedItem?.ToString() == "Invert (2) · Effect" && mixSource.Items.Cast<object>().Any(item => item.ToString() == "Invert (1) · Effect"),
                "The mixer can distinguish both instances of the same effect");
            Click(ButtonIn(reopened, "Undo"));
            Click(ExistingSocket("Mix input 1"));
            Click(ButtonIn(reopened, "Add mix input"));
            Check(!ButtonIn(reopened, "Redo").IsEnabled, "A new edit discards the previous redo branch");
            Check(!ButtonIn(reopened, "Show in graph").IsVisible && Equals(ExistingSocket("Mix input 3").Content, "○"),
                "An optional open mix inlet stays available without a wiring issue");
            Slider ThirdLevel() => reopened.GetVisualDescendants().OfType<Slider>().Single(slider =>
                AutomationProperties.GetName(slider) == "Level for mix input 3");
            var level = ThirdLevel();
            using (var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true))
            {
                var location = level.TranslatePoint(new Point(level.Bounds.Width / 2, level.Bounds.Height / 2), reopened)!.Value;
                level.RaiseEvent(new PointerPressedEventArgs(level, pointer, reopened, location, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
                level.Value = .65;
                level.Value = .25;
                level.RaiseEvent(new PointerReleasedEventArgs(level, pointer, reopened, location, 1,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
            }
            Click(ButtonIn(reopened, "Undo"));
            Check(ThirdLevel().Value == .5, "A complete slider gesture takes one draft undo step");
            Click(ButtonIn(reopened, "Redo"));
            Click(ExistingSocket("Remove empty input 3"));
            Check(!reopened.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "Mix input 3"),
                "An unused mix socket can be removed");
            Click(ButtonIn(reopened, "Undo"));
            Check(ThirdLevel().Value == .25 && _engine.UndoCount == liveUndo && ReferenceEquals(playback, _media.PatchFor(layer.Id)),
                "Undo restores the socket and its level without touching session history or live playback");

            Click(ButtonIn(reopened, "Add mix input"));
            ComboBox PinSource(int slot) => reopened.GetVisualDescendants().OfType<ComboBox>().Single(box =>
                AutomationProperties.GetName(box) == $"Source for mix input {slot}");
            Slider FourthLevel() => reopened.GetVisualDescendants().OfType<Slider>().Single(slider =>
                AutomationProperties.GetName(slider) == "Level for mix input 4");
            FourthLevel().Value = .75;
            await PickAtInlet(ExistingSocket("Mix input 2"), "Swap with input…", "input 3", "Input 3 · Open");
            Check(ExistingSocket("Mix input 3").IsFocused && PinSource(2).SelectedItem?.ToString() == "Disconnected" &&
                PinSource(3).SelectedItem?.ToString() == "Invert · Effect" && ThirdLevel().Value == .5 && FourthLevel().Value == .75,
                "Exchanging a connected input and an open inlet moves the branch and its gain without touching other slots");
            Click(ButtonIn(reopened, "Undo"));
            Check(PinSource(2).SelectedItem?.ToString() == "Invert · Effect" && PinSource(3).SelectedItem?.ToString() == "Disconnected" &&
                ThirdLevel().Value == .25 && FourthLevel().Value == .75, "Undo restores the vacant slot and its own level");
            Click(ExistingSocket("Mix input 4"));
            await Pick(ButtonIn(reopened, "+ Input"), "grid built-in", "Grid  ·  Built-in");
            Click(ExistingSocket("Mix input 4"));
            Check(PinSource(3).SelectedItem?.ToString() == "Disconnected" && PinSource(4).SelectedItem?.ToString() == "Grid · Input" &&
                ThirdLevel().Value == .25 && FourthLevel().Value == .75, "The toolbar fills the explicitly selected free inlet and retains both inlet levels");
            Click(ButtonIn(reopened, "Undo"));
            await PickAtInlet(ExistingSocket("Mix input 4"), "Add source here…", "grid built-in", "Grid  ·  Built-in");
            Check(ExistingSocket("Grid output").IsFocused, "Choosing a source by keyboard leaves focus on the new node");
            Click(ExistingSocket("Mix input 4"));
            Check(PinSource(3).SelectedItem?.ToString() == "Disconnected" && PinSource(4).SelectedItem?.ToString() == "Grid · Input" &&
                ThirdLevel().Value == .25 && FourthLevel().Value == .75, "Adding a source at the fourth inlet keeps both inlet levels and leaves the earlier inlet open");
            reopened.GetVisualDescendants().OfType<Border>().Single(header => AutomationProperties.GetName(header) == "Select Grid").Focus();
            Click(ButtonIn(reopened, "Remove node"));
            Check(ExistingSocket("Mix input 4").IsFocused && PinSource(4).SelectedItem?.ToString() == "Disconnected",
                "Removing a source focuses its downstream mix inlet for replacement");
            Click(ButtonIn(reopened, "Undo"));
            Click(ExistingSocket("Mix input 4"));
            Check(PinSource(4).SelectedItem?.ToString() == "Grid · Input", "Undo restores the removed source and its original inlet");
            Click(ButtonIn(reopened, "Undo"));

            // Both uses feed the same mixer, so fan-out must count cables, including repeated uses at one node.
            Slider Wet() => reopened.GetVisualDescendants().OfType<Slider>().Single(s => AutomationProperties.GetName(s) == "Wet / dry");
            Click(ExistingSocket("Mix input 4"));
            Choose(PinSource(4), "Invert · Effect");
            Slider SecondLevel() => reopened.GetVisualDescendants().OfType<Slider>().Single(slider =>
                AutomationProperties.GetName(slider) == "Level for mix input 2");
            await PickAtInlet(ExistingSocket("Mix input 2"), "Swap with input…", "input 4", "Input 4 · Invert");
            Check(PinSource(2).SelectedItem?.ToString() == PinSource(4).SelectedItem?.ToString() && SecondLevel().Value == .75 && FourthLevel().Value == .5,
                "Two inputs from the same effect exchange their individual gains");
            Click(ButtonIn(reopened, "Undo"));
            FourthLevel().Focus();
            FourthLevel().Value = SecondLevel().Value;
            FourthLevel().Value = .11;
            FourthLevel().RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            Check(FourthLevel().IsFocused && FourthLevel().Value == .5, "Keyboard Undo keeps focus on the restored mix level");
            await PickAtInlet(ExistingSocket("Mix input 2"), "Swap with input…", "input 4", "Input 4 · Invert");
            Check(ButtonIn(reopened, "Redo").IsEnabled && ExistingSocket("Mix input 4").IsFocused, "Exchanging identical pins preserves redo and follows the selected slot");
            Click(ButtonIn(reopened, "Undo"));
            Check(FourthLevel().Value == .75, "An unchanged swap consumes no undo step");
            Click(ExistingSocket("Invert input 1"));
            Wet().Value = .6;
            Check(reopened.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text?.Contains("Shared by 2 inputs") == true),
                "The inspector identifies a shared effect even when both cables enter the same Mix");
            var editSurface = reopened.GetVisualDescendants().OfType<MixerSurface>().Single();
            Click(ButtonIn(reopened, "Preview draft"));
            await Wait(() => reopened.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Playing draft"), "Shared preview did not start.");
            var sharedPixel = await editSurface.ProbeAsync();
            UseInletAction(ExistingSocket("Mix input 4"), "Preview input signal");
            var sharedMonitor = editSurface.PreviewSignal;
            var sharedBranchPixel = await editSurface.ProbeAsync();
            UseInletAction(ExistingSocket("Mix input 2"), "Preview input signal");
            Check(sharedMonitor is not null && editSurface.PreviewSignal == sharedMonitor &&
                (await editSurface.ProbeAsync()).Fingerprint == sharedBranchPixel.Fingerprint &&
                _engine.UndoCount == liveUndo && ReferenceEquals(playback, _media.PatchFor(layer.Id)),
                "Two mix inlets sharing an effect monitor the same pre-level image while the live tile retains its playback instance");
            await VerifyEffectBypass();
            async Task VerifyEffectBypass()
            {
                bool Shows(string text) => reopened.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == text);
                CheckBox Enabled() => reopened.GetVisualDescendants().OfType<CheckBox>().Single(box => Equals(box.Content, "Enabled"));
                bool BypassMarked(Border card) => card.GetVisualDescendants().OfType<TextBlock>().Any(label =>
                    label.Text == "BYPASSED" && label.IsVisible);
                MenuItem EffectAction(Border card, string label) =>
                    card.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, label));

                var header = NodeHeader(reopened, "Invert");
                header.Focus();
                header.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.B, KeyModifiers = KeyModifiers.Control });
                Check(Enabled().IsChecked == true && ButtonIn(reopened, "Restart preview").IsEnabled, "Modified B leaves the draft alone");
                header.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.B });
                header.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.B });
                header.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyUpEvent, Key = Key.B });
                Check(BypassMarked(header) && Enabled().IsChecked == false && header.IsFocused &&
                    Shows("Preview effect on · Draft bypassed") && editSurface.PreviewSignal == sharedMonitor &&
                    (await editSurface.ProbeAsync()).Fingerprint == sharedBranchPixel.Fingerprint,
                    "Holding B bypasses the selected effect once and identifies the still-enabled monitored signal");
                CaptureEditor(reopened, "node-patch-bypass.png");
                var retiredEnable = EffectAction(header, "Enable effect");
                Click(ButtonIn(reopened, "Undo"));
                header = NodeHeader(reopened, "Invert");
                retiredEnable.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(Enabled().IsChecked == true && !BypassMarked(header) && Wet().Value == .6 &&
                    ButtonIn(reopened, "Redo").IsEnabled && Shows("Playing draft"), "A single Undo restores the effect and its wet level");
                Click(ButtonIn(reopened, "Redo"));
                retiredEnable.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(Enabled().IsChecked == false && BypassMarked(NodeHeader(reopened, "Invert")),
                    "A retired menu cannot enable the rebuilt bypassed card");
                Click(ButtonIn(reopened, "Update preview"));
                await Wait(() => Shows("Playing draft"), "Bypassed shared preview did not start.");
                var bypassedMix = await editSurface.ProbeAsync();
                UseInletAction(ExistingSocket("Mix input 4"), "Preview input signal");
                var raw = await editSurface.ProbeAsync();
                Check(raw.Blue > 245 && raw.Green < 8 && raw.Red < 8 && bypassedMix.Blue > sharedPixel.Blue + 30,
                    "Updating a shared bypass sends the original blue signal through the effect and into the mix");
                NodeHeader(reopened, "Mix").Focus();
                header = NodeHeader(reopened, "Invert");
                header.ContextMenu!.Open(header);
                EffectAction(header, "Enable effect").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(Enabled().IsChecked == true && !BypassMarked(header) && Wet().Value == .6 &&
                    Shows("Preview bypassed · Draft effect on") && (await editSurface.ProbeAsync()).Fingerprint == raw.Fingerprint,
                    "The header menu enables its own effect while the previous bypassed image stays visible");
                Enabled().Focus();
                Enabled().IsChecked = false;
                Check(BypassMarked(header) && Shows("Playing draft"), "The inspector toggle updates the card and the preview comparison");
                Enabled().RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
                Check(Enabled().IsFocused && Enabled().IsChecked == true, "Keyboard Undo keeps focus on the restored effect switch");
                // Return to the shared cable's original history entry before the next editing gesture.
                for (var edit = 0; edit < 2; edit++) Click(ButtonIn(reopened, "Undo"));
                Click(ButtonIn(reopened, "Update preview"));
                await Wait(() => Shows("Playing draft"), "Restored shared preview did not start.");
                UseInletAction(ExistingSocket("Mix input 2"), "Preview input signal");
                Check((await editSurface.ProbeAsync()).Fingerprint == sharedBranchPixel.Fingerprint &&
                    _engine.UndoCount == liveUndo && ReferenceEquals(playback, _media.PatchFor(layer.Id)),
                    "Both shared inputs return to the original effect without editing or restarting the live tile");
            }
            Click(ButtonIn(reopened, "Full patch"));
            Check((await editSurface.ProbeAsync()).Fingerprint == sharedPixel.Fingerprint,
                "Returning from a shared effect restores the full preview with both inlet gains");
            var cableCanvas = reopened.GetVisualDescendants().OfType<Canvas>().Single(c => AutomationProperties.GetName(c) == "Patch graph");
            Point PortCenter(string port)
            {
                var button = ExistingSocket(port);
                return button.TranslatePoint(new Rect(button.Bounds.Size).Center, cableCanvas)!.Value;
            }
            Click(ButtonIn(reopened, "Fit graph"));
            reopened.UpdateLayout();
            var sharedCenter = PortCenter("Invert output");
            var fourthPin = PortCenter("Mix input 4");
            var fourthMiddle = (sharedCenter + fourthPin) / 2;
            Check(!RequestCableAt(reopened, cableCanvas, fourthMiddle + new Vector(0, 60)) &&
                !RequestCableAt(reopened, cableCanvas, sharedCenter - new Vector(5, 0)),
                "Empty canvas and a socket covering a cable keep their own context behavior");
            ExistingSocket("Invert output").ContextMenu?.Close();
            var closeCables = sharedCenter + new Vector(19, 0);
            await Wait(() => reopened.InputHitTest(cableCanvas.TranslatePoint(closeCables, reopened)!.Value) == cableCanvas,
                "The visible wire did not receive canvas input after fitting the graph.");
            Check(RequestCableAt(reopened, cableCanvas, closeCables), "Right-click reaches both visible wires leaving the shared effect");
            var cablePicker = (Flyout)FlyoutBase.GetAttachedFlyout(cableCanvas)!;
            var cableForm = (Control)cablePicker.Content!;
            var cableSearch = cableForm.GetVisualDescendants().OfType<TextBox>().Single();
            await Wait(() => cableSearch.IsFocused, "Cable choice did not focus the search.");
            Check(cableForm.GetVisualDescendants().OfType<ListBox>().Single().Items.Cast<object>().Select(item => item.ToString())
                .SequenceEqual(["Input 2 · Mix", "Input 4 · Mix"]), "Nearby wires list their exact destination inlet numbers");
            var historyBeforeCable = ToolTip.GetTip(ButtonIn(reopened, "Undo"));
            cableSearch.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Escape });
            Check(!cablePicker.IsOpen && Equals(historyBeforeCable, ToolTip.GetTip(ButtonIn(reopened, "Undo"))),
                "Escape from overlapping cables leaves the draft history untouched");
            RequestCableAt(reopened, cableCanvas, closeCables);
            await ChooseFromPicker((Flyout)FlyoutBase.GetAttachedFlyout(cableCanvas)!, "input 4 invert", "Input 4 · Mix");
            var cableInlet = ExistingSocket("Mix input 4");
            Check(cableInlet.ContextMenu!.IsOpen && !ExistingSocket("Mix input 2").ContextMenu!.IsOpen &&
                OnlyCableHighlighted(ExistingSocket("Invert output"), cableInlet, ExistingSocket("Mix input 2")),
                "Selecting a wire opens only its receiving menu and highlights that branch");
            cableInlet.ContextMenu.Close();
            CaptureEditor(reopened, "node-patch-cable-branches.png");
            Check(RequestCableAt(reopened, cableCanvas, fourthMiddle) && cableInlet.ContextMenu.IsOpen,
                "An unambiguous point on the curved fourth cable opens its inlet actions immediately");
            InletAction(cableInlet, "Insert effect…").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var wireEffectPicker = (Flyout)FlyoutBase.GetAttachedFlyout(cableInlet)!;
            Check(((Control)wireEffectPicker.Content!).GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Invert → Mix · input 4"),
                "The effect search identifies the cable being edited");
            await ChooseFromPicker(wireEffectPicker, "invert", "Invert");
            Check(ComboIn(reopened, "Image input").SelectedItem?.ToString() == "Invert (1) · Effect", "The inserted effect takes its image from the chosen wire");
            Click(ExistingSocket("Mix input 4"));
            Check(PinSource(2).SelectedItem?.ToString() == "Invert (1) · Effect" && PinSource(4).SelectedItem?.ToString() == "Invert (2) · Effect" &&
                SecondLevel().Value == .5 && FourthLevel().Value == .75 && (await editSurface.ProbeAsync()).Fingerprint == sharedPixel.Fingerprint,
                "Inserting directly on the fourth wire preserves the other branch, both gains and the running preview");
            Click(ButtonIn(reopened, "Update preview"));
            await Wait(() => reopened.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Playing draft"), "Cable edit preview did not start.");
            Check((await editSurface.ProbeAsync()).Blue > sharedPixel.Blue + 20, "Updating preview renders the extra inversion on the chosen cable");
            Click(ButtonIn(reopened, "Undo"));
            Check(PinSource(2).SelectedItem?.ToString() == "Invert · Effect" && PinSource(4).SelectedItem?.ToString() == "Invert · Effect" &&
                _engine.UndoCount == liveUndo && ReferenceEquals(playback, _media.PatchFor(layer.Id)), "One Undo restores both cables while the live tile keeps playing");
            Click(ButtonIn(reopened, "Update preview"));
            await Wait(() => reopened.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Playing draft"), "Restored cable preview did not start.");
            var freeInlet = ExistingSocket("Mix input 3");
            freeInlet.Focus();
            freeInlet.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Insert });
            var sourcePicker = (Flyout)FlyoutBase.GetAttachedFlyout(freeInlet)!;
            await ChooseFromPicker(sourcePicker, "grid built-in", "Grid  ·  Built-in");
            Check(ExistingSocket("Grid output").IsFocused, "Insert on an open inlet adds a source and focuses its output");
            Click(ButtonIn(reopened, "Undo"));
            var wiredInlet = ExistingSocket("Mix input 4");
            wiredInlet.Focus();
            wiredInlet.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Insert });
            wireEffectPicker = (Flyout)FlyoutBase.GetAttachedFlyout(wiredInlet)!;
            var effectSearch = ((Control)wireEffectPicker.Content!).GetVisualDescendants().OfType<TextBox>().Single();
            await Wait(() => effectSearch.IsFocused, "Insert on a connected inlet did not open effect search.");
            effectSearch.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Escape });
            Check(!wireEffectPicker.IsOpen && (await editSurface.ProbeAsync()).Fingerprint == sharedPixel.Fingerprint && ButtonIn(reopened, "Redo").IsEnabled,
                "Cancelling keyboard effect insertion preserves the restored preview and redo");
            DragHeader(reopened, NodeHeader(reopened, "Invert"), new Vector(460, 145));
            reopened.UpdateLayout();
            var reversedStart = PortCenter("Invert output");
            var reversedMiddle = (reversedStart + PortCenter("Mix input 4")) / 2;
            await Wait(() => reopened.InputHitTest(cableCanvas.TranslatePoint(reversedMiddle, reopened)!.Value) == cableCanvas,
                "The reversed wire midpoint was not visible.");
            Check(reversedStart.X > PortCenter("Mix input 4").X && RequestCableAt(reopened, cableCanvas, reversedMiddle) &&
                ExistingSocket("Mix input 4").ContextMenu!.IsOpen, "Moving the effect past the Mix makes its right-to-left cable selectable at its new position");
            ExistingSocket("Mix input 4").ContextMenu!.Close();
            Check(!RequestCableAt(reopened, cableCanvas, fourthMiddle), "A moved cable leaves no hit target at its former position");
            Click(ButtonIn(reopened, "Undo"));
            Click(ButtonIn(reopened, "−"));
            reopened.UpdateLayout();
            var restoredMiddle = (PortCenter("Invert output") + PortCenter("Mix input 4")) / 2;
            Check(RequestCableAt(reopened, cableCanvas, restoredMiddle) && ExistingSocket("Mix input 4").ContextMenu!.IsOpen,
                "Undo and a zoom change restore the hit target on the visible curve");
            ExistingSocket("Mix input 4").ContextMenu!.Close();
            Click(ButtonIn(reopened, "Fit graph"));
            var sharedOutput = ExistingSocket("Invert output");
            Follow(sharedOutput, Key.Right);
            var branchPicker = (Flyout)FlyoutBase.GetAttachedFlyout(sharedOutput)!;
            var branchForm = (Control)branchPicker.Content!;
            var branchSearch = branchForm.GetVisualDescendants().OfType<TextBox>().Single();
            var matches = branchForm.GetVisualDescendants().OfType<ListBox>().Single();
            Check(matches.Items.Cast<object>().Select(item => item.ToString()).SequenceEqual(["Mix · input 2", "Mix · input 4"]),
                "The destinations of a shared output list each receiving inlet in socket order");
            branchSearch.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Escape });
            await Wait(() => !branchPicker.IsOpen, "Escape did not close the destination search.");
            Check(reopened.IsVisible && sharedOutput.IsFocused, "Cancelling destination search returns to its output socket");
            await PickAtInlet(sharedOutput, "Show destinations (2)…", "input 4", "Mix · input 4");
            Check(ExistingSocket("Mix input 4").IsFocused && FourthLevel().Value == .75 &&
                (await editSurface.ProbeAsync()).Fingerprint == sharedPixel.Fingerprint && ButtonIn(reopened, "Restart preview").IsEnabled,
                "Searching for the fourth inlet reveals its inspector and preserves the running preview");
            var secondInlet = ExistingSocket("Mix input 2");
            var fourthInlet = ExistingSocket("Mix input 4");
            bool HasTrace(int slot) => reopened.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == $"Invert → Mix · input {slot}");
            Follow(fourthInlet, Key.Left);
            Check(sharedOutput.IsFocused && HasTrace(4) && OnlyCableHighlighted(sharedOutput, fourthInlet, secondInlet) &&
                sharedOutput.BorderThickness == fourthInlet.BorderThickness && fourthInlet.BorderThickness.Left > 0 && secondInlet.BorderThickness.Left == 0,
                "Following the fourth mix inlet upstream highlights only its cable at the shared output");
            CaptureEditor(reopened, "node-patch-traced-cable.png");
            Follow(sharedOutput, Key.Right);
            var returnPicker = (Flyout)FlyoutBase.GetAttachedFlyout(sharedOutput)!;
            var returnList = ((Control)returnPicker.Content!).GetVisualDescendants().OfType<ListBox>().Single();
            Check(returnList.SelectedItem?.ToString() == "Mix · input 4",
                "The return picker preselects the exact cable even when two lead to the same mix");
            await ChooseFromPicker(returnPicker, "", "Mix · input 4");
            Check(fourthInlet.IsFocused && HasTrace(4), "Enter returns to the traced inlet without another search");
            Follow(secondInlet, Key.Left);
            Check(HasTrace(2) && OnlyCableHighlighted(sharedOutput, secondInlet, fourthInlet),
                "Tracing the other use moves the highlight and the connection label together");
            Follow(ExistingSocket("Mix input 4"), Key.Right);
            Follow(ExistingSocket("Layer Output input 1"), Key.Left);
            var mixOutput = ExistingSocket("Mix output");
            Follow(mixOutput, Key.Left);
            var sources = (Flyout)FlyoutBase.GetAttachedFlyout(mixOutput)!;
            Check(((Control)sources.Content!).GetVisualDescendants().OfType<ListBox>().Single().Items.Cast<object>()
                .Select(item => item.ToString()).SequenceEqual(["Input 1 · red", "Input 2 · Invert", "Input 4 · Invert"]),
                "Upstream traversal lists occupied mix inputs, including repeated uses, and skips open sockets");
            await ChooseFromPicker(sources, "1 red", "Input 1 · red");
            Check(ExistingSocket("red output").IsFocused, "The upstream picker follows the selected mix branch to its source");
            Follow(fourthInlet, Key.Left);
            var oldDeleteNode = ButtonIn(reopened, "Remove node");
            Click(oldDeleteNode);
            Check(ExistingSocket("Mix input 4").IsFocused && PinSource(2).SelectedItem?.ToString() == "blue · Input" &&
                PinSource(4).SelectedItem?.ToString() == "blue · Input" && FourthLevel().Value == .75 &&
                (await editSurface.ProbeAsync()).Fingerprint == sharedPixel.Fingerprint && ReferenceEquals(playback, _media.PatchFor(layer.Id)),
                "Removing a shared effect returns to the traced fourth inlet and bypasses both uses while preview and playback continue");
            Click(oldDeleteNode);
            ExistingSocket("Mix input 4").RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            Check(ExistingSocket("Invert output").IsFocused && Wet().Value == .6 && ButtonIn(reopened, "Restart preview").IsEnabled,
                "One Undo restores the shared effect, both cables and its settings after a retired remove action");
            Follow(ExistingSocket("Mix input 4"), Key.Left);
            var oldJump = InletAction(ExistingSocket("Mix input 4"), "Show source · Invert");
            UseInletAction(ExistingSocket("Mix input 4"), "Make effect independent");
            oldJump.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(!HasTrace(4) && ExistingSocket("Mix input 4").BorderThickness.Left == 0 &&
                ExistingSocket("Invert (2) output").IsFocused && Wet().Value == .6 &&
                ComboIn(reopened, "Image input").SelectedItem?.ToString() == "blue · Input",
                "An independent effect starts with the latest settings and the original upstream source");
            ExistingSocket("Invert (2) output").RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            Check(ExistingSocket("Mix input 4").IsFocused, "Keyboard Undo returns from an independent effect to its original receiving input");
            ExistingSocket("Mix input 4").RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Y, KeyModifiers = KeyModifiers.Control });
            Check(ExistingSocket("Invert (2) output").IsFocused, "Keyboard Redo returns focus to the restored independent effect");
            Wet().Value = .2;
            Click(ExistingSocket("Invert (1) input 1"));
            Check(Wet().Value == .6, "Editing the independent copy preserves the other effect's settings");
            Click(ExistingSocket("Mix input 4"));
            Check(PinSource(2).SelectedItem?.ToString() == "Invert (1) · Effect" && PinSource(4).SelectedItem?.ToString() == "Invert (2) · Effect" &&
                FourthLevel().Value == .75 && (await editSurface.ProbeAsync()).Fingerprint == sharedPixel.Fingerprint,
                "Only the chosen cable uses the copy and the running preview holds until Update preview");
            var newCopyHeader = NodeHeader(reopened, "Invert (2)");
            var previousSignal = editSurface.PreviewSignal;
            PreviewKey(newCopyHeader);
            Check(!newCopyHeader.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Preview node output")).IsEnabled && editSurface.PreviewSignal == previousSignal,
                "A new same-name draft copy cannot take over the running signal before Update preview");
            Click(ButtonIn(reopened, "Update preview"));
            await Wait(() => reopened.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Playing draft"), "The independent preview did not start.");
            var independentPixel = await editSurface.ProbeAsync();
            Check(independentPixel.Blue > sharedPixel.Blue + 20 && independentPixel.Red < sharedPixel.Red - 20,
                "A preview update renders the reduced inversion on the separate branch");
            CaptureEditor(reopened, "node-patch-independent-effect.png");
            UseInletAction(ExistingSocket("Mix input 2"), "Preview input signal");
            var firstEffectId = editSurface.PreviewSignal!.NodeId;
            var firstEffectPixel = await editSurface.ProbeAsync();
            UseInletAction(ExistingSocket("Mix input 4"), "Preview input signal");
            var secondEffectId = editSurface.PreviewSignal!.NodeId;
            var secondEffectPixel = await editSurface.ProbeAsync();
            Check(firstEffectId != secondEffectId && secondEffectPixel.Blue > firstEffectPixel.Blue + 30 &&
                secondEffectPixel.Red < firstEffectPixel.Red - 30, "Independent effects can be monitored separately before either inlet gain");
            UseInletAction(ExistingSocket("Mix input 4"), "Remove effect here");
            Check(ExistingSocket("Mix input 4").IsFocused && PinSource(2).SelectedItem?.ToString() == "Invert · Effect" &&
                PinSource(4).SelectedItem?.ToString() == "blue · Input" && FourthLevel().Value == .75 && ButtonIn(reopened, "Apply patch").IsEnabled,
                "Removing the last use of an effect reconnects its upstream source and leaves a valid graph");
            await PickSignal(ExistingSocket("Choose preview signal"), "Invert (1)");
            Click(ExistingSocket("Locate preview node"));
            Check(NodeHeader(reopened, "Invert").IsFocused && PreviewMark(reopened) == NodeHeader(reopened, "Invert") &&
                editSurface.PreviewSignal?.NodeId == firstEffectId,
                "The running effect locates its original card after its draft label loses the duplicate number");
            await PickSignal(ExistingSocket("Choose preview signal"), "Invert (2)");
            Check(editSurface.PreviewSignal?.NodeId == secondEffectId && (await editSurface.ProbeAsync()).Fingerprint == secondEffectPixel.Fingerprint,
                "The signal picker keeps both started effect identities and their labels after removing a draft copy");
            Check(!ExistingSocket("Locate preview node").IsEnabled && PreviewMark(reopened) is null,
                "Removing the monitored copy never marks or locates the remaining same-name effect");
            await Wait(() => reopened.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Previewed node was removed from the draft."),
                "The preview did not identify its removed draft card.");
            Click(ButtonIn(reopened, "Undo"));
            Check(PreviewMark(reopened) == NodeHeader(reopened, "Invert (2)") && ExistingSocket("Locate preview node").IsEnabled &&
                editSurface.PreviewSignal?.NodeId == secondEffectId, "Undo restores the monitor mark on the exact draft copy");
            Click(ButtonIn(reopened, "Full patch"));
            Check(PinSource(4).SelectedItem?.ToString() == "Invert (2) · Effect" && ButtonIn(reopened, "Restart preview").IsEnabled,
                "One draft Undo restores the removed effect with the settings used by the preview");
            Click(ButtonIn(reopened, "Undo")); // Copy's Wet / dry.
            Click(ButtonIn(reopened, "Undo")); // Make effect independent.
            Click(ExistingSocket("Mix input 4"));
            Check(PinSource(2).SelectedItem?.ToString() == "Invert · Effect" && PinSource(4).SelectedItem?.ToString() == "Invert · Effect",
                "Undoing the independent copy restores both original cables");
            UseInletAction(ExistingSocket("Mix input 4"), "Remove effect here");
            Check(PinSource(2).SelectedItem?.ToString() == "Invert · Effect" && PinSource(4).SelectedItem?.ToString() == "blue · Input" &&
                FourthLevel().Value == .75 && ReferenceEquals(playback, _media.PatchFor(layer.Id)) && _engine.UndoCount == liveUndo,
                "Removing one shared use retains the other effect cable, inlet gain, and live playback");
            Click(ButtonIn(reopened, "Stop"));
            Click(ButtonIn(reopened, "Undo")); // Remove effect here.
            Click(ButtonIn(reopened, "Undo")); // Original Wet / dry.
            Click(ButtonIn(reopened, "Undo")); // Shared cable at input 4.
            Click(ExistingSocket("Mix input 4"));
            Choose(PinSource(4), "red · Input");
            await PickAtInlet(ExistingSocket("Mix input 4"), "Insert effect…", "invert", "Invert");
            Check(ComboIn(reopened, "Image input").SelectedItem?.ToString() == "red · Input", "The inserted effect takes its input from the selected cable");
            Click(ExistingSocket("Mix input 4"));
            Check(PinSource(1).SelectedItem?.ToString() == "red · Input" && PinSource(4).SelectedItem?.ToString() == "Invert (2) · Effect" &&
                FourthLevel().Value == .75,
                "Inserting an effect affects only the chosen use of a shared source and preserves its mix level");
            Click(ButtonIn(reopened, "Undo"));
            Click(ExistingSocket("Mix input 4"));
            Check(PinSource(4).SelectedItem?.ToString() == "red · Input" && PinSource(1).SelectedItem?.ToString() == "red · Input",
                "One draft Undo restores the original fan-out");
            Click(ButtonIn(reopened, "Redo"));
            Click(ButtonIn(reopened, "Preview draft"));
            await Wait(() => reopened.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Playing draft"), "The branch preview did not start.");
            var branchPixel = await reopened.GetVisualDescendants().OfType<MixerSurface>().Single().ProbeAsync();
            checks["Single cable effect preview pixel"] = branchPixel;
            Check(branchPixel.Red is > 40 and < 56 && branchPixel.Green is > 215 and < 231 && branchPixel.Blue is > 183 and < 199 &&
                ReferenceEquals(playback, _media.PatchFor(layer.Id)) && _engine.UndoCount == liveUndo,
                "The preview renders one dry and one inverted use of red while the launched patch keeps playing");
            Click(ButtonIn(reopened, "Stop"));
            // Return to the draft with three inlets for the common Bloom insertion below.
            for (var step = 0; step < 4; step++) Click(ButtonIn(reopened, "Undo"));
            Click(ExistingSocket("Layer Output input 1"));
            await Pick(ButtonIn(reopened, "+ Effect"), "Bloom", "Bloom");
            var (_, thresholdInput) = await OpenNumber(reopened, "Threshold");
            SubmitNumber(thresholdInput, "62.75");
            var (radiusPopup, radiusInput) = await OpenNumber(reopened, "Radius");
            radiusInput.Text = "2,75 % height";
            Check(NumberControl(reopened, "Radius").Value == .4, "Typing a Bloom radius leaves its authored value unchanged until Set value");
            Click(NumberAction(radiusPopup, "Set value"));
            await Pick(ButtonIn(reopened, "+ Input"), "Grid built-in", "Grid  ·  Built-in");
            Click(ButtonIn(reopened, "Apply patch"));
            await editRunning;
            var updated = layer.Clips[0]!.Patch!;
            var updatedMix = updated.Nodes.Single(node => node.Kind == PatchNodeKind.Mix);
            var bloom = updated.Nodes.Single(node => node.Effect?.Kind == EffectKind.Bloom);
            Check(bloom.Effect!.Parameters["threshold"] == .6275 && bloom.Effect.Parameters["radius"] == .55,
                "Apply saves the typed threshold and converts percent of image height into the intended Bloom radius");
            Check(updated.Nodes.Single(node => node.Kind == PatchNodeKind.Output).Inputs[0].From == bloom.Id &&
                bloom.Inputs[0].From == updatedMix.Id && updatedMix.Inputs.Length == 3 &&
                updatedMix.Inputs[2] == new PatchPin(updated.Nodes.Single(node => node.Generator == "Grid").Id, .25) &&
                ReferenceEquals(playback, _media.PatchFor(layer.Id)) && _engine.UndoCount == liveUndo + 1,
                "A new input reuses the saved mix level and passes through the common effect while live playback continues");
            var extraEdit = OpenPatchEditor(layer.Id, 1);
            await Wait(() => OwnedWindows.OfType<PatchEditorWindow>().Any(w => w.Bounds.Width > 0), "Second patch editor did not open.");
            var large = OwnedWindows.OfType<PatchEditorWindow>().Single();
            var patchName = PatchName(large);
            patchName.Text = " ";
            await Wait(() => !ButtonIn(large, "Apply patch").IsEnabled, "An empty patch name did not block Apply.");
            Check(ButtonIn(large, "Preview draft").IsEnabled, "A missing patch name permits an isolated preview");
            patchName.Text = "Eight inputs";
            await Wait(() => ButtonIn(large, "Apply patch").IsEnabled, "A valid name did not restore Apply.");
            Choose(ComboIn(large, "Launch shortcut"), "Alt+1");
            Check(!ButtonIn(large, "Apply patch").IsEnabled && ButtonIn(large, "Preview draft").IsEnabled,
                "A shortcut collision blocks saving while keeping the preview available");
            Button SourcePicker() => large.GetVisualDescendants().OfType<Button>().Single(button =>
                (AutomationProperties.GetLabeledBy(button) as TextBlock)?.Text == "Media source");
            await Pick(SourcePicker(), "offline video", "offline  ·  Video");
            Click(ButtonIn(large, "Preview draft"));
            await Wait(() => large.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text?.Contains("Missing patch input") == true),
                "The missing file did not produce a preview error.");
            var retrySurface = large.GetVisualDescendants().OfType<MixerSurface>().Single();
            File.Copy(clips[0].Source, offline);
            Check(await IsIdle(retrySurface) && ButtonIn(large, "Retry preview").IsEnabled,
                "A failed preview stays idle after the missing file becomes available");
            Click(ButtonIn(large, "Retry preview"));
            await Wait(() => large.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Playing draft"),
                "Explicit retry after restoring a file did not start.");
            Check((await retrySurface.ProbeAsync()).Red > 245 && !ButtonIn(large, "Apply patch").IsEnabled,
                "Explicit retry plays the recovered file even while the shortcut is taken");
            Click(ButtonIn(large, "Stop"));
            await Pick(SourcePicker(), GeneratorCatalog.StarterNames[0] + " built-in", GeneratorCatalog.StarterNames[0] + "  ·  Built-in");
            Choose(ComboIn(large, "Launch shortcut"), "Unassigned");
            large.Width = large.MinWidth;
            large.Height = large.MinHeight;
            foreach (var generator in GeneratorCatalog.StarterNames.Skip(1))
                await Pick(ButtonIn(large, "+ Input"), generator + " built-in", generator + "  ·  Built-in");
            Check(!ButtonIn(large, "+ Input").IsEnabled && ButtonIn(large, "Apply patch").IsEnabled,
                "The eight-input patch exposes its capacity in the editor");
            Button MixInlet(int slot) => large.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == $"Mix input {slot}");
            MixInlet(1).ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Disconnect cable")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(!MixInlet(1).ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Add source here…")).IsEnabled &&
                MixInlet(2).ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Insert effect…")).IsEnabled,
                "The eight-source limit also applies to an open inlet while an existing cable can still take an effect");
            MixInlet(1).Focus();
            MixInlet(1).RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Insert });
            Check(FlyoutBase.GetAttachedFlyout(MixInlet(1))?.IsOpen != true, "Keyboard source insertion respects the eight-input limit");
            Click(ButtonIn(large, "Undo"));
            Click(ButtonIn(large, "Fit graph"));
            var canvas = large.GetVisualDescendants().OfType<Canvas>().Single(control => AutomationProperties.GetName(control) == "Patch graph");
            var viewport = canvas.FindAncestorOfType<ScrollViewer>()!;
            var ports = canvas.GetVisualDescendants().OfType<Button>().ToArray();
            var visible = new Rect(viewport.Bounds.Size);
            var cards = canvas.Children.OfType<Border>().ToArray();
            Check(ports.Length == 18 && cards.All(card => card.TranslatePoint(default, viewport) is { } first && visible.Contains(first) &&
                card.TranslatePoint(new Point(card.Bounds.Width, card.Bounds.Height), viewport) is { } last && visible.Contains(last)),
                "Fit graph keeps all eight branches and the output visible at compact window size");
            CaptureEditor(large, "node-patch-eight-inputs.png");
            ComboBox InputSource(int number) => large.GetVisualDescendants().OfType<ComboBox>().Single(box =>
                AutomationProperties.GetName(box) == $"Source for mix input {number}");
            Slider InputLevel(int number) => large.GetVisualDescendants().OfType<Slider>().Single(slider =>
                AutomationProperties.GetName(slider) == $"Level for mix input {number}");
            static bool InInspectorView(Control field)
            {
                var viewer = field.FindAncestorOfType<ScrollViewer>()!;
                return field.TranslatePoint(default, viewer) is { } start && start.Y >= -1 &&
                    start.Y + field.Bounds.Height <= viewer.Viewport.Height + 1;
            }
            void MoveKey(int number, Key key)
            {
                var socket = MixInlet(number);
                socket.Focus();
                socket.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = key, KeyModifiers = KeyModifiers.Alt });
            }
            Click(MixInlet(8));
            await Wait(() => InInspectorView(InputSource(8)) && InInspectorView(InputLevel(8)), "Input 8 did not scroll into the inspector.");
            var eighth = InputSource(8).SelectedItem!.ToString();
            var seventh = InputSource(7).SelectedItem!.ToString();
            var oldLevel = InputLevel(8).Value;
            var setHistory = _engine.UndoCount;
            var liveInstance = _media.PatchFor(layer.Id);
            var firstSource = InputSource(1).SelectedItem?.ToString();
            var firstSocket = MixInlet(1);
            DragPatchPort(large, MixInlet(8), firstSocket.TranslatePoint(new Rect(firstSocket.Bounds.Size).Center, large)!.Value);
            Check(MixInlet(1).IsFocused && InputSource(1).SelectedItem?.ToString() == eighth &&
                InputSource(8).SelectedItem?.ToString() == firstSource, "A pointer can exchange the first and eighth sockets at compact overview zoom");
            MixInlet(1).RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            Check(eighth != seventh && !InInspectorView(InputSource(1)), "Selecting the last socket reveals its source and level in the compact inspector");
            CaptureEditor(large, "node-patch-mix-input.png");
            Follow(MixInlet(8), Key.Left);
            var eighthOutlet = large.GetVisualDescendants().OfType<Button>().Single(b => b.IsFocused);
            Check(large.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "100%") &&
                AutomationProperties.GetName(eighthOutlet) == GeneratorCatalog.StarterNames[7] + " output",
                "Following a cable from the compact overview brings the selected source to a readable zoom");
            Click(ButtonIn(large, "Fit graph"));
            Check(MixInlet(8).BorderThickness.Left > 0 && MixInlet(7).BorderThickness.Left == 0 &&
                large.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == $"{GeneratorCatalog.StarterNames[7]} → Mix · input 8"),
                "Fitting an eight-input graph preserves the traced connection through the overview rebuild");
            Follow(MixInlet(8), Key.Left);
            eighthOutlet = large.GetVisualDescendants().OfType<Button>().Single(b => b.IsFocused);
            Click(eighthOutlet);
            Check(eighthOutlet.BorderThickness.Left == 0 && MixInlet(8).BorderThickness.Left == 0,
                "Starting a new cable clears both trace markers");
            MixInlet(8).Focus();
            Click(MixInlet(8));
            await Wait(() => InInspectorView(InputLevel(8)), "Reconnecting the same source lost the eighth inspector row.");
            Check(MixInlet(8).IsFocused && !InInspectorView(InputSource(1)) && InputLevel(8).Value == oldLevel,
                "Reconnecting a focused inlet to the same source keeps the chosen inspector row visible");
            InputLevel(8).Value = .37;
            (string?, double)[] StackValues() => Enumerable.Range(1, 8)
                .Select(number => (InputSource(number).SelectedItem?.ToString(), InputLevel(number).Value)).ToArray();
            var beforeSwap = StackValues();
            var retiredSlider = InputLevel(8);
            var retiredSource = InputSource(1);
            var retiredArrow = large.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Move input 1 later");
            await PickAtInlet(MixInlet(8), "Swap with input…", "input 1", $"Input 1 · {GeneratorCatalog.StarterNames[0]}");
            retiredSlider.Value = .91;
            Choose(retiredSource, "Disconnected");
            Click(retiredArrow);
            var afterSwap = StackValues();
            Check(MixInlet(1).IsFocused && InInspectorView(InputLevel(1)) && afterSwap[0] == beforeSwap[7] &&
                afterSwap[7] == beforeSwap[0] && afterSwap[1..7].SequenceEqual(beforeSwap[1..7]),
                "A full eight-input mix swaps only the chosen ends with their levels and ignores retired row controls");
            MixInlet(1).RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            Check(MixInlet(8).IsFocused && InInspectorView(InputSource(8)) && StackValues().SequenceEqual(beforeSwap) &&
                _engine.UndoCount == setHistory && ReferenceEquals(liveInstance, _media.PatchFor(layer.Id)),
                "A nonadjacent swap takes one draft Undo and returns focus to the original eighth input");
            MoveKey(8, Key.Up);
            Check(MixInlet(7).IsFocused && InputSource(7).SelectedItem?.ToString() == eighth &&
                InputLevel(7).Value == .37 && InputSource(8).SelectedItem?.ToString() == seventh,
                "Alt+Up moves the focused socket with its source and level");
            var menu = MixInlet(7).ContextMenu!;
            menu.Open(MixInlet(7));
            menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Move input later")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Wait(() => !menu.IsOpen && MixInlet(8).IsFocused, "Reordering from the socket menu did not return focus to input 8.");
            MoveKey(8, Key.Down);
            Check(InputSource(8).SelectedItem?.ToString() == eighth && InputLevel(8).Value == .37 &&
                !MixInlet(8).ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Move input later")).IsEnabled,
                "The cable menu follows the moved input and the last socket stops at the stack boundary");
            MixInlet(8).RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            Check(MixInlet(7).IsFocused && InputSource(7).SelectedItem?.ToString() == eighth && InputLevel(7).Value == .37,
                "A menu reorder takes one draft Undo and keyboard focus follows the restored socket");
            Click(ButtonIn(large, "Undo"));
            Click(ButtonIn(large, "Undo"));
            Check(InputSource(8).SelectedItem?.ToString() == eighth && InputLevel(8).Value == oldLevel &&
                _engine.UndoCount == setHistory && ReferenceEquals(liveInstance, _media.PatchFor(layer.Id)),
                "Undo restores the original stack and gain while the live patch keeps its playback instance");
            var shortcut = ComboIn(large, "Launch shortcut");
            for (var index = 0; index <= MixerEngine.HistoryLimit; index++)
                shortcut.SelectedIndex = index % 2 == 0 ? 2 : 0;
            patchName.Focus();
            patchName.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            Check(shortcut.SelectedIndex == 2, "Text editing keeps Ctrl+Z in the name field");
            var undo = ButtonIn(large, "Undo");
            var steps = 0;
            while (undo.IsEnabled && steps <= MixerEngine.HistoryLimit)
            {
                Click(undo);
                steps++;
            }
            Check(steps == MixerEngine.HistoryLimit && !undo.IsEnabled && shortcut.SelectedIndex == 2,
                "The draft retains only the latest 100 edits");
            Click(ButtonIn(large, "Discard draft"));
            await extraEdit;
            File.Delete(offline);
            Check(layer.Clips[1] is null, "Cancelling the eight-input draft leaves the matrix intact");
            _engine.StopAll();

            async Task<PatchPlayback> LaunchGraph(LayerState target, NodePatch patch)
            {
                var placed = _engine.InsertPatch(target.Id, 1, "Render fixture", patch);
                if (!placed.Success) throw new IOException(placed.Error);
                _engine.Execute(new(ControlAction.LaunchClip, target.Id, 1));
                await Wait(() => _media.PatchFor(target.Id)?.IsReady == true, "Render fixture did not start.");
                return _media.PatchFor(target.Id)!;
            }
            var redInput = new PatchNode(PatchNodeKind.Input, 0, 0) { ResourceId = redResource.Id };
            PatchNode InvertAfter(PatchNode parent, bool enabled = true, double wet = 1) =>
                new(PatchNodeKind.Effect, 0, 0) { Effect = new(EffectKind.Invert, 1, wet, enabled), Inputs = [new(parent.Id)] };
            var inverse = InvertAfter(redInput);
            var bypass = InvertAfter(inverse, enabled: false);
            var dry = InvertAfter(bypass, wet: 0);
            var sink = new PatchNode(PatchNodeKind.Output, 0, 0) { Inputs = [new(dry.Id)] };
            await LaunchGraph(layer, new([redInput, inverse, bypass, dry, sink]));
            var cyan = await output.ProbeAsync();
            checks["Linear patch center pixel"] = cyan;
            Check(cyan.Red < 8 && cyan.Green > 245 && cyan.Blue > 245 && output.LastEffectPasses == 1 &&
                output.LastPatchCopies == 0 && output.ResidentPatchTargets == 0,
                "Active, disabled and fully dry effects in series use one effect pass and zero patch copies or retained targets");

            var blueInput = new PatchNode(PatchNodeKind.Input, 0, 0) { ResourceId = blue.Id };
            var innerMix = new PatchNode(PatchNodeKind.Mix, 0, 0) { Inputs = [new(inverse.Id), new(blueInput.Id, .5)] };
            var laterRead = InvertAfter(redInput, enabled: false);
            var outerMix = new PatchNode(PatchNodeKind.Mix, 0, 0) { Inputs = [new(innerMix.Id), new(laterRead.Id, .5)] };
            var fanOut = new NodePatch([redInput, inverse, blueInput, innerMix, laterRead, outerMix, sink with { Inputs = [new(outerMix.Id)] }]);
            await LaunchGraph(layer, fanOut.Duplicate());
            var forked = await output.ProbeAsync();
            checks["Nested fan-out center pixel"] = forked;
            Check(forked.Red is > 118 and < 137 && forked.Green is > 57 and < 72 && forked.Blue is > 118 and < 137,
                "A later branch still reads its original image after an intervening mix");

            var repeated = Enumerable.Range(0, NodePatch.MaximumInputs)
                .Select(_ => new PatchNode(PatchNodeKind.Input, 0, 0) { ResourceId = redResource.Id }).ToArray();
            var cyanBranch = InvertAfter(repeated[0]);
            var subtract = new PatchNode(PatchNodeKind.Mix, 0, 0)
            {
                Blend = BlendMode.Subtract,
                Inputs = [new(cyanBranch.Id), new(repeated[1].Id), .. repeated.Skip(2).Select(node => new PatchPin(node.Id, 0))]
            };
            var sharedGraph = new NodePatch([.. repeated, cyanBranch, subtract, sink with { Id = Guid.NewGuid(), Inputs = [new(subtract.Id)] }]);
            var shared = await LaunchGraph(layer, sharedGraph);
            var decoder = shared.Input(repeated[0].Id).Decoder!;
            var difference = await output.ProbeAsync();
            Check(difference.Red < 8 && difference.Green > 245 && difference.Blue > 245 && _media.ActiveDecoderCount == 1 &&
                output.ResidentMediaTextures == 1 &&
                repeated.All(node => ReferenceEquals(shared.Input(node.Id).Decoder, decoder)),
                "Eight references share one decoder and one source texture while Subtract preserves independent effects and socket order");
            var secondGraph = sharedGraph.Duplicate();
            var other = await LaunchGraph(backdrop, secondGraph);
            var independent = other.Input(secondGraph.Nodes.First(node => node.Kind == PatchNodeKind.Input).Id).Decoder;
            Check(_media.ActiveDecoderCount == 2 && independent is not null && !ReferenceEquals(decoder, independent),
                "Simultaneous launches of the same file on separate layers keep independent decoders");
            var diagnostics = _media.Diagnostics();
            Check(_media.PatchDecoderCount == 2 && diagnostics.Count == 2 && diagnostics.All(d => d.Clip == "Render fixture / red" && d.Frames > 0) &&
                diagnostics.Select(d => d.Layer).Distinct().Count() == 2 && LiveDiagnostics().Contains("2 / 8 patch file decoders in use"),
                "Live diagnostics identifies both patch layers and counts each shared file decoder once");
            var replacement = Path.Combine(directory, "relinked-blue.mkv");
            File.Copy(clips[1].Source, replacement, overwrite: true);
            var relink = _engine.RelinkResources(new Dictionary<Guid, string> { [redResource.Id] = replacement });
            Check(relink.Success && relink.Patches > 0 && relink.Clips == 0 && ReferenceEquals(shared, _media.PatchFor(layer.Id)) &&
                ReferenceEquals(other, _media.PatchFor(backdrop.Id)) && (await output.ProbeAsync()).Blue > 245,
                "Relinking a patch-only file preserves both running patches");
            _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
            await Wait(() => _media.PatchFor(layer.Id) is { IsReady: true } current && !ReferenceEquals(current, shared),
                "The relaunched patch did not resolve its replacement.");
            var yellow = await output.ProbeAsync();
            Check(yellow.Red > 245 && yellow.Green > 245 && yellow.Blue < 8,
                "A fresh launch renders the relinked file through the saved effect graph");
            _engine.Execute(new(ControlAction.StopLayer, layer.Id));
            var original = await output.ProbeAsync();
            Check(_media.ActiveDecoderCount == 1 && ReferenceEquals(other, _media.PatchFor(backdrop.Id)) &&
                original.Red < 8 && original.Green > 245 && original.Blue > 245, "Stopping one patch preserves the other layer's image and decoder");
            _engine.StopAll();
            Check((await output.ProbeAsync()).Brightness < 1 && _media.ActiveDecoderCount == 0 &&
                _media.PatchDecoderCount == 0 && _media.Diagnostics().Count == 0 && output.ResidentPatchTargets == 0 && output.ResidentMediaTextures == 0,
                "Stopping both patches releases the shared-source decoders and retained GL targets");

            var missingPath = Path.Combine(directory, "missing-" + Guid.NewGuid().ToString("N") + ".mkv");
            Check(_engine.RelinkResources(new Dictionary<Guid, string> { [redResource.Id] = missingPath }).Success,
                "The saved patches reference the offline test file");
            OpenShowCheck();
            var showCheck = _showCheck!;
            try
            {
                await Wait(() => showCheck.Report is not null, "Show check did not finish.");
                var action = new ShowCheckAction(ShowCheckActionKind.RevealClip, LayerId: backdrop.Id, ClipId: backdrop.Clips[1]!.Id);
                var reveal = showCheck.ResultActionButton(action);
                Check(reveal is { IsEnabled: true } && AutomationProperties.GetName(reveal) == $"Show {backdrop.Name} / 02 · Render fixture",
                    "The missing file identifies its patch by layer, slot and name in Show check");
                Click(reveal!);
                await showCheck.RepairWork;
                Check(_selectedLayer == backdrop.Id && _selectedSlot == 1 && _media.ActiveDecoderCount == 0 && backdrop.ActiveClip is null,
                    "Opening the affected patch from Show check selects the tile and keeps playback stopped");
            }
            finally { showCheck.Close(); }

            var chain = new List<PatchNode> { new(PatchNodeKind.Input, 20, 40) { Generator = "Grid" } };
            while (chain.Count < NodePatch.MaximumNodes - 3)
                chain.Add(InvertAfter(chain[^1]) with { X = 20 + chain.Count * 200, Y = 40 });
            chain[^2] = chain[^2] with { X = chain[^1].X, Y = chain[^1].Y };
            var bloomStage = new EffectPresetStage(EffectKind.Bloom, .4, .7, false)
                { Parameters = System.Collections.Immutable.ImmutableDictionary<string, double>.Empty.Add("threshold", .35) };
            var sharedBloom = new PatchNode(PatchNodeKind.Effect, 5900, 40) { Effect = bloomStage, Inputs = [new(chain[^1].Id)] };
            var lastMix = new PatchNode(PatchNodeKind.Mix, 6200, 40) { Inputs = [new(sharedBloom.Id), new(sharedBloom.Id, .32)] };
            var full = new NodePatch([.. chain, sharedBloom, lastMix, new(PatchNodeKind.Output, 6450, 40) { Inputs = [new(lastMix.Id)] }]);
            var inserted = _engine.InsertPatch(layer.Id, 0, "Full patch", full);
            Check(inserted.Success, "The capacity fixture opens as a valid 32-node patch");
            var editFull = OpenPatchEditor(layer.Id, 0);
            await Wait(() => OwnedWindows.OfType<PatchEditorWindow>().Any(w => w.Bounds.Width > 0), "Full patch editor did not open.");
            var fullEditor = OwnedWindows.OfType<PatchEditorWindow>().Single();
            Click(ButtonIn(fullEditor, "Fit graph"));
            Check(NodeHeader(fullEditor, "Bloom").GetVisualDescendants().OfType<TextBlock>().Any(label =>
                label.IsVisible && label.Text == "BYPASSED"), "The overview identifies an existing bypassed effect when opening a patch");
            Button FullSocket(string label) => fullEditor.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == label);
            Border FullHeader(int number) => fullEditor.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetName(b) == $"Select Invert ({number})");
            var lastNumber = chain.Count - 1;
            var hidden = FullHeader(lastNumber - 1);
            var covering = FullHeader(lastNumber);
            Border Card(Border h) => h.FindAncestorOfType<Border>()!;
            var findNode = ButtonIn(fullEditor, "Find node…");
            Check(Card(hidden).Bounds == Card(covering).Bounds && Card(hidden).ZIndex < Card(covering).ZIndex,
                "Two identically named effects fully overlap at the 32-node limit");
            DragHeader(fullEditor, covering, new Vector(2, 1));
            Check(Canvas.GetLeft(Card(covering)) == chain[^1].X && Canvas.GetTop(Card(covering)) == chain[^1].Y &&
                !ButtonIn(fullEditor, "Undo").IsEnabled, "A slight pointer movement selects the card at overview zoom without moving it");
            var originalFocus = FullSocket("Bloom output");
            originalFocus.Focus();
            originalFocus.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.F, KeyModifiers = KeyModifiers.Control });
            var finder = (Flyout)FlyoutBase.GetAttachedFlyout(findNode)!;
            var search = ((Control)finder.Content!).GetVisualDescendants().OfType<TextBox>().Single();
            var foundNodes = ((Control)finder.Content!).GetVisualDescendants().OfType<ListBox>().Single();
            await Wait(() => search.IsFocused && foundNodes.ItemCount == NodePatch.MaximumNodes, "The patch finder did not focus its search field.");
            search.Text = "no matching node";
            search.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Enter });
            Check(finder.IsOpen && foundNodes.ItemCount == 0 && !ButtonIn(fullEditor, "Undo").IsEnabled,
                "Enter immediately after typing a missing node leaves the draft and selection intact");
            search.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Escape });
            await Wait(() => !finder.IsOpen && originalFocus.IsFocused, "Cancelling node search did not return to its original socket.");
            Click(findNode);
            finder = (Flyout)FlyoutBase.GetAttachedFlyout(findNode)!;
            await Wait(() => finder.IsOpen && ((Control)finder.Content!).GetVisualDescendants().OfType<TextBox>().Single().IsFocused,
                "The reopened finder did not receive focus.");
            // A pending view change can rebuild the graph after a finder has opened.
            for (var zoomStep = 0; zoomStep < 12 && ReferenceEquals(hidden, FullHeader(lastNumber - 1)); zoomStep++)
                Click(ButtonIn(fullEditor, "+"));
            Click(ButtonIn(fullEditor, "Fit graph"));
            Check(finder.IsOpen && !ReferenceEquals(hidden, FullHeader(lastNumber - 1)),
                "Node search survives a graph view rebuild while its popup is open");
            await ChooseFromPicker(finder, $"effect ({lastNumber - 2}) ({lastNumber})", $"Invert ({lastNumber - 1})");
            hidden = FullHeader(lastNumber - 1);
            Check(hidden.IsFocused && Card(hidden).ZIndex > Card(FullHeader(lastNumber)).ZIndex && !ButtonIn(fullEditor, "Undo").IsEnabled &&
                fullEditor.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "100%"),
                "Finding a hidden effect by its two neighbors raises the exact card at readable zoom without an edit");
            Click(ButtonIn(fullEditor, "Preview draft"));
            await Wait(() => fullEditor.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Playing draft"),
                "The 32-node generator preview did not start.");
            PreviewKey(hidden);
            var fullSurface = fullEditor.GetVisualDescendants().OfType<MixerSurface>().Single();
            var watched = fullSurface.PreviewSignal;
            Check(watched?.NodeId == chain[^2].Id && PreviewMark(fullEditor) == hidden, "P monitors the focused duplicate effect by its stable ID");
            var oldPreviewAction = FullHeader(lastNumber).ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Preview node output"));
            FullHeader(lastNumber).Focus();
            Click(ButtonIn(fullEditor, "Fit graph"));
            oldPreviewAction.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(PreviewMark(fullEditor) == FullHeader(lastNumber - 1) && fullSurface.PreviewSignal == watched &&
                Card(FullHeader(lastNumber)).ZIndex > Card(FullHeader(lastNumber - 1)).ZIndex,
                "Overview retains the marked hidden node and rejects a retired header action");
            Click(FullSocket("Locate preview node"));
            Check(FullHeader(lastNumber - 1).IsFocused && Card(FullHeader(lastNumber - 1)).ZIndex > Card(FullHeader(lastNumber)).ZIndex &&
                fullSurface.PreviewSignal == watched && !ButtonIn(fullEditor, "Undo").IsEnabled &&
                fullEditor.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "100%"),
                "Locating preview at the 32-node limit reveals the exact covered card at readable zoom without editing");
            Click(ButtonIn(fullEditor, "Stop"));
            var oldRemove = InletAction(FullSocket("Mix input 2"), "Remove effect here");
            Check(!InletAction(FullSocket("Mix input 2"), "Make effect independent").IsEnabled && oldRemove.IsEnabled,
                "At 32 nodes an effect can still be removed from a cable and a new copy is disabled");
            FullSocket("Mix input 2").Focus();
            FullSocket("Mix input 2").RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Insert });
            Check(FlyoutBase.GetAttachedFlyout(FullSocket("Mix input 2"))?.IsOpen != true,
                "Keyboard effect insertion respects the 32-node limit");
            UseInletAction(FullSocket("Bloom input 1"), "Remove effect here");
            oldRemove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            UseInletAction(FullSocket("Mix input 2"), "Make effect independent");
            Click(ButtonIn(fullEditor, "Apply patch"));
            await editFull;
            var saved = layer.Clips[0]!.Patch!;
            var savedMix = saved.Nodes.Single(n => n.Id == lastMix.Id);
            var newBloom = saved.Nodes.Single(n => n.Id == savedMix.Inputs[1].From);
            Check(saved.Nodes.Length == NodePatch.MaximumNodes && savedMix.Inputs[0].From == sharedBloom.Id &&
                newBloom.Id != sharedBloom.Id && newBloom.Effect is { Kind: EffectKind.Bloom, Amount: .4, Mix: .7, Enabled: false } copied &&
                copied.Parameters["threshold"] == .35 && newBloom.Inputs[0].From == chain[^2].Id && savedMix.Inputs[1].Level == .32,
                "Apply retains distinct effect IDs, named parameters, bypass and gain at capacity, and ignores a retired cable menu");

            var sharedGenerator = new PatchNode(PatchNodeKind.Input, 20, 40) { Generator = "Grid" };
            var exclusiveGenerator = new PatchNode(PatchNodeKind.Input, 20, 150) { Generator = "Rings" };
            var separateGenerator = new PatchNode(PatchNodeKind.Input, 20, 260) { Generator = "Aurora" };
            var sharedStage = InvertAfter(sharedGenerator) with { X = 240, Y = 40 };
            var exclusiveStage = InvertAfter(exclusiveGenerator) with { X = 240, Y = 150 };
            var separateStage = InvertAfter(separateGenerator) with { X = 240, Y = 260 };
            var inner = new PatchNode(PatchNodeKind.Mix, 460, 110)
                { Inputs = [new(sharedStage.Id), new(exclusiveStage.Id, .32), new(exclusiveStage.Id, .71)] };
            var outer = new PatchNode(PatchNodeKind.Mix, 680, 65)
                { Inputs = [new(sharedStage.Id, .23), new(inner.Id, .61), new(sharedGenerator.Id, .45), new(separateStage.Id, .34)] };
            var finalOutput = new PatchNode(PatchNodeKind.Output, 900, 65) { Inputs = [new(outer.Id)] };
            var pruningGraph = new NodePatch([sharedGenerator, exclusiveGenerator, separateGenerator, sharedStage, exclusiveStage, separateStage, inner, outer, finalOutput]);
            Check(_engine.InsertPatch(layer.Id, 0, "Branch editing", pruningGraph).Success, "Nested branch fixture is valid");
            var editingBranches = OpenPatchEditor(layer.Id, 0);
            await Wait(() => OwnedWindows.OfType<PatchEditorWindow>().Any(w => w.Bounds.Width > 0), "Branch editor did not open.");
            var branches = OwnedWindows.OfType<PatchEditorWindow>().Single();
            Button BranchSocket(string label) => branches.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == label);
            bool HasHeader(string label) => branches.GetVisualDescendants().OfType<Border>().Any(b => AutomationProperties.GetName(b) == $"Select {label}");
            var otherMixRow = branches.GetVisualDescendants().OfType<Border>().Single(b => b.Child is TextBlock t && t.Text == "2 · Mix (1)");
            var nearOutlet = otherMixRow.TranslatePoint(new Point(otherMixRow.Bounds.Width - 2, 1), branches)!.Value;
            DragPatchPort(branches, BranchSocket("Mix (1) input 1"), nearOutlet);
            Check(!ButtonIn(branches, "Undo").IsEnabled && !branches.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.Text?.Contains("would create a loop") == true), "An inlet dropped on another mix input does not snap to its nearby outlet");
            var sharedMenu = BranchSocket("Mix (2) input 1").ContextMenu!.Items.OfType<MenuItem>();
            Check(!sharedMenu.Any(item => item.Header?.ToString()?.StartsWith("Remove branch here") == true) &&
                sharedMenu.Any(item => Equals(item.Header, "Disconnect cable")), "A shared source offers a single cable disconnect");
            UseInletAction(BranchSocket("Mix (2) input 4"), "Disconnect cable");
            var branchSocket = BranchSocket("Mix (2) input 2");
            const string removeThree = "Remove branch here (3 nodes)";
            var oldBranchAction = InletAction(branchSocket, removeThree);
            var impact = AutomationProperties.GetHelpText(oldBranchAction)!;
            Check(impact.Contains("Rings") && impact.Contains("Invert (2)") && impact.Contains("Mix (1)") && !impact.Contains("Grid"),
                "The branch menu lists the exclusive nodes before removal");
            UseInletAction(branchSocket, removeThree);
            Check(BranchSocket("Mix input 2").IsFocused && !HasHeader("Rings") && HasHeader("Aurora") && HasHeader("Grid") &&
                !ButtonIn(branches, "Apply patch").IsEnabled, "Removing a nested branch preserves shared ancestors and an unrelated disconnected branch");
            oldBranchAction.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            BranchSocket("Mix input 2").RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            Check(BranchSocket("Mix (2) input 2").IsFocused && HasHeader("Rings") && HasHeader("Mix (1)") &&
                Equals(BranchSocket("Mix (2) input 4").Content, "○"), "One Undo restores the nested branch and its inlet while keeping the earlier disconnect");
            BranchSocket("Mix (2) input 2").RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Y, KeyModifiers = KeyModifiers.Control });
            Click(ButtonIn(branches, "Show in graph"));
            var removeUnused = ButtonIn(branches, "Remove unused branch (2 nodes)");
            CaptureEditor(branches, "node-patch-unused-branch.png");
            Click(removeUnused);
            Check(ButtonIn(branches, "Apply patch").IsEnabled && !HasHeader("Aurora") && HasHeader("Grid") &&
                branches.GetVisualDescendants().OfType<Border>().Any(b => b.IsFocused && AutomationProperties.GetName(b) == "Select Layer Output"),
                "Removing the disconnected tail keeps the independent signal path valid and focuses the output");
            Click(ButtonIn(branches, "Undo"));
            Click(removeUnused);
            Check(HasHeader("Aurora") && !ButtonIn(branches, "Apply patch").IsEnabled, "A retired branch button cannot remove the restored nodes");
            Click(ButtonIn(branches, "Redo"));
            Click(ButtonIn(branches, "Apply patch"));
            await editingBranches;
            var trimmed = layer.Clips[0]!.Patch!;
            var expectedOuter = outer with { Inputs = outer.Inputs.SetItem(1, new(null, .61)).SetItem(3, new(null, .34)) };
            Check(trimmed.HasSameContent(new([sharedGenerator, sharedStage, expectedOuter, finalOutput])),
                "Applying the trimmed patch preserves every surviving ID, cable, position, effect setting and inlet gain");
        }
        finally { window.Close(); }
    }

    private static void DragPatchPort(Window editor, Control origin, Point end, Action<Pointer>? interrupt = null)
    {
        editor.UpdateLayout();
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        var start = origin.TranslatePoint(new Rect(origin.Bounds.Size).Center, editor)!.Value;
        origin.RaiseEvent(new PointerPressedEventArgs(origin, pointer, editor, start, 0,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        if (pointer.Captured != origin) throw new IOException("The patch socket did not capture the drag.");
        origin.RaiseEvent(new PointerEventArgs(PointerMovedEvent, origin, pointer, editor, end, 1,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
        interrupt?.Invoke(pointer);
        origin.RaiseEvent(new PointerReleasedEventArgs(origin, pointer, editor, end, 2,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        if (pointer.Captured is not null) throw new IOException("The patch socket retained pointer capture after release.");
        editor.UpdateLayout();
    }

    private static void VerifyPatchCableGestures(PatchEditorWindow editor, Action<bool, string> check, Action captureSwap)
    {
        Button Socket(string label) => editor.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == label);
        Button ActionButton(string label) => editor.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label));
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Point Center(Control control)
        {
            editor.UpdateLayout();
            return control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), editor)!.Value;
        }
        bool PreviewIsCurrent() => editor.GetVisualDescendants().OfType<Button>().Any(b => Equals(b.Content, "Restart preview") && b.IsEnabled);
        void Drag(Control origin, Point end, Action<Pointer>? interrupt = null) => DragPatchPort(editor, origin, end, interrupt);

        var empty = new Point(2, 2);
        Drag(Socket("blue output"), empty);
        Click(Socket("Mix input 1"));
        check(PreviewIsCurrent(), "Dropping outside the canvas cancels the cable before the next socket click");
        var source = Socket("blue output");
        Drag(source, Center(source));
        var canvas = source.GetVisualAncestors().OfType<Canvas>().Single(c => AutomationProperties.GetName(c) == "Patch graph");
        using (var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true))
            canvas.RaiseEvent(new PointerPressedEventArgs(canvas, pointer, editor, canvas.TranslatePoint(new Point(4, 4), editor)!.Value,
                0, new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        Click(Socket("Mix input 1"));
        check(PreviewIsCurrent(), "Clicking the empty canvas also cancels a cable started with a socket click");
        var target = Center(Socket("Mix input 1"));
        Drag(Socket("blue output"), target, _ => editor.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Escape }));
        Click(Socket("Mix input 1"));
        Drag(Socket("blue output"), target, p => p.Capture(null));
        Click(Socket("Mix input 1"));
        check(PreviewIsCurrent() && editor.IsVisible, "Escape and lost pointer capture cancel a drag without applying the cable or closing the editor");
        Drag(Socket("Mix output"), Center(Socket("Invert input 1")));
        check(PreviewIsCurrent() && editor.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text?.Contains("would create a loop") == true),
            "Dropping a cable that would create a loop preserves the existing connection");

        var first = Center(Socket("Mix input 1"));
        var second = Center(Socket("Mix input 2"));
        Drag(Socket("red output"), first + (second - first) * .49);
        check(PreviewIsCurrent(), "A drop on the first input side of the midpoint preserves its existing source");
        Drag(Socket("red output"), first + (second - first) * .56, _ =>
            check(Socket("Mix input 2").BorderThickness.Top > 0 && Socket("Mix input 1").BorderThickness.Top == 0,
                "The visible target ring marks the nearest mix input before the cable is dropped"));
        string? MixInput(int slot) => editor.GetVisualDescendants().OfType<ComboBox>()
            .Single(b => AutomationProperties.GetName(b) == $"Source for mix input {slot}").SelectedItem?.ToString();
        check(MixInput(1) == "red · Input" && MixInput(2) == "red · Input", "A drop between adjacent mix sockets connects the nearer input");
        Click(ActionButton("Undo"));

        Border MixLabel(string caption) => editor.GetVisualDescendants().OfType<Border>().Single(b => b.Child is TextBlock t && t.Text == caption);
        Drag(MixLabel("2 · Invert"), Center(MixLabel("1 · red")), _ =>
        {
            check(Socket("Mix input 1").BorderThickness.Top > 0 && Socket("Mix input 2").BorderThickness.Top > 0 &&
                editor.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Release to swap inputs 2 and 1 · Esc cancels"),
                "Dragging between mix rows marks both endpoints and describes the swap before release");
            captureSwap();
            editor.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Escape });
        });
        check(PreviewIsCurrent() && Socket("Mix input 1").BorderThickness.Top == 0 && Socket("Mix input 2").BorderThickness.Top == 0,
            "Escape clears the swap highlight and leaves the playing order intact");
        Drag(MixLabel("2 · Invert"), Center(Socket("Mix input 1")));
        check(Socket("Mix input 1").IsFocused && MixInput(1) == "Invert · Effect" && MixInput(2) == "red · Input",
            "Dropping a source label on another inlet exchanges both branches");
        Socket("Mix input 1").RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
        check(Socket("Mix input 2").IsFocused && PreviewIsCurrent(), "Undo restores a dragged branch to its original socket");
        var label = MixLabel("2 · Invert");
        Drag(label, Center(label));
        check(Socket("Mix input 2").IsFocused && PreviewIsCurrent(), "Clicking the mix row label inspects its exact socket during playback");
        var labelRequest = new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent };
        label.RaiseEvent(labelRequest);
        var labelMenu = Socket("Mix input 2").ContextMenu!;
        check(labelRequest.Handled && labelMenu.IsOpen, "Right-clicking the mix row label opens the cable menu of its socket");
        labelMenu.Close();
        Drag(Socket("red output"), Center(label), _ => check(Socket("Mix input 2").BorderThickness.Top > 0,
            "Dragging over the source name highlights the corresponding socket"));
        check(MixInput(2) == "red · Input" && MixInput(1) == "red · Input", "Dropping on a mix label changes only that use of the source");
        Drag(MixLabel("2 · red"), Center(Socket("Invert output")));
        check(PreviewIsCurrent(), "Dragging from the label to the original source restores the playing signal");

        var header = editor.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetName(b) == "Select Invert");
        var overlap = Center(Socket("Mix input 1")) - Center(Socket("Invert input 1"));
        Drag(header, Center(header) + overlap);
        var red = Socket("red output");
        red.ContextMenu!.Open(red);
        red.ContextMenu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Show destination · Mix · input 1"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        check(Socket("Mix input 1").IsFocused && Socket("Mix input 1").GetVisualAncestors().OfType<Border>().Last(b => b.Parent == canvas).ZIndex >
            header.FindAncestorOfType<Border>()!.ZIndex, "A cable jump brings the receiving card above an overlapping effect");
        var mixInlet = Socket("Mix input 1");
        mixInlet.ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Disconnect cable")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Click(ActionButton("Show in graph"));
        check(Socket("Mix input 1").IsFocused && Equals(Socket("Mix input 1").Content, "!"), "An incomplete mix reveals its free inlet on an overlapping card");
        Drag(Socket("red output"), Center(Socket("Mix input 1")));
        check(ActionButton("Apply patch").IsEnabled, "The revealed mix receives the repair cable above the overlapping effect");
        Click(ActionButton("Undo"));
        Click(ActionButton("Undo"));
        Border Header(string label) => editor.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetName(b) == $"Select {label}");
        Border EffectCard() => Header("Invert").FindAncestorOfType<Border>()!;
        Border MixCard() => Header("Mix").FindAncestorOfType<Border>()!;
        void HeaderKey(Key key, KeyModifiers modifiers = KeyModifiers.None, bool release = false) =>
            Header("Invert").RaiseEvent(new KeyEventArgs { RoutedEvent = release ? KeyUpEvent : KeyDownEvent, Key = key, KeyModifiers = modifiers });
        Header("Mix").Focus();
        Header("Invert").Focus();
        check(EffectCard().ZIndex > MixCard().ZIndex, "Focusing an overlapping node header brings that card to the front");
        var oldX = Canvas.GetLeft(EffectCard());
        var oldY = Canvas.GetTop(EffectCard());
        HeaderKey(Key.Left);
        HeaderKey(Key.Left);
        HeaderKey(Key.Left, release: true);
        HeaderKey(Key.Down, KeyModifiers.Shift);
        HeaderKey(Key.Down, KeyModifiers.Shift, release: true);
        check(Canvas.GetLeft(EffectCard()) == oldX - 2 && Canvas.GetTop(EffectCard()) == oldY + 10 && PreviewIsCurrent(),
            "Arrow keys move a focused card in graph coordinates with a larger Shift step during preview");
        HeaderKey(Key.Z, KeyModifiers.Control);
        check(Header("Invert").IsFocused && Canvas.GetLeft(EffectCard()) == oldX - 2 && Canvas.GetTop(EffectCard()) == oldY,
            "Keyboard Undo returns focus to the moved header for the next adjustment");
        HeaderKey(Key.Z, KeyModifiers.Control);
        check(Canvas.GetLeft(EffectCard()) == oldX && Canvas.GetTop(EffectCard()) == oldY, "One Undo restores a repeated arrow key movement");
        Drag(Socket("red output"), Center(Socket("Mix input 1")));
        string? EffectSource() => editor.GetVisualDescendants().OfType<ComboBox>()
            .Single(b => (AutomationProperties.GetLabeledBy(b) as TextBlock)?.Text == "Image input").SelectedItem?.ToString();
        check(EffectSource() == "red · Input", "When two inlets overlap the visible card receives the cable");
        Click(ActionButton("Undo"));
        Click(ActionButton("Undo"));

        var inlet = Socket("Invert input 1");
        inlet.Focus();
        inlet.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Delete });
        check(!ActionButton("Apply patch").IsEnabled && Socket("Invert input 1").IsFocused, "Delete disconnects the focused cable and keeps keyboard focus on its inlet");
        source = Socket("blue output");
        check(Equals(source.Content, "○") && source.ContextMenu is null,
            "An unused output shows an open socket while the repair marker identifies the unconnected effect input");
        Drag(source, Center(source));
        inlet = Socket("Invert input 1");
        Drag(inlet, Center(inlet));
        check(ActionButton("Apply patch").IsEnabled, "Two pointer clicks still connect an output to an inlet");
        Click(ActionButton("Undo"));
        Drag(Socket("Invert input 1"), Center(Socket("blue output")));
        check(ActionButton("Apply patch").IsEnabled, "An empty inlet can be connected by dragging back to its source");
        Drag(Socket("Invert input 1"), Center(Socket("red output")));
        check(EffectSource() == "red · Input", "Dragging a connected inlet to another output replaces its source");
        var menu = Socket("Invert input 1").ContextMenu!;
        menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Disconnect cable")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        check(Socket("Invert input 1").ContextMenu!.Items.OfType<MenuItem>().Single().Header?.ToString() == "Add source here…",
            "The cable menu disconnects the inlet in one action and exposes the empty inlet's source picker");
        for (var step = 0; step < 4; step++) Click(ActionButton("Undo"));
        check(PreviewIsCurrent(), "Each rewire and disconnect is a single draft Undo step");
    }
}
