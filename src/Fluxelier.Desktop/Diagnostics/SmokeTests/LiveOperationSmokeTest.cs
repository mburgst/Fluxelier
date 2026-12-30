using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed class BrokenDrawing : DrawnControl
{
    internal int Attempts { get; private set; }

    protected override void Draw(Avalonia.Media.DrawingContext context)
    {
        Attempts++;
        throw new InvalidOperationException("Test drawing");
    }
}

public sealed partial class MainWindow
{
    private static void SmokeClick(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static Button SmokeButton(Visual root, string label) => root.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label));

    private static void SmokeKey(InputElement target, Key key, PhysicalKey physical = PhysicalKey.None, KeyModifiers modifiers = KeyModifiers.None, bool down = true) =>
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = down ? KeyDownEvent : KeyUpEvent, Key = key, PhysicalKey = physical, KeyModifiers = modifiers });

    private static async Task SmokeCapture(Window window, string path)
    {
        await Task.Delay(150);
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        bitmap.Render(window);
        bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }

    /// <summary>A picture in one color that no compression changes.</summary>
    private async Task<ClipDefinition> SmokeStill(string directory, string name, string color)
    {
        var path = Path.Combine(directory, "still-" + name.ToLowerInvariant() + ".png");
        var start = new ProcessStartInfo(_media.FfmpegPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-f", "lavfi", "-i", $"color={color}:s=96x54", "-frames:v", "1", "-y", path })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new IOException(await error);
        return MediaImport.FromFile(path) with { Name = name };
    }

    private async Task VerifyLiveOperation(Dictionary<string, object> checks, string directory)
    {
        // A flash of the upper layer must stay inside its own picture.
        async Task CheckTransitionsOverOtherLayers()
        {
            LayerState bottom = _engine.Project.Layers[0], top = _engine.Project.Layers[1];
            _engine.Execute(new(ControlAction.LaunchClip, bottom.Id, 0));
            var small = _engine.AddEffect(new(EffectScope.Layer, top.Id), EffectKind.Zoom)!;
            _engine.EditEffect(new(ControlAction.EffectParameter, top.Id, EffectId: small.Id), .25);
            _engine.Execute(new(ControlAction.LaunchClip, top.Id, 1));
            for (var attempt = 0; attempt < 200 && !Is(await ProbeProgramPicture(_preview, .5), 0, 255, 0); attempt++) await Task.Delay(30);
            Check(Is(await ProbeProgramPicture(_preview, .5), 0, 255, 0) && Is(await ProbeProgramPicture(_preview, .04), 255, 0, 0), "A small layer lies over the lower one");
            foreach (var style in TransitionCatalog.All.Select(entry => entry.Style).Where(TransitionCatalog.Treats))
            {
                _engine.SetLayerTransition(top.Id, 0);
                _engine.Execute(new(ControlAction.LaunchClip, top.Id, 1));
                await WaitForStill(0, 255, 0, style);
                _engine.SetLayerTransitionStyle(top.Id, style);
                _engine.SetLayerTransition(top.Id, 2);
                _engine.Execute(new(ControlAction.LaunchClip, top.Id, 2));
                var (white, seen) = (false, 0);
                for (var clock = Stopwatch.StartNew(); top.Transition is not null && clock.ElapsedMilliseconds < 6000; await Task.Delay(10))
                {
                    if (!Is(await ProbeProgramPicture(_preview, .04), 255, 0, 0)) throw new IOException($"Live operation: {style} changes the layer below it.");
                    white |= Is(await ProbeProgramPicture(_preview, .5), 255, 255, 255);
                    seen++;
                }
                await Wait(() => top.Transition is null, "end of " + style);
                await WaitForStill(0, 0, 255, style);
                Check(seen > 3 && _preview.RenderError is null && (style != TransitionStyle.Flash || white),
                    $"{TransitionCatalog.Get(style).Name} leaves the layers below it alone", $"{seen} {_preview.RenderError}");
            }
            _engine.SetLayerTransition(top.Id, 0);
            _engine.RemoveEffect(new(EffectScope.Layer, top.Id), small.Id);
            _engine.StopAll();
        }

        // A fault in a click or in a drawing leaves the rest of the program running.
        async Task CheckFaults()
        {
            var broken = new BrokenDrawing { Width = 20, Height = 20 };
            var place = (Panel)_status.Parent!;
            FaultGuard.Enabled = true;
            try
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => throw new InvalidOperationException("Test fault"));
                await Task.Delay(60);
                Check(_status.Text!.Contains("The show goes on") && Equals(ToolTip.GetTip(_status), "Test fault"), "A fault behind a button shows in the status line", _status.Text);
                place.Children.Add(broken);
                await Task.Delay(120);
                broken.InvalidateVisual();
                await Task.Delay(120);
                Check(broken.Attempts > 1 && Equals(ToolTip.GetTip(_status), "Test drawing"), "A drawing that fails stays empty and is reported once", broken.Attempts);
            }
            finally
            {
                place.Children.Remove(broken);
                FaultGuard.Enabled = false;
                SetStatus("Ready");
            }
        }

        // Group A is red and group B is green.
        async Task CheckCrossfader()
        {
            LayerState bottom = _engine.Project.Layers[0], top = _engine.Project.Layers[1];
            var show = _engine.Project.Show;
            _engine.SetLayerGroup(bottom.Id, show.A.Id);
            _engine.SetLayerGroup(top.Id, show.B.Id);
            _engine.SetCrossfadeEnabled(true);
            _engine.Execute(new(ControlAction.LaunchClip, bottom.Id, 0));
            _engine.Execute(new(ControlAction.LaunchClip, top.Id, 1));
            async Task<FrameProbe> At(double position, CrossfadeSettings mix, double x = .5)
            {
                _engine.SetCrossfadeSettings(mix);
                _engine.Execute(CrossfadeTarget, position);
                await Task.Delay(60);
                return await ProbeProgramPicture(_preview, x);
            }
            for (var attempt = 0; attempt < 200 && !Is(await At(1, new()), 0, 255, 0); attempt++) await Task.Delay(30);
            Check(_crossfadeRow.IsVisible && Is(await At(0, new()), 255, 0, 0) && Is(await At(1, new()), 0, 255, 0) && Is(await At(.5, new()), 128, 128, 0),
                "The crossfader mixes both groups evenly");
            Check(Is(await At(.5, new(Curve: CrossfadeCurve.Full)), 255, 255, 0) && Is(await At(0, new(Curve: CrossfadeCurve.Full)), 255, 0, 0), "One curve keeps both groups at full brightness in the middle");
            Check(Is(await At(.45, new(Curve: CrossfadeCurve.Cut)), 255, 0, 0) && Is(await At(.55, new(Curve: CrossfadeCurve.Cut)), 0, 255, 0), "One curve cuts in the middle");
            var wipe = new CrossfadeSettings(TransitionStyle.Wipe);
            Check(Is(await At(.5, wipe, .1), 0, 255, 0) && Is(await At(.5, wipe, .9), 255, 0, 0), "The crossfader uses the looks of the transitions");
            Check(Is(await At(.5, new(TransitionStyle.Flash)), 255, 255, 255) && Is(await At(1, new(TransitionStyle.Flash)), 0, 255, 0), "Looks that change the picture work between the groups");
            // Hold the A/B value still so every new transition is sampled at exactly the same stages.
            var patterns = new List<byte[]>();
            foreach (var style in Enum.GetValues<TransitionStyle>().Where(style => style is >= TransitionStyle.Chevron and <= TransitionStyle.FlyIn))
            {
                var name = TransitionCatalog.Get(style).Name;
                var settings = new CrossfadeSettings(style);
                var start = await At(0, settings);
                var end = await At(1, settings);
                var middle = await At(.5, settings);
                Check(Is(start, 255, 0, 0) && Is(end, 0, 255, 0) && _preview.RenderError is null,
                    $"{name} preserves the two endpoints", _preview.RenderError);
                if (TransitionCatalog.Treats(style))
                {
                    var expected = style switch
                    {
                        TransitionStyle.Monochrome => Is(middle, 118, 118, 118),
                        TransitionStyle.Negative => Is(middle, 128, 128, 255),
                        _ => Is(middle, 128, 128, 0)
                    };
                    Check(expected, $"{name} mixes the two colors halfway", middle);
                    continue;
                }
                var pixels = (await _preview.CaptureOutputAsync(160, 90, default)).Rgb;
                var pattern = new byte[160 * 90];
                for (var index = 0; index < pattern.Length; index++)
                    pattern[index] = pixels[3 * index] > 220 ? (byte)1 : pixels[3 * index + 1] > 220 ? (byte)2 : (byte)0;
                Check(pattern.Contains((byte)1) && pattern.Contains((byte)2) && !patterns.Any(previous => previous.SequenceEqual(pattern)),
                    $"{name} shows both pictures in a distinct arrangement");
                patterns.Add(pattern);
            }
            _engine.SetTempo(240);
            _engine.SetCrossfadeSettings(new(Beats: 1));
            _engine.Execute(CrossfadeTarget, 0);
            SmokeClick(_crossfadeAuto);
            var started = _engine.IsCrossfading;
            for (var clock = Stopwatch.StartNew(); _engine.IsCrossfading && clock.ElapsedMilliseconds < 5000;) await Task.Delay(10);
            await Task.Delay(80);
            Check(started && show.Crossfade == 1 && _crossfader.Value == 1 && Is(await ProbeProgramPicture(_preview, .5), 0, 255, 0), "One click fades to the other group in time");
            await SmokeCapture(this, Path.Combine(directory, "crossfader.png"));
            checks["Crossfader screenshot"] = "crossfader.png";
            _engine.SetCrossfadeEnabled(false);
            _engine.SetLayerGroup(bottom.Id, null);
            _engine.SetLayerGroup(top.Id, null);
            _engine.StopAll();
        }

        void Check(bool passed, string label, object? detail = null)
        {
            if (!passed) throw new IOException($"Live operation: {label} {detail}");
            checks[label] = true;
        }
        async Task Wait(Func<bool> condition, string state, int milliseconds = 15000)
        {
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < milliseconds; await Task.Delay(15)) if (condition()) return;
            throw new IOException("Live operation timed out: " + state);
        }
        static bool Is(FrameProbe probe, double red, double green, double blue) =>
            Math.Abs(probe.Red - red) < 40 && Math.Abs(probe.Green - green) < 40 && Math.Abs(probe.Blue - blue) < 40;
        async Task WaitForStill(int r, int g, int b, TransitionStyle style)
        {
            var timer = Stopwatch.StartNew();
            while (true)
            {
                var pixel = await ProbeProgramPicture(_preview, .5);
                if (Is(pixel, r, g, b)) return;
                if (timer.ElapsedMilliseconds > 6000)
                    throw new IOException($"{style}: expected {r}/{g}/{b}, got {pixel} {_preview.RenderError}");
                await Task.Delay(15);
            }
        }
        static bool Shows(ClipTile tile, string text) => tile.GetVisualDescendants().OfType<TextBlock>().Any(block => block.IsVisible && block.Text == text);

        var red = await SmokeStill(directory, "Red", "red");
        var green = await SmokeStill(directory, "Green", "lime");
        var blue = await SmokeStill(directory, "Blue", "blue");
        var fixture = new MixerEngine();
        fixture.Project.Name = "Live operation";
        var layers = fixture.Project.Layers;
        foreach (var layer in layers.Take(2))
            for (var slot = 0; slot < 3; slot++) fixture.SetClip(layer.Id, slot, new[] { red, green, blue }[slot] with { Id = Guid.NewGuid() });
        _engine.Load(fixture.Project);
        _engine.StopAll();
        layers = _engine.Project.Layers;
        LayerState bottom = layers[0], top = layers[1];
        Select(bottom.Id, 0, false);
        await Task.Delay(300);

        // Transitions: both pictures are visible halfway, each at the place its style gives it.
        foreach (var (style, x, y, oldX, oldY) in new[]
        {
            (TransitionStyle.Wipe, .1, .5, .9, .5), (TransitionStyle.Push, .9, .5, .1, .5), (TransitionStyle.PushUp, .5, .9, .5, .1),
            (TransitionStyle.Iris, .5, .5, .03, .06), (TransitionStyle.Split, .5, .5, .03, .5), (TransitionStyle.Slide, .9, .5, .1, .5),
            (TransitionStyle.Diamond, .5, .5, .03, .06), (TransitionStyle.Edges, .02, .5, .5, .5), (TransitionStyle.Melt, .5, .03, .5, .97)
        })
        {
            _engine.SetLayerTransition(bottom.Id, 0);
            _engine.Execute(new(ControlAction.LaunchClip, bottom.Id, 0));
            await Wait(() => _media.FrameFor(bottom.Id)?.Version > 0, "first still");
            await WaitForStill(255, 0, 0, style);
            _engine.SetLayerTransitionStyle(bottom.Id, style);
            _engine.SetLayerTransition(bottom.Id, 3);
            _engine.Execute(new(ControlAction.LaunchClip, bottom.Id, 2));
            var together = false;
            var samples = new List<string>();
            for (var clock = Stopwatch.StartNew(); !together && clock.ElapsedMilliseconds < 6000; await Task.Delay(10))
            {
                var incoming = await ProbeProgramPicture(_preview, x, y);
                var outgoing = await ProbeProgramPicture(_preview, oldX, oldY);
                together = Is(incoming, 0, 0, 255) && Is(outgoing, 255, 0, 0);
                if (samples.Count < 8) samples.Add($"{clock.ElapsedMilliseconds}ms: {incoming.Red:F0}/{incoming.Blue:F0}, {outgoing.Red:F0}/{outgoing.Blue:F0}");
            }
            Check(together, $"{TransitionCatalog.Get(style).Name} shows both clips at their places", string.Join(" · ", samples) + " " + _preview.RenderError);
            await Wait(() => bottom.Transition is null, "end of the transition");
            await Task.Delay(100);
            Check(Is(await ProbeProgramPicture(_preview, oldX, oldY), 0, 0, 255), $"{TransitionCatalog.Get(style).Name} ends with the new clip alone");
        }
        _engine.SetLayerTransition(bottom.Id, 0);
        await CheckTransitionsOverOtherLayers();
        await CheckFaults();
        await CheckCrossfader();

        // Solo hides the layer above without stopping it.
        _engine.Execute(new(ControlAction.LaunchClip, bottom.Id, 0));
        _engine.Execute(new(ControlAction.LaunchClip, top.Id, 1));
        await Wait(() => _media.FrameFor(top.Id)?.Version > 0, "top still");
        await Task.Delay(200);
        Check(Is(await ProbeProgramPicture(_preview, .5), 0, 255, 0), "The upper layer covers the lower one");
        var solo = _rowViews[bottom.Id].Container.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "S"));
        SmokeClick(solo);
        await Task.Delay(200);
        Check(Is(await ProbeProgramPicture(_preview, .5), 255, 0, 0) && Shows(FindTile(top.Id, 1)!, "HIDDEN") && ReferenceEquals(top.ActiveClip, top.Clips[1]),
            "Solo shows one layer and names the hidden one");
        SmokeClick(solo);

        // An adjustment clip changes what is below it.
        Select(layers[2].Id, 0, false);
        AddAdjustmentClip();
        var adjustment = layers[2].Clips[0]!;
        _engine.AddEffect(new(EffectScope.Clip, layers[2].Id, adjustment.Id), EffectKind.Invert)!.Mix = 1;
        _engine.Execute(new(ControlAction.LaunchClip, layers[2].Id, 0));
        await Task.Delay(300);
        Check(Is(await ProbeProgramPicture(_preview, .5), 255, 0, 255) && _inspector.SelectedIndex == EffectsTab, "An adjustment clip applies its effects to all layers below");
        _engine.Execute(new(ControlAction.StopLayer, layers[2].Id));
        await Task.Delay(200);
        Check(Is(await ProbeProgramPicture(_preview, .5), 0, 255, 0), "The picture returns when the adjustment clip stops");
        _inspector.SelectedIndex = 0;

        // Start behavior, from the inspector to the tile.
        Select(top.Id, 0, false);
        _clipStart.SelectedIndex = 1;
        var held = FindTile(top.Id, 0)!;
        Check(top.Clips[0]!.Trigger == ClipTrigger.Hold && Shows(held, "HOLD"), "The inspector makes a clip run while it is held");
        held.Focus();
        SmokeKey(held, Key.Enter);
        SmokeKey(held, Key.Enter);
        Check(top.ActiveSlot == 0, "Pressing the tile starts the held clip");
        SmokeKey(held, Key.Enter, down: false);
        Check(top.ActiveClip is null, "Releasing it ends the clip");
        Select(top.Id, 1, false);
        _clipStart.SelectedIndex = 2;
        LaunchSelected();
        var started = top.ActiveSlot == 1;
        LaunchSelected();
        Check(started && top.ActiveClip is null && Shows(FindTile(top.Id, 1)!, "ON/OFF"), "A second press stops an on/off clip");

        // Keys: columns, clips of the selected layer, then a learned one.
        _engine.StopAll();
        _preview.Focusable = true;
        Focus();
        SmokeKey(this, Key.D3, PhysicalKey.Digit3);
        SmokeKey(this, Key.D3, PhysicalKey.Digit3, down: false);
        Check(bottom.ActiveSlot == 2 && top.ActiveSlot == 2, "The digit keys launch the columns in view");
        Select(bottom.Id, 0, false);
        SmokeKey(this, Key.W, PhysicalKey.W);
        SmokeKey(this, Key.W, PhysicalKey.W, down: false);
        Check(bottom.ActiveSlot == 1 && top.ActiveSlot == 2, "The row below launches the clips of the selected layer");
        Select(top.Id, 0, false);
        SmokeKey(this, Key.Q, PhysicalKey.Q);
        var holding = top.ActiveSlot == 0;
        SmokeKey(this, Key.Q, PhysicalKey.Q, down: false);
        Check(holding && top.ActiveClip is null, "A held clip ends with its key");
        Learn(new(ControlAction.SoloLayer, bottom.Id));
        SmokeKey(this, Key.B, PhysicalKey.B, KeyModifiers.Shift);
        SmokeKey(this, Key.B, PhysicalKey.B, KeyModifiers.Shift, down: false);
        var learned = _learnStatus.Text;
        SmokeKey(this, Key.B, PhysicalKey.B, KeyModifiers.Shift);
        SmokeKey(this, Key.B, PhysicalKey.B, KeyModifiers.Shift, down: false);
        Check(learned?.StartsWith("Mapped Keyboard · Shift+B") == true && bottom.Solo, "MIDI Learn accepts a key", learned);
        _engine.ToggleSolo(bottom.Id);

        // Autopilot with its controls. The first two clips of the upper layer are left out.
        _engine.StopAll();
        _engine.SetTempo(240);
        _autopilotPlan.Show(_engine.Project.Autopilot.Plan, false);
        _engine.SetAutopilot(new(new(AutopilotOrder.Forward, AutopilotClock.Beats, 4)));
        Select(top.Id, 1, false);
        _clipInAutopilot.IsChecked = false;
        Check(top.Clips[1]!.SkipAutopilot && _autopilotButton.IsEnabled && !_autopilotNext.IsEnabled, "A clip can be left out of the autopilot");
        _autopilotButton.IsChecked = true;
        var seen = new List<int>();
        await Wait(() =>
        {
            if (bottom.ActiveSlot is { } slot && (seen.Count == 0 || seen[^1] != slot)) seen.Add(slot);
            return seen.Count >= 5;
        }, "five clips by autopilot");
        Check(seen.Take(5).SequenceEqual([0, 1, 2, 0, 1]), "The autopilot plays the clips of a layer in order", string.Join(",", seen));
        Check(top.ActiveSlot != 1 && _autopilotNext.IsEnabled, "It skips the clip that is left out");
        var note = _rowViews[bottom.Id].Container.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsVisible).Select(block => block.Text).ToArray();
        Check(note.Any(text => text?.StartsWith("NEXT IN ") == true), "Each row counts down to its next clip", string.Join(" | ", note));
        Check(Enumerable.Range(0, 3).Any(slot => Shows(FindTile(bottom.Id, slot)!, "NEXT")), "The next clip is marked");
        await SmokeCapture(this, Path.Combine(directory, "autopilot.png"));
        checks["Autopilot screenshot"] = "autopilot.png";
        _engine.SetAutopilot(new(new(AutopilotOrder.Forward, AutopilotClock.Beats, 4000)));
        await Task.Delay(200);
        var before = bottom.ActiveSlot;
        SmokeClick(_autopilotNext);
        await Wait(() => bottom.ActiveSlot != before, "change on request");
        Check(true, "Next changes the clip at once");
        Select(bottom.Id, 0, false);
        _inspector.SelectedIndex = SetTab;
        await Task.Delay(100);
        _layerAutopilot.SelectedIndex = 2;
        var stays = bottom.ActiveSlot;
        SmokeClick(_autopilotNext);
        await Task.Delay(700);
        Check(bottom.SkipAutopilot && bottom.ActiveSlot == stays, "The Set tab leaves a layer out");
        _layerAutopilot.SelectedIndex = 1;
        var transitionMenu = (Flyout)_layerTransition.Flyout!;
        transitionMenu.ShowAt(_layerTransition);
        await Wait(() => transitionMenu.IsOpen && _layerTransition.Results.ItemCount == TransitionCatalog.All.Count, "transition picker");
        var previousStyle = bottom.TransitionStyle;
        var previousEdits = _engine.UndoCount;
        _layerTransition.Family.SelectedItem = "Shapes";
        if (transitionMenu.Content is Control panel)
        {
            await Task.Delay(160);
            using var image = new RenderTargetBitmap(new PixelSize((int)panel.Bounds.Width, (int)panel.Bounds.Height), new Vector(96, 96));
            image.Render(panel);
            image.Save(Path.Combine(directory, "transition-picker.png"), PngBitmapEncoderOptions.Default);
        }
        _layerTransition.Query.Text = "five pointed";
        Check(_layerTransition.Results.ItemCount == 1 && _layerTransition.Results.SelectedItem?.ToString() == "Star" &&
            bottom.TransitionStyle == previousStyle && _engine.UndoCount == previousEdits, "Filtering names and descriptions leaves the layer untouched");
        _layerTransition.Query.Text = "no such shape";
        SmokeKey(_layerTransition.Query, Key.Enter);
        Check(transitionMenu.IsOpen && _layerTransition.Results.ItemCount == 0 && bottom.TransitionStyle == previousStyle, "An empty search never runs a stale result");
        SmokeKey(_layerTransition.Query, Key.Escape);
        Check(!transitionMenu.IsOpen && _engine.UndoCount == previousEdits, "Escape closes the search without an edit");
        transitionMenu.ShowAt(_layerTransition);
        await Wait(() => transitionMenu.IsOpen && _layerTransition.Results.ItemCount == TransitionCatalog.All.Count, "reset transition search");
        _layerTransition.Query.Text = "iris";
        SmokeKey(_layerTransition.Query, Key.Enter);
        Check(!bottom.SkipAutopilot && bottom.Autopilot is not null && _layerPlan.IsVisible && bottom.TransitionStyle == TransitionStyle.Iris,
            "The Set tab gives a layer its own plan and transition");
        await SmokeCapture(this, Path.Combine(directory, "layer-settings.png"));
        _inspector.SelectedIndex = 0;
        _autopilotButton.IsChecked = false;
        Check(!_engine.AutopilotRunning && bottom.ActiveClip is not null, "The clips go on after the autopilot was switched off");

        // Command search.
        Focus();
        SmokeKey(this, Key.K, modifiers: KeyModifiers.Control);
        Check(_commandSearch.IsVisible && _commandSearch.Shown.Count > 40, "Ctrl+K lists the commands", _commandSearch.Shown.Count);
        _commandSearch.Query.Text = "autop on";
        Check(_commandSearch.Shown[0].Name == "Autopilot on", "The search finds words in any order", _commandSearch.Shown.FirstOrDefault()?.Name);
        await SmokeCapture(this, Path.Combine(directory, "command-search.png"));
        checks["Command search screenshot"] = "command-search.png";
        SmokeKey(_commandSearch.Query, Key.Enter);
        Check(!_commandSearch.IsVisible && _engine.AutopilotRunning, "Enter runs the first result");
        _autopilotButton.IsChecked = false;
        var blackout = _engine.Project.Blackout;
        SmokeKey(this, Key.K, modifiers: KeyModifiers.Control);
        SmokeKey(_commandSearch.Query, Key.Escape);
        Check(!_commandSearch.IsVisible && _engine.Project.Blackout == blackout, "Esc closes the search and leaves the picture alone");

        // Lamps: a controller on this computer receives what Program shows.
        _engine.StopAll();
        _engine.SetLayerTransition(bottom.Id, 0);
        _engine.Execute(new(ControlAction.LaunchClip, bottom.Id, 0));
        using var controller = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        _ledPortForTest = ((IPEndPoint)controller.Client.LocalEndPoint!).Port;
        async Task<bool> Lamps(byte red, byte green, byte blue)
        {
            using var limit = new CancellationTokenSource(10000);
            while (!limit.IsCancellationRequested)
            {
                var packet = (await controller.ReceiveAsync(limit.Token)).Buffer;
                if (packet.Length == DdpPacket.HeaderBytes + 12 && packet[10..].Chunk(3).All(lamp => Math.Abs(lamp[0] - red) < 12 && Math.Abs(lamp[1] - green) < 12 && Math.Abs(lamp[2] - blue) < 12)) return true;
            }
            return false;
        }
        OpenLeds();
        var lamps = _ledWindow!;
        SmokeClick(lamps.Add);
        Check(lamps.Problem?.Contains("IP address") == true, "The lamp window asks for an address first", lamps.Problem);
        lamps.Address.Text = "127.0.0.1";
        lamps.Columns.Value = 4;
        lamps.EnabledBox.IsChecked = true;
        Check(lamps.Problem == "" && LedOutput is not null && await Lamps(255, 0, 0), "Lamps show Program", lamps.Problem);
        await SmokeCapture(lamps, Path.Combine(directory, "led-lamps.png"));
        checks["Lamps screenshot"] = "led-lamps.png";
        _engine.Execute(new(ControlAction.Blackout));
        Check(await Lamps(0, 0, 0), "Blackout turns the lamps dark");
        _engine.Execute(new(ControlAction.Blackout));
        Check(await Lamps(255, 0, 0), "They come back after the blackout");
        lamps.EnabledBox.IsChecked = false;
        Check(LedOutput is null && await Lamps(0, 0, 0), "They go out when the output ends");
        lamps.Close();
        Leds.Fixtures.Clear();
        _engine.StopAll();
    }
}
