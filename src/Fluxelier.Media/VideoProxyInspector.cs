using Fluxelier.Core;

namespace Fluxelier.Media;

public static class VideoProxyInspector
{
    public static async Task<VideoProxy> InspectAsync(MediaResource original, string path, string? ffprobe, CancellationToken cancellation)
    {
        path = Path.GetFullPath(path);
        var before = Snapshot(original.Source);
        var candidate = Snapshot(path);
        var proxy = new VideoProxy(path,before.Size,before.Ticks,candidate.Size,candidate.Ticks);
        if (!proxy.IsValidFor(original)) throw new InvalidDataException("Choose a separate video proxy file.");
        var metadata = await Task.WhenAll(MediaProbe.ReadAsync(SourceKind.Video,original.Source,ffprobe,cancellation),
            MediaProbe.ReadAsync(SourceKind.Video,path,ffprobe,cancellation));
        ValidateMatch(metadata[0], metadata[1]);
        if (Snapshot(original.Source) != before || Snapshot(path) != candidate)
            throw new IOException("The source or proxy changed during inspection.");
        return proxy;
    }

    /// <param name="frames">By how much the lengths may differ. An even frame rate can cost or add a picture at both ends.</param>
    internal static void ValidateMatch(MediaMetadata source, MediaMetadata alternate, int frames = 1)
    {
        if (source.DurationSeconds is not { } length || alternate.DurationSeconds is not { } proxyLength ||
            source.FrameRate is not { } rate || alternate.FrameRate is not { } proxyRate ||
            Math.Abs(length-proxyLength) > frames/Math.Min(rate,proxyRate)+.001 || Math.Abs(rate-proxyRate) > .05 ||
            source.Width is not > 0 || source.Height is not > 0 || alternate.Width is not > 0 || alternate.Height is not > 0 ||
            Math.Abs(source.Width.Value/(double)source.Height.Value-alternate.Width.Value/(double)alternate.Height.Value) > .02)
            throw new InvalidDataException("The proxy needs the same duration, frame rate and aspect ratio as its original.");
    }

    public static bool IsCurrent(MediaResource resource, VideoProxy proxy)
    {
        try
        {
            return Snapshot(resource.Source) == (proxy.OriginalBytes,proxy.OriginalTicks) &&
                Snapshot(proxy.Path) == (proxy.ProxyBytes,proxy.ProxyTicks);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return false; }
    }

    internal static (long Size,long Ticks) Snapshot(string path)
    {
        var info = new FileInfo(path);
        return (info.Length,info.LastWriteTimeUtc.Ticks);
    }
}
