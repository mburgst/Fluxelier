using Fluxelier.Core;

namespace Fluxelier.Media;

public static class MediaImport
{
    public sealed record Batch(IReadOnlyList<ClipDefinition> Clips, IReadOnlyList<string> Errors);
    public sealed record Progress(int Processed, int Total, string FileName);
    public static Batch PrepareBatch(IEnumerable<string> paths, CancellationToken cancellation = default, IProgress<Progress>? progress = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var clips = new List<ClipDefinition>(); var errors = new List<string>();
        var inputs = paths.SelectMany(path => FilesOf(path, errors, cancellation)).ToArray();
        for (var i = 0; i < inputs.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var path = inputs[i];
            try { clips.Add(FromFile(path)); }
            catch (Exception error) when (error is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException)
            { errors.Add(Path.GetFileName(path) + ": " + error.Message); }
            if (i % 16 == 0 || i == inputs.Length-1) progress?.Report(new(i+1,inputs.Length,Path.GetFileName(path)));
        }
        cancellation.ThrowIfCancellationRequested();
        return new(clips, errors);
    }
    /// <summary>A folder stands for the files in it, without those of the folders below.</summary>
    private static IEnumerable<string> FilesOf(string path, List<string> errors, CancellationToken cancellation)
    {
        if (!Directory.Exists(path)) return [path];
        try { return [.. MediaFolder.Read(path, cancellation).Entries.Where(entry => entry.Kind is not null).Select(entry => entry.Path)]; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { errors.Add(Path.GetFileName(path) + ": " + error.Message); return []; }
    }
    public static readonly string[] Extensions = [".mp4", ".mov", ".mkv", ".webm", ".avi", ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".glsl", ".frag", ".vmshader"];
    /// <summary>What a file becomes as a clip, or null if it cannot become one.</summary>
    public static SourceKind? KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp" => SourceKind.Image,
        ".gif" => SourceKind.Gif,
        ".glsl" or ".frag" or ".vmshader" => SourceKind.Shader,
        ".mp4" or ".mov" or ".mkv" or ".webm" or ".avi" => SourceKind.Video,
        _ => null
    };
    public static ClipDefinition FromFile(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) throw new FileNotFoundException("Media file not found.", path);
        var kind = KindOf(path) ?? throw new NotSupportedException($"Unsupported format: {Path.GetExtension(path).ToLowerInvariant()}");
        var asset = ShaderAsset.IsBundle(path) ? ShaderAsset.Load(path) : null;
        return new() { Name = string.IsNullOrWhiteSpace(asset?.Name) ? Path.GetFileNameWithoutExtension(path) : asset.Name, Kind = kind, Source = path,
            OriginUrl = string.IsNullOrWhiteSpace(asset?.OriginUrl) ? null : ShadertoyLink.Parse(asset.OriginUrl).Url,
            Attribution = string.IsNullOrWhiteSpace(asset?.Attribution) ? null : asset.Attribution,
            PadColor = kind switch { SourceKind.Image => 29, SourceKind.Gif => 53, SourceKind.Shader => 49, _ => 37 } };
    }
}
