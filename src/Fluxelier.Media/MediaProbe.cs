using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Fluxelier.Core;

namespace Fluxelier.Media;

public sealed record MediaMetadata(string Codec, int? Width, int? Height, double? FrameRate, double? DurationSeconds, string? PixelFormat, long Bytes)
{
    public bool SwapsDisplayAxes { get; init; }
    /// <summary>The four letters that tell the kinds of one codec apart.</summary>
    public string? CodecTag { get; init; }
    public string Summary => string.Join(" · ",new[] {
        Width is { } w && Height is { } h ? $"{w}×{h}" : null,
        FrameRate is { } fps ? FormattableString.Invariant($"{fps:0.##} fps") : null,
        DurationSeconds is { } seconds ? FormattableString.Invariant($"{seconds:0.##} s") : null, Codec }.OfType<string>());
}

public static class MediaProbe
{
    private const int AnimationPacketLimit = 512;

    public static async Task<MediaMetadata> ReadAsync(SourceKind kind, string path, string? executable, CancellationToken cancellation = default,
        bool inspectImageOrientation = false)
    {
        cancellation.ThrowIfCancellationRequested();
        if (kind == SourceKind.Generator) return new("GPU generator",null,null,null,null,null,0);
        var file = new FileInfo(path);
        if (!file.Exists) throw new FileNotFoundException("Media file is missing. Use Relink or Find missing.",path);
        if (kind == SourceKind.Shader)
        {
            if (ShaderAsset.IsBundle(path))
            {
                var asset = await Task.Run(() => ShaderAsset.Load(path),cancellation);
                return new($"GLSL bundle · {asset.Textures.Length} texture channel(s)",null,null,null,null,"RGBA8",file.Length);
            }
            if (file.Length > 128*1024) throw new InvalidDataException("Shader exceeds 128 KB.");
            await using var input = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if (input.Length > 128*1024) throw new InvalidDataException("Shader exceeds 128 KB.");
            var bytes = new byte[(int)input.Length]; await input.ReadExactlyAsync(bytes,cancellation);
            ShaderSourceRules.Validate(Encoding.UTF8.GetString(bytes));
            return new("GLSL source",null,null,null,null,null,bytes.Length);
        }
        if (executable is null) throw new FileNotFoundException("ffprobe is missing. Install FFmpeg or set VIDEOMIXER_FFPROBE.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation); timeout.CancelAfter(TimeSpan.FromSeconds(8));
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        void Add(params string[] args) { foreach (var arg in args) start.ArgumentList.Add(arg); }
        Add("-v", "error", "-protocol_whitelist", "file,pipe", "-probesize", "5000000", "-analyzeduration", "3000000", "-select_streams", "v:0");
        var entries = "stream=codec_name,codec_tag_string,width,height,pix_fmt,avg_frame_rate,r_frame_rate,duration:stream_side_data=rotation:format=duration,size";
        if (kind.IsAnimatedPng(path) && file.Length <= 64 * 1024 * 1024)
        {
            // ffprobe can omit the APNG duration. Request packet timings in the same bounded probe.
            // One extra packet distinguishes a complete animation from a truncated prefix.
            Add("-ignore_loop", "1", "-read_intervals", $"%+#{AnimationPacketLimit + 1}");
            entries += ":packet=duration_time";
        }
        if (inspectImageOrientation && kind == SourceKind.Image)
        {
            // Still-image EXIF orientation can be attached to the decoded frame instead of the stream.
            Add("-max_pixels", DecodeSettings.NativePixelLimit.ToString(CultureInfo.InvariantCulture), "-read_intervals", "%+#1");
            entries += ":frame_side_data=rotation";
        }
        Add("-show_entries", entries, "-of", "json", path);
        using var process = Process.Start(start) ?? throw new IOException("Media inspection did not start.");
        using var killOnCancel = timeout.Token.Register(() => {
            try { if (!process.HasExited) process.Kill(entireProcessTree:true); }
            catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        });
        var output = ReadBounded(process.StandardOutput,64*1024,timeout.Token);
        var errors = ReadBounded(process.StandardError,16*1024,timeout.Token);
        try
        {
            var json = await output; await process.WaitForExitAsync(timeout.Token); var error = await errors;
            timeout.Token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new InvalidDataException("Cannot inspect media: "+error.Trim());
            return Parse(json,kind,file.Length);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new TimeoutException("Media inspection exceeded 8 seconds."); }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree:true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync();
            try { await Task.WhenAll(output,errors); } catch { /* Observed above, or cancelled during cleanup. */ }
        }
    }
    private static async Task<string> ReadBounded(StreamReader reader, int limit, CancellationToken cancellation)
    {
        var text = new StringBuilder(); var buffer = new char[2048];
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(),cancellation); if (read == 0) return text.ToString();
            if (text.Length+read > limit) throw new InvalidDataException("Media inspection output exceeded its size limit.");
            text.Append(buffer,0,read);
        }
    }
    public static MediaMetadata Parse(string json, SourceKind kind, long bytes)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("streams",out var streams) || streams.GetArrayLength() == 0)
            throw new InvalidDataException("No video/image stream found.");
        var stream = streams[0];
        int Dimension(string name) => stream.TryGetProperty(name,out var value) && value.TryGetInt32(out var result) && result > 0 ? result : throw new InvalidDataException("Invalid media dimensions.");
        string? String(JsonElement element,string name) => element.TryGetProperty(name,out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        double? Number(string? value) => double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var number) && double.IsFinite(number) && number > 0 ? number : null;
        double? Rate(string? value)
        {
            var parts = value?.Split('/');
            if (parts?.Length != 2) return Number(value);
            return Number(parts[0]) is { } n && Number(parts[1]) is { } d && double.IsFinite(n/d) ? n/d : null;
        }
        var duration = Number(String(stream,"duration"));
        if (duration is null && document.RootElement.TryGetProperty("format",out var format)) duration = Number(String(format,"duration"));
        if (duration is null && kind == SourceKind.Gif && String(stream, "codec_name") == "apng" &&
            document.RootElement.TryGetProperty("packets", out var packets) && packets.GetArrayLength() is > 0 and <= AnimationPacketLimit)
        {
            // Frame delays may vary. Missing timings leave the duration unknown.
            double? seconds = 0;
            foreach (var packet in packets.EnumerateArray()) seconds += Number(String(packet, "duration_time"));
            if (seconds is { } total && double.IsFinite(total)) duration = total;
        }
        static double? Rotation(JsonElement item)
        {
            if (item.TryGetProperty("side_data_list", out var data) && data.ValueKind == JsonValueKind.Array)
                foreach (var entry in data.EnumerateArray())
                    if (entry.TryGetProperty("rotation", out var value) && value.TryGetDouble(out var angle)) return angle;
            return null;
        }
        double? rotation = null;
        if (document.RootElement.TryGetProperty("frames", out var frames) && frames.GetArrayLength() > 0) rotation = Rotation(frames[0]);
        rotation ??= Rotation(stream);
        return new(String(stream,"codec_name") ?? "unknown",Dimension("width"),Dimension("height"),
            kind == SourceKind.Image ? null : Rate(String(stream,"avg_frame_rate")) ?? Rate(String(stream,"r_frame_rate")),
            kind == SourceKind.Image ? null : duration,String(stream,"pix_fmt"),bytes)
        {
            CodecTag = String(stream,"codec_tag_string"),
            SwapsDisplayAxes = rotation is { } degrees && Math.Abs(Math.Abs(degrees % 180) - 90) < 1
        };
    }
}

