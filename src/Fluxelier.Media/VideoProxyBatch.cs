using System.Globalization;
using Fluxelier.Core;

namespace Fluxelier.Media;

public sealed record VideoProxyProgress(int Index, int Total, string Name, string Stage, double Fraction);

/// <summary>Small copies cost little space. Hap copies are large but go to the graphics card as they are, and Hap Q keeps fine gradients.</summary>
public enum VideoCopyKind { Small, Hap, HapQ }

/// <summary>Owns the files of one batch until the session has accepted their proxy links.</summary>
public sealed class VideoProxyBatch(string ffmpeg, string ffprobe, string root) : IAsyncDisposable
{
    private string? _directory;

    public static string DefaultDirectory => AppDataPaths.For("Media", "Proxies");
    /// <summary>Videos of the last batch that are Hap already and need no copy.</summary>
    public int AlreadyHap { get; private set; }

    public async Task<IReadOnlyList<(MediaResource Original, VideoProxy? Proxy)>> PrepareAsync(
        IReadOnlyList<MediaResource> videos, VideoCopyKind kind, IProgress<VideoProxyProgress>? progress, CancellationToken cancellation)
    {
        var review = await InspectAsync(videos, kind, progress, cancellation);
        return await PrepareReviewedAsync(review, progress, cancellation);
    }

    internal async Task<VideoCopyPlan> InspectAsync(IReadOnlyList<MediaResource> videos, VideoCopyKind kind,
        IProgress<VideoProxyProgress>? progress, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (kind != VideoCopyKind.Small && !(await ExternalProcess.RunAsync(ffmpeg, ["-hide_banner", "-encoders"], null, TimeSpan.FromSeconds(20), cancellation)).Contains(" hap "))
            throw new NotSupportedException("This FFmpeg cannot write Hap videos. The full builds for Windows can. Small copies work with every build.");
        var items = new List<VideoCopyItem>(videos.Count);
        for (var index = 0; index < videos.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var video = videos[index];
            progress?.Report(new(index, videos.Count, video.Name, "Checking", 0));
            try
            {
                var stamp = VideoProxyInspector.Snapshot(video.Source);
                if (video.Proxy is { } existing && VideoProxyInspector.IsCurrent(video, existing) && Serves(existing.Path, kind))
                    items.Add(new(video, stamp, CopyAction.UseExisting, "Existing copy"));
                else if (kind != VideoCopyKind.Small && HapFormat(video.Source) is not null)
                    items.Add(new(video, stamp, CopyAction.AlreadyHap, "Already Hap"));
                else
                {
                    var metadata = await MediaProbe.ReadAsync(SourceKind.Video, video.Source, ffprobe, cancellation);
                    if (metadata is not { DurationSeconds: > 0, FrameRate: > 0, Width: > 0, Height: > 0 })
                        throw new InvalidDataException("A copy needs a video with known dimensions, length and frame rate.");
                    var (label, bytes) = Estimate(metadata, kind);
                    items.Add(new(video, stamp, CopyAction.Encode, label, metadata, bytes));
                }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException)
            {
                throw new IOException($"{video.Name} · {error.Message}", error);
            }
        }
        cancellation.ThrowIfCancellationRequested();
        return new(root, kind, [.. items], StorageSpace.Available(root));
    }

