using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    [SupportedOSPlatform("windows")]
    private async Task VerifyVirtualCamera(Dictionary<string, object> checks, string directory, bool registered)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User ?? throw new InvalidOperationException("Windows account is missing.");
        if (registered && !VirtualCameraRegistration.IsRegistered(sid, currentComponent: true))
            throw new InvalidOperationException("Register this build's camera in Fluxelier first.");
        var original = _engine.Project;
        var fixture = new MixerEngine();
        var layer = fixture.Project.Layers[0];
        var path = Path.Combine(directory, "camera-colors.frag");
        await File.WriteAllTextAsync(path, """
            void mainImage(out vec4 c, in vec2 p) {
                c = p.y > iResolution.y * 0.5 ? vec4(1.0, 0.0, 0.0, 1.0) : vec4(0.0, 0.0, 1.0, 1.0);
            }
            """);
        fixture.SetClip(layer.Id, 0, new() { Name = "Camera colors", Kind = SourceKind.Shader, Source = path });
        var output = new VirtualCameraOutput(sid, blackout: false, testClass: registered ? null : Guid.NewGuid());
        Process? reader = null;
        string? deviceId = null;
        var windowsDevices = new DirectShowCaptureBackend(_media.FfmpegPath);
        try
        {
            await output.Ready;
            if (registered)
            {
                if (string.IsNullOrWhiteSpace(output.SymbolicLink)) throw new IOException("Windows did not return a camera device path.");
                checks["Windows published the session camera"] = true;
            }
            _preview.ProgramVirtualCamera = output;
            _engine.Load(fixture.Project);
            _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
            if (registered && _media.FfmpegPath is { } ffmpeg)
            {
                deviceId = await FindDirectShowDevice();
                if (deviceId is null) throw new IOException("Windows did not enumerate the Fluxelier camera over DirectShow.");
                reader = StartReader(ffmpeg, deviceId);
                checks["An independent Windows camera reader opens the exact Fluxelier device"] = true;
            }
            await Check("The camera supplies oriented 720p Program with BT.709 NV12 colors", frame =>
                Pixel(frame, 180) is (62 or 63 or 64, >= 100 and <= 104, >= 238 and <= 241) &&
                Pixel(frame, 540) is (31 or 32 or 33, >= 238 and <= 241, >= 116 and <= 120));

            _engine.Execute(new(ControlAction.MasterOpacity), .5);
            await Check("The final master fader attenuates the camera", frame => Pixel(frame, 180) is (>= 37 and <= 42, _, _));
            _preview.IsVisible = false;
            _engine.Execute(new(ControlAction.Blackout));
            await Check("Blackout replaces the cached picture while Program rendering is hidden", Black);

            _engine.Execute(new(ControlAction.Blackout));
            await Check("A hidden surface cannot revive a frame from before Blackout", Black);
            _preview.IsVisible = true;
            _engine.Execute(new(ControlAction.MasterOpacity), 1);
            await Check("A fresh Program frame resumes the camera", frame => Pixel(frame, 180).Y >= 62);
            await CloseReader();
            await output.StopAsync();
            if (!registered) await Check("A stopped publisher leaves the media source black", Black);
            else if (deviceId is not null)
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                while ((await windowsDevices.ListDevicesAsync(deadline.Token)).Any(device => device.Id == deviceId))
                    await Task.Delay(100, deadline.Token);
                checks["Windows removes the stopped camera from enumeration"] = true;
            }
            else
            {
                try
                {
                    await ReadFrame();
                    throw new IOException("The stopped camera is still available through Windows enumeration.");
                }
                catch (COMException error) when (error.HResult == unchecked((int)0x80070490))
                { checks["Windows removes the stopped camera from enumeration"] = true; }
            }
        }
        finally
        {
            _preview.IsVisible = true;
            _preview.ProgramVirtualCamera = null;
            await CloseReader();
            await output.StopAsync();
            _engine.Load(original);
        }

        async Task Check(string label, Func<byte[], bool> passes)
        {
            var expires = DateTime.UtcNow.AddSeconds(6);
            byte[] frame;
            do
            {
                frame = await ReadFrame();
                if (passes(frame)) { checks[label] = true; return; }
                await Task.Delay(50);
            } while (DateTime.UtcNow < expires);
            throw new IOException($"{label}. Sample values {Pixel(frame, 180)} and {Pixel(frame, 540)}. {_preview.RenderError} {output.Status} {output.Counters}.");
        }

        async Task<byte[]> ReadFrame()
        {
            try
            {
                if (reader is not null)
                {
                    var frame = new byte[VirtualCameraOutput.FrameBytes];
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    await reader.StandardOutput.BaseStream.ReadExactlyAsync(frame, timeout.Token);
                    return frame;
                }
                return await Task.Run(() => VirtualCameraOutput.ReadSmokeFrame(output.CameraClass, sid, output.SymbolicLink))
                    .WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (Exception error) when (error is TimeoutException or OperationCanceledException)
            { throw new IOException($"Windows camera read timed out. {output.Counters}.", error); }
        }

        async Task<string?> FindDirectShowDevice()
        {
            var link = output.SymbolicLink!;
            var endOfInstance = link.IndexOf("#{", StringComparison.Ordinal);
            if (endOfInstance <= 0) throw new IOException("Windows returned an unexpected camera device path.");
            var instance = link[..endOfInstance];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            do
            {
                var match = (await windowsDevices.ListDevicesAsync(timeout.Token)).SingleOrDefault(device =>
                    device.Id.Contains(instance, StringComparison.OrdinalIgnoreCase));
                if (match is not null) return match.Id;
                await Task.Delay(100, timeout.Token);
            } while (!timeout.IsCancellationRequested);
            return null;
        }

        async Task CloseReader()
        {
            if (reader is null) return;
            try
            {
                if (!reader.HasExited) reader.Kill(entireProcessTree: true);
                await reader.WaitForExitAsync();
            }
            finally { reader.Dispose(); reader = null; }
        }

        static Process StartReader(string ffmpeg, string deviceId)
        {
            var info = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-rtbufsize", "16M",
                "-f", "dshow", "-i", "video=" + deviceId, "-an", "-threads", "1", "-pix_fmt", "nv12", "-f", "rawvideo", "pipe:1" })
                info.ArgumentList.Add(argument);
            return Process.Start(info) ?? throw new IOException("Could not start the Windows camera reader.");
        }

        static bool Black(byte[] frame) => Pixel(frame, 180) == (16, 128, 128) && Pixel(frame, 540) == (16, 128, 128);
        static (byte Y, byte U, byte V) Pixel(byte[] frame, int row)
        {
            const int column = VirtualCameraOutput.Width / 2;
            var chroma = VirtualCameraOutput.Width * (VirtualCameraOutput.Height + row / 2) + column;
            return (frame[row * VirtualCameraOutput.Width + column], frame[chroma], frame[chroma + 1]);
        }
    }
}
