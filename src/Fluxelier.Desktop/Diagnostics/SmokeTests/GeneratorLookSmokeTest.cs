using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyVisualLooks(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Generator look · " + name);
            checks.Add("Generator look · " + name, true);
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var path = Path.Combine(directory, "fixture" + GeneratorLook.Extension);
        async Task<(GeneratorLookWindow Window, Task Closed)> Open()
        {
            var pending = VisualFile(null, path);
            await AwaitGroupLayout(() => _visualReview is { IsVisible: true, Bounds.Width: > 0 }, "generator look review");
            return (_visualReview!, pending);
        }

        var fixture = new MixerEngine();
        var id = fixture.Project.Layers[0].Id;
        fixture.SetClip(id, 0, GeneratorClip(GeneratorCatalog.SeaGlass) with
        {
            Name = "Harbor lights",
            Effects = [EffectCatalog.Create(EffectKind.Vignette), EffectCatalog.Create(EffectKind.HueShift) with { Mix = .32 }]
        });
        var original = _engine.Project;
        var state = (_dirty, _selectedLayer, _selectedSlot, _engine.PerformanceLocked);
        try
        {
            _engine.SetPerformanceLocked(false);
            _engine.Load(fixture.Project);
            Select(id, 0, true);
            var layer = _engine.Project.Layers[0];
            var live = layer.ActiveClip!;
            var revision = layer.PlaybackRevision;
            _engine.ClearHistory();
            _dirty = false;
            Check(Commands().Any(c => c.Name == "Open generator look…") &&
                Commands().Any(c => c.Name == "Save generator look…"), "Both file commands are searchable");
            await VisualFile(live, path);
            Check(File.Exists(path) && !_dirty && _engine.UndoCount == 0, "Saving a look leaves the set untouched");
            var (review, finish) = await Open();
            Check(review.Playing is null && review.Add.IsEnabled && review.Message?.Contains("Slot 2") == true,
                "Loading only inspects the file and identifies the next free slot");
            Click(review.Preview);
            var normal = await review.Surface.ProbeAsync();
            Check(review.Playing?.Effects.Count == 2 && review.Playing != live && review.Surface.RenderError is null,
                "The preview runs the imported chain in a private mixer");
            var stillPath = Path.Combine(directory, "look-picture.png");
            WriteStill(stillPath, await review.Surface.CaptureStillAsync(CancellationToken.None));
            using (var picture = new Bitmap(stillPath))
            {
                var image = new Image { Source = picture };
                review.Stage.Children.Add(image);
                try { await SmokeCapture(review, Path.Combine(directory, "generator-look.png")); }
                finally { review.Stage.Children.Remove(image); }
            }
            review.Bypass.IsChecked = true;
            review.Light.IsChecked = true;
            Check(review.Playing is { EffectsEnabled: false } && live.EffectsEnabled &&
                normal.Fingerprint != (await review.Surface.ProbeAsync()).Fingerprint, "Dry preview leaves live effects enabled");
            Click(review.Preview);
            Check(review.Playing is null && !_dirty && revision == layer.PlaybackRevision, "Stopping the preview does not touch Program");
            (review.Width, review.Height) = (review.MinWidth, review.MinHeight);
            await Task.Delay(180);
            Check(FitsIn(review.Add, review) && FitsIn(review.Light, review) && FitsIn(review.Preview, review) &&
                review.Stage.Bounds.Height >= 120, "Compact review keeps the preview and placement controls visible");
            Click(review.Add);
            await finish;
            Check(layer.Clips[1] is { EffectsEnabled: true } added && added.Id != live.Id &&
                added.Name == live.Name && added.Source == live.Source && added.Effects[1].Id != live.Effects[1].Id &&
                added.Effects[1].Mix == .32 && _engine.UndoCount == 1, "Placement gets the saved effects with fresh IDs");
            Check(_engine.Undo() && layer.Clips[1] is null && ReferenceEquals(live, layer.ActiveClip) &&
                layer.PlaybackRevision == revision, "One undo removes the new clip without restarting playback");
            Select(id, 0, false);
            var (stale, closeStale) = await Open();
            _engine.SetPerformanceLocked(true);
            _engine.SetPerformanceLocked(false);
            Click(stale.Add);
            Check(!stale.Add.IsEnabled && layer.Clips[1] is null && _engine.UndoCount == 0,
                "A temporary edit lock invalidates a planned insertion");
            stale.Close();
            await closeStale;

            var flash = GeneratorClip(GeneratorCatalog.PaperRain);
            flash.Effects.Add(EffectCatalog.Create(EffectKind.Strobe));
            await VisualFile(flash, path);
            _engine.SetPerformanceLocked(true);
            var (safe, closeSafe) = await Open();
            Check(!safe.Add.IsEnabled && safe.Playing is null, "Edit lock allows review only");
            Click(safe.Preview);
            Check(safe.Playing?.Effects[0].Enabled == false && flash.Effects[0].Enabled,
                "The private preview always skips Strobe");
            safe.Close();
            await closeSafe;
            _engine.SetPerformanceLocked(false);
            await File.WriteAllTextAsync(path, "{}");
            await VisualFile(null, path);
            Check(_visualReview is null && _visualFile is null && _status.Text?.Contains("Generator look") == true &&
                layer.Clips[1] is null, "A malformed file reports an error without adding a clip");
        }
        finally
        {
            _visualReview?.Close();
            _engine.SetPerformanceLocked(false);
            _engine.Load(original);
            if (_engine.Find(state._selectedLayer) is not null) Select(state._selectedLayer, state._selectedSlot, false);
            _engine.SetPerformanceLocked(state.PerformanceLocked);
            _dirty = state._dirty;
        }
    }
}