/// <summary>At most one probe at a time; cache only successful results for a particular file version.</summary>
public sealed class MediaProbeCache(string? executable)
{
    private readonly SemaphoreSlim _worker = new(1);
    private readonly Dictionary<string,MediaMetadata> _cache = [];
    private readonly Queue<string> _order = [];
    private int _version;
    /// <summary>Changes with every new result, so displays only need to read the cache again when it does.</summary>
    public int Version => Volatile.Read(ref _version);
    private static string Key(SourceKind kind,string path)
    { var file = new FileInfo(path); return ResourceCatalog.Key(kind,path)+":"+(file.Exists ? file.Length+":"+file.LastWriteTimeUtc.Ticks : "missing"); }
    public MediaMetadata? GetCached(SourceKind kind,string path)
    {
        if (kind == SourceKind.Generator) return null;
        try { var key = Key(kind,path); lock (_cache) return _cache.GetValueOrDefault(key); }
        catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
    }
    public async Task<MediaMetadata> ReadAsync(SourceKind kind,string path,CancellationToken cancellation = default)
    {
        await _worker.WaitAsync(cancellation);
        try
        {
            var key = kind == SourceKind.Generator ? "generator:"+path : Key(kind,path);
            lock (_cache) if (_cache.TryGetValue(key,out var cached)) return cached;
            var result = await MediaProbe.ReadAsync(kind,path,executable,cancellation);
            if (kind != SourceKind.Generator && key != Key(kind,path)) throw new IOException("The file changed during inspection. Please retry.");
            lock (_cache)
            {
                _cache[key] = result; _order.Enqueue(key);
                while (_cache.Count > 128) _cache.Remove(_order.Dequeue());
            }
            Interlocked.Increment(ref _version);
            return result;
        }
        finally { _worker.Release(); }
    }
}
