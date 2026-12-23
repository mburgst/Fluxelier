using System.Globalization;
using VideoMixer.Core;

namespace VideoMixer.Media;

public sealed record VideoProxyProgress(int Index, int Total, string Name, string Stage, double Fraction);

/// <summary>Owns the files of one batch until the session has accepted their proxy links.</summary>
public sealed class VideoProxyBatch(string ffmpeg, string ffprobe, string root) : IAsyncDisposable
{
    private string? _directory;

    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VideoMixer", "Media", "Proxies");

    public async Task<IReadOnlyList<(MediaResource Original, VideoProxy? Proxy)>> PrepareAsync(
        IReadOnlyList<MediaResource> videos, IProgress<VideoProxyProgress>? progress, CancellationToken cancellation)
    {
        var id = Guid.NewGuid().ToString("N");
        var stage = Path.Combine(root, ".partial-" + id);
        var final = Path.Combine(root, id);
        var links = new List<(MediaResource, VideoProxy?)>();
        for (var index = 0; index < videos.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var video = videos[index];
            var current = index;
            void Report(string phase, double fraction) => progress?.Report(new(current, videos.Count, video.Name, phase, fraction));

            Report("Checking", 0);
            if (video.Proxy is { } existing && VideoProxyInspector.IsCurrent(video, existing))
            {
                Report("Existing proxy", 1);
                continue;
            }

            try
            {
                var original = VideoProxyInspector.Snapshot(video.Source);
                var metadata = await MediaProbe.ReadAsync(SourceKind.Video, video.Source, ffprobe, cancellation);
                if (metadata.DurationSeconds is not { } duration || metadata.FrameRate is null)
                    throw new InvalidDataException("Proxy creation requires a known source duration and frame rate.");
                // Keep alpha, higher bit depths and other pixel formats on the FFV1 path.
                var useMpeg4 = metadata.PixelFormat == "yuv420p" && metadata.Width % 2 == 0 && metadata.Height % 2 == 0;
                var codec = useMpeg4 ? "mpeg4" : "ffv1";
                if (_directory is null) _directory = Directory.CreateDirectory(stage).FullName;
                var fileName = video.Id.ToString("N") + (useMpeg4 ? ".mp4" : ".mkv");
                var path = Path.Combine(stage, fileName);
                Report("Encoding", 0);
                await EncodeAsync(video.Source, path, duration, useMpeg4, fraction => Report("Encoding", fraction), cancellation);
                Report("Verifying", .99);
                var proxy = VideoProxyInspector.Snapshot(path);
                var encoded = await MediaProbe.ReadAsync(SourceKind.Video, path, ffprobe, cancellation);
                if (proxy.Size <= 0 || encoded.Codec != codec)
                    throw new InvalidDataException("The generated proxy is invalid.");
                VideoProxyInspector.ValidateMatch(metadata, encoded);
                if (VideoProxyInspector.Snapshot(video.Source) != original || VideoProxyInspector.Snapshot(path) != proxy)
                    throw new IOException("The original or proxy file changed during preparation.");
                links.Add((video, new(Path.Combine(final, fileName), original.Size, original.Ticks, proxy.Size, proxy.Ticks)));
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

    private Task<string> EncodeAsync(string source, string destination, double duration, bool useMpeg4,
        Action<double> progress, CancellationToken cancellation)
    {
        // Fit within 1280×720 (720×1280 for portrait) without enlarging smaller sources.
        const string scale = "scale=w='min(iw,if(gte(iw,ih),1280,720))':h='min(ih,if(gte(iw,ih),720,1280))':force_original_aspect_ratio=decrease";
        string[] encoding = useMpeg4
            ? ["-enc_time_base", "1:60000", "-c:v", "mpeg4", "-q:v", "4", "-pix_fmt", "yuv420p"]
            : ["-enc_time_base", "demux", "-c:v", "ffv1", "-level", "3"];
        return ExternalProcess.RunAsync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-nostdin", "-n", "-xerror",
            "-threads", "2", "-protocol_whitelist", "file,pipe", "-noautorotate", "-i", source,
            "-map", "0:v:0", "-an", "-sn", "-dn", "-filter_threads", "1", "-vf", useMpeg4 ? scale + ":force_divisible_by=2" : scale,
            "-fps_mode", "passthrough", ..encoding, "-g", "1", "-threads", "2",
            "-progress", "pipe:1", "-nostats", destination],
            null, TimeSpan.FromHours(2), cancellation, line =>
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                    long.TryParse(line.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out var microseconds))
                    progress(Math.Clamp(microseconds / 1_000_000d / duration, 0, .98));
            });
    }

    public void KeepFiles() => _directory = null;

    public async ValueTask DisposeAsync()
    {
        if (_directory is { } directory)
            await Task.Run(() => MediaCacheFiles.RetryAsync(() => Directory.Delete(directory, recursive: true), CancellationToken.None));
    }
}
