using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Fluxelier.Core;

namespace Fluxelier.Media;

public sealed record ThumbnailPixels(int Width, int Height, byte[] Rgba, bool Premultiplied)
{
    /// <summary>Length of the file, or null for a still image and where the decoder does not know it.</summary>
    public double? Seconds { get; init; }
    /// <summary>Size, frame rate and codec of the file in a few words.</summary>
    public string? Details { get; init; }
    public bool IsHap { get; init; }
}

/// <summary>One bounded, short-lived decoder. No preview files or long-running video loops.</summary>
public static partial class ThumbnailExtractor
{
    public const int Width = 240, Height = 135;
    public static Task<ThumbnailPixels> ExtractAsync(ClipDefinition clip, string executable, CancellationToken cancellationToken = default) =>
        ExtractCore(clip,executable,Width,Height,clip.PosterSeconds,cancellationToken);

    /// <summary>First decoded frame at a requested source time; ignores the placement's In/Out and poster selection.</summary>
    public static Task<ThumbnailPixels> ExtractFrameAsync(ClipDefinition clip,string executable,double seconds,CancellationToken cancellationToken = default)
    {
        if (!ClipPlayback.Supports(clip.Kind)) throw new NotSupportedException("Timeline previews require a video, GIF or APNG.");
        if (!double.IsFinite(seconds) || seconds is < 0 or > ClipPlayback.MaximumSeconds) throw new ArgumentOutOfRangeException(nameof(seconds));
        return ExtractCore(clip,executable,ScrubPreview.Width,ScrubPreview.Height,seconds,cancellationToken);
    }
    /// <summary>How many moments of a video lie one above the other in the picture of <see cref="ExtractMomentsAsync"/>.</summary>
    public const int Moments = 8;
    private const double ShortVideo = 30;

