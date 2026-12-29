using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyAnimatedPng(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Animated PNG test failed: " + name);
            checks["APNG: " + name] = true;
        }

        var executable = _media.FfmpegPath ?? throw new IOException("The animated PNG test needs FFmpeg.");
        var path = Path.Combine(directory, "overlay-" + Guid.NewGuid().ToString("N") + ".apng");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var argument in new[] {
            "-hide_banner", "-loglevel", "error", "-nostdin", "-n",
            "-f", "lavfi", "-i", "color=red@0.25:s=96x54:r=8:d=0.5,format=rgba",
            "-f", "lavfi", "-i", "color=blue@0.75:s=96x54:r=8:d=0.5,format=rgba",
            "-filter_complex", "[0:v][1:v]concat=n=2:v=1:a=0", "-c:v", "apng", "-threads", "1", "-plays", "0", path
        }) start.ArgumentList.Add(argument);
        using (var process = Process.Start(start) ?? throw new IOException("Could not start the APNG encoder."))
        {
            var errors = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
                await process.WaitForExitAsync();
                await errors;
                throw new TimeoutException("The APNG encoder did not finish.");
            }
            var error = await errors;
            if (process.ExitCode != 0) throw new IOException("Could not generate APNG: " + error);
        }

        var clip = MediaImport.FromFile(path);
        Check(ClipPresentation.TypeLabel(clip) == "APNG" && ClipPlayback.Supports(clip.Kind), "Import recognizes an animated image");
        var info = await MediaProbe.ReadAsync(clip.Kind, path, FfmpegLocator.FindProbe());
        Check(info is { Codec: "apng", DurationSeconds: >= .99 and <= 1.01 }, "One pass lasts a second despite embedded infinite repeat");
        var still = await ThumbnailExtractor.ExtractFrameAsync(clip, executable, .625);
        var center = (still.Width * (still.Height / 2) + still.Width / 2) * 4;
        Check(still.Rgba[center + 2] > 170 && still.Rgba[center + 3] is >= 188 and <= 194, "Scrubbing reaches the translucent blue frame");

        var seed = new MixerEngine();
        var row = seed.Project.Layers[0];
        seed.SetClip(row.Id, 0, clip);
        seed.SetClip(row.Id, 1, clip with { Id = Guid.NewGuid(), Playback = new(0, null, ClipPlayMode.OnceHold) });
        _engine.Load(seed.Project);
        var layer = _engine.Project.Layers[0];
        try
        {
            Select(layer.Id, 0, true);
            var stage = 0;
            var timer = Stopwatch.StartNew();
            while (stage < 3 && timer.Elapsed < TimeSpan.FromSeconds(12))
            {
                if (_media.ErrorFor(layer.Id) is { } error) throw new IOException("APNG playback failed: " + error);
                if (_media.FrameFor(layer.Id) is { Version: > 0 } frame)
                    lock (frame.SyncRoot)
                    {
                        var i = (frame.Width * (frame.Height / 2) + frame.Width / 2) * 4;
                        var alpha = frame.Pixels[i + 3];
                        if (stage == 1 ? frame.Pixels[i + 2] > 240 && alpha is >= 188 and <= 194
                            : frame.Pixels[i] > 240 && alpha is >= 60 and <= 66) stage++;
                    }
                await Task.Delay(20);
            }
            Check(stage == 3, "Playback keeps alpha and wraps from blue to red");
            Select(layer.Id, 1, true);
            timer.Restart();
            while (!_media.Ended(layer.Id) && timer.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(20);
            Check(_media.Ended(layer.Id) && _media.ErrorFor(layer.Id) is null, "Once hold ignores embedded repeat");
            var program = await _preview.ProbeAsync();
            Check(program.Blue > 150 && program.Blue < 245 && program.Red < 10 && _preview.RenderError is null,
                "Program composites the last translucent frame");
        }
        finally { _engine.StopAll(); }
    }
}
