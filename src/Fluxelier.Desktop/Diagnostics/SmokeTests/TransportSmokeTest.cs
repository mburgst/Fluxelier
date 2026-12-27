using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Midi;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyTransport(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("Transport test failed: "+name); checks[name] = true; }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(string name)
        {
            await Task.Delay(120);
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96));
            bitmap.Render(this); bitmap.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default);
        }
        void ChooseGrid(LaunchQuantization step) => _launchGrid.SelectedIndex = LaunchGrid.Choices.ToList().FindIndex(choice => choice.Value == step);
        var demo = new MixerEngine(); demo.SeedDemo();
        // Explicit multi-layer fixture; the user-facing demo no longer repeats generators across layers.
        foreach (var i in new[] { 1,2 }) foreach (var slot in new[] { 1,2 })
            demo.SetClip(demo.Project.Layers[i].Id,slot,new() { Name = $"Column test {i}/{slot}",Kind = SourceKind.Generator,Source = "Prism" });
        _engine.Load(demo.Project); _inspector.SelectedIndex = 0;
        var first = _engine.Project.Layers[0]; var original = first.ActiveClip;
        _engine.Execute(new(ControlAction.PauseLayer,first.Id));
        var before = await _preview.ProbeAsync(); var revision = first.PlaybackRevision;
        _tempo.Value = 30; ChooseGrid(LaunchQuantization.Bar); _engine.SynchronizeBeat();
        Check(_engine.Project.TempoBpm == 30 && _engine.Project.LaunchQuantization == LaunchQuantization.Bar,"Tempo and launch grid controls update the engine");
        VerifyMatrixNavigation(checks, first);
        _dirty = false; var savedRevision = _revision;
        Click(_slotHeaders[1]);
        Check(_engine.QueuedLaunches.Count == 3 && ReferenceEquals(original,first.ActiveClip) && first.Paused,"Column button queues three populated layers and preserves current pause");
        Check(!_dirty && _revision == savedRevision,"Queue requests do not dirty persistent session state");
        Check(_rowViews.Values.Sum(row => row.Container.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text?.Contains("QUEUED") == true)) == 3,"Queued clip badges are visible in the matrix");
        Check((await _preview.ProbeAsync()).Fingerprint == before.Fingerprint && first.PlaybackRevision == revision,"Queued launch keeps paused GPU pixels and playback revision unchanged");
        await Capture("transport-queued.png"); Click(_cancelQueued);
        Check(_engine.QueuedLaunches.Count == 0 && !_cancelQueued.IsEnabled && (await _preview.ProbeAsync()).Fingerprint == before.Fingerprint,"Cancel queued button preserves live output");

        _engine.PlaceResources([first.Clips[0]!.ResourceId!.Value],_engine.Project.Layers[1].Id,9); _engine.SetSlotBank(1);
        Click(_slotHeaders[1]);
        Check(_slotHeaders[1].Content as string == "▶ 10" && _engine.QueuedLaunches.Count == 1 &&
            _engine.QueuedFor(_engine.Project.Layers[1].Id)?.ClipId == _engine.Project.Layers[1].Clips[9]!.Id,"Column header follows the visible slot bank");
        Click(_cancelQueued); _engine.SetSlotBank(0);
        _tempo.Value = 300; ChooseGrid(LaunchQuantization.Beat); _engine.SynchronizeBeat();
        var playbackEvents = 0; void Observe(ChangeKind kind) { if (kind == ChangeKind.Playback) playbackEvents++; }
        _engine.Changed += Observe;
        try
        {
            Click(_slotHeaders[1]);
            Check(ReferenceEquals(original,first.ActiveClip),"Beat launch waits for the UI scheduler instead of starting immediately");
            for (var i = 0; i < 150 && _engine.QueuedLaunches.Count > 0; i++) await Task.Delay(20);
            Check(_engine.QueuedLaunches.Count == 0 && _engine.Project.Layers.Take(3).All(l => l.ActiveSlot == 1) && playbackEvents == 1,
                "Real UI timer releases the column once in one playback event");
        }
        finally { _engine.Changed -= Observe; }
        Check(!first.Paused && (await _preview.ProbeAsync()).Fingerprint != before.Fingerprint && await _outputSurface!.ProbeBrightnessAsync() > 1 &&
            _preview.RenderError is null && _outputSurface.RenderError is null,"Quantized column change reaches both GPU outputs");
        var led = ControllerProfile.ApcMini.Leds(_engine.Project,_engine.QueuedLaunches).Single(p => p.Note == ApcMiniProfile.NoteFor(0,1));
        Check(led.Color == first.Clips[1]!.PadColor && led.Channel == 6,"Released column restores configured APC color and live brightness");

        ChooseGrid(LaunchQuantization.Bar); Click(_slotHeaders[2]); _engine.StopAll();
        Check(_engine.QueuedLaunches.Count == 0 && _engine.Project.Layers.All(l => l.ActiveClip is null),"Stop all cancels queued launches immediately");
        _tempo.Value = 137.5m;
        var path = Path.Combine(directory,"transport.mix.json"); await ProjectStorage.SaveAsync(path,_engine.Project);
        _engine.Load(await ProjectStorage.LoadAsync(path,_engine.Limits));
        Check(_tempo.Value == 137.5m && _launchGrid.SelectedItem as string == "Next bar · 4 beats" && _engine.QueuedLaunches.Count == 0,"Session load restores tempo grid controls without queued launches");

        var oldState = WindowState; var oldWidth = Width; var oldHeight = Height;
        WindowState = WindowState.Normal; Width = 1100; Height = 720;
        await Task.Delay(180);
        Rect InTransport(Control control) => new(control.TranslatePoint(default, _transportPanel)!.Value, control.Bounds.Size);
        var cancelBounds = InTransport(_cancelQueued);
        var matrixHeight = _matrixScroll.Bounds.Height;
        var tempoEditor = _tempo.GetVisualDescendants().OfType<TextBox>().Single();
        Check(new Control[] { _tempo, _launchGrid, _cancelQueued }.All(control => control.Bounds.Height >= 36 &&
                Math.Abs(InTransport(control).Center.Y - cancelBounds.Center.Y) < 1) &&
            InTransport(_cancelQueued).Right <= _transportPanel.Bounds.Width && InTransport(_autopilotSettings).Right <= _transportPanel.Bounds.Width &&
            tempoEditor.Bounds.Width >= 44, "Compact transport keeps tempo, launch grid and cancel on one row");

        _tempo.Value = 30;
        _engine.SynchronizeBeat();
        Click(_slotHeaders[2]);
        await Task.Delay(80);
        Check(_cancelQueued.Content as string == "Cancel 3 queued" && _cancelQueued.IsEnabled && InTransport(_cancelQueued) == cancelBounds &&
            _matrixScroll.Bounds.Height == matrixHeight, "Queue status appears without moving the cancel action or resizing the matrix");
        await Capture("transport-compact.png");
        Click(_cancelQueued);
        _tempo.Value = 137.5m;
        Width = oldWidth; Height = oldHeight; WindowState = oldState;
        checks["Queued transport screenshot"] = "transport-queued.png"; checks["Compact transport screenshot"] = "transport-compact.png";
    }

    private void VerifyMatrixNavigation(Dictionary<string,object> checks, LayerState layer)
    {
        void Check(bool ok, string name)
        {
            if (!ok) throw new IOException("Matrix navigation test failed: " + name);
            checks[name] = true;
        }
        static void KeyDown(ClipTile tile, Key key) =>
            tile.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });

        var active = FindTile(layer.Id, 0)!;
        var adjacent = FindTile(layer.Id, 1)!;
        var below = FindTile(_engine.Project.Layers[1].Id, 1)!;
        var current = layer.ActiveClip;
        var revision = layer.PlaybackRevision;
        Check(active.Focus(NavigationMethod.Tab), "Clip tile accepts keyboard focus");
        KeyDown(active, Key.Right);
        KeyDown(adjacent, Key.Down);
        Check(below.IsFocused && _selectedLayer == _engine.Project.Layers[1].Id && _selectedSlot == 1 &&
            _engine.QueuedLaunches.Count == 0 && ReferenceEquals(current, layer.ActiveClip) && layer.PlaybackRevision == revision,
            "Matrix arrows move focus and the inspector without queueing or launching a clip");
        KeyDown(below, Key.Up);
        KeyDown(adjacent, Key.Left);
        var activeName = AutomationProperties.GetName(active);
        Check(active.IsFocused && activeName?.Contains(", slot 01,", StringComparison.Ordinal) == true &&
            activeName.Contains(", paused", StringComparison.Ordinal) && active.FocusAdorner is not null,
            "Focused tile has a focus ring and announces its slot and paused state");
        active.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        active.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Enter });
        Check(AutomationProperties.GetName(active)?.Contains(", paused, queued", StringComparison.Ordinal) == true &&
            active.GetVisualDescendants().OfType<TextBlock>().Any(text => text.IsVisible && text.Text == "PAUSED") &&
            active.GetVisualDescendants().OfType<TextBlock>().Any(text => text.IsVisible && text.Text == "QUEUED"),
            "Keyboard launch cues a restart and keeps both paused and queued states visible");
        _engine.CancelQueuedLaunches();
        _engine.ToggleMute(layer.Id);
        Check(active.GetVisualDescendants().OfType<TextBlock>().Any(text => text.IsVisible && text.Text == "MUTED") &&
            AutomationProperties.GetName(active)?.Contains(", muted", StringComparison.Ordinal) == true,
            "Muted active clip carries a visible and spoken muted state");
        _engine.ToggleMute(layer.Id);
        _selectModeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        KeyDown(active, Key.Right);
        adjacent.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
        adjacent.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Space });
        Check(_selection.Ids.Contains(layer.Clips[1]!.Id) && _engine.QueuedLaunches.Count == 0 &&
            ReferenceEquals(current, layer.ActiveClip) && layer.PlaybackRevision == revision,
            "Keyboard activation in Select mode marks a clip without a launch");
        _selectModeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}
