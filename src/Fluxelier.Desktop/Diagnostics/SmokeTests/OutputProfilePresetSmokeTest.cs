using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyOutputProfilePresets(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string label)
        {
            if (!success) throw new IOException("Output preset: " + label);
            checks[label] = true;
        }

        var engine = new MixerEngine();
        await using var media = new MediaPool();
        var local = new OutputProfile
        {
            Name = "Stage left", UseSelectedLayers = true, LayerIds = [engine.Project.Layers[0].Id, Guid.NewGuid()],
            Slices = [new() { Input = OutputSliceSource.Layer, InputId = engine.Project.Layers[1].Id }]
        };
        var original = new OutputConfiguration { Enabled = true, Profiles = [local] };
        engine.ApplyOutputs(engine.Project, engine.Project.Outputs, original);
        engine.ClearHistory();
        OutputConfiguration? output = null;
        var editor = new OutputMappingWindow(engine, media, Stopwatch.StartNew(), () => ["Test screen"],
            (_, _, _) => throw new InvalidOperationException("Presets must not open a display."), (_, _) => { }, value => output = value)
        {
            Width = 1100, Height = 720
        };
        var path = Path.Combine(directory, "pillar" + OutputProfilePreset.Extension);
        async Task<(Task Pending, QuestionWindow Window)> Review()
        {
            var pending = editor.LoadProfilePreset(path);
            for (var timer = Stopwatch.StartNew(); timer.ElapsedMilliseconds < 5000 && !pending.IsCompleted; await Task.Delay(25))
                if (editor.OwnedWindows.OfType<QuestionWindow>().SingleOrDefault() is { } window)
                {
                    await Task.Delay(80);
                    return (pending, window);
                }
            throw new IOException("Output preset review did not open. " + editor.Status.Text);
        }
        editor.Show(this);
        try
        {
            await Task.Delay(100);
            var button = SmokeButton(editor, "Presets…");
            Check(button.Flyout is Flyout && button.Bounds.Height >= 40 && FitsIn(button, editor),
                "Output presets are reachable on a 1100 by 720 desk");
            var source = new OutputProfile
            {
                Name = "Projector", Width = 1280, Height = 800, Calibration = new() { Left = .2, Red = .9 },
                Slices = [new() { Name = "Pillar", Mesh = OutputMesh.Flat(3, 2), Input = OutputSliceSource.Program }, new()]
            };
            editor.SetDraft(original with { Profiles = [source] });
            await editor.SaveProfilePreset("Lobby pillar", path);
            Check(File.Exists(path) && ReferenceEquals(original, engine.Project.Outputs) && engine.UndoCount == 0,
                "Saving a draft as an output preset leaves session and history unchanged");
            editor.SetDraft(original);
            var (cancel, review) = await Review();
            var summary = string.Join(" ", review.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text));
            Check(summary.Contains("Lobby pillar") && summary.Contains("Stage left") && summary.Contains("Add 1 slice") &&
                summary.Contains("No source IDs") && summary.Contains("Missing or empty local inputs (1)") &&
                ReferenceEquals(editor.Draft, original),
                "Output preset review explains target, extra slices and missing local inputs before edits");
            await SmokeCapture(review, Path.Combine(directory, "output-preset-review.png"));
            SmokeClick(SmokeButton(review, "Cancel"));
            await cancel;
            Check(ReferenceEquals(editor.Draft, original) && output is null, "Cancelling an output preset leaves the draft alone");

            var (stale, staleReview) = await Review();
            engine.SetPerformanceLocked(true);
            engine.SetPerformanceLocked(false);
            SmokeClick(SmokeButton(staleReview, "Load into draft"));
            await stale;
            Check(ReferenceEquals(editor.Draft, original) && engine.UndoCount == 0,
                "A performance lock cycle invalidates an open output preset review");

            editor.ShowOnOutputs.IsChecked = true;
            var (load, confirm) = await Review();
            Check(confirm.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text?.Contains("immediately") == true),
                "Output preset review warns when open displays follow the draft");
            SmokeClick(SmokeButton(confirm, "Load into draft"));
            await load;
            var result = editor.Draft.Profiles[0];
            Check(ReferenceEquals(original, engine.Project.Outputs) && engine.UndoCount == 0 && result.Id == local.Id &&
                result.Name == local.Name && result.LayerIds.SequenceEqual(local.LayerIds) && result.Slices.Length == 2 &&
                result.Slices[0].Id == local.Slices[0].Id && result.Slices[0].InputId == local.Slices[0].InputId &&
                result.Slices[1].Input == OutputSliceSource.Profile && result.Slices[0].Mesh is { Columns: 3 } &&
                result.Calibration == source.Calibration && output?.Profiles[0] == result,
                "Output presets update only the preview and draft and keep local inputs in position");
            editor.ShowOnOutputs.IsChecked = false;
            SmokeClick(editor.ApplyButton);
            Check(output is null && engine.UndoCount == 1 && engine.Project.Outputs.Profiles[0] == result,
                "Apply commits the imported screen in a single history step");
            engine.Undo();
            Check(ReferenceEquals(engine.Project.Outputs, original), "Undo restores the original screen and routing after a preset");
        }
        finally { editor.Close(); }
    }
}