    internal async Task<IReadOnlyList<(MediaResource Original, VideoProxy? Proxy)>> PrepareReviewedAsync(
        VideoCopyPlan review, IProgress<VideoProxyProgress>? progress, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (review.Directory != root) throw new InvalidOperationException("The copy destination changed.");
        var id = Guid.NewGuid().ToString("N");
        var stage = Path.Combine(root, ".partial-" + id);
        var final = Path.Combine(root, id);
        var links = new List<(MediaResource, VideoProxy?)>();
        var kind = review.Kind;
        AlreadyHap = review.AlreadyHap;
        // A share, linked copy or local volume may have changed while the operator read the review.
        foreach (var item in review.Items)
        {
            cancellation.ThrowIfCancellationRequested();
            item.RequireCurrent();
        }
        var remaining = review.Estimate;
        foreach (var item in review.Items)
        {
            if (item.Action != CopyAction.Encode) continue;
            cancellation.ThrowIfCancellationRequested();
            var video = item.Source;
            var current = links.Count;
            void Report(string phase, double fraction) => progress?.Report(new(current, review.NewCount, video.Name, phase, fraction));
            try
            {
                var metadata = item.Metadata!;
                var duration = metadata.DurationSeconds!.Value;
                var plan = Plan(metadata, kind);
                var original = item.Stamp;
                if (review.NeedsSpace(StorageSpace.Available(root), remaining))
                    throw new IOException("Too little space for the remaining playback copies and a 2 GiB reserve.");
                remaining -= item.EstimatedBytes;
                if (_directory is null) _directory = Directory.CreateDirectory(stage).FullName;
                var fileName = video.Id.ToString("N") + plan.Extension;
                var path = Path.Combine(stage, fileName);
                Report("Encoding", 0);
                await EncodeAsync(video.Source, path, duration, plan, fraction => Report("Encoding", fraction), cancellation);
                Report("Verifying", .99);
                var proxy = VideoProxyInspector.Snapshot(path);
                var encoded = await MediaProbe.ReadAsync(SourceKind.Video, path, ffprobe, cancellation);
                if (proxy.Size <= 0 || encoded.Codec != plan.Codec || !Serves(path, kind))
                    throw new InvalidDataException("FFmpeg wrote a copy that cannot be used.");
                VideoProxyInspector.ValidateMatch(metadata, encoded, kind == VideoCopyKind.Small ? 1 : 2);
                if (VideoProxyInspector.Snapshot(video.Source) != original || VideoProxyInspector.Snapshot(path) != proxy)
                    throw new IOException("The original or its copy changed in the meantime.");
                links.Add((video, new(Path.Combine(final, fileName), original.Size, original.Ticks, proxy.Size, proxy.Ticks, FullSize: kind != VideoCopyKind.Small)));
                Report("Verified", 1);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException)
            {
                throw new IOException($"{video.Name} · {error.Message}", error);
            }
        }

        cancellation.ThrowIfCancellationRequested();
        if (links.Count > 0)
        {
            await MediaCacheFiles.RetryAsync(() => Directory.Move(stage, final), cancellation);
            _directory = final;
        }
        return links;
    }

