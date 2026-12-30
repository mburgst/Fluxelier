using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    /// <summary>Bent slices in two GL contexts, then the editor with its draft on an open output.</summary>
    private async Task VerifyCurvedMapping(Dictionary<string, object> checks, string directory)
    {
        void Check(bool passed, string label, object? detail = null)
        {
            if (!passed) throw new IOException($"Curved mapping: {label} {detail}");
            checks[label] = true;
        }
        async Task Pixel(MixerSurface surface, double x, double y, double red, double green, string label)
        {
            FrameProbe? probe = null;
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 5000; await Task.Delay(40))
            {
                probe = await surface.ProbeAtAsync(x, y);
                if (Math.Abs(probe.Red - red * 255) < 6 && Math.Abs(probe.Green - green * 255) < 6 && probe.Blue < 6) break;
            }
            Check(surface.RenderError is null && Math.Abs(probe!.Red - red * 255) < 6 && Math.Abs(probe.Green - green * 255) < 6 && probe.Blue < 6, label,
                $"{probe} {surface.RenderError}");
        }

        // Red shows the place across, green the place from the top.
        var path = Path.Combine(directory, "output-gradient.frag");
        await File.WriteAllTextAsync(path, "void mainImage(out vec4 c,in vec2 p) { vec2 uv=p/iResolution.xy; c=vec4(uv.x,1.-uv.y,0.,1.); }");
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, MediaImport.FromFile(path));
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        await using var media = new MediaPool();
        var profile = new OutputProfile { Width = 320, Height = 180 };
        var first = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 320, Height = 180, OutputProfileId = profile.Id };
        var second = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 640, Height = 360, OutputProfileId = profile.Id };
        var window = new Window { Width = 1000, Height = 410, Content = Ui.Row(first, second) };
        void Slice(OutputSlice slice, OutputCalibration? matching = null)
        {
            profile = profile with { Slices = [slice], Calibration = matching ?? new() };
            engine.ApplyOutputs(engine.Project, engine.Project.Outputs, new() { Enabled = true, CanvasWidth = 640, CanvasHeight = 360, Profiles = [profile] });
        }
        // The middle of the upper edge comes down by 40 %. A curve is there at 30 % after a quarter of the width, a fold at 20 %.
        var pillar = OutputMesh.Flat(3, 2).Move(1, new(.5, .4));
        Slice(new() { Mesh = pillar });
        window.Show(this);
        try
        {
            await Pixel(first, .5, .7, .5, .5, "A curve moves the middle of its slice");
            await Pixel(first, .25, .65, .25, .5, "A curve is round between its points");
            await Pixel(first, .5, .25, 0, 0, "Outside the curve the output is black");
            await Pixel(second, .25, .65, .25, .5, "A second output draws the same curve");
            var dense = new OutputSlice { Mesh = pillar.Resample(24, 24) };
            Slice(dense);
            await Pixel(first, .25, .65, .25, .5, "A 24 by 24 surface retains the pillar curve");
            await Pixel(second, .5, .7, .5, .5, "A second context follows the dense grid");
            var meshes = first.MeshBuildCount;
            Slice(dense with { FlipX = true });
            await Pixel(first, .25, .65, .75, .5, "Dense slice flips are shader state");
            Check(first.MeshBuildCount == meshes, "Changing the crop orientation reuses the control net and vertex buffer");
            Slice(new() { Mesh = pillar with { Smooth = false } });
            await Pixel(first, .25, .6, .25, .5, "Without Smooth the curve is a fold");
            Slice(new() { Mesh = pillar, Mask = new([new(0, 0), new(.5, 0), new(.5, 1), new(0, 1)]) });
            await Pixel(first, .75, .65, 0, 0, "A mask cuts a curved slice in output coordinates");
            await Pixel(first, .25, .65, .25, .5, "Inside the mask the curve stays");
            Slice(new() { Mesh = pillar }, new() { Left = .5 });
            await Pixel(first, .25, .65, .125, .25, "Soft edges belong to the output, not to the curve");
            foreach (var slice in new[]
            {
                new OutputSlice { Destination = new() { TopLeft = new(.3, .1), TopRight = new(.7, .2), BottomRight = new(1, .9), BottomLeft = new(0, 1) } },
                new OutputSlice { QuarterTurns = 1, FlipX = true, Fit = OutputFit.Fit, Source = new(.1, .2, .7, .6) }
            })
            {
                Slice(slice);
                await Task.Delay(150);
                var flat = await first.CaptureOutputAsync(320, 180, CancellationToken.None);
                Slice(slice with { Mesh = OutputMesh.Flat(5, 4) });
                await Task.Delay(150);
                var mesh = await first.CaptureOutputAsync(320, 180, CancellationToken.None);
                // Edges can fall on either side of a pixel.
                var different = flat.Rgb.Zip(mesh.Rgb).Count(pair => Math.Abs(pair.First - pair.Second) > 3);
                Check(different < flat.Rgb.Length / 100, "A flat mesh draws the same picture as the slice without one", different);
                Slice(slice with { Mesh = OutputMesh.Flat(24, 24) });
                await Task.Delay(150);
                var fine = await first.CaptureOutputAsync(320, 180, CancellationToken.None);
                var changed = flat.Rgb.Zip(fine.Rgb).Count(pair => Math.Abs(pair.First - pair.Second) > 3);
                Check(changed < flat.Rgb.Length / 100, $"The maximum mesh preserves flat mapping at rotation {slice.QuarterTurns}", changed);
            }
        }
        finally { engine.StopAll(); window.Close(); }

        var fixture = new MixerEngine();
        fixture.SetClip(fixture.Project.Layers[0].Id, 0, MediaImport.FromFile(path));
        var screen = new OutputProfile { Name = "Pillar" };
        fixture.ApplyOutputs(fixture.Project, fixture.Project.Outputs, new() { Enabled = true, Profiles = [screen] });
        fixture.ClearHistory();
        CloseOutputs();
        _engine.Load(fixture.Project);
        _engine.Execute(new(ControlAction.LaunchClip, _engine.Project.Layers[0].Id));
        Check(ShowProfileOutput(screen.Id, 0, false).Contains("on display"), "The output of the pillar opens");
        OpenOutputMapping();
        var editor = _outputEditor!;
        await Task.Delay(200);
        editor.Curve.SelectedItem = "3 × 2";
        const int middle = 4 + 1;
        Check(editor.Draft.Profiles[0].Slices[0].Mesh is { Columns: 3, Rows: 2 } && editor.Warp.MoveHandle(middle, new(.5, .4)) &&
            editor.Draft.Profiles[0].Slices[0].Mesh!.Points[1] == new OutputPoint(.5, .4), "Dragging a point bends the draft");
        await Pixel(_outputSurface!, .5, .7, .5, .7, "The output keeps the applied shape");
        editor.ShowOnOutputs.IsChecked = true;
        await Pixel(_outputSurface!, .5, .7, .5, .5, "The output follows the draft while it is shown there");
        Check(_engine.Project.Outputs.Profiles[0].Slices[0].Mesh is null && _engine.UndoCount == 0, "Showing the draft does not change the set");
        editor.Warp.Selected = middle;
        editor.Warp.Focus();
        SmokeKey(editor.Warp, Key.Down, modifiers: KeyModifiers.Shift);
        SmokeKey(editor.Warp, Key.Right);
        var nudged = editor.Draft.Profiles[0].Slices[0].Mesh!.Points[1];
        Check(Math.Abs(nudged.X - .5 - 1d / 1920) < 1e-9 && Math.Abs(nudged.Y - .4 - 10d / 1080) < 1e-9, "Arrow keys move a point by pixels", nudged);
        editor.Warp.MoveHandle(middle, new(.5, .4));
        var small = editor.Warp.Bounds.Height;
        editor.LargePreview.IsChecked = true;
        await Task.Delay(200);
        Check(editor.Warp.Bounds.Height > 2 * small && !editor.Tabs.IsVisible, "The large preview takes the place of the settings", editor.Warp.Bounds);
        await SmokeCapture(editor, Path.Combine(directory, "curved-mapping-large.png"));
        editor.LargePreview.IsChecked = false;
        await Task.Delay(200);
        Check(Math.Abs(editor.Warp.Bounds.Height - small) < 1 && editor.Tabs.IsVisible, "They come back afterwards", editor.Warp.Bounds);
        await SmokeCapture(editor, Path.Combine(directory, "curved-mapping.png"));
        checks["Curved mapping screenshot"] = "curved-mapping.png";
        editor.Curve.SelectedItem = "5 × 5";
        Check(editor.Draft.Profiles[0].Slices[0].Mesh is { Columns: 5, Rows: 5 } finer && Math.Abs(finer.Points[1].Y - .3) < 1e-9, "More points keep the shape");
        editor.Curve.SelectedItem = "24 × 24";
        var denseDraft = editor.Draft;
        var grid = denseDraft.Profiles[0].Slices[0].Mesh!;
        Check(grid is { Columns: 24, Rows: 24 } && grid.Points.Length == 576 && editor.Warp.Selected == -1,
            "Increasing the curve density clears the previous handle selection");
        editor.PointColumn.SelectedIndex = 8;
        editor.PointRow.SelectedIndex = 10;
        Check(editor.Warp.SelectedPoint == 10 * 24 + 8, "The column and row selectors find an exact point in a dense mesh");
        editor.LargePreview.IsChecked = true;
        await Task.Delay(160);
        editor.Warp.Focus();
        SmokeKey(editor.Warp, Key.Home);
        Check(editor.Warp.Selected == 0, "Home selects the destination corner");
        SmokeKey(editor.Warp, Key.Right, modifiers: KeyModifiers.Control);
        Check(editor.Warp.SelectedPoint == 1, "Keyboard navigation includes edge points");
        SmokeKey(editor.Warp, Key.End);
        Check(editor.Warp.Selected == 2, "End selects the last corner");
        SmokeKey(editor.Warp, Key.Home, modifiers: KeyModifiers.Control);
        SmokeKey(editor.Warp, Key.Up, modifiers: KeyModifiers.Control);
        const int chosen = 11 * 24 + 12;
        Check(editor.Warp.SelectedPoint == chosen && editor.PointHint.Text?.Contains("Column 13 · Row 12") == true &&
            ReferenceEquals(denseDraft, editor.Draft), "Keyboard navigation follows rows without editing the mesh");
        SmokeKey(editor.Warp, Key.Right, modifiers: KeyModifiers.Shift);
        var moved = editor.Draft.Profiles[0].Slices[0].Mesh!;
        Check(Math.Abs(moved.Points[chosen].X - grid.Points[chosen].X - 10d / screen.Width) < 1e-9 &&
            moved.Points[chosen + 1] == grid.Points[chosen + 1], "Moving the selected knot preserves its neighbor");
        await SmokeCapture(editor, Path.Combine(directory, "dense-mesh-24.png"));
        checks["Dense mapping screenshot"] = "dense-mesh-24.png";
        SmokeKey(editor.Warp, Key.Back);
        var reset = editor.Draft.Profiles[0].Slices[0].Mesh!;
        Check(reset.Points[chosen] == new OutputPoint(12 / 23d, 11 / 23d) && reset.Points[chosen + 1] == grid.Points[chosen + 1] &&
            _engine.Project.Outputs.Profiles[0].Slices[0].Mesh is null && _engine.UndoCount == 0,
            "Backspace resets only the chosen point and the applied profile stays unchanged");
        // Restore the regular curve before testing live draft and Apply at its center.
        editor.Warp.MoveHandle(4 + chosen, grid.Points[chosen]);
        editor.LargePreview.IsChecked = false;
        editor.ShowOnOutputs.IsChecked = false;
        await Pixel(_outputSurface!, .5, .7, .5, .7, "Without it the output returns to the applied shape");
        SmokeClick(editor.ApplyButton);
        await Pixel(_outputSurface!, .5, .7, .5, .5, "Apply bends the output");
        Check(_engine.UndoCount == 1, "The curve is one undo step", _engine.UndoCount);
        editor.ShowOnOutputs.IsChecked = true;
        Check(_engine.Project.Outputs.Profiles[0].Slices[0].Mesh is { Columns: 24, Rows: 24 },
            "Apply persists the full dense mesh");
        editor.Warp.MoveHandle(4 + chosen, new(.5, .5));
        editor.Close();
        await Pixel(_outputSurface!, .5, .7, .5, .5, "Closing the editor takes the draft off the outputs");
        CloseOutputs();
        _engine.StopAll();
        _dirty = false;
    }
}
