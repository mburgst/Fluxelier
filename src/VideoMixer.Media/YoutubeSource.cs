using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VideoMixer.Media;

public sealed record YoutubeLink(string Id)
{
    public string Url => "https://www.youtube.com/watch?v="+Id;
    public static YoutubeLink Parse(string input)
    {
        if (input.Length > 2048 || !Uri.TryCreate(input.Trim(),UriKind.Absolute,out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length > 0 || !uri.IsDefaultPort) throw new FormatException("Enter a YouTube video link (watch, youtu.be or Shorts).");
        string? id = null;
        var parts = uri.AbsolutePath.Split('/',StringSplitOptions.RemoveEmptyEntries);
        if (uri.Host.Equals("youtu.be",StringComparison.OrdinalIgnoreCase) && parts.Length == 1) id = parts[0];
        else if (new[] { "youtube.com","www.youtube.com","m.youtube.com","music.youtube.com" }.Contains(uri.Host,StringComparer.OrdinalIgnoreCase))
        {
            if (parts.Length == 1 && parts[0] == "watch")
            {
                var values = uri.Query.TrimStart('?').Split('&').Select(p => p.Split('=',2)).Where(p => p.Length == 2 && p[0] == "v").ToArray();
                if (values.Length == 1) id = Uri.UnescapeDataString(values[0][1]);
            }
            else if (parts.Length == 2 && parts[0] is "shorts" or "embed" or "live") id = parts[1];
        }
        if (id is null || !Regex.IsMatch(id,"^[A-Za-z0-9_-]{11}$",RegexOptions.CultureInvariant))
            throw new FormatException("Use a link to one YouTube video. Playlists and channel links are not supported.");
        return new(id); // Drop playlist, tracking, start-time and all other parameters before invoking a provider.
    }
}

public readonly record struct YoutubeChapter(double InSeconds,double OutSeconds,string Title);

public sealed record YoutubeVideo(string Id,string Title,double Duration,string? Uploader,string? License)
{
    public const int MaximumMinutes = 61;
    public const int MaximumDuration = MaximumMinutes*60;
    private const int MaximumChapters = SceneDetector.MaximumScenes;
    private const int MaximumChapterTitle = 128;
    internal const int QualityBasedDuration = 30*60;
    [JsonIgnore]
    public ImmutableArray<YoutubeChapter> Chapters { get; init; } = [];

    internal bool MatchesDuration(double durationSeconds)
    {
        var tolerance = Duration > QualityBasedDuration ? 2 : Math.Max(2,Duration*.02);
        return double.IsFinite(Duration) && Duration is > 0 and <= MaximumDuration &&
            double.IsFinite(durationSeconds) && durationSeconds > 0 && Math.Abs(durationSeconds-Duration) <= tolerance;
    }

    public ImmutableArray<YoutubeChapter> ChaptersForDuration(double durationSeconds)
    {
        if (Chapters.IsDefaultOrEmpty || Chapters.Length > MaximumChapters || !MatchesDuration(durationSeconds)) return [];
        var result = ImmutableArray.CreateBuilder<YoutubeChapter>(Chapters.Length);
        double previousEnd = 0;
        var remainingTitleCharacters = 4096;
        foreach (var chapter in Chapters)
        {
            if (!double.IsFinite(chapter.InSeconds) || !double.IsFinite(chapter.OutSeconds) ||
                chapter.InSeconds < previousEnd || chapter.OutSeconds <= chapter.InSeconds || chapter.OutSeconds > Duration+2)
                return [];
            previousEnd = chapter.OutSeconds;
            if (chapter.InSeconds >= durationSeconds) continue;
            var title = Clean(chapter.Title,Math.Min(MaximumChapterTitle,remainingTitleCharacters))?.Trim();
            remainingTitleCharacters -= title?.Length ?? 0;
            result.Add(new(chapter.InSeconds,Math.Min(chapter.OutSeconds,durationSeconds),
                string.IsNullOrWhiteSpace(title) ? $"Chapter {result.Count+1}" : title));
        }
        return result.ToImmutable();
    }

