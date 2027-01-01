using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyBlankClip(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Blank clip · " + name);
            checks.Add("Blank clip · " + name, true);
        }

        var original = _engine.Project;
        var state = (_dirty, _selectedLayer, _selectedSlot, _engine.PerformanceLocked, Tab: _inspector.SelectedIndex,
            Filter: _browser.GeneratorFilter.SelectedIndex, _inspectorWidth);
        var fixture = new MixerEngine();
        var below = fixture.Project.Layers[0];
        var above = fixture.Project.Layers[1];
        fixture.SetClip(below.Id, 0, GeneratorClip(GeneratorCatalog.Color) with { Fill = new(0x20B060) });
        fixture.SetClip(above.Id, 0, GeneratorClip(GeneratorCatalog.Color) with { Fill = new(0xC04020) });
        fixture.SetClip(above.Id, 2, GeneratorClip("Prism"));
        try
        {
            _engine.SetPerformanceLocked(false);
            _engine.Load(fixture.Project);
            Select(above.Id, 0, false);
            _engine.LaunchColumn(0);
            await AwaitGroupLayout(() => _preview.TotalFrames > 0, "the first Program frame before sampling");
            var prior = await _preview.ProbeAsync();
            Check(prior.Red > 180 && prior.Green < 70 && prior.Blue < 40, "Foreground covers the backdrop");
            var playing = above.ActiveClip;
            var revision = above.PlaybackRevision;
            var backdropRevision = below.PlaybackRevision;
            _engine.ClearHistory();
            var add = Commands().Single(c => c.Name == "Blank clip");
            add.Run();
            Check(above.Clips[1]?.Source == GeneratorCatalog.Blank && above.Clips[2]?.Source == "Prism" &&
                _selectedSlot == 1 && _engine.UndoCount == 1, "The command uses the first free slot and leaves the next clip alone");
            Check(_engine.Undo() && above.Clips[1] is null && ReferenceEquals(playing, above.ActiveClip) &&
                revision == above.PlaybackRevision, "Add and Undo do not change playback");
            Select(above.Id, 1, false);
            AddBlankClip();
            _engine.SetPerformanceLocked(true);
            Check(Commands().All(c => c.Name != "Blank clip"), "Editing is unavailable under the performance lock");
            _engine.LaunchColumn(1);
            var revealed = await _preview.ProbeAsync();
            Check(above.ActiveClip is { Source: GeneratorCatalog.Blank } && below.PlaybackRevision == backdropRevision &&
                _preview.RenderError is null && Math.Abs(revealed.Red - 32) < 3 &&
                Math.Abs(revealed.Green - 176) < 3 && Math.Abs(revealed.Blue - 96) < 3,
                "Column launch reveals the unchanged live backdrop without drawing the poster");
            _engine.Execute(new(ControlAction.LaunchClip, above.Id, 0));
            Check((await _preview.ProbeAsync()).Red > 180 && !above.Muted && above.Opacity == 1,
                "The next clip can cover the backdrop without resetting a fader");

            _engine.SetPerformanceLocked(false);
            SetInspectorWidth(NarrowInspector);
            OpenBrowser(MediaPanel.Place.Generators);
            _browser.GeneratorFilter.SelectedIndex = (int)GeneratorBrowser.Filter.Tools;
            var grid = _browser.Sources;
            var index = grid.Tiles.ToList().FindIndex(t => t.Name == GeneratorCatalog.Blank);
            Check(index >= 0 && !_browser.Compare.IsEnabled && _browser.ComparisonSources().Length == 0,
                "The transparent source appears in Tools and stays out of animated comparisons");
            grid.Select(index);
            await AwaitGroupLayout(() => _browser.VisiblePosters.Any(c => GeneratorCatalog.IsBlank(c)) &&
                _browser.VisiblePosters.All(c => _thumbnails.Get(c.Id) is not null), "blank and color posters");
            await SmokeCapture(_browser, Path.Combine(directory, "blank-clip.png"));
        }
        finally
        {
            _engine.SetPerformanceLocked(false);
            _browser.GeneratorFilter.SelectedIndex = state.Filter;
            _inspector.SelectedIndex = state.Tab;
            SetInspectorWidth(state._inspectorWidth);
            _engine.Load(original);
            if (_engine.Find(state._selectedLayer) is not null) Select(state._selectedLayer, state._selectedSlot, false);
            _engine.SetPerformanceLocked(state.PerformanceLocked);
            _dirty = state._dirty;
        }
    }
}
