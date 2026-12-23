using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyRetroEffects(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new IOException("Retro effects: " + name);
            checks[name] = true;
        }

        var time = new BeatTestClock();
        var engine = new MixerEngine(new(1, 3), time);
        using var media = new MediaPool();
        var preview = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 320, Height = 180 };
        var output = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 640, Height = 360 };
        var surfaces = new[] { (Surface: preview, Name: "preview"), (Surface: output, Name: "output") };
        var window = new Window { Width = 1000, Height = 400, Content = Ui.Row(preview, output) };
        var layer = engine.Project.Layers[0];

        async Task<ClipDefinition> Shader(string name, string body)
        {
            var path = Path.Combine(directory, "retro-" + name + ".frag");
            await File.WriteAllTextAsync(path, "void mainImage(out vec4 c,in vec2 p) { vec2 uv=p/iResolution.xy; " + body + " }");
            return new() { Name = name, Kind = SourceKind.Shader, Source = path };
        }

        engine.SetClip(layer.Id, 0, await Shader("pattern", """
            float a=uv.x<.25 ? 0. : uv.x<.75 ? .5 : 1.;
            float stripe=step(.5,fract(5.*uv.x+3.*uv.y));
            c=vec4(.18+.62*uv.x,.15+.57*uv.y,mix(.26,.86,stripe),a);
            """));
        engine.SetClip(layer.Id, 1, await Shader("tones", """
            vec3 tone=vec3(uv.x<.18 ? 0. : uv.x<.68 ? .5 : uv.x<.82 ? .74 : 1.);
            if (uv.x>=.18 && uv.x<.32) tone=vec3(.34,.24,.21);
            c=vec4(tone,uv.y<.12 ? 0. : uv.y>.88 ? .5 : 1.);
            """));
        engine.SetClip(layer.Id, 2, await Shader("moving-bars", """
            float folds = .5+.5*cos(37.0*uv.x+2.5*uv.y);
            vec3 bars = mix(vec3(.2,.04,.08),vec3(.94,.52,.34),folds);
            float beam = 1.0-step(.075,abs(uv.x-(.22+.38*fract(.37*iTime))));
            c = vec4(max(bars,beam*vec3(.88,.81,.62))*(.74+.26*uv.y),1.0);
            """));
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        var address = new EffectAddress(EffectScope.Clip, layer.Id, layer.ActiveClip!.Id);
        EffectKind[] kinds = [EffectKind.VhsGlitch, EffectKind.Crt, EffectKind.Vhs, EffectKind.Dither1Bit, EffectKind.FilmGrain, EffectKind.FilmLook];
        var revision = layer.PlaybackRevision;
        time.Seconds = .32;
        var timeline = new MediaTimeline(.32, time);
        layer.AttachMediaTime(timeline);

        EffectDefinition CaptureMarker(EffectAddress at)
        {
            var marker = engine.AddEffect(at, EffectKind.Invert)!;
            marker.Enabled = false;
            return marker;
        }

        void Set(EffectDefinition effect, string key, double value)
        {
            if (!EffectParameters.Set(effect, key, value))
                throw new IOException($"Retro effects: unknown parameter {effect.Kind}/{key}.");
        }

        static int PixelOffset(ThumbnailPixels frame, double x, double y) =>
            ((int)(y * frame.Height) * frame.Width + (int)(x * frame.Width)) * 4;

        Task<ThumbnailPixels[]> Capture(Guid marker) =>
            Task.WhenAll(surfaces.Select(s => s.Surface.CaptureEffectInputAsync(marker, CancellationToken.None)));

        static bool IsPremultiplied(byte[] pixels)
        {
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var alpha = pixels[i + 3] + 1;
                if (pixels[i] > alpha || pixels[i + 1] > alpha || pixels[i + 2] > alpha) return false;
            }
            return true;
        }

        window.Show(this);
        try
        {
            foreach (var kind in kinds)
            {
                var original = await Task.WhenAll(surfaces.Select(s => s.Surface.ProbeAsync()));
                var effect = engine.AddEffect(address, kind)!;
                var marker = CaptureMarker(address);
                var history = engine.UndoCount;
                for (var i = 0; i < surfaces.Length; i++)
                {
                    var (surface, name) = surfaces[i];
                    var filtered = await surface.ProbeAsync();
                    Check(surface.RenderError is null && surface.LastEffectPasses == 1 && filtered.Fingerprint != original[i].Fingerprint,
                        $"{kind} changes pixels in one pass · {name}");
                    var frame = await surface.CaptureEffectInputAsync(marker.Id, CancellationToken.None);
                    var transparent = PixelOffset(frame, .12, .5);
                    var halfAlpha = PixelOffset(frame, .5, .5);
                    Check(frame.Rgba[transparent + 3] == 0 && Math.Abs(frame.Rgba[halfAlpha + 3] - 128) <= 2 &&
                        IsPremultiplied(frame.Rgba),
                        $"{kind} respects transparent edges and premultiplied color · {name}");
                }

                if (kind is EffectKind.Vhs or EffectKind.VhsGlitch or EffectKind.FilmGrain)
                {
                    var first = await preview.ProbeAsync();
                    time.Seconds += .73;
                    var later = await preview.ProbeAsync();
                    Check(first.Fingerprint != later.Fingerprint, $"{kind} texture advances with clip time");
                    engine.Execute(new(ControlAction.PauseLayer, layer.Id));
                    time.Seconds += 1;
                    Check((await preview.ProbeAsync()).Fingerprint == later.Fingerprint, $"{kind} freezes on clip pause");
                    engine.Execute(new(ControlAction.PauseLayer, layer.Id));
                    layer.AttachMediaTime(timeline);
                }

                effect.Mix = 0;
                for (var i = 0; i < surfaces.Length; i++)
                {
                    var (surface, name) = surfaces[i];
                    Check((await surface.ProbeAsync()).Fingerprint == original[i].Fingerprint && surface.LastEffectPasses == 0,
                        $"{kind} zero wet mix restores input and skips the pass · {name}");
                }
                Check(engine.UndoCount == history && layer.PlaybackRevision == revision, $"{kind} render and parameter evaluation preserve playback and edit history");
                engine.ReplaceEffects(address, []);
            }

            var tracking = EffectPresetCatalog.All.Single(p => p.Name == "Tracking failure");
            Check(engine.ApplyEffectPreset(address, tracking), "Tracking failure applies through the preset path");
            var glitch = layer.ActiveClip!.Effects.Single();
            var strengthTarget = new ControlTarget(ControlAction.EffectParameter, EffectId: glitch.Id);
            var glitchMarker = CaptureMarker(address);
            var clockStart = time.Seconds;
            layer.AttachMediaTime(new MediaTimeline(0, time));
            time.Seconds = clockStart + .62;
            engine.Execute(strengthTarget, 0);
            var clean = await Capture(glitchMarker.Id);
            Check(surfaces.All(s => s.Surface.LastEffectPasses == 0), "VHS Glitch at zero strength skips the pass");
            engine.Execute(strengthTarget, 1);
            var peak = await Capture(glitchMarker.Id);
            time.Seconds = clockStart + 1.6;
            var recovered = await Capture(glitchMarker.Id);
            for (var i = 0; i < surfaces.Length; i++)
            {
                var (surface, label) = surfaces[i];
                var pixels = peak[i].Rgba;
                var opaque = Enumerable.Range(0, pixels.Length / 4).Where(p => pixels[4 * p + 3] == 255).ToArray();
                Check(surface.RenderError is null && opaque.Length > 0 &&
                    opaque.Count(p => pixels[4 * p] < 24) > opaque.Length * .95 &&
                    opaque.Count(p => pixels[4 * p] > 72) > opaque.Length * .004,
                    $"Tracking failure shows a dark signal gap with bright static · {label}");
                Check(IsPremultiplied(pixels) && Enumerable.Range(0, pixels.Length / 4)
                    .All(p => pixels[4 * p + 3] == clean[i].Rgba[4 * p + 3]),
                    $"Tracking failure retains the input matte at peak disruption · {label}");
                Check(recovered[i].Rgba.AsSpan().SequenceEqual(clean[i].Rgba),
                    $"Tracking failure restores the clean image between bursts · {label}");
            }
            engine.ReplaceEffects(address, []);

            engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
            var tones = new EffectAddress(EffectScope.Clip, layer.Id, layer.ActiveClip!.Id);
            var dither = engine.AddEffect(tones, EffectKind.Dither1Bit)!;
            dither.Amount = 1;
            Set(dither, "cellSize", 1);
            Set(dither, "darkBlue", 1);
            Set(dither, "lightBlue", 0);
            var paletteMarker = CaptureMarker(tones);
            var palette = await preview.CaptureEffectInputAsync(paletteMarker.Id, CancellationToken.None);
            static bool IsDark(byte r, byte g, byte b) => r <= 2 && g <= 2 && b >= 253;
            static bool IsLight(byte r, byte g, byte b) => r >= 253 && g >= 253 && b <= 2;
            bool IsInkAt(double x, Func<byte, byte, byte, bool> ink)
            {
                var offset = PixelOffset(palette, x, .5);
                return ink(palette.Rgba[offset], palette.Rgba[offset + 1], palette.Rgba[offset + 2]);
            }
            Check(IsInkAt(.15, IsDark) && IsInkAt(.85, IsLight), "1-bit uses the two independently authored inks");
            var inkCounts = (Dark: 0, Light: 0);
            for (var y = palette.Height / 4; y < palette.Height * 3 / 4; y++)
            for (var x = palette.Width / 3; x < palette.Width * 2 / 3; x++)
            {
                var offset = (y * palette.Width + x) * 4;
                var (r, g, b) = (palette.Rgba[offset], palette.Rgba[offset + 1], palette.Rgba[offset + 2]);
                if (IsDark(r, g, b)) inkCounts.Dark++;
                if (IsLight(r, g, b)) inkCounts.Light++;
            }
            Check(inkCounts.Dark > 25 && inkCounts.Light > 25, "1-bit represents a middle tone with a spatial pattern of both inks");

            var preset = EffectPreset.Capture("Two custom inks", [dither], true);
            var presetPath = Path.Combine(directory, "retro-custom-inks.vfx.json");
            await EffectPresetStorage.SaveAsync(presetPath, preset);
            var restoredPreset = await EffectPresetStorage.LoadAsync(presetPath);
            Check(restoredPreset.Instantiate() is [var savedDither] && savedDither.Kind == EffectKind.Dither1Bit &&
                savedDither.Parameter("darkBlue") == 1 && savedDither.Parameter("lightBlue") == 0,
                "Retro preset roundtrip preserves the named ink values");
            var sessionPath = Path.Combine(directory, "retro.mix.json");
            await ProjectStorage.SaveAsync(sessionPath, engine.Project);
            var restoredProject = await ProjectStorage.LoadAsync(sessionPath, engine.Limits);
            var restoredEffects = restoredProject.Layers[0].Clips[1]!.Effects;
            Check(restoredEffects[0].Id == dither.Id && restoredEffects[0].Kind == EffectKind.Dither1Bit &&
                restoredEffects[0].Parameter("darkBlue") == 1, "Session roundtrip keeps the retro effect identity and parameters");

            engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
            var filmPresets = EffectPresetCatalog.All.Where(p => p.Effects.Any(f => f.Kind == EffectKind.FilmLook)).ToArray();
            var looks = new HashSet<ulong>();
            foreach (var look in filmPresets)
            {
                Check(engine.ApplyEffectPreset(address, look), $"{look.Name} applies via the effect-preset path");
                var inPreview = await preview.ProbeAsync();
                var onOutput = await output.ProbeAsync();
                Check(preview.RenderError is null && output.RenderError is null &&
                    preview.LastEffectPasses == look.Effects.Count && output.LastEffectPasses == look.Effects.Count &&
                    inPreview.Brightness > 0 && onOutput.Brightness > 0, $"{look.Name} renders in both contexts");
                looks.Add(inPreview.Fingerprint);
            }
            Check(filmPresets.Length >= 3 && looks.Count == filmPresets.Length, "Film presets produce distinct original looks");

            engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
            engine.ReplaceEffects(tones, []);
            var dryMarker = CaptureMarker(tones);
            var dry = await Capture(dryMarker.Id);
            static int At(ThumbnailPixels frame, double x, int channel) =>
                frame.Rgba[PixelOffset(frame, x, .5) + channel];
            foreach (var name in new[] { "Golden Hour", "Matte Editorial", "Bleach Bypass" })
            {
                var look = EffectPresetCatalog.All.Single(p => p.Name == name);
                Check(engine.ApplyEffectPreset(tones, look), $"Apply photo preset {name}");
                var effect = layer.ActiveClip!.Effects.Single();
                var marker = CaptureMarker(tones);
                var full = await Capture(marker.Id);
                var strength = new ControlTarget(ControlAction.EffectParameter, EffectId: effect.Id);
                engine.Execute(strength, .5);
                var middle = await Capture(marker.Id);

                for (var i = 0; i < surfaces.Length; i++)
                {
                    var (surface, label) = surfaces[i];
                    var before = dry[i];
                    var graded = full[i];
                    var tonalChange = effect.Kind switch
                    {
                        EffectKind.GoldenHour => At(graded, .9, 0) > At(graded, .9, 1) + 3 &&
                            At(graded, .9, 1) > At(graded, .9, 2) + 12,
                        EffectKind.MatteEditorial => At(graded, .10, 0) >= 20 && At(graded, .9, 0) <= 242,
                        EffectKind.BleachBypass => At(graded, .24, 0) < At(before, .24, 0) - 18 &&
                            At(graded, .75, 0) > At(before, .75, 0) + 12 &&
                            2 * (At(graded, .24, 0) - At(graded, .24, 2)) < At(before, .24, 0) - At(before, .24, 2),
                        _ => false
                    };
                    Check(tonalChange && surface.RenderError is null && surface.LastEffectPasses == 1,
                        $"{name} produces its characteristic tone in one pass · {label}");
                    Check(IsPremultiplied(graded.Rgba) && Enumerable.Range(0, graded.Rgba.Length / 4)
                        .All(p => graded.Rgba[4 * p + 3] == before.Rgba[4 * p + 3]),
                        $"{name} keeps the input alpha · {label}");
                    Check(new[] { .10, .24, .5, .75, .9 }.All(x => Enumerable.Range(0, 3).All(c =>
                            Math.Abs(2 * At(middle[i], x, c) - At(before, x, c) - At(graded, x, c)) <= 2)),
                        $"{name} Strength blends the entire look · {label}");
                }

                engine.Execute(strength, 0);
                var bypassed = await Capture(marker.Id);
                for (var i = 0; i < surfaces.Length; i++)
                    Check(bypassed[i].Rgba.AsSpan().SequenceEqual(dry[i].Rgba) && surfaces[i].Surface.LastEffectPasses == 0,
                        $"{name} at zero strength reproduces the input · {surfaces[i].Name}");
            }
            engine.Execute(new(ControlAction.LaunchClip, layer.Id, 2));
            var presets = new EffectAddress(EffectScope.Clip, layer.Id, layer.ActiveClip!.Id);
            var presetRevision = layer.PlaybackRevision;
            clockStart = time.Seconds;
            layer.AttachMediaTime(new MediaTimeline(0, time));
            var originalBars = await Capture(CaptureMarker(presets).Id);
            foreach (var (name, passes) in new[] { ("Tube Monitor", 2), ("RGB Fringes", 2), ("Pixel Tear", 4) })
            {
                var look = EffectPresetCatalog.All.Single(p => p.Name == name);
                Check(engine.ApplyEffectPreset(presets, look), $"Apply preset {name}");
                var frames = await Capture(CaptureMarker(presets).Id);
                for (var i = 0; i < surfaces.Length; i++)
                {
                    var (surface, label) = surfaces[i];
                    Check(surface.RenderError is null && surface.LastEffectPasses == passes &&
                        !frames[i].Rgba.AsSpan().SequenceEqual(originalBars[i].Rgba), $"{name} renders on {label}");
                }
            }

            var intro = EffectPresetCatalog.All.Single(p => p.Name == "VHS Tracking Intro");
            Check(engine.ApplyEffectPreset(presets, intro) && layer.ActiveClip!.Effects.Select(e => e.Kind)
                .SequenceEqual(new[] { EffectKind.Vhs, EffectKind.VhsGlitch, EffectKind.Crt }),
                "VHS Tracking Intro applies the three stages in signal order");
            var introGlitch = layer.ActiveClip!.Effects[1];
            var introMarker = CaptureMarker(presets);
            async Task<ThumbnailPixels[]> RenderIntro(double seconds)
            {
                time.Seconds = clockStart + seconds;
                return await Capture(introMarker.Id);
            }

            var leadIn = await RenderIntro(2.4);
            var dryLeadIn = await Capture(layer.ActiveClip!.Effects[0].Id);
            introGlitch.Enabled = false;
            var leadInWithoutGlitch = await RenderIntro(2.4);
            introGlitch.Enabled = true;
            var disruption = await RenderIntro(2.85);
            var signalGap = await RenderIntro(3.43);
            var relocked = await RenderIntro(4.5);
            introGlitch.Enabled = false;
            var relockedWithoutGlitch = await RenderIntro(4.5);
            for (var i = 0; i < surfaces.Length; i++)
            {
                var (surface, label) = surfaces[i];
                Check(leadIn[i].Rgba.AsSpan().SequenceEqual(leadInWithoutGlitch[i].Rgba) &&
                    !leadIn[i].Rgba.AsSpan().SequenceEqual(dryLeadIn[i].Rgba), $"Intro lead-in retains tape and CRT · {label}");
                Check(signalGap[i].Rgba[PixelOffset(signalGap[i], .5, .5)] < 24 &&
                    leadIn[i].Rgba[PixelOffset(leadIn[i], .5, .5)] > 40, $"Intro loses signal after the start delay · {label}");
                Check(surface.RenderError is null && relocked[i].Rgba.AsSpan().SequenceEqual(relockedWithoutGlitch[i].Rgba),
                    $"Intro locks back to the tape image · {label}");
            }
            SaveEffectPixels(leadIn[1], Path.Combine(directory, "vhs-tracking-lead-in.png"));
            SaveEffectPixels(disruption[1], Path.Combine(directory, "vhs-tracking-disruption.png"));
            SaveEffectPixels(signalGap[1], Path.Combine(directory, "vhs-tracking-signal-gap.png"));

            var beatSkip = EffectPresetCatalog.All.Single(p => p.Name == "Beat Skip");
            Check(engine.ApplyEffectPreset(presets, beatSkip), "Apply preset Beat Skip");
            var beatInput = layer.ActiveClip!.Effects[0].Id;
            var beatMarker = CaptureMarker(presets).Id;
            clockStart = time.Seconds;
            layer.AttachMediaTime(new MediaTimeline(0, time));
            engine.SynchronizeBeat();
            await Capture(beatMarker);
            time.Seconds = clockStart + .14;
            var liveBars = await Capture(beatInput);
            var skipped = await Capture(beatMarker);
            Check(surfaces.All(s => s.Surface.RenderError is null && s.Surface.LastEffectPasses == 2) &&
                Enumerable.Range(0, surfaces.Length).All(i => !skipped[i].Rgba.AsSpan().SequenceEqual(liveBars[i].Rgba)),
                "Beat Skip holds and smears the moving image on both surfaces");
            time.Seconds = clockStart + .20;
            await Capture(beatMarker);
            Check(surfaces.All(s => s.Surface.LastEffectPasses == 1) && layer.PlaybackRevision == presetRevision,
                "Beat Skip releases the hold within the cycle and leaves playback running");

            engine.Execute(new(ControlAction.Blackout));
            Check(await preview.ProbeBrightnessAsync() < .1 && await output.ProbeBrightnessAsync() < .1,
                "Blackout remains final after the retro and photo stages");
        }
        finally { window.Close(); engine.StopAll(); }
    }
}
