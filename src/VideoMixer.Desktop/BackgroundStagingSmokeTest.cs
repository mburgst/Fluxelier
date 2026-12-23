using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyBackgroundStaging(Dictionary<string, object> checks, string directory)
    {
        var engine = new MixerEngine();
        engine.SetResolution(MediaResolution.Preview360);
        var layer = engine.Project.Layers[0];
        var clip = MediaImport.FromFile(Path.Combine(directory, "media-composite-alpha.mkv"));
        engine.SetClip(layer.Id, 0, clip);
        var profile = new OutputProfile { Name = "Upload reference", Width = 320, Height = 180 };
        var corrected = new OutputProfile { Name = "Upload calibration", Width = 320, Height = 180, Calibration = new() { Red = .5 } };
        var configuration = new OutputConfiguration { Enabled = true, CanvasWidth = 640, CanvasHeight = 360, Profiles = [profile, corrected] };
        Check(engine.ApplyOutputs(engine.Project, engine.Project.Outputs, configuration), "Both outputs are mapped");
        await using var media = new MediaPool();
        engine.Changed += _ => media.Synchronize(engine.Project);
        var sharing = new D3d11MediaSharing(backgroundStaging: true);
        var clock = Stopwatch.StartNew();
        var (first, left) = Open(profile, 0);
        var (second, right) = Open(corrected, 1);
        try
        {
            engine.LaunchColumn(0);
            await WaitFor(() => left.TotalFrames > 2 && right.TotalFrames > 2 && media.FrameFor(layer.Id) is { Version: > 0 },
                "The full-source video loop draws in both windows");
            if (sharing.ReadDiagnostics().ActiveContexts != 2)
            {
                checks["Background staging · platform fallback"] = sharing.ReadDiagnostics().FallbackReason ?? "Unavailable";
                return;
            }
            await WaitFor(() => sharing.ReadDiagnostics().BackgroundUploads > 4 && left.ReadyVjExports > 1 && right.ReadyVjExports > 1,
                "The render contexts consume completed worker textures");
            var reference = await CaptureCompositedPixel(left, .5);
            var gain = await CaptureCompositedPixel(right, .5);
            Check(Math.Abs(reference.R - 100) <= 3 && Math.Abs(reference.G - 33) <= 3 && Math.Abs(reference.B - 15) <= 3 &&
                Math.Abs(reference.R / 2d - gain.R) <= 2 && Math.Abs(reference.G - gain.G) <= 2 && Math.Abs(reference.B - gain.B) <= 2,
                "Background textures preserve alpha and per-window color correction");

            engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            var hold = media.FrameFor(layer.Id);
            var background = sharing.ReadDiagnostics().BackgroundUploads;
            var captured = await left.CaptureOutputAsync(160, 90, CancellationToken.None);
            var center = (captured.Width * (captured.Height / 2) + captured.Width / 2) * 3;
            Check(Math.Abs(captured.Rgb[center] - reference.R) <= 2 &&
                ReferenceEquals(hold, media.FrameFor(layer.Id)) && sharing.ReadDiagnostics().BackgroundUploads == background,
                "A paused capture uses the exact local version without replacing the decoder");

            second.Close();
            first.Close();
            await WaitFor(() => sharing.ReadDiagnostics().RegisteredContexts == 0 && !sharing.UploadPreparationRunning,
                "Closing the outputs retires the independent upload device");
        }
        finally
        {
            if (second.IsVisible) second.Close();
            if (first.IsVisible) first.Close();
            engine.StopAll();
        }

        (Window Window, MixerSurface Surface) Open(OutputProfile output, int index)
        {
            var surface = new MixerSurface(engine, media, clock)
            {
                OutputProfileId = output.Id, MediaSharing = sharing, UseReadyVjHandoff = true,
                PaceVjOutputHandoffs = true, PaceReadyOutputProduction = true
            };
            var bounds = Screens.Primary?.WorkingArea ?? new PixelRect(0, 0, 800, 600);
            var window = new Window
            {
                Title = "Fluxelier · Staging test", Width = 256, Height = 144, Content = surface, Background = Brushes.Black,
                CanResize = false, ShowActivated = false, ShowInTaskbar = false, Position = new(bounds.X + 32 + index * 270, bounds.Y + 40)
            };
            window.Show(this);
            return (window, surface);
        }

        async Task WaitFor(Func<bool> ready, string name)
        {
            var start = Stopwatch.GetTimestamp();
            while (!ready() && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(6) && media.ErrorFor(layer.Id) is null)
                await Task.Delay(20);
            Check(ready(), name + (media.ErrorFor(layer.Id) is { } error ? " · " + error : ""));
        }

        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Background staging: " + name);
            checks["Background staging · " + name] = true;
        }
    }
}
