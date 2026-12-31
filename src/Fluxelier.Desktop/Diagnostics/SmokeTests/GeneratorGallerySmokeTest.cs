using System.Diagnostics;
using Avalonia.Controls;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private Task VerifyGeneratorGallery(Dictionary<string, object> checks, string directory) =>
        VerifyGallery(checks, directory, GeneratorCatalog.GalleryNames, "Generator gallery", "gallery");

    private Task VerifyStageGallery(Dictionary<string, object> checks, string directory) =>
        VerifyGallery(checks, directory, GeneratorCatalog.StageNames, "Stage gallery", "stage");

    private Task VerifyMotionGallery(Dictionary<string, object> checks, string directory) =>
        VerifyGallery(checks, directory, GeneratorCatalog.MotionNames, "Motion gallery", "motion");

    private async Task VerifyGallery(Dictionary<string, object> checks, string directory,
        IReadOnlyList<string> names, string label, string prefix)
    {
        static void ValidatePixels(ThumbnailPixels picture, bool overlay, string name)
        {
            var data = picture.Rgba;
            var count = picture.Width * picture.Height;
            var clear = 0;
            var lit = 0;
            var opaque = 0;
            for (var i = 0; i < data.Length; i += 4)
            {
                var value = Math.Max(data[i], Math.Max(data[i + 1], data[i + 2]));
                var alpha = data[i + 3];
                if (value > alpha + 1) throw new IOException(name + " has non-premultiplied pixels.");
                if (alpha == 0) ++clear;
                if (alpha == 255) ++opaque;
                if (value > 115) ++lit;
            }
            if (lit < count / 100 || (overlay ? clear < count / 10 : opaque != count))
                throw new IOException($"{name} has unexpected coverage. Lit {lit}, clear {clear}, opaque {opaque} of {count}.");
        }

        void Check(bool success, string name)
        {
            if (!success) throw new IOException(label + " · " + name);
            checks[label + " · " + name] = true;
        }

        var clock = new BeatTestClock();
        var engine = new MixerEngine(new(1, 1), clock);
        using var media = new MediaPool();
        var preview = new MixerSurface(engine, media, Stopwatch.StartNew()) { Width = 480, Height = 270 };
        var window = new Window { Width = 500, Height = 290, Content = preview };
        var layer = engine.Project.Layers[0];
        static ClipDefinition Source(string name) => new() { Name = name, Source = name, Kind = SourceKind.Generator };
        static bool Same(ThumbnailPixels a, ThumbnailPixels b) => a.Rgba.AsSpan().SequenceEqual(b.Rgba);
        window.Show(this);
        try
        {
            await preview.ProbeAsync();
            // The default shader draws Aurora. A missing catalog entry must fail even if it renders a colorful frame.
            var posters = new List<ThumbnailPixels> { await preview.CaptureThumbnailAsync(Source("Aurora"), CancellationToken.None) };
            foreach (var name in names)
            {
                var clip = Source(name);
                var overlay = GeneratorBrowser.IsOverlay(name);
                var poster = await preview.CaptureThumbnailAsync(clip, CancellationToken.None);
                ValidatePixels(poster, overlay, name + " poster");
                Check(!posters.Any(other => Same(other, poster)), name + " has its own GPU poster");
                posters.Add(poster);

                engine.SetClip(layer.Id, 0, clip);
                engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
                var marker = engine.AddEffect(new(EffectScope.Clip, layer.Id, clip.Id), EffectKind.Invert)!;
                marker.Enabled = false;
                layer.AttachMediaTime(new MediaTimeline(2, clock));
                var revision = layer.PlaybackRevision;
                Task<ThumbnailPixels> Capture() => preview.CaptureEffectInputAsync(marker.Id, CancellationToken.None);
                var frame = await Capture();
                ValidatePixels(frame, overlay, name);
                Check(preview.RenderError is null && preview.LastEffectPasses == 0, name + " renders with no post-processing");
                var slug = name.ToLowerInvariant().Replace(' ', '-');
                SaveEffectPixels(frame, Path.Combine(directory, $"{prefix}-{slug}.png"));

                clock.Seconds += .75;
                var later = await Capture();
                Check(!Same(frame, later), name + " advances with the clip clock");
                engine.Execute(new(ControlAction.PauseLayer, layer.Id));
                clock.Seconds += .75;
                Check(layer.Paused && layer.PlaybackRevision == revision && Same(later, await Capture()),
                    name + " holds the exact frame on pause");
                engine.StopAll();
            }
        }
        finally { window.Close(); engine.StopAll(); }
    }
}
