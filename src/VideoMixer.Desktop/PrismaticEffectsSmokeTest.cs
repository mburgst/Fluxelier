using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyPrismaticEffects(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name, object? measured = null)
        {
            if (!condition) throw new InvalidOperationException("Prismatic effects: " + name +
                (measured is null ? "" : $" ({measured})"));
            checks[name] = measured ?? true;
        }

        var time = new BeatTestClock();
        var engine = new MixerEngine(new(1, 2), time);
        using var media = new MediaPool();
        var small = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 320, Height = 180 };
        var large = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 640, Height = 360 };
        var window = new Window { Width = 1000, Height = 400, Content = Ui.Row(small, large) };
        var surfaces = new[] { (Surface: small, Label: "preview"), (Surface: large, Label: "output") };
        var layer = engine.Project.Layers[0];
        async Task<ClipDefinition> Shader(string name, string body)
        {
            var path = Path.Combine(directory, name + ".frag");
            await File.WriteAllTextAsync(path, "void mainImage(out vec4 c, in vec2 p) { " + body + " }");
            return new() { Kind = SourceKind.Shader, Name = name, Source = path };
        }
        async Task<(ulong Small, ulong Large)> Pixels() => ((await small.ProbeAsync()).Fingerprint, (await large.ProbeAsync()).Fingerprint);
        static int AlphaAt(ThumbnailPixels pixels, double x, double y) =>
            pixels.Rgba[((int)(y * pixels.Height) * pixels.Width + (int)(x * pixels.Width)) * 4 + 3];

        engine.SetClip(layer.Id, 0, await Shader("prismatic-gradient",
            "vec2 uv=p/iResolution.xy; vec3 rgb=vec3(uv.x,uv.y,.25+.6*step(.4,uv.x)); c=vec4(rgb,1.0);"));
        engine.SetClip(layer.Id, 1, await Shader("prismatic-alpha-patch",
            """
            vec2 uv=p/iResolution.xy, delta=abs(uv-vec2(.37,.5));
            vec3 rgb=uv.x<.37 ? vec3(1,.74,.34) : vec3(.55,.9,1);
            c=vec4(rgb,(delta.x<.085 && delta.y<.12) ? .65 : 0.0);
            """));
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        window.Show(this);
        try
        {
            var clear = await Pixels();
            var address = new EffectAddress(EffectScope.Clip, layer.Id, layer.ActiveClip!.Id);
            var shards = engine.AddEffect(address, EffectKind.PrismaticShards)!;
            var offset = new ControlTarget(ControlAction.EffectParameter, EffectId: shards.Id);
            var split = await Pixels();
            Check(split.Small != clear.Small && split.Large != clear.Large &&
                small.LastEffectPasses == 1 && large.LastEffectPasses == 1, "Prismatic shards split images in one GPU pass on both surfaces");
            engine.Execute(offset with { ParameterKey = "shardSize" }, .78);
            var coarse = await Pixels();
            Check(coarse.Small != split.Small && coarse.Large != split.Large, "Shard size changes the geometry on both surfaces");
            engine.Execute(offset with { ParameterKey = "colorFringe" }, 0);
            var noFringe = await Pixels();
            Check(noFringe.Small != coarse.Small && noFringe.Large != coarse.Large, "Color fringe changes seam pixels independently of size");
            engine.Execute(offset with { ParameterKey = "colorFringe" }, .65);

            var cc = new MidiMessage("Prismatic test controller", MidiMessageKind.ControlChange, 0, 40, 0);
            var midiTarget = offset with { LayerId = layer.Id };
            engine.SetMidiPickup(true);
            engine.Bind(cc, midiTarget);
            Check(engine.DescribeMidiTarget(midiTarget).EndsWith(" · Offset", StringComparison.Ordinal), "MIDI identifies the Offset control");
            engine.ApplyMappedMidi(cc);
            Check(shards.Amount == EffectCatalog.Get(shards.Kind).Default && engine.LastMidiFeedback?.State == MidiInputState.Waiting,
                "MIDI pickup keeps Offset until the controller crosses it");
            var beforeMidi = await Pixels();
            engine.ApplyMappedMidi(cc with { Value = 127 });
            var afterMidi = await Pixels();
            Check(shards.Amount == 1 && afterMidi.Small != beforeMidi.Small && afterMidi.Large != beforeMidi.Large,
                "MIDI CC drives Offset on both surfaces");

            Check(engine.AssignDriver(offset, lfo: new(offset, From: 0, To: .8, Clock: ModulationClock.Beats, Period: 1)),
                "Offset accepts a one-beat LFO driver");
            engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            var revision = layer.PlaybackRevision;
            var authored = ProjectStorage.Serialize(engine.Project);
            Check(await Pixels() == clear && small.LastEffectPasses == 0 && large.LastEffectPasses == 0,
                "Beat-driven zero Offset restores the original and skips the pass");
            time.Seconds = .25;
            var peak = await Pixels();
            Check(peak.Small != clear.Small && peak.Large != clear.Large && layer.Paused && layer.PlaybackRevision == revision &&
                authored.SequenceEqual(ProjectStorage.Serialize(engine.Project)), "Beat changes Offset while paused without writing the Set or retriggering");
            var shardAnchor = engine.AddEffect(address, EffectKind.Invert)!;
            shardAnchor.Enabled = false;
            SaveEffectPixels(await large.CaptureEffectInputAsync(shardAnchor.Id, CancellationToken.None),
                Path.Combine(directory, "prismatic-shards.png"));
            engine.RemoveEffect(address, shardAnchor.Id);

            engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
            address = new(EffectScope.Clip, layer.Id, layer.ActiveClip!.Id);
            var rays = engine.AddEffect(address, EffectKind.LightRays)!;
            EffectParameters.Set(rays, "centerY", .5);
            var anchor = engine.AddEffect(address, EffectKind.Invert)!;
            anchor.Enabled = false;
            foreach (var (surface, label) in surfaces)
            {
                EffectParameters.Set(rays, "centerX", .1);
                var right = await surface.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
                var forward = AlphaAt(right, .66, .5);
                var backward = AlphaAt(right, .18, .5);
                var outside = AlphaAt(right, .66, .02);
                Check(forward > 8 && backward == 0 && outside == 0,
                    "Light rays extend coverage away from the origin · " + label, new { forward, backward, outside });
                if (surface == large) SaveEffectPixels(right, Path.Combine(directory, "light-rays.png"));
                EffectParameters.Set(rays, "centerX", .9);
                var left = await surface.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
                forward = AlphaAt(left, .18, .5);
                backward = AlphaAt(left, .66, .5);
                Check(forward > 8 && backward == 0, "Moving the Light rays origin reverses the direction · " + label,
                    new { forward, backward });
            }

            var allocations = (small.ReducedEffectTargetAllocationCount, large.ReducedEffectTargetAllocationCount);
            var particles = engine.AddEffect(address, EffectKind.ImageParticles)!;
            EffectParameters.Set(particles, "motion", 0);
            particles.Amount = 1;
            engine.MoveEffect(address, particles.Id, -1);
            await Pixels();
            Check(small.LastEffectPasses == 5 && large.LastEffectPasses == 5 &&
                allocations == (small.ReducedEffectTargetAllocationCount, large.ReducedEffectTargetAllocationCount),
                "Light rays and Image to particles share the two existing reduced targets");
            var saved = ProjectStorage.CreateSnapshot(engine.Project);
            ProjectStorage.Validate(saved, engine.Limits);
            var restoredShards = saved.Layers[0].Clips[0]!.Effects.Single();
            var restoredEffects = saved.Layers[0].Clips[1]!.Effects;
            Check(restoredShards.Kind == EffectKind.PrismaticShards && restoredShards.Id == shards.Id &&
                restoredShards.Parameter("shardSize") == .78 && restoredShards.Parameter("colorFringe") == .65 &&
                saved.Performance.Drivers.Single().Target == offset && saved.MidiBindings.Single().Target == midiTarget &&
                restoredEffects[0].Kind == EffectKind.LightRays && restoredEffects[0].Parameter("centerX") == .9 &&
                restoredEffects[1].Kind == EffectKind.ImageParticles && restoredEffects[1].Parameter("motion") == 0,
                "Set roundtrip preserves the effects, controls and Offset MIDI and beat bindings");
            engine.RemoveEffect(address, rays.Id);

            foreach (var (surface, label) in surfaces)
            {
                var dots = await surface.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
                var redDot = false;
                var blueDot = false;
                var scattered = false;
                var validAlpha = true;
                for (var i = 0; i < dots.Rgba.Length; i += 4)
                {
                    var red = dots.Rgba[i];
                    var blue = dots.Rgba[i + 2];
                    var alpha = dots.Rgba[i + 3];
                    validAlpha &= red <= alpha && dots.Rgba[i + 1] <= alpha && blue <= alpha;
                    redDot |= red > blue + 8;
                    blueDot |= blue > red + 8;
                    scattered |= alpha > 6 && i / 4 % dots.Width > dots.Width * .49;
                }
                Check(validAlpha && redDot && blueDot && scattered && AlphaAt(dots, .86, .5) == 0,
                    "Scattered dots retain source color and premultiplied alpha · " + label);
                if (surface == large) SaveEffectPixels(dots, Path.Combine(directory, "image-to-particles.png"));
            }
            var still = await Pixels();
            time.Seconds += 1;
            Check(await Pixels() == still, "Zero particle drift keeps a stable layout at fixed Scatter");
            EffectParameters.Set(particles, "motion", 1);
            var moving = await Pixels();
            time.Seconds += 1;
            var moved = await Pixels();
            Check(moved.Small != moving.Small && moved.Large != moving.Large, "Particle drift animates on both surfaces");
            particles.Amount = 0;
            foreach (var (surface, label) in surfaces)
            {
                var restored = await surface.CaptureEffectInputAsync(anchor.Id, CancellationToken.None);
                Check(AlphaAt(restored, .37, .5) is >= 165 and <= 167 && AlphaAt(restored, .51, .5) == 0 &&
                    surface.LastEffectPasses == 0 && surface.ReducedEffectBufferSize.Width == 0,
                    "Zero Scatter restores the image and releases unused scratch textures · " + label);
            }
        }
        finally
        {
            window.Close();
            engine.StopAll();
        }
    }
}