    private static FrameFormat? HapFormat(string path)
    {
        try { using var movie = HapMovie.Open(path); return movie?.Format; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>A video with transparent parts has the same copy for both kinds of Hap.</summary>
    private static bool Serves(string path, VideoCopyKind kind) => HapFormat(path) switch
    {
        null => kind == VideoCopyKind.Small,
        FrameFormat.Dxt1 => kind == VideoCopyKind.Hap,
        FrameFormat.YCoCg => kind == VideoCopyKind.HapQ,
        _ => kind != VideoCopyKind.Small
    };

    private sealed record EncodingPlan(string Codec, string Extension, string Scale, string[] Arguments, double BytesPerPixel, int LongEdge, int ShortEdge);

    private static EncodingPlan Plan(MediaMetadata metadata, VideoCopyKind kind)
    {
        // Fit within the edges, turned for upright videos, without enlarging smaller sources.
        static string Fit(int longEdge, int shortEdge) =>
            $"scale=w='min(iw,if(gte(iw,ih),{longEdge},{shortEdge}))':h='min(ih,if(gte(iw,ih),{shortEdge},{longEdge}))':force_original_aspect_ratio=decrease";
        if (kind == VideoCopyKind.Small)
        {
            // Keep alpha, higher bit depths and other pixel formats on the FFV1 path.
            var compact = metadata.PixelFormat == "yuv420p" && metadata.Width % 2 == 0 && metadata.Height % 2 == 0;
            return compact
                ? new("mpeg4", ".mp4", Fit(1280, 720) + ":force_divisible_by=2", ["-fps_mode", "passthrough", "-enc_time_base", "1:60000", "-c:v", "mpeg4", "-q:v", "4", "-pix_fmt", "yuv420p", "-g", "1"], 0, 1280, 720)
                : new("ffv1", ".mkv", Fit(1280, 720), ["-fps_mode", "passthrough", "-enc_time_base", "demux", "-c:v", "ffv1", "-level", "3", "-g", "1"], 0, 1280, 720);
        }
        var format = HasAlpha(metadata.PixelFormat) ? "hap_alpha" : kind == VideoCopyKind.HapQ ? "hap_q" : "hap";
        // Pictures of equal length let the player find each of them without a list, and blocks of four pixels need such edges.
        return new("hap", ".mov", Fit(3840, 2160) + ":force_divisible_by=4,format=rgba",
            ["-fps_mode", "cfr", "-r", metadata.FrameRate!.Value.ToString("0.######", CultureInfo.InvariantCulture), "-c:v", "hap", "-format", format, "-compressor", "snappy"],
            format == "hap" ? .5 : 1, 3840, 2160);
    }

    private static bool HasAlpha(string? pixelFormat) => pixelFormat is not null &&
        (pixelFormat.StartsWith("yuva", StringComparison.Ordinal) || pixelFormat.StartsWith("gbrap", StringComparison.Ordinal) || pixelFormat.StartsWith("ya", StringComparison.Ordinal) ||
         pixelFormat.StartsWith("rgba", StringComparison.Ordinal) || pixelFormat.StartsWith("bgra", StringComparison.Ordinal) || pixelFormat is "argb" or "abgr" or "pal8");

    // Plan from the same size limits and alpha routing as the encoder. Compression and MOV overhead vary.
    internal static (string Label, long? Bytes) Estimate(MediaMetadata metadata, VideoCopyKind kind)
    {
        var plan = Plan(metadata, kind);
        if (plan.BytesPerPixel == 0) return (plan.Codec == "mpeg4" ? "MPEG-4" : "FFV1", null);
        var width = metadata.Width!.Value;
        var height = metadata.Height!.Value;
        var scale = Math.Min(1, Math.Min((double)plan.LongEdge / Math.Max(width, height), (double)plan.ShortEdge / Math.Min(width, height)));
        var frames = Math.Ceiling(metadata.DurationSeconds!.Value * metadata.FrameRate!.Value);
        var bytes = Math.Ceiling(width * scale * height * scale * plan.BytesPerPixel * frames);
        var label = HasAlpha(metadata.PixelFormat) ? "Hap Alpha" : kind == VideoCopyKind.HapQ ? "Hap Q" : "Hap";
        return (label, bytes >= long.MaxValue ? long.MaxValue : (long)bytes);
    }

    private Task<string> EncodeAsync(string source, string destination, double duration, EncodingPlan plan, Action<double> progress, CancellationToken cancellation) =>
        ExternalProcess.RunAsync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-nostdin", "-n", "-xerror",
            "-threads", "2", "-protocol_whitelist", "file,pipe", "-noautorotate", "-i", source,
            "-map", "0:v:0", "-an", "-sn", "-dn", "-filter_threads", "1", "-vf", plan.Scale,
            ..plan.Arguments, "-threads", "2", "-progress", "pipe:1", "-nostats", destination],
            null, TimeSpan.FromHours(6), cancellation, line =>
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                    long.TryParse(line.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out var microseconds))
                    progress(Math.Clamp(microseconds / 1_000_000d / duration, 0, .98));
            });

    public void KeepFiles() => _directory = null;

    /// <summary>All copies on this computer, whichever set made them.</summary>
    public static (int Files, long Bytes) Measure(string root)
    {
        var (files, bytes) = (0, 0L);
        if (Directory.Exists(root))
            foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories)) (files, bytes) = (files + 1, bytes + file.Length);
        return (files, bytes);
    }

    /// <summary>Sets that used a copy go back to its original. Returns how many files stayed because something still plays them.</summary>
    public static int DeleteAll(string root)
    {
        var kept = 0;
        if (!Directory.Exists(root)) return kept;
        foreach (var directory in Directory.GetDirectories(root))
        {
            foreach (var file in Directory.GetFiles(directory))
                try { File.Delete(file); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { kept++; }
            try { Directory.Delete(directory); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return kept;
    }

    public async ValueTask DisposeAsync()
    {
        if (_directory is { } directory)
            await Task.Run(() => MediaCacheFiles.RetryAsync(() => Directory.Delete(directory, recursive: true), CancellationToken.None));
    }
}
