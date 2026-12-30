using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyMatrixOverview(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Matrix overview: " + name);
            checks["Matrix overview · " + name] = true;
        }

        var original = _engine.Project;
        var state = (WindowState, Width, Height, _selectedLayer, _selectedSlot, _matrixOffset, _dirty, _engine.PerformanceLocked);
        var fixture = new MixerEngine();
        while (fixture.AddClipBank(false)) { }
        var layers = fixture.Project.Layers;
        var last = layers[^1];
        var names = new[] { "Opener", "Pulse", "Prism", "Neon", "Wave", "Glow", "Strobe", "Finale" };
        var labels = new[] { "Back wall", "Rhythm", "Shapes", "Textures", "Light", "Accents", "Overlays", "Titles" };
        for (var row = 0; row < layers.Count; row++)
        {
            layers[row].Name = labels[row];
            for (var slot = 0; slot < 64; slot++)
                if (slot is 0 or 63 || (slot + row * 3) % 7 < 2)
                    fixture.SetClip(layers[row].Id, slot, new()
                    {
                        Name = names[slot % 8] + " " + (row + 1), Kind = SourceKind.Generator, Source = "Rings"
                    });
        }
        fixture.Project.MatrixGroups = [new(Guid.NewGuid(), "Encore", 60, 63, "#7996B5")];
        try
        {
            _engine.SetPerformanceLocked(false);
            WindowState = WindowState.Normal;
            (Width, Height) = (1100, 720);
            _engine.Load(fixture.Project);
            Select(layers[0].Id, 0, true);
            _engine.Execute(new(ControlAction.LaunchClip, layers[2].Id, 63));
            _engine.Execute(new(ControlAction.PauseLayer, layers[2].Id));
            _engine.Execute(new(ControlAction.LaunchClip, layers[5].Id, 63));
            _engine.SetTempo(60);
            _engine.SetLaunchQuantization(LaunchQuantization.FourBars);
            _engine.SynchronizeBeat();
            _engine.Execute(new(ControlAction.LaunchClip, last.Id, 63));
            _engine.SetPerformanceLocked(true);
            var expected = last.Clips[63];
            var queued = _engine.QueuedFor(last.Id);
            var revision = layers[0].PlaybackRevision;
            var before = (_revision, _dirty, _engine.UndoCount);
            _findMatrixClipButton.Focus(NavigationMethod.Tab);
            SmokeKey(_findMatrixClipButton, Key.F, modifiers: KeyModifiers.Control | KeyModifiers.Shift);
            await AwaitGroupLayout(() => _overview?.IsVisible == true, "the matrix overview");
            var window = _overview!;
            SmokeClick(window.Bank(7));
            await AwaitGroupLayout(() => window.Tile(7, 7).Bounds.Height > 0, "bank eight");
            Check(_matrixOffset == 0 && _engine.Project.SlotBank == 0 && _selectedSlot == 0,
                "Browsing keeps the matrix view, selected slot and APC assignment");
            Check(queued is not null && AutomationProperties.GetName(window.Tile(7, 7))!.Contains("QUEUED") &&
                AutomationProperties.GetName(window.Tile(2, 7))!.Contains("PAUSED") &&
                AutomationProperties.GetName(window.Tile(5, 7))!.Contains("LIVE"), "Shows playing, paused and pending clips");
            await SmokeCapture(window, Path.Combine(directory, "matrix-overview.png"));
            checks["matrix-overview.png"] = "matrix-overview.png";
            window.Width = 820;
            await AwaitGroupLayout(() => Math.Abs(window.ClientSize.Width - 820) < 2, "the narrow bank navigator");
            Check(window.Bank(7).Bounds.Width >= 80 && window.Tile(7, 7).Bounds.Width >= 70 &&
                window.Tile(7, 7).Bounds.Height >= 40, "Banks and slots remain usable on a narrow display");
            SmokeClick(window.Active);
            Check(window.Tile(0, 0).IsFocused, "Active focuses a running clip across banks");
            SmokeKey(window.Tile(0, 0), Key.D8);
            Check(window.Tile(0, 0).IsFocused && AutomationProperties.GetName(window.Tile(0, 0))!.Contains("57"),
                "Digit eight browses columns 57 to 64");
            SmokeKey(window.Tile(0, 0), Key.Left);
            Check(window.Tile(0, 7).IsFocused && AutomationProperties.GetName(window.Tile(0, 7))!.Contains("56"),
                "Arrow keys cross a bank boundary");
            SmokeClick(window.Queued);
            Check(window.Tile(7, 7).IsFocused, "Queued focuses the exact pending placement");
            SmokeClick(window.Tile(7, 7));
            Check(_overview is null && _selectedLayer == last.Id && _selectedSlot == 63 &&
                ReferenceEquals(SelectedClip, expected) && _matrixOffset == 56 && _engine.Project.SlotBank == 0,
                "Reveal reaches slot 64 without reassigning the controller");
            Check(before == (_revision, _dirty, _engine.UndoCount) && _engine.QueuedFor(last.Id) == queued &&
                last.ActiveClip is null && layers[0].PlaybackRevision == revision, "Reveal preserves live playback, queue and edit history");
            OpenMatrixOverview();
            window = _overview!;
            _engine.CancelQueuedLaunches();
            await AwaitGroupLayout(() => !window.Queued.IsEnabled, "removing a cancelled launch from the overview");
            Check(!AutomationProperties.GetName(window.Tile(7, 7))!.Contains("QUEUED"),
                "Cancellation clears the queue marker while the window remains open");
            window.Close();
            _engine.SetPerformanceLocked(false);
            OpenMatrixOverview();
            window = _overview!;
            var stale = window.Tile(7, 7);
            _engine.SetClip(last.Id, 63, null);
            SmokeClick(stale);
            Check(ReferenceEquals(window, _overview) && _engine.Project.SlotBank == 0,
                "A changed placement cannot be revealed from stale data");
            SmokeClick(window.Bank(3));
            SmokeClick(SmokeButton(window, "Assign APC to bank 4"));
            Check(_engine.Project.SlotBank == 3 && _matrixOffset == 24 && layers[0].PlaybackRevision == revision,
                "Only the explicit APC action maps the pads");
            _engine.Load(new MixerEngine().Project);
            await AwaitGroupLayout(() => _overview is null, "closing the old overview after set replacement");
            OpenMatrixOverview();
            Check(_overview is { Active.IsEnabled: false, Queued.IsEnabled: false }, "One empty bank needs no live navigation");
            SmokeKey(_overview!, Key.Escape);
            Check(_overview is null, "Escape closes the overview");

            // Older sets may have a partial last bank.
            var shortSet = new MixerEngine().Project;
            foreach (var row in shortSet.Layers) row.Clips.Add(null);
            _engine.Load(shortSet);
            OpenMatrixOverview();
            window = _overview!;
            SmokeClick(window.Bank(1));
            Check(window.Tile(0, 0).IsVisible && !window.Tile(0, 1).IsVisible &&
                !window.GetVisualDescendants().OfType<TextBlock>().Any(label => label.IsEffectivelyVisible && label.Text == "10"),
                "A partial bank offers only real columns");
            SmokeClick(window.Tile(0, 0));
            Check(_selectedSlot == 8 && _matrixOffset == 1 && _engine.Project.SlotBank == 0 &&
                _engine.Project.Layers[0].ActiveClip is null, "Reveal selects an empty slot without launching");
        }
        finally
        {
            _overview?.Close();
            _engine.SetPerformanceLocked(false);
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
