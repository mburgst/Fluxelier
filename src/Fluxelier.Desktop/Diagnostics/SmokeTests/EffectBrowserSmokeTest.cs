using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyEffectBrowser(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string description)
        {
            if (!ok) throw new IOException("Effect browser · " + description);
            checks["Effect browser · " + description] = true;
        }

        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var list = (Flyout)_effectRack.CatalogButton.Flyout!;
        var picker = _effectRack.Picker;
        async Task Search(string term, EffectKind? expected)
        {
            picker.Search.Text = term;
            bool Found() => expected is null ? picker.Results.ItemCount == 0 :
                (picker.Results.SelectedItem as EffectDescriptor)?.Kind == expected;
            for (var i = 0; i < 150 && !Found(); i++) await Task.Delay(20);
            Check(Found(), "Search for " + term);
        }

        var fixture = new MixerEngine();
        fixture.StopAll();
        var id = fixture.Project.Layers[0].Id;
        fixture.SetClip(id, 0, new() { Name = "Live fixture", Source = "Prism", Kind = SourceKind.Generator });
        _engine.Load(fixture.Project);
        try
        {
            Select(id, 0, true);
            OpenEffectInspector(EffectScope.Clip);
            var layer = _engine.Project.Layers[0];
            var clip = layer.ActiveClip!;
            var revision = layer.PlaybackRevision;
            _engine.ClearHistory();
            _dirty = false;
            await Task.Delay(100);
            list.ShowAt(_effectRack.CatalogButton);
            await Task.Delay(100);
            Check(list.IsOpen && picker.Demo is null, "Browsing starts without a preview");
            await Search("ring depth", EffectKind.PolarWarp);
            await Search("stipple transparent", EffectKind.Stipple);
            await Search("bloom", EffectKind.Bloom);
            Click(picker.TryFirst);
            var demo = picker.Demo!;
            var surface = demo.Preview.After;
            await surface.ProbeAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Check(surface.RenderError is null && surface.LastEffectPasses == 4 && surface.ReducedEffectBufferSize.Width > 0,
                "Prism runs the isolated Bloom pass");
            picker.Search.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Enter });
            Check(list.IsOpen && clip.Effects.Count == 0, "Enter in demo mode cannot add a live effect");
            Click(demo.Compare);
            await surface.ProbeAsync();
            Check(surface.LastEffectPasses == 0 && surface.ReducedEffectBufferSize.Width == 0, "Original releases Bloom targets");
            Click(demo.Compare);
            await surface.ProbeAsync();
            Check(surface.LastEffectPasses == 4, "Comparison restores the selected preview");
            foreach (var kind in new[] { EffectKind.Strobe, EffectKind.DepthFog, EffectKind.CubeLut, EffectKind.HandCutout, EffectKind.IsfFilter })
            {
                await Search(EffectCatalog.Get(kind).Name, kind);
                await surface.ProbeAsync();
                Check(!demo.Compare.IsEnabled && surface.LastEffectPasses == 0, "Skip automatic preview of " + kind);
            }
            foreach (var kind in new[] { EffectKind.Brightness, EffectKind.HslColorMixer, EffectKind.ColorCurves, EffectKind.Displacement })
            {
                await Search(EffectCatalog.Get(kind).Name, kind);
                await surface.ProbeAsync();
                Check(demo.Add.Content is "Add with defaults" && demo.Compare.IsEnabled &&
                    surface.RenderError is null && surface.LastEffectPasses > 0, "Show labeled example for " + kind);
            }
            await Search("unknown effect 123", null);
            Check(!demo.Add.IsEnabled, "An empty search clears the proposed effect");
            picker.Search.Text = "distortion";
            picker.Results.SelectedItem = EffectCatalog.Get(EffectKind.PolarWarp);
            picker.Results.ScrollIntoView(picker.Results.SelectedIndex);
            Check(picker.Results.ItemCount > 5 && picker.Results.SelectedIndex >= 0, "Select a match from the distortion category");
            await surface.ProbeAsync();
            Check(demo.Add.IsEnabled && demo.Compare.IsEnabled && surface.LastEffectPasses == 1, "The preview follows the selection");
            // RenderTargetBitmap omits GL surfaces. Include the frame read back from this demo.
            var pixels = await surface.CaptureStillAsync(CancellationToken.None);
            var path = Path.Combine(directory, "prism-demo.png");
            WriteStill(path, pixels);
            using (var picture = new Avalonia.Media.Imaging.Bitmap(path))
            {
                var still = new Image { Source = picture, IsHitTestVisible = false };
                Ui.Place(demo, still, 0, 1);
                try { await SmokeCapture(picker, Path.Combine(directory, "effect-browser.png")); }
                finally { demo.Children.Remove(still); }
            }
            Check(!_dirty && _engine.UndoCount == 0 && clip.Effects.Count == 0 && layer.PlaybackRevision == revision &&
                ReferenceEquals(layer.ActiveClip, clip), "Preview preserves playback, history and clean state");
            Click(demo.Add);
            await Task.Delay(140);
            Check(!list.IsOpen && picker.Demo is null && clip.Effects.Single().Kind == EffectKind.PolarWarp &&
                _engine.UndoCount == 1 && layer.PlaybackRevision == revision, "Add commits once and closes the demo");
            _engine.Undo();
            Check(clip.Effects.Count == 0 && layer.PlaybackRevision == revision, "Undo preserves playback");
            ShowInspector(ClipTab);
            OpenCommandSearch();
            _commandSearch.Query.Text = "try clip effects";
            SmokeKey(_commandSearch.Query, Key.Enter);
            await AwaitGroupLayout(() => list.IsOpen && picker.Demo is not null, "preview from command search");
            Check(picker.Destination.Text == "Clip · Live fixture" && !_engine.PerformanceLocked,
                "Command search opens a demo for the selected clip");
            await Search("brightness gain", EffectKind.Brightness);
            picker.Search.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Enter, KeyModifiers = KeyModifiers.Control });
            await Task.Delay(140);
            Check(!list.IsOpen && picker.Demo is null && clip.Effects.Single() is { Kind: EffectKind.Brightness, Amount: .5 },
                "Ctrl+Enter adds the normal default without the example adjustment");
            _engine.Undo();
            await AddEffectFromList("auto scroll", EffectKind.AutoScroll);
            Check(clip.Effects.Single().Kind == EffectKind.AutoScroll, "Quick add still works on the next visit");
        }
        finally
        {
            list.Hide();
            _engine.Load(new MixerEngine().Project);
        }
    }
}
