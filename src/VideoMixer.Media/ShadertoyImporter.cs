using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VideoMixer.Core;

namespace VideoMixer.Media;

public sealed record ShadertoyImportOptions(string Url,string ApiKey = "",string SourceText = "",string Name = "",string Author = "",string License = "",bool Refresh = false,ShaderTextureInput[]? Textures = null,
    string CommonSource = "", bool LocalOnly = false)
{ public override string ToString() => "Shadertoy import request"; } // Never format an app key into diagnostics.
public sealed record ShadertoyImportResult(ClipDefinition Clip,bool Reused);

public sealed class ShadertoyImporter(IShadertoySource source,string cacheDirectory)
{
    // JSON escaping can expand valid 128-KiB GLSL beyond the API's 512-KiB response limit.
    private const int MaximumManifestBytes = 1024*1024;
    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VideoMixer","Media","Shadertoy");
    private sealed record Manifest(int Version,ShadertoyDocument Document,string Hash);
    private sealed record Cached(string Folder,Manifest Manifest);
    private static string Hash(ShadertoyDocument document,ShaderAsset asset) => Convert.ToHexString(SHA256.HashData(asset.Textures.Length == 0 ?
        JsonSerializer.SerializeToUtf8Bytes(document) : JsonSerializer.SerializeToUtf8Bytes(new { Document = document, Asset = asset })));

