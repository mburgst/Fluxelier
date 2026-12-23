using System.Diagnostics;
using System.Text;
using VideoMixer.Core;

namespace VideoMixer.Media;

public sealed record LiveCaptureDevice(string Id, string Name);

/// <summary>Video-only backend. Fill one RGBA buffer and publish before requesting the next buffer.</summary>
public interface ILiveCaptureBackend
{
    Task<IReadOnlyList<LiveCaptureDevice>> ListDevicesAsync(CancellationToken cancellation);
    Task CaptureAsync(string deviceId, Func<Memory<byte>> nextFrame, Action publish, CancellationToken cancellation);
}

internal sealed class DirectShowCaptureBackend(string? ffmpeg) : ILiveCaptureBackend
{
    private const string DiagnosticPrefix = "[dshow @ ";
    private const string InputPrefix = "[in#0 @ ";
    private const int MaxDevices = 128;
    private const int MaxDeviceListingChars = 128 * 1024;

    public async Task<IReadOnlyList<LiveCaptureDevice>> ListDevicesAsync(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        using var process = Start(["-hide_banner", "-loglevel", "info", "-nostdin", "-list_devices", "true", "-f", "dshow", "-i", "dummy"]);
        using var stop = timeout.Token.Register(() => Kill(process));
        var output = ReadListing(process.StandardError, timeout.Token);
        var discard = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
        try
        {
            var listing = await output.ConfigureAwait(false);
            await discard.ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            timeout.Token.ThrowIfCancellationRequested();
            // DirectShow exits after listing, sometimes with a nonzero status.
            if (!HasDeviceListing(listing))
                throw new IOException("FFmpeg could not list DirectShow devices. Verify the installed build supports DirectShow.");
            return ParseDevices(listing);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException("Windows device discovery timed out.");
        }
        finally
        {
            Kill(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            try { await discard.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
    }

    internal static IReadOnlyList<LiveCaptureDevice> ParseDevices(string listing)
    {
        var devices = new List<LiveCaptureDevice>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        using var reader = new StringReader(listing);
        string? name = null;
        while (reader.ReadLine() is { } line)
        {
            if (DiagnosticText(line) is not { } text) continue;
            const string alternative = "Alternative name \"";
            if (text.StartsWith(alternative, StringComparison.Ordinal) && text.EndsWith('"'))
            {
                var id = text[alternative.Length..^1];
                if (name is not null && LiveCaptureDeviceId.IsValid(id) && ids.Add(id))
                {
                    if (devices.Count == MaxDevices) throw new IOException("Too many DirectShow video devices.");
                    devices.Add(new(id, name));
                }
                name = null;
                continue;
            }

            name = null;
            var closingQuote = text.LastIndexOf('"');
            if (text.StartsWith('"') && closingQuote > 1 && text.EndsWith(')'))
            {
                var mediaTypes = text[(closingQuote + 1)..^1].TrimStart();
                if (!mediaTypes.StartsWith('(') || !mediaTypes[1..].Split(',', StringSplitOptions.TrimEntries).Contains("video"))
                    continue;
                var friendly = new string(text[1..closingQuote].Where(c => !char.IsControl(c)).Take(128).ToArray()).Trim();
                name = friendly.Length == 0 ? "Video input" : friendly;
            }
        }
        return devices.AsReadOnly();
    }

    private static bool HasDeviceListing(string listing)
    {
        using var reader = new StringReader(listing);
        while (reader.ReadLine() is { } line)
            if (DiagnosticText(line) is { } text &&
                (text.StartsWith("Alternative name \"", StringComparison.Ordinal) ||
                    text.StartsWith("Could not enumerate video devices", StringComparison.Ordinal) ||
                    text.StartsWith("Could not enumerate audio devices", StringComparison.Ordinal)))
                return true;
        return false;
    }

    private static string? DiagnosticText(string line)
    {
        if (!line.StartsWith(DiagnosticPrefix, StringComparison.Ordinal) && !line.StartsWith(InputPrefix, StringComparison.Ordinal))
            return null;
        var end = line.IndexOf(']');
        return end < 0 ? null : line[(end + 1)..].Trim();
    }

    public async Task CaptureAsync(string deviceId, Func<Memory<byte>> nextFrame, Action publish, CancellationToken cancellation)
    {
        if (!LiveCaptureDeviceId.IsValid(deviceId)) throw new ArgumentException("Invalid video device identifier.", nameof(deviceId));
        cancellation.ThrowIfCancellationRequested();
        var width = LiveCaptureLease.Width;
        var height = LiveCaptureLease.Height;
        // Driver defaults maximize compatibility with physical and virtual cameras.
        // Normalize the delivered frames, not the negotiated hardware mode.
        var filter = FormattableString.Invariant($"fps=30,scale={width}:{height}:force_original_aspect_ratio=decrease:reset_sar=1,format=rgba,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:color=black@0");
        using var process = Start(["-hide_banner", "-loglevel", "error", "-nostdin", "-threads", "2",
            "-f", "dshow", "-rtbufsize", "16M", "-i", "video=" + deviceId, "-map", "0:v:0", "-an", "-sn", "-dn",
            "-filter_threads", "1", "-vf", filter, "-c:v", "rawvideo", "-threads:v", "1", "-pix_fmt", "rgba", "-f", "rawvideo", "pipe:1"]);
        using var stop = cancellation.Register(() => Kill(process));
        var error = ReadErrorTail(process.StandardError);
        var published = false;
        try
        {
            while (true)
            {
                await process.StandardOutput.BaseStream.ReadExactlyAsync(nextFrame(), cancellation).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                publish();
                published = true;
            }
        }
        catch (EndOfStreamException)
        {
            Kill(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            var detail = await error.ConfigureAwait(false);
            if (published) throw new IOException("Video signal stopped. Check the connection, then launch the clip again.");
            throw new IOException(OpenError(detail));
        }
        finally
        {
            Kill(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await error.ConfigureAwait(false);
        }
    }

    internal static string OpenError(string detail)
    {
        if (detail.Contains("Could not find video device", StringComparison.OrdinalIgnoreCase))
            return "Video device not found. Connect the original device or select another one.";
        if (detail.Contains("access is denied", StringComparison.OrdinalIgnoreCase) ||
            detail.Contains("permission denied", StringComparison.OrdinalIgnoreCase))
            return "Windows denied camera access. Check the camera privacy settings.";
        if (detail.Contains("device is busy", StringComparison.OrdinalIgnoreCase) ||
            detail.Contains("device is in use", StringComparison.OrdinalIgnoreCase))
            return "The video device is busy. Release it in the other app, then try again.";
        return "Could not open the video device. Check its signal, camera permissions and whether another app is using it.";
    }

    private Process Start(string[] arguments)
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Live video input requires Windows DirectShow.");
        if (ffmpeg is null) throw new FileNotFoundException("FFmpeg is unavailable. Install the project's local FFmpeg tools.");
        var info = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return Process.Start(info) ?? throw new IOException("FFmpeg did not start.");
    }

    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    private static async Task<string> ReadListing(StreamReader reader, CancellationToken token)
    {
        var result = new StringBuilder();
        var buffer = new char[2048];
        while (await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false) is var size && size > 0)
        {
            if (result.Length + size > MaxDeviceListingChars) throw new IOException("DirectShow device listing exceeded its size limit.");
            result.Append(buffer, 0, size);
        }
        return result.ToString();
    }

    private static async Task<string> ReadErrorTail(StreamReader reader)
    {
        const int limit = 8 * 1024;
        var result = new StringBuilder();
        var buffer = new char[2048];
        while (await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false) is var size && size > 0)
        {
            result.Append(buffer, 0, size);
            if (result.Length > limit) result.Remove(0, result.Length - limit);
        }
        return result.ToString();
    }
}
