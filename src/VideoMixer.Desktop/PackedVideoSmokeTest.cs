using System.Collections;
using System.Reflection;
using System.Runtime.Intrinsics.X86;
using System.Text;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyPackedVideoCompositing(Dictionary<string, object> checks, string directory)
    {
        const int width = 640, height = 360;
        var imagePath = Path.Combine(directory, "packed-video-source.ppm");
        var videoPath = Path.Combine(directory, "packed-opaque-video.mkv");
        var header = Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");
        var source = new byte[header.Length + width * height * 3];
        header.CopyTo(source, 0);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var offset = header.Length + (y * width + x) * 3;
            var lane = x % 4;
            source[offset] = (byte)((y < height / 2 ? 210 : 35) + lane * 3);
            source[offset + 1] = (byte)(31 + lane * 5);
            source[offset + 2] = (byte)((y < height / 2 ? 45 : 208) + lane * 7);
        }
        await File.WriteAllBytesAsync(imagePath, source);
        await ExternalProcess.RunAsync(_media.FfmpegPath!, [
            "-hide_banner", "-loglevel", "error", "-nostdin", "-f", "image2", "-framerate", "30",
            "-loop", "1", "-i", imagePath,
            "-frames:v", "8", "-c:v", "ffv1", "-pix_fmt", "bgr0", "-threads", "1", "-y", videoPath
        ], directory, TimeSpan.FromSeconds(10));

        var fixture = new MixerEngine();
        var layer = fixture.Project.Layers[0];
        fixture.SetResolution(MediaResolution.Preview360);
        var mapping = new OutputConfiguration { Enabled = true, CanvasWidth = width, CanvasHeight = height };
        fixture.ApplyOutputs(fixture.Project, fixture.Project.Outputs, mapping);
        fixture.SetClip(layer.Id, 0, MediaImport.FromFile(videoPath) with { Playback = new(0, null, ClipPlayMode.OnceHold) });
        _engine.Load(fixture.Project);
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        for (var attempt = 0; attempt < 250 && _media.FrameFor(layer.Id)?.Version is not > 0 &&
            _media.ErrorFor(layer.Id) is null; attempt++)
            await Task.Delay(20);
        var frame = _media.FrameFor(layer.Id);
        Check(frame is { Version: > 0, Width: width, Height: height }, "An opaque video decodes at the exact composition dimensions");
        lock (frame!.SyncRoot)
        {
            for (var i = 0; i < 8; i++)
                if (frame.Pixels[i * 4 + 3] != 255 ||
                    !frame.Pixels.AsSpan(i * 4, 3).SequenceEqual(source.AsSpan(header.Length + i * 3, 3)))
                    throw new IOException("The packed video fixture must preserve every test lane as opaque RGB.");
        }
        _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        var clipAddress = new EffectAddress(EffectScope.Clip, layer.Id, layer.Clips[0]!.Id);
        var saturation = _engine.AddEffect(clipAddress, EffectKind.Saturation)!;
        _engine.Execute(new(ControlAction.EffectParameter, EffectId: saturation.Id), .81);
        _engine.Execute(new(ControlAction.EffectMix, EffectId: saturation.Id), .63);

        foreach (var (surface, label) in new[] { (_preview, "preview"), (_outputSurface!, "output") })
        {
            _engine.SetChainEnabled(clipAddress, true);
            await ComparePaths(surface, 1, $"Packed video with Saturation · {label}");
            _engine.SetChainEnabled(clipAddress, false);
            await ComparePaths(surface, 0, $"Packed video with clip FX bypass · {label}");
            var above = await surface.ProbeAtAsync(.5, .25);
            var below = await surface.ProbeAtAsync(.5, .75);
            Check(above.Red > 190 && above.Green < 65 && above.Blue < 80 &&
                below.Blue > 190 && below.Green < 65 && below.Red < 80,
                $"Packed video displays the correct RGB channels and row order · {label}");
        }

        async Task ComparePaths(MixerSurface surface, int passes, string name)
        {
            _engine.SetCrossfadeEnabled(false);
            var fast = await surface.CaptureOutputAsync(320, 180, default);
            Check(surface.RenderError is null && surface.CompositionPixels == (width, height) &&
                surface.LastEffectPasses == passes && TextureUsesPackedRgb(surface, layer.Id) == Ssse3.IsSupported,
                name + " uses the matching canvas and the expected packed upload path");

            // The video still routes Outside. Empty A/B buses force the established passes and RGBA upload.
            _engine.SetCrossfadeEnabled(true);
            var reference = await surface.CaptureOutputAsync(320, 180, default);
            Check(surface.RenderError is null && !TextureUsesPackedRgb(surface, layer.Id) &&
                fast.Rgb.Zip(reference.Rgb, (a, b) => Math.Abs(a - b)).Max() <= 2,
                name + " matches forced RGBA multipass output");
            if (passes == 0)
            {
                var referenceFull = await surface.ProbeAsync();
                _engine.SetCrossfadeEnabled(false);
                var fastFull = await surface.ProbeAsync();
                Check(fastFull.Fingerprint == referenceFull.Fingerprint,
                    name + " preserves the full render fingerprint across individual packed RGB lanes");
            }
            _engine.SetCrossfadeEnabled(false);
        }

        void Check(bool ok, string name)
        {
            if (!ok) throw new IOException("Packed video smoke: " + name);
            checks[name] = true;
        }
    }

    private static bool TextureUsesPackedRgb(MixerSurface surface, Guid layerId)
    {
        // The smoke test observes the actual upload choice without adding controls to the renderer.
        var textures = typeof(MixerSurface).GetField("_textures", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(surface) as IDictionary;
        var state = textures?[layerId] ?? throw new IOException("The video texture was not uploaded.");
        return state.GetType().GetField("PackedRgb")!.GetValue(state) is true;
    }
}