    public async Task<bool> HasLocalCopyAsync(ShadertoyLink link, CancellationToken cancellation = default)
    {
        link = ShadertoyLink.Parse(link.Url);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cacheDirectory));
        foreach (var folder in await CacheCandidatesAsync(root, link, cancellation).ConfigureAwait(false))
        {
            var entry = await ReadCached(folder, link, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            if (entry is not null) return true;
        }
        return false;
    }

    private static Task<string[]> CacheCandidatesAsync(string root, ShadertoyLink link, CancellationToken cancellation) =>
        Task.Run(() => Directory.Exists(root)
            ? Directory.EnumerateDirectories(root, "v1-" + link.Id + "-*").OrderDescending().Take(128).ToArray()
            : [], cancellation);

    public async Task<ShadertoyImportResult> ImportAsync(ShadertoyImportOptions options,Func<ShaderAsset,CancellationToken,Task> validateGpu,
        CancellationToken cancellation = default,IProgress<string>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(validateGpu);
        var link = ShadertoyLink.Parse(options.Url); cancellation.ThrowIfCancellationRequested();
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cacheDirectory));
        var prefix = "v1-"+link.Id+"-"; var cached = new List<Cached>();
        var pasted = !string.IsNullOrWhiteSpace(options.SourceText) || !string.IsNullOrWhiteSpace(options.CommonSource);
        var useLatest = !pasted && !options.Refresh;
        ShaderAsset? latestAsset = null;
        foreach (var folder in await CacheCandidatesAsync(root, link, cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            if (await ReadCached(folder, link, cancellation) is { } entry)
            {
                cached.Add(entry.Copy);
                if (useLatest) { latestAsset = entry.Asset; break; }
            }
        }
        var inputs = options.Textures ?? [];
        if (inputs.Length > 4 || inputs.Any(i => i is null || i.Channel is < 0 or > 3) || inputs.Select(i => i.Channel).Distinct().Count() != inputs.Length)
            throw new InvalidDataException("Select at most one image for each channel 0–3.");
        if (inputs.Length > 0 && !pasted)
            throw new NotSupportedException("Local textures currently require pasted GLSL.");
        ShadertoyDocument document; ShaderAsset? asset = null;
        if (useLatest && cached.FirstOrDefault() is { } existing)
        { document = existing.Manifest.Document; asset = latestAsset; }
        else if (pasted)
        {
            progress?.Report("Checking pasted shader source");
            document = ShadertoyDocument.FromManualSource(link, options.SourceText, options.CommonSource,
                options.Name, options.Author, options.License, inputs.Length > 0);
        }
        else
        {
            if (options.LocalOnly) throw new InvalidDataException("The local copy is missing or invalid. Paste or load the shader source to import it.");
            progress?.Report("Fetching Shadertoy API source");
            document = ShadertoyDocument.Parse(await source.FetchAsync(link,options.ApiKey.Trim(),cancellation),link);
        }
        if (asset is null)
        {
            var textures = new List<ShaderTexture>();
            foreach (var input in inputs.OrderBy(i => i.Channel))
            { progress?.Report($"Preparing iChannel{input.Channel} · {Path.GetFileName(input.Path)}"); textures.Add(await ShaderTextureDecoder.ReadAsync(input,cancellation)); }
            asset = new ShaderAsset(1,document.Source,textures.ToArray(),document.Name,link.Url,Attribution(document)).Validate();
        }
        progress?.Report("Compiling shader on this GPU");
        await validateGpu(asset,cancellation); cancellation.ThrowIfCancellationRequested();
        var hash = Hash(document,asset);
        if (cached.FirstOrDefault(c => c.Manifest.Hash == hash) is { } reused)
            return new(CreateClip(link,document,reused.Folder,reused.Manifest.Version),true);
        var version = asset.Textures.Length == 0 ? 1 : 2;
        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(new Manifest(version,document,hash));
        if (manifestBytes.Length > MaximumManifestBytes) throw new InvalidDataException("Shader cache metadata exceeds 1 MB.");
        Directory.CreateDirectory(root);
        var stage = Path.Combine(root,".partial-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stage);
        try
        {
            progress?.Report("Saving local shader and attribution");
            if (version == 1) await File.WriteAllTextAsync(Path.Combine(stage,"shader.frag"),document.Source,cancellation);
            else await File.WriteAllBytesAsync(Path.Combine(stage,"shader.vmshader"),asset.Serialize(),cancellation);
            await File.WriteAllBytesAsync(Path.Combine(stage,"source.json"),manifestBytes,cancellation);
            await File.WriteAllTextAsync(Path.Combine(stage,"README.txt"),$"{document.Name}\n{link.Url}\nAuthor: {document.Author}\nReported license: {document.License}\n"+
                "Imported content retains its author's rights. No MIT license is applied by Fluxelier. Consult the source and original code comments.\n\n"+document.Description+
                string.Concat(asset.Textures.Select(t => $"\niChannel{t.Channel}: {t.SourceName} · {t.Width}x{t.Height}\nTexture attribution: {(t.Attribution.Length == 0 ? "Not supplied" : t.Attribution)}\n")),cancellation);
            cancellation.ThrowIfCancellationRequested();
            var final = Path.Combine(root,prefix+DateTime.UtcNow.Ticks.ToString("D19")+"-"+Guid.NewGuid().ToString("N"));
            await MediaCacheFiles.RetryAsync(() => Directory.Move(stage,final),cancellation);
            return new(CreateClip(link,document,final,version),false);
        }
        finally
        {
            var full = Path.GetFullPath(stage);
            if (Path.GetDirectoryName(full) != root || !Path.GetFileName(full).StartsWith(".partial-",StringComparison.Ordinal))
                throw new InvalidOperationException("Invalid shader cleanup directory.");
            await MediaCacheFiles.RetryAsync(() => { if (Directory.Exists(full)) Directory.Delete(full,true); },CancellationToken.None);
        }
    }
    private static async Task<(Cached Copy, ShaderAsset Asset)?> ReadCached(string folder,ShadertoyLink link,CancellationToken cancellation)
    {
        try
        {
            if ((File.GetAttributes(folder)&FileAttributes.ReparsePoint) != 0) return null;
            var info = new FileInfo(Path.Combine(folder,"source.json"));
            if (!info.Exists || info.Length > MaximumManifestBytes) return null;
            var manifest = JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(info.FullName,cancellation),new JsonSerializerOptions { MaxDepth = 16 });
            if (manifest is not { Version:1 or 2, Document:not null }) return null;
            var asset = await ReadAsset(folder,manifest.Version,cancellation);
            if ((asset.Textures.Length > 0) != (manifest.Version == 2) || Hash(manifest.Document.Validate(link,manifest.Version == 2),asset) != manifest.Hash ||
                asset.Source != manifest.Document.Source) return null;
            return (new(folder,manifest), asset);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException or NotSupportedException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
    private static Task<ShaderAsset> ReadAsset(string folder,int version,CancellationToken cancellation) =>
        Task.Run(() => ShaderAsset.Load(Path.Combine(folder,version == 1 ? "shader.frag" : "shader.vmshader")),cancellation);
    private static ClipDefinition CreateClip(ShadertoyLink link,ShadertoyDocument document,string folder,int version) => new() {
        Name = document.Name, Kind = SourceKind.Shader, Source = Path.Combine(folder,version == 1 ? "shader.frag" : "shader.vmshader"), OriginUrl = link.Url, PadColor = 49,
        Attribution = Attribution(document)
    };
    private static string Attribution(ShadertoyDocument document) => (string.IsNullOrWhiteSpace(document.Author) ? "Author not supplied" : document.Author)+" · "+
        (string.IsNullOrWhiteSpace(document.License) ? "License not supplied; see source and code comments" : "Reported license: "+document.License);
}