    /// <summary>
    /// Frames spread over a whole video. A short loop often has a single key frame, so it is read once from start to end. A long video
    /// only gives the key frames nearest to each moment. The decoder stays behind everything that plays.
    /// </summary>
    public static async Task<ThumbnailPixels> ExtractMomentsAsync(string path, double seconds, string executable, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(seconds) || seconds is <= 0 or > ClipPlayback.MaximumSeconds) throw new ArgumentOutOfRangeException(nameof(seconds));
        cancellationToken.ThrowIfCancellationRequested();
        string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
        var picture = FormattableString.Invariant($"scale={Width}:{Height}:force_original_aspect_ratio=decrease,format=rgba,pad={Width}:{Height}:(ow-iw)/2:(oh-ih)/2:color=black@0");
        // A background strip must not start a full CPU-sized filter pool alongside live decoding.
        var arguments = new List<string> { "-filter_threads", "1", "-filter_complex_threads", "1" };
        if (seconds <= ShortVideo)
        {
            arguments.AddRange(["-threads", "1", "-protocol_whitelist", "file,pipe", "-i", path, "-an", "-sn", "-dn", "-vf",
                $"fps={Number(Moments / seconds)}:start_time=0,{picture},tpad=stop=-1:stop_mode=clone,trim=end_frame={Moments},tile=1x{Moments}"]);
        }
        else
        {
            for (var moment = 0; moment < Moments; moment++)
                arguments.AddRange(["-skip_frame", "nokey", "-noaccurate_seek", "-ss", Number(seconds * (moment + .5) / Moments), "-threads", "1", "-protocol_whitelist", "file,pipe", "-i", path]);
            var rows = Enumerable.Range(0, Moments).ToArray();
            arguments.AddRange(["-filter_complex", string.Concat(rows.Select(row => $"[{row}:v:0]trim=end_frame=1,setpts=PTS-STARTPTS,{picture}[m{row}];")) +
                string.Concat(rows.Select(row => $"[m{row}]")) + $"vstack=inputs={Moments}[all]", "-map", "[all]"]);
        }
        return await Read(executable, arguments, Width, Height * Moments, background: true, cancellationToken);
    }

    private static async Task<ThumbnailPixels> ExtractCore(ClipDefinition clip, string executable, int width, int height, double? sourceTime, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(clip.Source)) throw new FileNotFoundException("Preview source is missing.", clip.Source);
        if (clip.Kind is SourceKind.Shader or SourceKind.Generator) throw new NotSupportedException("Shaders need a GPU preview.");
        var arguments = new List<string> { "-threads", "1" };
        var playback = ClipPlayback.Supports(clip.Kind) ? sourceTime is { } time ? new ClipPlayback(time) : clip.Playback : new();
        var seek = FfmpegSeek.For(playback);
        if (clip.Kind == SourceKind.Gif) arguments.AddRange(["-ignore_loop", "1"]);
        if (seek.Start > 0) arguments.AddRange(["-ss", seek.Start.ToString("R", CultureInfo.InvariantCulture)]);
        if (seek.Duration is { } inputDuration) arguments.AddRange(["-t", inputDuration.ToString("R", CultureInfo.InvariantCulture)]);
        // Trim before selection; scale before buffering twelve candidate frames.
        arguments.AddRange(["-protocol_whitelist", "file,pipe", "-i", clip.Source, "-map", "0:v:0", "-an", "-sn", "-dn", "-filter_threads", "1", "-vf",
            seek.Filter + $"scale={width}:{height}:force_original_aspect_ratio=decrease,format=rgba,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:color=black@0" + (sourceTime is null ? ",thumbnail=12" : "")]);
        var pixels = await Read(executable, arguments, width, height, background: false, cancellationToken);
        return clip.Kind == SourceKind.Image ? pixels with { Seconds = null } : pixels;
    }

    /// <summary>Runs one decoder for one picture. It never outlives the call.</summary>
    private static async Task<ThumbnailPixels> Read(string executable, List<string> arguments, int width, int height, bool background, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in (string[])["-hide_banner", "-loglevel", "level+info", "-nostats", "-nostdin", .. arguments, "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgba", "-threads", "1", "pipe:1"])
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Preview decoder did not start.");
        if (background)
            try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        var errors = ReadLog(process.StandardError);
        try
        {
            var pixels = new byte[width * height * 4];
            await process.StandardOutput.BaseStream.ReadExactlyAsync(pixels, timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var log = await errors;
            if (process.ExitCode != 0) throw new IOException(log.Errors);
            return new(width, height, pixels, false) { Seconds = log.Seconds, Details = log.Details, IsHap = log.Codec == "hap" };
        }
        catch (EndOfStreamException)
        {
            await process.WaitForExitAsync(timeout.Token);
            throw new IOException("No preview frame. " + (await errors).Errors);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new TimeoutException("Preview decoding exceeded 8 seconds."); }
        finally
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync();
            await errors;
        }
    }

    private sealed record Log(string Errors, double? Seconds, string? Codec, string? Details);

    /// <summary>The decoder describes the file beside its own messages, so nobody has to ask for that a second time.</summary>
    private static async Task<Log> ReadLog(StreamReader reader)
    {
        var tail = "";
        double? seconds = null;
        (string Codec, string Details)? picture = null;
        while (await reader.ReadLineAsync() is { } line)
        {
            picture ??= Describe(line);
            if (seconds is null && LengthLine().Match(line) is { Success: true } length &&
                TimeSpan.TryParse(length.Groups[1].Value, CultureInfo.InvariantCulture, out var time)) seconds = time.TotalSeconds;
            if (!line.Contains("[error]") && !line.Contains("[fatal]")) continue;
            tail += line + '\n';
            if (tail.Length > 2048) tail = tail[^2048..];
        }
        return new(tail.Trim(), seconds, picture?.Codec, picture?.Details);
    }

    /// <summary>Reads the line about the picture of the input, for example: Stream #0:0: Video: h264 (High), yuv420p, 1920x1080, 30 fps</summary>
    internal static (string Codec, string Details)? Describe(string line)
    {
        if (PictureLine().Match(line) is not { Success: true } match) return null;
        var codec = match.Groups["codec"].Value;
        var name = codec switch
        {
            "h264" => "H.264", "hevc" => "H.265", "av1" => "AV1", "vp8" => "VP8", "vp9" => "VP9", "hap" => "Hap", "dxv" => "DXV", "prores" => "ProRes", "mpeg4" => "MPEG-4",
            "mjpeg" => "JPEG", "ffv1" => "FFV1", _ => codec.ToUpperInvariant()
        };
        var rate = match.Groups["rate"] is { Success: true } fps && codec is not ("mjpeg" or "png" or "webp" or "bmp" or "tiff") ? $" · {fps.Value} fps" : "";
        return (codec, $"{match.Groups["width"].Value} × {match.Groups["height"].Value}{rate} · {name}");
    }

    [GeneratedRegex(@"Stream #\d+:\d+.*?: Video: (?<codec>\w+).*?, (?<width>\d{1,5})x(?<height>\d{1,5})\b(?:.*?, (?<rate>[\d.]+) fps)?")]
    private static partial Regex PictureLine();

    [GeneratedRegex(@"Duration: (\d+:\d\d:\d\d(?:\.\d+)?)")]
    private static partial Regex LengthLine();
}
