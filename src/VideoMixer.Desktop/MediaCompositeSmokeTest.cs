using System.Text;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyMediaCompositeBlending(Dictionary<string, object> checks, string directory)
    {
        // Match the actual decoder dimensions so FFmpeg's resampling does not round half alpha.
        const int width = 640, height = 360;
        const double opacity = .64, saturationAmount = .31, saturationMix = .72, brightnessAmount = .85;
        byte[] opaque = [35, 184, 220, 255], translucent = [201, 65, 29, 128], clear = [240, 40, 130, 0];
        byte[] backdrop = [51, 153, 204];
        var imagePath = Path.Combine(directory, "media-composite-source.pam");
        var videoPath = Path.Combine(directory, "media-composite-alpha.mkv");
        var backdropPath = Path.Combine(directory, "media-composite-backdrop.frag");
        var header = Encoding.ASCII.GetBytes($"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n");
        var source = new byte[header.Length + width * height * 4];
        header.CopyTo(source, 0);
        for (var y = 0; y < height; y++)
        {
            var stripe = y < height / 3 ? opaque : y < height * 2 / 3 ? translucent : clear;
            for (var x = 0; x < width; x++) stripe.CopyTo(source, header.Length + (y * width + x) * 4);
        }
        await File.WriteAllBytesAsync(imagePath, source);
        await ExternalProcess.RunAsync(_media.FfmpegPath!, [
            "-hide_banner", "-loglevel", "error", "-nostdin", "-f", "image2", "-framerate", "30",
            "-loop", "1", "-i", imagePath,
            "-frames:v", "6", "-c:v", "ffv1", "-pix_fmt", "bgra", "-threads", "1", "-y", videoPath
        ], directory, TimeSpan.FromSeconds(10));
        await File.WriteAllTextAsync(backdropPath, "void mainImage(out vec4 c,in vec2 p){c=vec4(.2,.6,.8,1.0);}");

        var fixture = new MixerEngine();
        fixture.SetResolution(MediaResolution.Preview360);
        var back = fixture.Project.Layers[0];
        var front = fixture.Project.Layers[1];
        fixture.SetClip(back.Id, 0, MediaImport.FromFile(backdropPath));
        fixture.SetClip(front.Id, 0, MediaImport.FromFile(videoPath) with { Playback = new(0, null, ClipPlayMode.OnceHold) });
        _engine.Load(fixture.Project);
        _engine.Execute(new(ControlAction.LayerOpacity, front.Id), opacity);
        _engine.LaunchColumn(0);
        for (var attempt = 0; attempt < 250 && _media.FrameFor(front.Id)?.Version is not > 0 &&
            _media.ErrorFor(front.Id) is null; attempt++)
            await Task.Delay(20);
        var frame = _media.FrameFor(front.Id);
        Check(frame is { Version: > 0 }, "The alpha fixture decodes through the ordinary video path");
        lock (frame!.SyncRoot)
        {
            var upper = (frame.Height / 6 * frame.Width + frame.Width / 2) * 4;
            var middle = (frame.Height / 2 * frame.Width + frame.Width / 2) * 4;
            var lower = (frame.Height * 5 / 6 * frame.Width + frame.Width / 2) * 4;
            Check(frame.Pixels.AsSpan(upper, 4).SequenceEqual(opaque) &&
                frame.Pixels.AsSpan(middle, 4).SequenceEqual(translucent) && frame.Pixels[lower + 3] == 0,
                "The decoder preserves opaque, half-alpha and transparent source stripes");
        }
        _engine.Execute(new(ControlAction.PauseLayer, front.Id));

        var layerAddress = new EffectAddress(EffectScope.Layer, front.Id);
        var clipAddress = new EffectAddress(EffectScope.Clip, front.Id, front.Clips[0]!.Id);
        await ComparePaths("Normal video blend with no effects", ExpectedCenter(false, false), 0);
        var saturation = _engine.AddEffect(layerAddress, EffectKind.Saturation)!;
        _engine.Execute(new(ControlAction.EffectParameter, EffectId: saturation.Id), saturationAmount);
        _engine.Execute(new(ControlAction.EffectMix, EffectId: saturation.Id), saturationMix);
        await ComparePaths("Single-point media composite with a partially mixed Saturation effect", ExpectedCenter(true, false), 1);
        var brightness = _engine.AddEffect(clipAddress, EffectKind.Brightness)!;
        _engine.Execute(new(ControlAction.EffectParameter, EffectId: brightness.Id), brightnessAmount);
        await ComparePaths("Multiple stages fall back and apply clip Brightness before layer Saturation", ExpectedCenter(true, true), 2);
        _engine.SetChainEnabled(clipAddress, false);
        await ComparePaths("Bypassing the clip chain restores the single-stage composite", ExpectedCenter(true, false), 1);
        _engine.RemoveEffect(layerAddress, saturation.Id);
        var photoLook = _engine.AddEffect(layerAddress, EffectKind.GoldenHour)!;
        _engine.Execute(new(ControlAction.EffectParameter, EffectId: photoLook.Id), .65);
        await ComparePaths("Golden Hour in the single-stage media composite", null, 1);

        void Check(bool ok, string name)
        {
            if (!ok) throw new IOException("Media composite smoke: " + name);
            checks[name] = true;
        }

        async Task ComparePaths(string name, double[]? expected, int passes)
        {
            var surfaces = new[] { (_preview, "preview"), (_outputSurface!, "output") };
            foreach (var (surface, label) in surfaces)
            {
                _engine.SetCrossfadeEnabled(false);
                var active = await surface.CaptureOutputAsync(160, 90, default);
                Check(surface.RenderError is null && surface.LastEffectPasses == passes, name + " counts effect stages · " + label);
                var center = ((active.Height / 2) * active.Width + active.Width / 2) * 3;
                if (expected is not null)
                    Check(expected.Select((value, channel) => Math.Abs(value - active.Rgb[center + channel])).Max() <= 2,
                        name + " preserves premultiplied alpha and independently calculated RGB · " + label);
                // Both A/B buses are empty. Routing is still Outside, so this bypasses the
                // single-pass path without changing the expected composition over black.
                _engine.SetCrossfadeEnabled(true);
                var reference = await surface.CaptureOutputAsync(160, 90, default);
                var maxDifference = active.Rgb.Zip(reference.Rgb, (a, b) => Math.Abs(a - b)).Max();
                Check(surface.RenderError is null && maxDifference <= 2,
                    name + " matches the established multipass output within RGBA8 rounding · " + label);
                _engine.SetCrossfadeEnabled(false);
            }
        }

        double[] ExpectedCenter(bool withSaturation, bool withBrightness)
        {
            var alpha = translucent[3] / 255d;
            var pixel = translucent.Take(3).Select(value => Quantize(value / 255d * alpha)).ToArray();
            if (withBrightness)
                pixel = pixel.Select(value => Quantize(Math.Clamp(value / alpha * 2 * brightnessAmount, 0, 1) * alpha)).ToArray();
            if (withSaturation)
            {
                var luma = (.2126 * pixel[0] + .7152 * pixel[1] + .0722 * pixel[2]) / alpha;
                pixel = pixel.Select(value => {
                    var wet = Math.Clamp(luma + (value / alpha - luma) * 2 * saturationAmount, 0, 1) * alpha;
                    return Quantize((1 - saturationMix) * value + saturationMix * wet);
                }).ToArray();
            }
            return pixel.Select((value, channel) =>
                (backdrop[channel] / 255d * (1 - alpha * opacity) + value * opacity) * 255d).ToArray();
        }

        static double Quantize(double value) => Math.Round(value * 255, MidpointRounding.AwayFromZero) / 255;
    }
}
