using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyAutopilotPasses(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Autopilot pass test failed: " + name);
            checks["Autopilot passes · " + name] = true;
        }
        async Task Wait(Func<bool> ready, string name)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.Elapsed < TimeSpan.FromSeconds(15)) await Task.Delay(20);
            Check(ready(), name);
        }

        var executable = _media.FfmpegPath ?? throw new IOException("The pass test needs an FFmpeg fixture.");
        var path = Path.Combine(directory, "passes-" + Guid.NewGuid().ToString("N") + ".mkv");
        await CreateClipRangeFixture(executable, path);
        var seed = new MixerEngine();
        var row = seed.Project.Layers[0];
        seed.SetClip(row.Id, 0, new() { Name = "Red", Kind = SourceKind.Video, Source = path, Playback = new(0, .95) });
        seed.SetClip(row.Id, 1, new() { Name = "Blue", Kind = SourceKind.Video, Source = path, Playback = new(2, 2.95) });
        _engine.Load(seed.Project);
        var layer = _engine.Project.Layers[0];
        Select(layer.Id, 0, false);
        var popup = _autopilotSettings.Flyout!;
        try
        {
            popup.ShowAt(_autopilotSettings);
            await Wait(() => _autopilotPlan.Bounds.Width > 0, "Plan opens");
            var fields = _autopilotPlan.GetVisualDescendants().OfType<Control>().ToArray();
            var clock = fields.OfType<ComboBox>().Single(box => box.Name == "AutopilotClock");
            var count = fields.OfType<NumericUpDown>().Single(box => box.Name == "AutopilotLength");
            clock.SelectedIndex = (int)AutopilotClock.Passes;
            Check(_engine.Project.Autopilot.Plan is { Clock: AutopilotClock.Passes, Length: 2 } &&
                count.Maximum == AutopilotPlan.MaximumPasses && AutomationProperties.GetName(count) == "Passes",
                "Choosing passes updates the unit, limit and default");
            count.Value = 3;
            Check(_engine.Project.Autopilot.Plan.Length == 3 && fields.OfType<TextBlock>().Any(label =>
                label.IsVisible && label.Text?.Contains("One-shots") == true), "The count and fallback are visible");
            _autopilotColumns.IsChecked = true;
            Check(_engine.Project.Autopilot is { WholeColumns: true, Plan.Clock: AutopilotClock.Beats } && clock.ItemCount == 2,
                "Whole columns exclude individual pass timing");
            _autopilotColumns.IsChecked = false;
            clock.SelectedIndex = (int)AutopilotClock.Passes;
            popup.Hide();
            Select(layer.Id, 0, true);
            _autopilotButton.IsChecked = true;
            bool Shows(string text) => _rowViews[layer.Id].Container.GetVisualDescendants().OfType<TextBlock>()
                .Any(label => label.IsVisible && label.Text == text);
            await Wait(() => layer.ActiveSlot == 0 && Shows("PASS 1/2"), "The first pass is shown on the running row");
            await Wait(() => layer.ActiveSlot == 0 && Shows("PASS 2/2"), "The second pass is shown before the change");
            await Wait(() => layer.ActiveSlot == 1 && Shows("PASS 1/2"), "The count starts again on the next clip");
            _autopilotButton.IsChecked = false;
            Check(!_engine.AutopilotRunning && layer.ActiveSlot == 1, "Turning off the autopilot keeps the playing clip");
        }
        finally
        {
            popup.Hide();
            _engine.StopAll();
        }
    }
}
