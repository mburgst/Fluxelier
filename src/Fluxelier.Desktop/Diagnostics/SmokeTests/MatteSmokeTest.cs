using System.Diagnostics;
using Avalonia.Controls;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyMattes(Dictionary<string, object> checks, string directory)
    {
        var clock = new BeatTestClock();
        var engine = new MixerEngine(new(8, 8), clock);
        await using var pool = new MediaPool();
        engine.Changed += kind =>
        {
            if (kind is ChangeKind.Playback or ChangeKind.Structure or ChangeKind.PlaybackCompleted)
                pool.Synchronize(engine.Project);
        };
        var surface = new MixerSurface(engine, pool, Stopwatch.StartNew()) { Width = 320, Height = 180 };
        var window = new Window { Width = 340, Height = 200, Content = surface };
        var red = engine.Project.Layers[0];
        var blue = engine.Project.Layers[1];
        var mask = engine.Project.Layers[2];

        async Task<ClipDefinition> Source(string name, string color)
        {
            var path = Path.Combine(directory, $"matte-{name}.frag");
            await File.WriteAllTextAsync(path, $"void mainImage(out vec4 c, in vec2 p) {{ c=vec4({color}); }}");
            return MediaImport.FromFile(path);
        }

        // A green matte can only change the balance between the blue image and
        // the red background. Finding green here would indicate source leakage.
        async Task Expect(string label, int r, int b, double x = .5)
        {
            var sample = await ProbeProgramPicture(surface, x);
            if (surface.RenderError is not null || Math.Abs(sample.Red - r) > 4 || sample.Green > 4 || Math.Abs(sample.Blue - b) > 4)
                throw new IOException($"Matte · {label}. Expected {r}/0/{b}, got {sample}. {surface.RenderError}");
            checks["Matte · " + label] = true;
        }

        window.Show(this);
        try
        {
            engine.SetClip(red.Id, 0, await Source("red", "1.,0.,0.,1."));
            engine.SetClip(blue.Id, 0, await Source("blue", "0.,0.,1.,1."));
            engine.SetClip(mask.Id, 0, await Source("green", "0.,1.,0.,.5"));
            engine.SetClip(mask.Id, 1, await Source("clear", "1.,1.,1.,0."));
            foreach (var layer in new[] { red, blue, mask }) engine.Execute(new(ControlAction.LaunchClip, layer.Id));
            var green = mask.Clips[0]!;
            engine.SetClipBlend(mask.Id, green.Id, BlendMode.AlphaMatte);
            await Expect("Clip alpha cuts the full composition to black", 0, 128);

            var stack = engine.CreateLayerGroup("Blue image", firstLayer: blue.Id)!;
            engine.AssignLayerGroup(mask.Id, stack.Id);
            await Expect("A group matte leaves the outside red background visible", 127, 128);
            engine.SetClipBlend(mask.Id, green.Id, BlendMode.LumaMatte);
            await Expect("Half-transparent green transmits half its luma", 164, 91);
            engine.Execute(new(ControlAction.LayerOpacity, mask.Id), .5);
            await Expect("Layer opacity controls the strength of the mask", 82, 173);
            engine.Execute(new(ControlAction.LayerOpacity, mask.Id), 1);

            engine.SetClipBlend(mask.Id, green.Id, BlendMode.Normal);
            var child = engine.CreateLayerGroup("Cutout", stack.Id, mask.Id)!;
            engine.SetLayerGroupBlend(child.Id, BlendMode.LumaMatte);
            engine.MixLayerGroup(child.Id, opacity: .5);
            await Expect("A nested layer group can be the matte", 82, 173);
            engine.Execute(new(ControlAction.MasterOpacity), .5);
            await Expect("Master follows the finished matte", 41, 86);
            engine.Execute(new(ControlAction.Blackout));
            await Expect("Blackout overrides all matte inputs", 0, 0);
            engine.Execute(new(ControlAction.Blackout));
            engine.Execute(new(ControlAction.MasterOpacity), 1);

            engine.DissolveLayerGroup(child.Id);
            engine.SetClipBlend(mask.Id, green.Id, BlendMode.AlphaMatte);
            engine.SetClipBlend(mask.Id, mask.Clips[1]!.Id, BlendMode.AlphaMatte);
            engine.SetLayerTransitionStyle(mask.Id, TransitionStyle.Push);
            engine.SetLayerTransition(mask.Id, 2);
            engine.Execute(new(ControlAction.LaunchClip, mask.Id, 1));
            clock.Seconds = 1;
            await Expect("Moving matte leaves the outgoing side alone", 127, 128, .25);
            await Expect("Clear pixels within the incoming rectangle cut holes", 255, 0, .75);
            clock.Seconds = 2;
            engine.AdvanceShow();
            await Expect("Fully transparent matte reveals the parent background", 255, 0);

            engine.StopAll();
            engine.DissolveLayerGroup(stack.Id);
            engine.SetClip(blue.Id, 1, await SmokeStill(directory, "Matte-blue", "blue"));
            engine.SetClip(blue.Id, 2, await SmokeStill(directory, "Matte-green", "lime"));
            var picture = new PatchNode(PatchNodeKind.Input, 0, 0) { ResourceId = blue.Clips[1]!.ResourceId };
            var key = new PatchNode(PatchNodeKind.Input, 0, 150) { ResourceId = blue.Clips[2]!.ResourceId };
            var mix = new PatchNode(PatchNodeKind.Mix, 250, 0)
            {
                Blend = BlendMode.LumaMatte,
                Inputs = [new(picture.Id, .5), new(key.Id, .5)]
            };
            var sink = new PatchNode(PatchNodeKind.Output, 500, 0) { Inputs = [new(mix.Id)] };
            var placed = engine.InsertPatch(blue.Id, 3, "Luma patch", new([picture, key, mix, sink]));
            if (!placed.Success) throw new IOException(placed.Error);
            engine.Execute(new(ControlAction.LaunchClip, red.Id));
            engine.Execute(new(ControlAction.LaunchClip, blue.Id, 3));
            // The private test pool has no main-window control tick to start the patch.
            for (var i = 0; i < 400 && pool.PatchFor(blue.Id)?.IsReady != true; ++i)
            {
                pool.CompletePlayback(engine);
                await Task.Delay(20);
            }
            if (pool.PatchFor(blue.Id) is not { IsReady: true })
                throw new IOException("Matte patch inputs did not start. " + pool.PatchFor(blue.Id)?.Error);
            checks["Matte · Both patch inputs are ready before the color probe"] = true;
            await Expect("Patch uses its first input as the image and the second as a variable matte", 146, 109);
        }
        finally
        {
            engine.StopAll();
            window.Close();
        }
    }
}
