using System.Diagnostics;
using System.Globalization;
using VideoMixer.Core;

namespace VideoMixer.Media;

public sealed record ThumbnailPixels(int Width, int Height, byte[] Rgba, bool Premultiplied);

/// <summary>One bounded, short-lived decoder. No preview files or long-running video loops.</summary>
public static class ThumbnailExtractor
{
    public const int Width = 160, Height = 90;
    public static Task<ThumbnailPixels> ExtractAsync(ClipDefinition clip, string executable, CancellationToken cancellationToken = default) =>
        ExtractCore(clip,executable,Width,Height,clip.PosterSeconds,cancellationToken);

    /// <summary>First decoded frame at a requested source time; ignores the placement's In/Out and poster selection.</summary>
    public static Task<ThumbnailPixels> ExtractFrameAsync(ClipDefinition clip,string executable,double seconds,CancellationToken cancellationToken = default)
    {
        if (!ClipPlayback.Supports(clip.Kind)) throw new NotSupportedException("Timeline previews require a video or GIF.");
        if (!double.IsFinite(seconds) || seconds is < 0 or > ClipPlayback.MaximumSeconds) throw new ArgumentOutOfRangeException(nameof(seconds));
        return ExtractCore(clip,executable,ScrubPreview.Width,ScrubPreview.Height,seconds,cancellationToken);
    }
    private static async Task<ThumbnailPixels> ExtractCore(ClipDefinition clip,string executable,int width,int height,double? sourceTime,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(clip.Source)) throw new FileNotFoundException("Preview source is missing.", clip.Source);
        if (clip.Kind is SourceKind.Shader or SourceKind.Generator) throw new NotSupportedException("Shaders need a GPU preview.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-threads", "1" }) start.ArgumentList.Add(argument);
        var playback = ClipPlayback.Supports(clip.Kind) ? sourceTime is { } time ? new ClipPlayback(time) : clip.Playback : new();
        var seek=FfmpegSeek.For(playback);
        if (clip.Kind == SourceKind.Gif) { start.ArgumentList.Add("-ignore_loop"); start.ArgumentList.Add("1"); }
        if (seek.Start>0)
        { start.ArgumentList.Add("-ss"); start.ArgumentList.Add(seek.Start.ToString("R",CultureInfo.InvariantCulture)); }
        if (seek.Duration is { } inputDuration)
        { start.ArgumentList.Add("-t"); start.ArgumentList.Add(inputDuration.ToString("R",CultureInfo.InvariantCulture)); }
        // Trim before selection; scale before buffering twelve candidate frames.
        foreach (var argument in new[] { "-protocol_whitelist", "file,pipe", "-i", clip.Source }) start.ArgumentList.Add(argument);
        foreach (var argument in new[] { "-map", "0:v:0", "-an", "-sn", "-dn", "-filter_threads", "1", "-vf",
            seek.Filter+$"scale={width}:{height}:force_original_aspect_ratio=decrease,format=rgba,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:color=black@0"+(sourceTime is null ? ",thumbnail=12" : ""),
            "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgba", "-threads", "1", "pipe:1" }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Preview decoder did not start.");
        var errors = ReadErrors(process.StandardError);
        try
        {
            var pixels = new byte[width*height*4];
            await process.StandardOutput.BaseStream.ReadExactlyAsync(pixels, timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode != 0) throw new IOException(await errors);
            return new(width, height, pixels, false);
        }
        catch (EndOfStreamException)
        {
            await process.WaitForExitAsync(timeout.Token);
            throw new IOException("No preview frame. " + await errors);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new TimeoutException("Preview decoding exceeded 8 seconds."); }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync();
            await errors;
        }
    }

    private static async Task<string> ReadErrors(StreamReader reader)
    {
        var tail = "";
        while (await reader.ReadLineAsync() is { } line) { tail += line+'\n'; if (tail.Length > 2048) tail = tail[^2048..]; }
        return tail.Trim();
    }
}
