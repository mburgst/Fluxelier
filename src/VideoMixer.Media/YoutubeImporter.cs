using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using VideoMixer.Core;

namespace VideoMixer.Media;

public sealed record YoutubeImportResult(ClipDefinition Clip,bool Reused);

/// <summary>Immutable persistent media files; a project references them like any other local source.</summary>
public sealed class YoutubeImporter(IYoutubeSource source,string ffmpeg,string ffprobe,string cacheDirectory)
{
    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VideoMixer","Media","YouTube");
    private sealed record Manifest(int Version,int Height,YoutubeVideo Video,long Bytes,long Modified)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? Chapters { get; init; }
    }
    private const long MaximumOutputBytes = 4L*1024*1024*1024;
    private const int MaximumManifestBytes = 64*1024;
    public async Task<YoutubeImportResult> ImportAsync(string url,int height,CancellationToken cancellation = default,IProgress<YoutubeProgress>? progress = null)
    {
        var link = YoutubeLink.Parse(url);
        if (height is not (720 or 1080)) throw new ArgumentOutOfRangeException(nameof(height));
        cancellation.ThrowIfCancellationRequested();
        var root = Path.GetFullPath(cacheDirectory); Directory.CreateDirectory(root);
        var prefix = $"v1-{link.Id}-{height}-";
        progress?.Report(new("Checking local media",null,link.Id));
        foreach (var folder in Directory.EnumerateDirectories(root,prefix+"*").OrderDescending())
        {
            cancellation.ThrowIfCancellationRequested();
            if (await ReadCached(folder,link,height,cancellation) is { } clip) return new(clip,true);
        }
        progress?.Report(new("Reading YouTube details",null,link.Id));
        var video = await source.InspectAsync(link,cancellation);
        if (video.Id != link.Id || string.IsNullOrWhiteSpace(video.Title) || video.Title.Length > 512 ||
            !double.IsFinite(video.Duration) || video.Duration is <= 0 or > YoutubeVideo.MaximumDuration)
            throw new InvalidDataException("Invalid video metadata.");
        var stage = Path.Combine(root,".partial-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stage);
        try
        {
            progress?.Report(new("Downloading",0,video.Title));
            var input = Path.GetFullPath(await source.DownloadAsync(link,height,stage,progress,cancellation));
            if (!input.StartsWith(stage+Path.DirectorySeparatorChar,OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new IOException("Downloader returned a file outside its working folder.");
            var inputFile = new FileInfo(input);
            if (!inputFile.Exists || inputFile.Length is <= 0 or > YtdlpSource.MaximumDownloadBytes) throw new IOException(YtdlpSource.DownloadLimitMessage);
            var output = Path.Combine(stage,"clip.mp4");
            progress?.Report(new("Converting to silent MP4",0,video.Title));
            await NormalizeAsync(input,output,height,video.Duration,ffmpeg,progress,cancellation);
            var details = await MediaProbe.ReadAsync(SourceKind.Video,output,ffprobe,cancellation);
            ValidateOutput(details,video,height);
            File.Delete(input); // The private downloaded intermediate; never a user/imported source file.
            var file = new FileInfo(output);
            var manifest = new Manifest(1,height,video,file.Length,file.LastWriteTimeUtc.Ticks);
            var chapters = video.ChaptersForDuration(video.Duration);
            if (!chapters.IsEmpty) manifest = manifest with { Chapters = JsonSerializer.SerializeToElement(chapters) };
            var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
            if (manifestBytes.Length > MaximumManifestBytes && manifest.Chapters is not null)
                manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest with { Chapters = null });
            if (manifestBytes.Length > MaximumManifestBytes) throw new InvalidDataException("Video metadata exceeds 64 KiB.");
            await File.WriteAllBytesAsync(Path.Combine(stage,"source.json"),manifestBytes,cancellation);
            cancellation.ThrowIfCancellationRequested();
            var final = Path.Combine(root,prefix+Guid.NewGuid().ToString("N"));
            progress?.Report(new("Finalizing local media",1,video.Title));
            await MediaCacheFiles.RetryAsync(() => Directory.Move(stage,final),cancellation);
            progress?.Report(new("Ready",1,video.Title));
            return new(CreateClip(link,video,Path.Combine(final,"clip.mp4")),false);
        }
        finally { await MediaCacheFiles.RetryAsync(() => DeleteStage(root,stage),CancellationToken.None); }
    }
    private async Task<ClipDefinition?> ReadCached(string folder,YoutubeLink link,int height,CancellationToken cancellation)
    {
        try
        {
            var manifest = await ReadCompletedManifestAsync(folder,link,height,cancellation);
            if (manifest is null) return null;
            var path = Path.Combine(folder,"clip.mp4"); var file = new FileInfo(path);
            if (!MatchesFile(manifest,file)) return null;
            ValidateOutput(await MediaProbe.ReadAsync(SourceKind.Video,path,ffprobe,cancellation),manifest.Video,height);
            cancellation.ThrowIfCancellationRequested(); return CreateClip(link,manifest.Video,path);
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException or TimeoutException) { return null; }
    }

    /// <summary>Returns null for unverified media, or an empty array for a verified cache entry without usable chapters.</summary>
    public static async Task<ImmutableArray<YoutubeChapter>?> ReadCachedChaptersAsync(string mediaPath,string originUrl,
        double durationSeconds,CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        try
        {
            var link = YoutubeLink.Parse(originUrl);
            var file = new FileInfo(mediaPath);
            if (!file.Exists || file.Name != "clip.mp4" || (file.Attributes&FileAttributes.ReparsePoint) != 0) return null;
            var folder = file.Directory!;
            var prefix = $"v1-{link.Id}-";
            if (!folder.Name.StartsWith(prefix,StringComparison.Ordinal)) return null;
            var version = folder.Name.AsSpan(prefix.Length);
            var separator = version.IndexOf('-');
            if (separator < 0 || !Guid.TryParseExact(version[(separator+1)..],"N",out _)) return null;
            var height = version[..separator] switch { "720" => 720, "1080" => 1080, _ => 0 };
            if (height == 0) return null;
            var manifest = await ReadCompletedManifestAsync(folder.FullName,link,height,cancellation);
            file.Refresh();
            cancellation.ThrowIfCancellationRequested();
            if (manifest is null || !MatchesFile(manifest,file) || !manifest.Video.MatchesDuration(durationSeconds)) return null;
            if (manifest.Chapters is not { } chapters) return ImmutableArray<YoutubeChapter>.Empty;
            var video = manifest.Video with { Chapters = YoutubeVideo.ReadChapterArray(chapters,providerFields:false) };
            return video.ChaptersForDuration(durationSeconds);
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException or FormatException or ArgumentException or NotSupportedException)
        { return null; }
    }

    private static async Task<Manifest?> ReadCompletedManifestAsync(string folder,YoutubeLink link,int height,CancellationToken cancellation)
    {
        if ((File.GetAttributes(folder)&FileAttributes.ReparsePoint) != 0) return null;
        var path = Path.Combine(folder,"source.json");
        if ((File.GetAttributes(path)&FileAttributes.ReparsePoint) != 0) return null;
        await using var stream = File.Open(path,new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read,
            Share = FileShare.Read, Options = FileOptions.Asynchronous|FileOptions.SequentialScan });
        var length = stream.Length;
        if (length is <= 0 or > MaximumManifestBytes) return null;
        var bytes = new byte[(int)length];
        await stream.ReadExactlyAsync(bytes,cancellation);
        var manifest = JsonSerializer.Deserialize<Manifest>(bytes);
        return manifest is { Version:1 } && manifest.Height == height && manifest.Video is { } video && video.Id == link.Id &&
            !string.IsNullOrWhiteSpace(video.Title) && video.Title.Length <= 512 && double.IsFinite(video.Duration) &&
            video.Duration is > 0 and <= YoutubeVideo.MaximumDuration ? manifest : null;
    }

    private static bool MatchesFile(Manifest manifest,FileInfo file) => file.Exists && file.Length > 0 &&
        file.Length == manifest.Bytes && file.LastWriteTimeUtc.Ticks == manifest.Modified;
    private static ClipDefinition CreateClip(YoutubeLink link,YoutubeVideo video,string path) => new() {
        Name = video.Title, Kind = SourceKind.Video, Source = path, OriginUrl = link.Url, PadColor = 5,
        Attribution = string.Join(" · ",new[] { video.Uploader,video.License is { Length: > 0 } license ? "Reported license: "+license : "License not supplied by source" }.OfType<string>()) };
    private static void ValidateOutput(MediaMetadata details,YoutubeVideo video,int height)
    {
        if (details.Codec != "mpeg4" || details.Width is null or <= 0 || details.Width > height*16/9 || details.Height is null or <= 0 || details.Height > height ||
            details.FrameRate is null || Math.Abs(details.FrameRate.Value-30) > .1 || details.DurationSeconds is not { } seconds ||
            !video.MatchesDuration(seconds) || details.Bytes is <= 0 or >= MaximumOutputBytes-1024*1024)
            throw new InvalidDataException("Converted media is incomplete or outside the supported profile.");
    }
    public static Task<string> NormalizeAsync(string input,string output,int height,double duration,string executable,
        IProgress<YoutubeProgress>? progress = null,CancellationToken cancellation = default)
    {
        if (height is not (720 or 1080)) throw new ArgumentOutOfRangeException(nameof(height));
        if (!double.IsFinite(duration) || duration <= 0 || duration > YoutubeVideo.MaximumDuration) throw new ArgumentOutOfRangeException(nameof(duration));
        var width = height*16/9;
        var filter = $"fps=30,scale=w='min(iw,{width})':h='min(ih,{height})':force_original_aspect_ratio=decrease:force_divisible_by=2";
        string[] rateControl = duration <= YoutubeVideo.QualityBasedDuration ? ["-q:v","3"] : height == 720
            ? ["-b:v","3M","-maxrate","4M","-bufsize","8M"] : ["-b:v","5M","-maxrate","7M","-bufsize","14M"];
        return ExternalProcess.RunAsync(executable,["-hide_banner","-loglevel","error","-nostdin","-n","-threads","2","-protocol_whitelist","file,pipe",
            "-i",input,"-map","0:v:0","-an","-sn","-dn","-filter_threads","1","-vf",filter,"-c:v","mpeg4",..rateControl,"-pix_fmt","yuv420p","-g","30","-threads","2",
            "-t",YoutubeVideo.MaximumDuration.ToString(CultureInfo.InvariantCulture),"-fs",MaximumOutputBytes.ToString(CultureInfo.InvariantCulture),
            "-movflags","+faststart","-progress","pipe:1","-nostats",output],
            null,TimeSpan.FromHours(1),cancellation,line => {
                if (line.StartsWith("out_time_us=",StringComparison.Ordinal) && double.TryParse(line[12..],NumberStyles.Float,CultureInfo.InvariantCulture,out var microseconds) && duration > 0)
                    progress?.Report(new("Converting to silent MP4",Math.Clamp(microseconds/1_000_000/duration,0,1),"30 fps · "+height+"p maximum"));
            });
    }
    private static void DeleteStage(string root,string stage)
    {
        var full = Path.GetFullPath(stage);
        if (Path.GetDirectoryName(full) != root || !Path.GetFileName(full).StartsWith(".partial-",StringComparison.Ordinal))
            throw new InvalidOperationException("Invalid import cleanup path.");
        if (Directory.Exists(full)) Directory.Delete(full,true);
    }
}
