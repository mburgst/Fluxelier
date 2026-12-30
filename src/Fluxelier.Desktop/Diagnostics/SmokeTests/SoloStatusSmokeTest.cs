using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifySoloStatus(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string label)
        {
            if (!success) throw new IOException("Solo status · " + label);
            checks.Add("Solo status · " + label, true);
        }

        var original = _engine.Project;
        var state = (WindowState, Width, Height, _selectedLayer, _selectedSlot, _matrixOffset, _dirty,
            _engine.PerformanceLocked, _compactMatrix.IsChecked);
        var fixture = new MixerEngine();
        fixture.SeedDemo();
        var rows = fixture.Project.Layers;
        var labels = new[] { "Back wall", "Orbits", "Grid", "Highlights" };
        fixture.Project.Name = "Stage rehearsal";
        for (var row = 0; row < labels.Length; row++)
        {
            rows[row].Name = labels[row];
            if (row == 0) continue;
            for (var slot = 0; slot < 4; slot++)
            {
                var source = GeneratorCatalog.StarterNames[(row * 2 + slot) % 8];
                fixture.SetClip(rows[row].Id, slot, new() { Name = source, Source = source, Kind = SourceKind.Generator });
            }
        }
        var parent = fixture.CreateLayerGroup("Stage")!;
        var child = fixture.CreateLayerGroup("Light", parent.Id, rows[1].Id)!;
        var muted = fixture.CreateLayerGroup("Top", firstLayer: rows[3].Id)!;
        bool RowShows(int index, string title) => _rowViews[rows[index].Id].Container.GetVisualDescendants()
            .OfType<TextBlock>().Any(label => label.IsEffectivelyVisible && label.Text == title);

        try
        {
            _engine.SetPerformanceLocked(false);
            _compactMatrix.IsChecked = false;
            WindowState = WindowState.Normal;
            (Width, Height) = (1280, 800);
            _engine.Load(fixture.Project);
            Select(rows[0].Id, 0, true);
            for (var i = 1; i < labels.Length; i++) _engine.Execute(new(ControlAction.LaunchClip, rows[i].Id, i));
            _engine.MixLayerGroup(muted.Id, muted: true);
            _engine.MixLayerGroup(child.Id, opacity: .65);
            _engine.SetPerformanceLocked(true);
            Check(!_clearSolos.IsVisible && !Commands().Any(command => command.Name == "Clear all solos"),
                "No inactive clear command");
            _engine.MixLayerGroup(parent.Id, solo: true);
            _engine.ToggleSolo(rows[2].Id);
            await AwaitGroupLayout(() => FitsIn(_clearSolos, this) && _clearSolos.Bounds.Width > 0 &&
                Math.Abs(ClientSize.Width - 1280) < 2, "the solo status in the layer heading");
            Check(_clearSolos.IsEnabled && _clearSolos.Content is "Solo 2  ×" &&
                AutomationProperties.GetName(_clearSolos) == "Clear all solos", "Two live switches under edit lock");
            var tip = ToolTip.GetTip(_clearSolos) as string;
            Check(tip?.Contains("Group · Stage") == true && tip.Contains("Layer · Grid"), "Active layer and parent group are named");
            Check(RowShows(0, "HIDDEN BY SOLO") && RowShows(3, "GROUP MUTED") && !_engine.Project.Hides(rows[1]),
                "A muted group stays distinct from a solo exclusion");
            await AwaitGroupLayout(() => _thumbnails.Get(rows[0].Clips[0]!.Id) is not null, "the first solo matrix poster");
            await SmokeCapture((Grid)_matrixScroll.Parent!, Path.Combine(directory, "matrix-solo.png"));
            var before = (rows[0].PlaybackRevision, rows[0].ActiveClip, _engine.UndoCount);
            SmokeClick(_clearSolos);
            Check(!_clearSolos.IsVisible && !_engine.Project.Hides(rows[0]) && _engine.Project.Hides(rows[3]) &&
                child.Opacity == .65 && muted.Muted && _engine.PerformanceLocked, "One click restores the mix and keeps mutes and levels");
            Check(before == (rows[0].PlaybackRevision, rows[0].ActiveClip, _engine.UndoCount),
                "Clearing keeps the live clip, revision and history");
            _engine.ToggleSolo(rows[0].Id);
            _compactMatrix.IsChecked = true;
            (Width, Height) = (1100, 720);
            await AwaitGroupLayout(() => Math.Abs(ClientSize.Width - 1100) < 2 && FitsIn(_clearSolos, this),
                "the compact solo action");
            Check(_clearSolos.Focus(NavigationMethod.Tab) && RowShows(1, "HIDDEN"), "Keyboard access in compact mode");
            Commands().Single(command => command.Name == "Clear all solos").Run();
            Check(!_clearSolos.IsVisible && !rows[0].Solo, "Command search restores the mix");
            _compactMatrix.IsChecked = false;
            _engine.MixLayerGroup(parent.Id, opacity: 0);
            Check(RowShows(1, "GROUP AT 0%"), "A zero parent fader explains the hidden child");
        }
        finally
        {
            _engine.SetPerformanceLocked(false);
            _compactMatrix.IsChecked = state.IsChecked;
            _engine.Load(original);
            Select(state._selectedLayer, state._selectedSlot, false);
            ScrollMatrixTo(state._matrixOffset);
            _dirty = state._dirty;
            _engine.SetPerformanceLocked(state.PerformanceLocked);
            (Width, Height, WindowState) = (state.Width, state.Height, state.WindowState);
            Refresh();
        }
    }
}