    internal static ImmutableArray<YoutubeChapter> ReadChapterArray(JsonElement chapters,bool providerFields)
    {
        if (chapters.ValueKind != JsonValueKind.Array || chapters.GetArrayLength() is 0 or > MaximumChapters) return [];
        var start = providerFields ? "start_time" : nameof(YoutubeChapter.InSeconds);
        var end = providerFields ? "end_time" : nameof(YoutubeChapter.OutSeconds);
        var name = providerFields ? "title" : nameof(YoutubeChapter.Title);
        var result = ImmutableArray.CreateBuilder<YoutubeChapter>(chapters.GetArrayLength());
        foreach (var item in chapters.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !TrySeconds(item,start,out var from) || !TrySeconds(item,end,out var to)) return [];
            var title = item.TryGetProperty(name,out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            result.Add(new(from,to,Clean(title,MaximumChapterTitle) ?? ""));
        }
        return result.MoveToImmutable();
    }

    private static bool TrySeconds(JsonElement item,string name,out double seconds)
    {
        seconds = 0;
        return item.TryGetProperty(name,out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out seconds);
    }

    private static string? Clean(string? value,int length) => value is null ? null : new string(value.Where(c => !char.IsControl(c)).Take(length).ToArray());

    public static YoutubeVideo Parse(string json,YoutubeLink requested)
    {
        using var document = JsonDocument.Parse(json); var item = document.RootElement;
        if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid YouTube metadata.");
        string? Text(string name) => item.TryGetProperty(name,out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        bool Flag(string name) => item.TryGetProperty(name,out var value) && value.ValueKind == JsonValueKind.True;
        var type = Text("_type"); var id = Text("id"); var title = Text("title");
        if (id != requested.Id || type is not (null or "video") || Flag("is_live") || Flag("is_upcoming") || Text("live_status") is "is_live" or "is_upcoming" || Flag("has_drm"))
            throw new InvalidDataException("Only completed, accessible videos without DRM can be imported.");
        if (string.IsNullOrWhiteSpace(title) || !item.TryGetProperty("duration",out var duration) || duration.ValueKind != JsonValueKind.Number || !duration.TryGetDouble(out var seconds) ||
            !double.IsFinite(seconds) || seconds <= 0 || seconds > MaximumDuration)
            throw new InvalidDataException($"Video duration must be known and no longer than {MaximumMinutes} minutes.");
        var video = new YoutubeVideo(requested.Id,Clean(title,512)!,seconds,Clean(Text("uploader") ?? Text("channel"),512),Clean(Text("license"),512));
        if (!item.TryGetProperty("chapters",out var chapters)) return video;
        var withChapters = video with { Chapters = ReadChapterArray(chapters,providerFields:true) };
        return withChapters with { Chapters = withChapters.ChaptersForDuration(seconds) };
    }
}
public sealed record YoutubeProgress(string Stage,double? Fraction,string Detail);
public interface IYoutubeSource
{
    Task<YoutubeVideo> InspectAsync(YoutubeLink link,CancellationToken cancellation);
    Task<string> DownloadAsync(YoutubeLink link,int height,string directory,IProgress<YoutubeProgress>? progress,CancellationToken cancellation);
}

public sealed record YoutubeTools(string Python,string Node,string Ffmpeg,string Ffprobe)
{
    public static YoutubeTools Find()
    {
        string? FindPath(string variable,string name)
        {
            var configured = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return Path.GetFullPath(configured);
            return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => Path.Combine(d,name)).FirstOrDefault(File.Exists);
        }
        var python = Environment.GetEnvironmentVariable("VIDEOMIXER_YOUTUBE_PYTHON");
        if (string.IsNullOrWhiteSpace(python) || !File.Exists(python))
            foreach (var start in new[] { AppContext.BaseDirectory,Environment.CurrentDirectory })
                for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
                {
                    var candidate = Path.Combine(directory.FullName,"tools","youtube","Scripts","python.exe");
                    if (File.Exists(candidate)) { python = candidate; break; }
                }
        var node = FindPath("VIDEOMIXER_NODE",OperatingSystem.IsWindows() ? "node.exe" : "node");
        if (python is null || !File.Exists(python) || node is null || FfmpegLocator.Find() is not { } ffmpeg || FfmpegLocator.FindProbe() is not { } probe)
            throw new FileNotFoundException("YouTube tools are missing. Run scripts/Install-YoutubeTools.ps1 (Python 3.11+, Node.js 22+) and scripts/Install-Ffmpeg.ps1. Then retry.");
        return new(Path.GetFullPath(python),Path.GetFullPath(node),ffmpeg,probe);
    }
}

public sealed class YtdlpSource(YoutubeTools tools) : IYoutubeSource
{
    public const long MaximumDownloadBytes = 2L*1024*1024*1024;
    internal const string DownloadLimitMessage = "Downloaded video is missing or exceeds the 2 GiB limit.";
    private const string ProgressTemplate = """download:VM_PROGRESS:{"downloaded_bytes":%(progress.downloaded_bytes)j,"total_bytes":%(progress.total_bytes)j,"total_bytes_estimate":%(progress.total_bytes_estimate)j}""";
    private string[] Common => ["-I","-m","yt_dlp","--ignore-config","--no-plugin-dirs","--no-remote-components","--no-js-runtimes",
        "--js-runtimes","node:"+tools.Node,"--no-playlist","--no-cache-dir","--color","never","--encoding","utf-8",
        "--socket-timeout","15","--retries","2","--fragment-retries","2","--extractor-retries","1","--ffmpeg-location",tools.Ffmpeg];
    public async Task<YoutubeVideo> InspectAsync(YoutubeLink link,CancellationToken cancellation)
    {
        var json = await ExternalProcess.RunAsync(tools.Python,[..Common,"--skip-download","--dump-single-json","--",link.Url],null,TimeSpan.FromSeconds(90),cancellation);
        return YoutubeVideo.Parse(json,link);
    }
    public async Task<string> DownloadAsync(YoutubeLink link,int height,string directory,IProgress<YoutubeProgress>? progress,CancellationToken cancellation)
    {
        if (height is not (720 or 1080)) throw new ArgumentOutOfRangeException(nameof(height));
        var format = $"bv[height<={height}]/b[height<={height}]";
        await ExternalProcess.RunAsync(tools.Python,[..Common,"--no-simulate","--newline","--progress","--progress-delta","0.5",
            "--progress-template",ProgressTemplate,"--output-na-placeholder","null","--max-filesize",MaximumDownloadBytes.ToString(CultureInfo.InvariantCulture),
            "--match-filter",FormattableString.Invariant($"!is_live & !is_upcoming & duration <= {YoutubeVideo.MaximumDuration}"),
            "--format",format,"--output","source.%(ext)s","--",link.Url],
            directory,TimeSpan.FromHours(1),cancellation,line => {
                var (read, fraction) = ReadProgress(line);
                if (read > MaximumDownloadBytes) throw new IOException(DownloadLimitMessage);
                if (fraction is not null) progress?.Report(new("Downloading",fraction,link.Id));
            });
        var files = Directory.GetFiles(directory,"source.*").Where(p => !p.EndsWith(".part") && !p.EndsWith(".ytdl")).ToArray();
        if (files.Length != 1 || new FileInfo(files[0]).Length is <= 0 or > MaximumDownloadBytes)
            throw new IOException(DownloadLimitMessage);
        return files[0];
    }
    public static double? TryProgress(string line) => ReadProgress(line).Fraction;

    private static (double? Bytes,double? Fraction) ReadProgress(string line)
    {
        const string prefix = "VM_PROGRESS:"; if (!line.StartsWith(prefix,StringComparison.Ordinal)) return default;
        try
        {
            using var json = JsonDocument.Parse(line[prefix.Length..]); var item = json.RootElement;
            if (item.ValueKind != JsonValueKind.Object) return default;
            double? Number(string key) => item.TryGetProperty(key,out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;
            var read = Number("downloaded_bytes");
            var total = Number("total_bytes") ?? Number("total_bytes_estimate");
            return (read,read is { } bytes && total is > 0 ? Math.Clamp(bytes/total.Value,0,1) : null);
        }
        catch (JsonException) { return default; }
    }
}
