using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VideoMixer.Media;

public sealed record ShadertoyLink(string Id)
{
    public string Url => "https://www.shadertoy.com/view/"+Id;
    public static ShadertoyLink Parse(string input)
    {
        if (input.Length > 2048 || !Uri.TryCreate(input.Trim(),UriKind.Absolute,out var uri) || uri.Scheme is not ("https" or "http") ||
            !uri.IsDefaultPort || uri.UserInfo.Length > 0 || !new[] { "shadertoy.com","www.shadertoy.com" }.Contains(uri.Host,StringComparer.OrdinalIgnoreCase))
            throw new FormatException("Enter a link to one shader: https://www.shadertoy.com/view/ID");
        var parts = uri.AbsolutePath.Split('/',StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || parts[0] is not ("view" or "embed") || !Regex.IsMatch(parts[1],"^[A-Za-z0-9]{6}$"))
            throw new FormatException("Use a Shadertoy view or embed link with a six-character shader ID.");
        return new(parts[1]);
    }
}

public sealed record ShadertoyDocument(string Id,string Name,string Author,string License,string Description,string Common,string Image)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string Source => (Common.Length > 0 ? "// Common pass\n"+Common+"\n" : "")+"// Image pass\n"+Image+"\n";
    public ShadertoyDocument Validate(ShadertoyLink link,bool textureChannels = false)
    {
        if (Id != link.Id || string.IsNullOrWhiteSpace(Name) || Name.Length > 512 || Author is null || Author.Length > 512 ||
            License is null || License.Length > 4096 || Description is null || Description.Length > 8192 || Common is null || Image is null)
            throw new InvalidDataException("Invalid Shadertoy metadata or mismatched shader ID.");
        ShaderSourceRules.ValidateShadertoy(Source,textureChannels); return this;
    }
    public static ShadertoyDocument FromCode(ShadertoyLink link,string source,string? name = null,string? author = null,string? license = null,bool textureChannels = false) =>
        FromGlsl(link, source, "", name, author, license, textureChannels);

    public static ShadertoyDocument FromManualSource(ShadertoyLink link, string image, string? common = null,
        string? name = null, string? author = null, string? license = null, bool textureChannels = false)
    {
        if (string.IsNullOrWhiteSpace(image)) throw new InvalidDataException("Paste or load the Image GLSL / API JSON first.");
        if (image.AsSpan().TrimStart().StartsWith("{", StringComparison.Ordinal))
        {
            if (!string.IsNullOrWhiteSpace(common))
                throw new InvalidDataException("The JSON document already supplies its passes. Clear the Common field to import it.");
            if (textureChannels) throw new NotSupportedException("Local textures currently require GLSL code instead of API JSON.");
            return Parse(image, link);
        }

        var document = FromGlsl(link, image, string.IsNullOrWhiteSpace(common) ? "" : common, name, author, license, textureChannels);
        if (document.Common.Length > 0 &&
            (!ShaderSourceRules.HasImageEntryPoint(document.Image) || ShaderSourceRules.HasImageEntryPoint(document.Common)))
            throw new InvalidDataException("Put the mainImage function in the Image field and shared code in Common.");
        return document;
    }

    private static ShadertoyDocument FromGlsl(ShadertoyLink link, string image, string common, string? name,
        string? author, string? license, bool textureChannels) =>
        new ShadertoyDocument(link.Id, string.IsNullOrWhiteSpace(name) ? "Shadertoy " + link.Id : name.Trim(),
            author?.Trim() ?? "", license?.Trim() ?? "", "", common, image).Validate(link, textureChannels);

    public static ShadertoyDocument Parse(string json,ShadertoyLink link)
    {
        if (Encoding.UTF8.GetByteCount(json) > ShadertoyApiSource.MaximumBytes) throw new InvalidDataException("Shadertoy JSON exceeds 512 KB.");
        try
        {
            using var document = JsonDocument.Parse(json,new JsonDocumentOptions { MaxDepth = 16 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected a Shadertoy API object.");
            UniqueProperties(root);
            if (root.TryGetProperty("Error",out _)) throw new InvalidDataException("The API did not return a shader. Check its API visibility and your app key.");
            if (root.TryGetProperty("Shader",out var wrapper)) root = wrapper;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("info",out var info) || info.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("renderpass",out var passes) || passes.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Shader JSON needs info and renderpass fields.");
            string? common = null, image = null;
            foreach (var pass in passes.EnumerateArray())
            {
                if (pass.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid shader pass.");
                var type = Text(pass,"type");
                if (type is not ("image" or "common")) throw new NotSupportedException("Only Image and optional Common passes are supported. Buffer, sound, cubemap and feedback passes are not yet supported.");
                if (pass.TryGetProperty("inputs",out var inputs) && (inputs.ValueKind != JsonValueKind.Array || inputs.GetArrayLength() != 0))
                    throw new NotSupportedException("This shader has channel inputs. Textures, keyboard, audio and buffer inputs are not yet supported.");
                if (pass.TryGetProperty("outputs",out var outputs) && (outputs.ValueKind != JsonValueKind.Array ||
                    (type == "common" ? outputs.GetArrayLength() != 0 : outputs.GetArrayLength() != 1 ||
                    !outputs[0].TryGetProperty("channel",out var channel) || !channel.TryGetInt32(out var number) || number != 0)))
                    throw new NotSupportedException("Expected one Image output on channel zero.");
                var code = Text(pass,"code");
                if (type == "image") { if (image is not null) throw new NotSupportedException("Multiple Image passes are not supported."); image = code; }
                else { if (common is not null) throw new NotSupportedException("Multiple Common passes are not supported."); common = code; }
            }
            if (image is null) throw new InvalidDataException("Shader has no Image pass.");
            return new ShadertoyDocument(Text(info,"id"),Text(info,"name"),Text(info,"username"),Text(info,"license"),Text(info,"description"),common ?? "",image).Validate(link);
        }
        catch (JsonException) { throw new InvalidDataException("Invalid Shadertoy JSON."); }
        catch (InvalidOperationException) { throw new InvalidDataException("Invalid Shadertoy JSON field types."); }
    }
    private static string Text(JsonElement item,string name) => item.TryGetProperty(name,out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
    private static void UniqueProperties(JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in item.EnumerateObject())
            { if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate shader JSON property."); UniqueProperties(property.Value); }
        }
        else if (item.ValueKind == JsonValueKind.Array) foreach (var child in item.EnumerateArray()) UniqueProperties(child);
    }
}

public interface IShadertoySource
{
    Task<string> FetchAsync(ShadertoyLink link,string apiKey,CancellationToken cancellation);
}

public sealed class ShadertoyApiSource : IShadertoySource
{
    public const int MaximumBytes = 512*1024;
    private static readonly HttpClient Shared = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };
    private readonly HttpClient _client;
    public ShadertoyApiSource(HttpClient? client = null) => _client = client ?? Shared;
    public async Task<string> FetchAsync(ShadertoyLink link,string apiKey,CancellationToken cancellation)
    {
        ShadertoyLink.Parse(link.Url);
        if (!Regex.IsMatch(apiKey,"^[A-Za-z0-9_-]{1,128}$")) throw new InvalidOperationException("Enter your Shadertoy app key, or paste GLSL / API JSON instead.");
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation); deadline.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await _client.GetAsync("https://www.shadertoy.com/api/v1/shaders/"+link.Id+"?key="+apiKey,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
            if (!response.IsSuccessStatusCode) throw new IOException(response.StatusCode switch {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Shadertoy denied API access. Check your app key and shader visibility, or paste its source.",
                HttpStatusCode.NotFound => "Shader unavailable through the API. Check the link and API visibility.",
                HttpStatusCode.TooManyRequests => "Shadertoy API rate limit reached. Try later or paste source.",
                _ => "Shadertoy API request failed (HTTP "+(int)response.StatusCode+"). Redirects are not followed."
            });
            if (response.Content.Headers.ContentLength > MaximumBytes) throw new IOException("Shadertoy response exceeds 512 KB.");
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token); using var data = new MemoryStream(); var buffer = new byte[8192];
            while (true)
            {
                var count = await stream.ReadAsync(buffer,deadline.Token); if (count == 0) break;
                if (data.Length+count > MaximumBytes) throw new IOException("Shadertoy response exceeds 512 KB.");
                data.Write(buffer,0,count);
            }
            var text = Encoding.UTF8.GetString(data.ToArray());
            if (!text.TrimStart().StartsWith('{')) throw new IOException("Shadertoy returned no API JSON. Access may be restricted; paste source instead.");
            return text;
        }
        // Do not retain inner HTTP exceptions: their request URI can contain the API key.
        catch (HttpRequestException) { throw new IOException("Could not reach the Shadertoy API. Check the connection or paste source."); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { throw new TimeoutException("Shadertoy API request timed out."); }
    }
}
