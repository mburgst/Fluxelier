using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyShortcuts(Dictionary<string, object> checks, string directory)
    {
        void Check(bool ok, string name)
        {
            if (!ok) throw new IOException($"Keyboard shortcuts: {name}. Window: {_shortcutsWindow?.ClientSize}.");
            checks[name] = true;
        }

        async Task WaitFor(Func<bool> ready, string name)
        {
            for (var attempt = 0; attempt < 160 && !ready(); attempt++) await Task.Delay(25);
            Check(ready(), name);
        }

        static MidiMessage Press(Key key, bool shift = false) => KeyboardControl.Message((int)key, shift, false, false, true);
        var locked = _engine.PerformanceLocked;
        try
        {
            _engine.SetPerformanceLocked(false);
            var fixture = new MixerEngine();
            fixture.SeedDemo();
            _engine.Load(fixture.Project);
            var layer = _engine.Project.Layers[0];
            var clip = layer.Clips[0]!;
            var launch = new ControlTarget(ControlAction.LaunchClip, layer.Id, 0);
            Check(_engine.RenameClip(layer.Id, clip.Id, "Night Bloom") &&
                _engine.Bind(Press(Key.D1), launch) &&
                _engine.Bind(Press(Key.G, shift: true), new(ControlAction.CueGo)) &&
                _engine.Bind(new("Fixture pads", MidiMessageKind.Note, 0, 7, 127), new(ControlAction.NextBank)),
                "Shortcut fixture mixes two learned keys with a hardware-only binding");
            _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
            _engine.SetPerformanceLocked(true);
            var active = layer.ActiveClip;
            var before = (_engine.UndoCount, _revision, _dirty, _engine.Project.Blackout);
            SmokeKey(this, Key.F1);
            var window = _shortcutsWindow ?? throw new IOException("F1 did not open the shortcut reference.");
            var search = window.GetVisualDescendants().OfType<TextBox>().Single();
            var learned = window.GetVisualDescendants().OfType<CheckBox>().Single();
            var close = SmokeButton(window, "Close");
            TextBlock? Label(string text) => window.GetVisualDescendants().OfType<TextBlock>()
                .FirstOrDefault(block => block.Text == text && block.IsEffectivelyVisible);
            double X(string title) => Label(title)?.TranslatePoint(default, window)?.X ?? double.NaN;

            await WaitFor(() => X("Clip matrix") - X("Live") > 300 && FitsIn(search, window) && FitsIn(close, window),
                "Wide shortcut reference has two columns with search and Close in view");
            Check(Label("1") is not null && Label("Shift+G") is not null && Label(_engine.DescribeMidiTarget(launch)) is not null &&
                Label("Next clip bank") is null && Label("Ctrl+Space") is not null, "F1 shows key destinations and omits the MIDI-only pad");
            await SmokeCapture(window, Path.Combine(directory, "shortcuts.png"));
            checks["shortcuts.png"] = "shortcuts.png";

            search.Text = "bloom   LEARNED night";
            Check(Label("1") is not null && Label("Shift+G") is null && Label("Live") is null,
                "Shortcut search matches the key group and clip name in any word order");
            SmokeKey(search, Key.D1, PhysicalKey.Digit1);
            SmokeKey(search, Key.D1, PhysicalKey.Digit1, down: false);
            search.Text = "preview MEDIA";
            Check(Label("Media") is not null && Label("Space") is not null && Label("Clip matrix") is null && Label("Ctrl+Space") is null,
                "Media shortcuts distinguish source preview from matrix and live actions");
            search.Text = "no-such-command";
            Check(window.GetVisualDescendants().OfType<TextBlock>().Any(label => label.IsEffectivelyVisible &&
                label.Text?.StartsWith("No matching shortcuts", StringComparison.Ordinal) == true), "An empty shortcut search offers a way back");
            SmokeKey(search, Key.Escape);
            Check(window.IsVisible && string.IsNullOrEmpty(search.Text) && Label("Live") is not null, "Escape clears the shortcut search before closing");
            window.Width = 520;
            window.Height = 520;
            await WaitFor(() => window.ClientSize.Width <= 521 && Math.Abs(X("Live") - X("Clip matrix")) < 1 &&
                new Control[] { search, learned, close, SmokeButton(window, "Clear") }.All(control => FitsIn(control, window)),
                "Narrow shortcut reference stacks sections and keeps its controls visible");
            await SmokeCapture(window, Path.Combine(directory, "shortcuts-compact.png"));
            checks["shortcuts-compact.png"] = "shortcuts-compact.png";
            learned.IsChecked = true;
            Check(Label("Shift+G") is not null && Label("Media") is null && active is not null && ReferenceEquals(active, layer.ActiveClip) &&
                _engine.PerformanceLocked && before == (_engine.UndoCount, _revision, _dirty, _engine.Project.Blackout),
                "Filtering learned keys preserves the lock, active clip, blackout and edit state");

            _engine.SetPerformanceLocked(false);
            _engine.RenameClip(layer.Id, clip.Id, "New destination");
            await WaitFor(() => Label(_engine.DescribeMidiTarget(launch)) is not null && clip.Name == "New destination",
                "The open reference follows a renamed clip");
            foreach (var key in new[] { Key.A, Key.B, Key.C, Key.D, Key.E, Key.F, Key.H })
                _engine.Bind(Press(key), new(ControlAction.TapTempo));
            var next = SmokeButton(window, "Next");
            await WaitFor(() => next.IsEffectivelyVisible && next.IsEnabled && FitsIn(next, window), "A long learned list has reachable page controls");
            SmokeClick(next);
            Check(Label("Shift+G") is not null && !next.IsEnabled && Label("1") is null, "Next shows the remaining learned keys");
            _engine.Load(new MixerEngine().Project);
            await WaitFor(() => Label("Shift+G") is null && !next.IsEffectivelyVisible &&
                window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.IsEffectivelyVisible && text.Text?.StartsWith("No keys learned", StringComparison.Ordinal) == true),
                "Replacing the set removes old shortcut destinations while the window is open");
            SmokeKey(search, Key.Escape);
            SmokeKey(search, Key.Escape);
            Check(_shortcutsWindow is null, "Escape clears Learned only and closes the unfiltered reference");
        }
        finally
        {
            _shortcutsWindow?.Close();
            _engine.SetPerformanceLocked(locked);
        }
    }
}
