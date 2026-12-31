using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyGeneratorCompare(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Compare generators · " + name);
            checks["Compare generators · " + name] = true;
        }

        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task<GeneratorCompareWindow> Open(bool fromSearch = false)
        {
            if (fromSearch)
            {
                OpenCommandSearch();
                _commandSearch.Query.Text = "compare generators";
                SmokeKey(_commandSearch.Query, Key.Enter);
            }
            else Click(_browser.Compare);
            await AwaitGroupLayout(() => _generatorCompare?.IsVisible == true, "generator comparison");
            return _generatorCompare!;
        }

        var savedStars = _settings.FavoriteGenerators;
        var fixture = new MixerEngine();
        var id = fixture.Project.Layers[0].Id;
        fixture.SetClip(id, 0, GeneratorClip("Aurora"));
        fixture.SetClip(id, 2, GeneratorClip("Rings"));
        _engine.Load(fixture.Project);
        var state = (WindowState, Width, Height, _inspectorWidth);
        try
        {
            _settings.FavoriteGenerators = [];
            WindowState = WindowState.Normal;
            (Width, Height) = (1100, 720);
            SetInspectorWidth(NarrowInspector);
            Select(id, 0, true);
            var layer = _engine.Project.Layers[0];
            var live = layer.ActiveClip!;
            var revision = layer.PlaybackRevision;
            _engine.ClearHistory();
            _dirty = false;
            OpenBrowser(MediaPanel.Place.Generators);
            await Task.Delay(150);
            var grid = _browser.Sources;
            Check(FitsIn(_browser.GeneratorFilter, _inspector) && FitsIn(_browser.Compare, _inspector) &&
                FitsIn(_browser.AddButton, _inspector), "Filters and pair action fit in the narrow inspector");
            Check(GeneratorBrowser.Visuals.Length == 28 && grid.Tiles.Count == GeneratorCatalog.Names.Count,
                "Twenty-eight animated visuals plus titles and tools");
            _browser.GeneratorFilter.SelectedIndex = (int)GeneratorBrowser.Filter.Titles;
            Check(!_browser.Compare.IsEnabled && _browser.ComparisonSources().Length == 0,
                "A title-only filter cannot offer unrelated comparisons");
            _browser.GeneratorFilter.SelectedIndex = (int)GeneratorBrowser.Filter.Overlays;
            Check(_browser.Compare.IsEnabled && _browser.ComparisonSources().Length == 2 &&
                _browser.ComparisonSources().All(GeneratorBrowser.IsOverlay), "Without a selection the preview respects the current filter");
            Check(grid.Tiles.Count == 12 && grid.Tiles.All(t => GeneratorBrowser.IsOverlay(t.Name)), "Filter transparent overlays");
            _browser.SearchBox.Text = "flower alpha";
            SmokeKey(_browser.SearchBox, Key.Down);
            Check(grid.Tiles.Count == 1 && grid.Tiles[0].Name == GeneratorCatalog.Rosette, "Search by description and coverage");
            var poster = grid.Tiles[0].Clip;
            var single = await Open();
            Check(single.LeftPreview.Choice == GeneratorCatalog.Rosette && single.RightPreview.Choice is null &&
                !single.Swap.IsEnabled && single.LeftPreview.Add.IsEnabled && !single.RightPreview.Add.IsEnabled && !single.AddBoth.IsEnabled,
                "A single result leaves the other side empty until the operator chooses a visual");
            Click(single.RightPreview.Next);
            Check(single.RightPreview.Choice == GeneratorBrowser.Visuals[0] && single.RightPreview.Add.IsEnabled &&
                single.AddBoth.IsEnabled, "Choosing the second preview enables pair placement");
            single.Close();
            _browser.SearchBox.Text = "";
            SmokeKey(_browser.SearchBox, Key.Down);
            Check(FitsIn(_browser.Favorite, _inspector) && FitsIn(_browser.OpenLook, _inspector),
                "Favorite and Open look fit in the compact browser");
            _browser.GeneratorFilter.SelectedIndex = (int)GeneratorBrowser.Filter.Backgrounds;
            Check(grid.Tiles.Count == 16 && grid.Tiles.All(t => !GeneratorBrowser.IsOverlay(t.Name) && GeneratorBrowser.IsVisual(t.Name)),
                "Backgrounds exclude titles, tools and overlays");
            _browser.GeneratorFilter.SelectedIndex = (int)GeneratorBrowser.Filter.Motion;
            Check(grid.Tiles.Select(t => t.Name).SequenceEqual(GeneratorCatalog.MotionNames), "New motion visuals are discoverable");
            _browser.GeneratorFilter.SelectedIndex = (int)GeneratorBrowser.Filter.Stage;
            Check(grid.Tiles.Select(t => t.Name).SequenceEqual(GeneratorCatalog.StageNames), "The stage collection keeps its own filter");
            grid.Select(0);
            grid.Select(3, KeyModifiers.Control);
            Click(_browser.Favorite);
            Check(_settings.FavoriteGenerators.SequenceEqual([GeneratorCatalog.NightDrive, GeneratorCatalog.PaperRain]) &&
                !_dirty && _engine.UndoCount == 0, "One star on a pair changes only local settings");
            await AwaitGroupLayout(() => _browser.VisiblePosters.Any() &&
                _browser.VisiblePosters.All(c => _thumbnails.Get(c.Id) is not null), "stage posters");
            await SmokeCapture(_browser, Path.Combine(directory, "generator-stage.png"));
            _browser.GeneratorFilter.SelectedIndex = (int)GeneratorBrowser.Filter.Favorites;
            Check(grid.Tiles.Count == 2 && _browser.ComparisonSources().SequenceEqual(_settings.FavoriteGenerators),
                "Favorites also restrict comparison");
            grid.Select(0);
            grid.Select(1, KeyModifiers.Control);
            Click(_browser.Favorite);
            Check(grid.Tiles.Count == 0 && !_browser.Favorite.IsEnabled && !_browser.AddButton.IsEnabled &&
                _browser.Notice?.Contains("No favorites") == true, "Removing the last favorites shows how to get started");
            _browser.GeneratorFilter.SelectedIndex = (int)GeneratorBrowser.Filter.Gallery;
            Check(grid.Tiles.Select(t => t.Name).SequenceEqual(GeneratorCatalog.GalleryNames) &&
                ReferenceEquals(poster, grid.Tiles[4].Clip), "Filtering preserves poster identities");
            grid.Select(4);
            grid.Select(5, KeyModifiers.Control);
            await AwaitGroupLayout(() => _browser.VisiblePosters.Any() &&
                _browser.VisiblePosters.All(c => _thumbnails.Get(c.Id) is not null), "gallery posters");
            await SmokeCapture(_browser, Path.Combine(directory, "generator-browser.png"));
            var dialog = await Open();
            var left = dialog.LeftPreview;
            var right = dialog.RightPreview;
            Check(left.Choice == GeneratorCatalog.Rosette && right.Choice == GeneratorCatalog.InkFlow,
                "Two selected browser tiles open in order");
            await Task.WhenAll(left.Surface.ProbeAsync(), right.Surface.ProbeAsync());
            var dark = await ProbeProgramPicture(left.Surface, .09);
            dialog.Light.IsChecked = true;
            var light = await ProbeProgramPicture(left.Surface, .09);
            Check(dark.Red < 5 && light.Red > 195 && light.Blue > 195, "The preview backing reveals transparency");
            dialog.Light.IsChecked = false;
            Click(right.Next);
            Check(right.Choice == GeneratorCatalog.HexTide && left.Choice == GeneratorCatalog.Rosette,
                "Next wraps on one side within the filtered collection");
            Click(right.Back);
            Check(right.Choice == GeneratorCatalog.InkFlow, "Back wraps to the last matching visual");
            Click(dialog.Swap);
            Check(left.Choice == GeneratorCatalog.InkFlow && right.Choice == GeneratorCatalog.Rosette &&
                !_dirty && _engine.UndoCount == 0, "Swap changes the private placement order only");
            left.Choices.SelectedItem = GeneratorCatalog.Ridgeline;
            right.Choices.SelectedItem = GeneratorCatalog.InkFlow;
            Click(dialog.Restart);
            var frames = await Task.WhenAll(left.Surface.ProbeAsync(), right.Surface.ProbeAsync());
            Check(left.Surface.RenderError is null && right.Surface.RenderError is null &&
                frames[0].Fingerprint != frames[1].Fingerprint, "Restart renders different pictures in separate mixers");
            Check(!_dirty && _engine.UndoCount == 0 && ReferenceEquals(live, layer.ActiveClip) &&
                revision == layer.PlaybackRevision && layer.Clips[1] is null, "Browsing leaves the live set untouched");

            // RenderTargetBitmap omits GL controls. Read the actual pictures back from the two preview surfaces.
            async Task<Bitmap> Read(GeneratorCompareWindow.Pane pane, string side)
            {
                var path = Path.Combine(directory, "generator-" + side + ".png");
                WriteStill(path, await pane.Surface.CaptureStillAsync(CancellationToken.None));
                return new Bitmap(path);
            }
            using (var a = await Read(left, "left"))
            using (var b = await Read(right, "right"))
            {
                var first = new Image { Source = a };
                var second = new Image { Source = b };
                Ui.Place(left, first, 0, 1);
                Ui.Place(right, second, 0, 1);
                try { await SmokeCapture(dialog, Path.Combine(directory, "generator-compare.png")); }
                finally { left.Children.Remove(first); right.Children.Remove(second); }
            }

            (dialog.Width, dialog.Height) = (dialog.MinWidth, dialog.MinHeight);
            await Task.Delay(180);
            Check(FitsIn(left.Add, dialog) && FitsIn(right.Choices, dialog) && FitsIn(dialog.AddBoth, dialog) &&
                FitsIn(dialog.Swap, dialog) && FitsIn(right.Back, dialog) && right.Choices.Bounds.Width >= 115 &&
                left.Surface.Bounds.Height >= 120, "Compact comparison keeps pictures and actions visible");
            Click(dialog.AddBoth);
            Check(_generatorCompare is null && layer.Clips[1] is null && layer.Clips[2]?.Source == "Rings" &&
                layer.Clips[3]?.Source == GeneratorCatalog.Ridgeline && layer.Clips[4]?.Source == GeneratorCatalog.InkFlow &&
                _engine.UndoCount == 1, "The pair goes to consecutive free slots without shifting clips");
            Check(_engine.Undo() && layer.Clips[3] is null && layer.Clips[4] is null &&
                ReferenceEquals(live, layer.ActiveClip) && revision == layer.PlaybackRevision, "One undo keeps the live clip running");

            Select(id, 0, false);
            var stale = await Open(fromSearch: true);
            _engine.SetPerformanceLocked(true);
            _engine.SetPerformanceLocked(false);
            Click(stale.AddBoth);
            Click(stale.RightPreview.Next);
            Check(!stale.RightPreview.Add.IsEnabled && stale.IsVisible && !stale.AddBoth.IsEnabled && layer.Clips[3] is null && _engine.UndoCount == 0,
                "A temporary edit lock invalidates the destination");
            stale.Close();
            var one = await Open();
            var source = one.RightPreview.Choice;
            Click(one.RightPreview.Add);
            Check(_generatorCompare is null && layer.Clips[1]?.Source == source && layer.Clips[3] is null &&
                layer.PlaybackRevision == revision, "Single add can use an isolated free slot");
            _engine.Undo();
            var replaced = await Open();
            _engine.Load(ProjectStorage.CreateSnapshot(_engine.Project));
            Click(replaced.LeftPreview.Add);
            Check(replaced.IsVisible && !replaced.LeftPreview.Add.IsEnabled &&
                _engine.Project.Layers[0].Clips[1] is null, "A new project with matching IDs rejects a stale comparison");
        }
        finally
        {
            _generatorCompare?.Close();
            _settings.FavoriteGenerators = savedStars;
            _engine.SetPerformanceLocked(false);
            _engine.Load(new MixerEngine().Project);
            _inspector.SelectedIndex = ClipTab;
            (WindowState, Width, Height) = (state.WindowState, state.Width, state.Height);
            SetInspectorWidth(state._inspectorWidth);
        }
    }
}
