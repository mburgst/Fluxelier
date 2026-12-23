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
    private async Task VerifyD3d11MediaSharing(Dictionary<string, object> checks, string directory)
    {
        var engine = new MixerEngine();
        engine.SetResolution(MediaResolution.Preview360);
        var layer = engine.Project.Layers[0];
        var profiles = new[] { new OutputProfile { Name = "Sharing A" }, new OutputProfile { Name = "Sharing B" } };
        Check(engine.ApplyOutputs(engine.Project, engine.Project.Outputs, new OutputConfiguration
        {
            Enabled = true, CanvasWidth = 640, CanvasHeight = 360, Profiles = [.. profiles]
        }), "Output profiles use the same canvas");
        var opaque = MediaImport.FromFile(Path.Combine(directory, "clip-ranges.mkv")) with
        {
            Playback = new(.1, .5, ClipPlayMode.OnceHold)
        };
        var alpha = MediaImport.FromFile(Path.Combine(directory, "media-composite-alpha.mkv")) with
        {
            Playback = new(0, null, ClipPlayMode.OnceHold)
        };
        engine.SetClip(layer.Id, 0, opaque);
        engine.SetClip(layer.Id, 1, alpha);
        await using var media = new MediaPool();
        engine.Changed += _ => media.Synchronize(engine.Project);
        var clock = Stopwatch.StartNew();
        var sharing = new D3d11MediaSharing();
        var local = new D3d11MediaSharing(forceUnavailable: true);
        var windows = new Window?[2];
        var surfaces = new MixerSurface?[2];
        try
        {
            Open(0, sharing);
            Open(1, sharing);
            await WaitFor(() => sharing.ReadDiagnostics().RegisteredContexts == 2, "Two output contexts register");
            engine.Execute(new(ControlAction.LaunchClip, layer.Id));
            await WaitFor(() => media.FrameFor(layer.Id) is { Version: > 0 }, "Opaque fixture decodes");
            engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            var red = await CapturePair();
            Check(IsColor(red, 0), "Both outputs read the red source version");
            var diagnostics = sharing.ReadDiagnostics();
            if (diagnostics.ActiveContexts == 2)
            {
                Check(diagnostics.SharedUploads > 0 && diagnostics.CrossContextReads > 0 &&
                    diagnostics.FenceWaits + diagnostics.CompletedDependencies > 0,
                    "The other output reads the Direct3D resource after its writer dependency", diagnostics);
                Check(diagnostics.StagedUploads + diagnostics.DirectUploads == diagnostics.SharedUploads &&
                    diagnostics.PeakStagingSlotsPerContext <= D3d11UploadPool.MaxSlots,
                    "The staging pool stays bounded and accounts for every shared upload", diagnostics);
                Check(Equal(await CapturePair(), red) && sharing.ReadDiagnostics().ReusedVersions > diagnostics.ReusedVersions,
                    "Both renderers reuse the uploaded source version while paused");
            }
            else
                Check(diagnostics.FallbackReason is not null && diagnostics.LocalUploads > 0 && diagnostics.SharedReads == 0,
                    "An unavailable Direct3D device uses the existing local upload path", diagnostics);

            // Reseek the same paused decoder so the texture identity stays constant while its bytes change.
            var frame = media.FrameFor(layer.Id)!;
            var version = frame.Version;
            Check(engine.SetClipPlayback(layer.Id, layer.ActiveClip!.Id, new(1.1, 1.5, ClipPlayMode.OnceHold)),
                "Reseek the existing opaque source");
            await WaitFor(() => frame.Version > version, "The paused source publishes a new version");
            var green = await CapturePair();
            Check(IsColor(green, 1) && !green.Rgb.AsSpan().SequenceEqual(red.Rgb) &&
                ReferenceEquals(frame, media.FrameFor(layer.Id)), "Both outputs read current texels after the same source is reseeked");

            var oldReads = sharing.ReadDiagnostics().CrossContextReads;
            Close(1);
            await WaitFor(() => sharing.ReadDiagnostics().RegisteredContexts == 1, "Closing an output unregisters its context");
            var survivor = await surfaces[0]!.CaptureOutputAsync(160, 90, default);
            Check(Equal(survivor, green) && ReferenceEquals(frame, media.FrameFor(layer.Id)),
                "The remaining output keeps the published frame when another window closes");
            Open(1, sharing);
            await WaitFor(() => sharing.ReadDiagnostics().RegisteredContexts == 2, "The replacement output context registers");
            Check(Equal(await CapturePair(), green), "A reopened output displays the current decoder version");
            if (diagnostics.ActiveContexts == 2)
                Check(sharing.ReadDiagnostics().CrossContextReads > oldReads,
                    "The reopened output resumes GPU sharing with the surviving window");

            engine.Execute(new(ControlAction.LaunchClip, layer.Id, Slot: 1));
            await WaitFor(() => media.FrameFor(layer.Id) is { Version: > 0 } next && !ReferenceEquals(next, frame),
                "The RGBA fixture replaces the old source");
            // A new version between the two callbacks can legitimately be uploaded
            // by each context. Use the held final frame to test cross-context reuse.
            await WaitFor(() => media.Diagnostics() is [{ Ended: true }], "The RGBA fixture holds a single version for both paths");
            var rgba = await CapturePair();
            Check(rgba.Rgb.Any(value => value > 20), "Both outputs display the replacement video with alpha");

            var beforeGeneral = sharing.ReadDiagnostics();
            engine.SetCrossfadeEnabled(true); // The layer routes Outside. This forces the general RGBA source path.
            var general = await CapturePair();
            var afterGeneral = sharing.ReadDiagnostics();
            Check(general.Rgb.Zip(rgba.Rgb, (a, b) => Math.Abs(a - b)).Max() <= 2,
                "The general video path preserves the alpha and RGB of the fused path");
            if (afterGeneral.ActiveContexts == 2)
                Check(afterGeneral.SharedReads >= beforeGeneral.SharedReads + 2 &&
                    afterGeneral.CrossContextReads > beforeGeneral.CrossContextReads && afterGeneral.LocalUploads == beforeGeneral.LocalUploads,
                    "The general video path also shares its RGBA upload between outputs", new { Before = beforeGeneral, After = afterGeneral });
            engine.SetCrossfadeEnabled(false);

            engine.ToggleMute(layer.Id);
            await WaitFor(() => sharing.ReadDiagnostics() is { ResidentTextures: 0, ResidentStagingSlots: 0 },
                "Inactive shared textures and staging slots expire while both windows stay open");
            engine.ToggleMute(layer.Id);
            Check(Equal(await CapturePair(), rgba), "Reactivating the source recreates the uploads with the same pixels");

            Close(1);
            Close(0);
            await WaitFor(() => sharing.ReadDiagnostics() is { RegisteredContexts: 0, ResidentTextures: 0, ResidentStagingSlots: 0 },
                "Closing both outputs releases the native textures and staging slots");
            Open(0, local);
            Open(1, local);
            await WaitFor(() => local.ReadDiagnostics().RegisteredContexts == 2, "Both forced-fallback contexts register");
            Check(Equal(await CapturePair(), rgba), "Automatic local upload produces the same RGBA output");
            var fallback = local.ReadDiagnostics();
            Check(fallback.ActiveContexts == 0 && fallback.FallbackReason is not null &&
                fallback.LocalUploads > 0 && fallback.SharedUploads == 0 && fallback.SharedReads == 0,
                "An unavailable sharing backend renders both windows using only local uploads", fallback);
        }
        finally
        {
            Close(1);
            Close(0);
            engine.StopAll();
        }

        void Open(int index, D3d11MediaSharing group)
        {
            var surface = new MixerSurface(engine, media, clock) { OutputProfileId = profiles[index].Id, MediaSharing = group };
            var bounds = Screens.Primary?.WorkingArea ?? new PixelRect(0, 0, 800, 600);
            var window = new Window
            {
                Content = surface, Width = 320, Height = 180, Background = Brushes.Black, CanResize = false,
                ShowActivated = false, ShowInTaskbar = false,
                Position = new PixelPoint(bounds.X + 20 + index * 32, bounds.Y + 24 + index * 32)
            };
            surfaces[index] = surface;
            windows[index] = window;
            window.Show(this);
        }

        void Close(int index)
        {
            windows[index]?.Close();
            windows[index] = null;
            surfaces[index] = null;
        }

        async Task<OutputMonitorPixels> CapturePair()
        {
            var images = await Task.WhenAll(surfaces.Select(surface => surface!.CaptureOutputAsync(160, 90, default)));
            Check(surfaces.All(surface => surface!.RenderError is null) && Equal(images[0], images[1]),
                "Mapped Direct3D test outputs match without a render error");
            return images[0];
        }

        async Task WaitFor(Func<bool> ready, string name)
        {
            var start = Stopwatch.GetTimestamp();
            while (!ready() && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5) && media.ErrorFor(layer.Id) is null)
                await Task.Delay(20);
            Check(ready(), name + (media.ErrorFor(layer.Id) is { } error ? " · " + error : ""));
        }

        void Check(bool condition, string name, object? detail = null)
        {
            if (!condition) throw new IOException("Direct3D sharing smoke: " + name);
            checks["Direct3D sharing · " + name] = detail ?? true;
        }

        static bool Equal(OutputMonitorPixels first, OutputMonitorPixels other) => first.Rgb.AsSpan().SequenceEqual(other.Rgb);
        static bool IsColor(OutputMonitorPixels image, int channel)
        {
            var center = (image.Height / 2 * image.Width + image.Width / 2) * 3;
            return image.Rgb[center + channel] > 235 && image.Rgb[center + (channel + 1) % 3] < 10 &&
                image.Rgb[center + (channel + 2) % 3] < 10;
        }
    }
}
