using System.Diagnostics;
using Avalonia.Input;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifySliceInputs(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string label)
        {
            if (!success) throw new IOException("Slice input: " + label);
            checks[label] = true;
        }

        var engine = new MixerEngine();
        var project = engine.Project;
        var original = project.Outputs;
        var group = engine.CreateLayerGroup("Stage", firstLayer: project.Layers[0].Id)!;
        await using var pool = new MediaPool();
        OutputConfiguration? shown = null;
        var editor = new OutputMappingWindow(engine, pool, Stopwatch.StartNew(), () => ["Screen"],
            (_, _, _) => "", (_, _) => { }, config => shown = config) { Width = 1100, Height = 720 };
        editor.Show(this);
        try
        {
            if (Program.SmokeScope == "slice-routing") await VerifyCompactOutputMappingLayout(editor, checks, directory);
            editor.SetDraft(original with { Enabled = true });
            await AwaitGroupLayout(() => editor.SliceInput.Bounds.Height >= 40, "the slice input selector");
            var split = SmokeButton(editor, "Split L/R");
            Check(FitsIn(split, editor) && FitsIn(editor.SliceInput, editor) && split.Focus(NavigationMethod.Tab) &&
                editor.SliceInput.Focus(NavigationMethod.Tab), "Split and input controls accept keyboard focus at 1100 by 720");
            SmokeClick(split);
            editor.SliceInput.SelectedIndex = 2;
            var halves = editor.Draft.Profiles[0].Slices;
            Check(halves.Length == 2 && halves[0].Id != halves[1].Id && halves[0].Destination.TopRight.X == .5 &&
                halves[1].Destination.TopLeft.X == .5 && halves[0].Input == OutputSliceSource.Profile &&
                halves[1].Input == OutputSliceSource.Group && halves[1].InputId == group.Id &&
                shown is null && ReferenceEquals(original, project.Outputs), "Split selects the right half and changes only the draft");
            await SmokeCapture(editor, Path.Combine(directory, "output-slice-inputs.png"));
            checks["output-slice-inputs.png"] = "output-slice-inputs.png";
            Check(editor.Warp.PickSlice(new(.25, .4)) && editor.SliceInput.SelectedIndex == 0 &&
                editor.Warp.PickSlice(new(.75, .4)) && editor.SliceInput.SelectedIndex == 2 &&
                !editor.Warp.PickSlice(new(.75, .4)), "The preview changes slice without changing its input");
            editor.ShowOnOutputs.IsChecked = true;
            Check(shown?.Profiles[0].Slices[1].InputId == group.Id, "Show draft previews per-slice inputs explicitly");
            editor.ShowOnOutputs.IsChecked = false;
            engine.DissolveLayerGroup(group.Id);
            Check(editor.SliceInput.SelectedItem?.ToString()?.Contains("Missing group") == true &&
                editor.Draft.Profiles[0].Slices[1].InputId == group.Id, "A deleted group stays visible as a missing slice input");
            editor.SliceInput.SelectedIndex = 2;
            var edits = engine.UndoCount;
            SmokeClick(editor.ApplyButton);
            Check(project.Outputs.Profiles[0].Slices[1].InputId == project.Layers[0].Id &&
                engine.UndoCount == edits + 1 && shown is null, "Reassigning and applying both halves takes one edit");
            Check(editor.RevealSlice(halves[0].Id) && editor.SliceInput.SelectedIndex == 0 &&
                editor.RevealSlice(halves[1].Id) && editor.SliceInput.SelectedIndex == 2, "A readiness link selects the exact applied slice");
            engine.Undo();
            Check(ReferenceEquals(project.Outputs, original), "Undo restores the unsplit projection");
        }
        finally { editor.Close(); }
    }
}
