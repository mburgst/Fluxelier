using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Fluxelier.Core;

public enum IsfInputType { Float, Bool, Choice, Color, Point }
public sealed record IsfInput(string Name, IsfInputType Type, ImmutableArray<EffectParameterDescriptor> Parameters,
    ImmutableArray<int> Choices = default);

/// <summary>
/// Portable source and metadata of a shader in the Interactive Shader Format with one pass. With an input named inputImage it changes a
/// picture, without one it draws a picture of its own.
/// </summary>
public sealed partial record IsfFilter
{
    public const int MaximumBytes = 64 * 1024, MaximumInputs = 32, MaximumControls = 40, MaximumChoices = 32;
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string Name { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string Code { get; }
    /// <summary>The optional vertex shader that lies beside some files. It only prepares coordinates for the fragments.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string? Vertex { get; }
    [JsonIgnore] public string FragmentBody { get; }
    [JsonIgnore] public ImmutableArray<IsfInput> Inputs { get; }
    [JsonIgnore] public ImmutableArray<EffectParameterDescriptor> Parameters { get; }
    /// <summary>False for a generator, which draws without a picture below it.</summary>
    [JsonIgnore] public bool NeedsImage { get; }
    [JsonIgnore] public bool FromGlsl { get; }

    [GeneratedRegex(@"^(?!gl_)(?!.*__)[A-Za-z_][A-Za-z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();
    // The version belongs to the program around it, and nothing can be loaded from here.
    [GeneratedRegex(@"^[ \t]*#[ \t]*(?:version|extension|pragma|line)\b[^\n]*", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex OwnedDirective();
    private static readonly string[] Reserved = ["RENDERSIZE", "TIME", "TIMEDELTA", "FRAMEINDEX", "PASSINDEX", "DATE",
        "isf_FragNormCoord", "vv_FragNormCoord", "vUv", "iResolution", "iTime", "iTimeDelta", "iFrame", "uAmount", "uMix", "outputColor", "main"];

    public IsfFilter(string name, string code, string? vertex = null)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(char.IsControl) || string.IsNullOrWhiteSpace(code) ||
            System.Text.Encoding.UTF8.GetByteCount(code) > MaximumBytes || vertex is not null && System.Text.Encoding.UTF8.GetByteCount(vertex) > MaximumBytes)
            throw new InvalidDataException($"Choose a local ISF shader up to {MaximumBytes / 1024} KiB.");
        Name = name;
        Code = code;
        Vertex = string.IsNullOrWhiteSpace(vertex) ? null : vertex;
        var source = code.AsSpan().TrimStart();
        if (source.Length > 0 && source[0] == '\uFEFF') source = source[1..].TrimStart();
        var comment = source.IndexOf("*/");
        if (!source.StartsWith("/*") || comment < 2)
            throw new InvalidDataException("This is no ISF shader. Its JSON header must be the first comment.");
        try
        {
            using var json = JsonDocument.Parse(source[2..comment].ToString(), new() { MaxDepth = 8, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid ISF metadata.");
            FromGlsl = root.TryGetProperty("FLUXELIER_SOURCE", out var sourceType) && sourceType.ValueKind == JsonValueKind.String && sourceType.ValueEquals("GLSL");
            if (root.TryGetProperty("IMPORTED", out var imported) && Any(imported)) throw new InvalidDataException("This ISF shader loads pictures of its own, which is not supported.");
            if (root.TryGetProperty("PASSES", out var passes) && !SinglePass(passes)) throw new InvalidDataException("This ISF shader needs several passes or a buffer that keeps its picture. Only shaders with one pass are supported.");
            var controls = ImmutableArray.CreateBuilder<IsfInput>();
            var names = Reserved.ToHashSet(StringComparer.Ordinal);
            if (root.TryGetProperty("INPUTS", out var inputs) && Any(inputs))
            {
                if (inputs.ValueKind != JsonValueKind.Array || inputs.GetArrayLength() > MaximumInputs) throw new InvalidDataException($"An ISF shader can have up to {MaximumInputs} inputs.");
                foreach (var input in inputs.EnumerateArray())
                {
                    var key = RequiredText(input, "NAME");
                    var type = RequiredText(input, "TYPE");
                    if (!Identifier().IsMatch(key) || key.StartsWith("flux", StringComparison.Ordinal) || !names.Add(key))
                        throw new InvalidDataException("ISF input names must be distinct GLSL identifiers.");
                    if (type == "image")
                    {
                        if (key != "inputImage") throw new InvalidDataException(names.Contains("startImage") || key is "startImage" or "endImage"
                            ? "This ISF shader is a transition. Only sources and effects are supported." : "This ISF shader needs a second picture, which is not supported.");
                        NeedsImage = true;
                        continue;
                    }
                    var label = (input.TryGetProperty("LABEL", out var labelField) && labelField.ValueKind == JsonValueKind.String ? labelField.GetString() : null) is { Length: > 0 } text ? text : key;
                    if (label.Any(char.IsControl)) throw new InvalidDataException("Invalid ISF input label.");
                    controls.Add(ParseInput(input, key, label.Length > 64 ? label[..64] : label, type));
                }
            }
            Inputs = controls.ToImmutable();
            Parameters = Inputs.SelectMany(input => input.Parameters).ToImmutableArray();
            if (Parameters.Length > MaximumControls) throw new InvalidDataException($"An ISF shader can have up to {MaximumControls} controls.");
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {
            throw new InvalidDataException("Invalid ISF metadata.", error);
        }
        FragmentBody = OwnedDirective().Replace(source[(comment+2)..].ToString(), "");
        if (string.IsNullOrWhiteSpace(FragmentBody)) throw new InvalidDataException("This ISF shader has no GLSL code.");
        if (Vertex is not null) Vertex = OwnedDirective().Replace(Vertex, "");
    }

    private static bool Any(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Array => element.GetArrayLength() > 0,
        JsonValueKind.Object => element.EnumerateObject().Any(),
        _ => false
    };

    // A description alone changes nothing. A target, a size or a kept picture would need further textures.
    private static bool SinglePass(JsonElement passes) => !Any(passes) || passes.ValueKind == JsonValueKind.Array && passes.GetArrayLength() == 1 &&
        passes[0].ValueKind == JsonValueKind.Object && passes[0].EnumerateObject().All(property => property.Name is "DESCRIPTION" or "FLOAT");

    private static string RequiredText(JsonElement element, string key) =>
        element.GetProperty(key).GetString() ?? throw new InvalidDataException("Missing ISF " + key + ".");

    private static IsfInput ParseInput(JsonElement input, string key, string label, string type)
    {
        JsonElement? Field(string name) => input.TryGetProperty(name, out var value) && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? value : null;
        double[]? Numbers(string name) => Field(name) is { ValueKind: JsonValueKind.Array } list ? [.. list.EnumerateArray().Select(item => item.GetDouble())] : null;
        EffectParameterDescriptor Range(string name, string title, double? start, double? low, double? high)
        {
            var (minimum, maximum) = (low ?? 0, high ?? Math.Max(1, start ?? 1));
            if (!(minimum >= -1e6 && maximum <= 1e6)) throw new InvalidDataException("Invalid ISF range.");
            if (maximum <= minimum) maximum = minimum + 1;
            // Some shaders start outside their own range. Their first picture is then the nearest one inside.
            return new(name, title, (Math.Clamp(start ?? minimum, minimum, maximum) - minimum) / (maximum - minimum), minimum, maximum, "")
                { NumberFormat = "0.####" };
        }
        switch (type)
        {
            case "float":
                return new(key, IsfInputType.Float, [Range(key, label, Field("DEFAULT")?.GetDouble(), Field("MIN")?.GetDouble(), Field("MAX")?.GetDouble())]);
            case "point2D":
                var (place, low, high) = (Numbers("DEFAULT"), Numbers("MIN"), Numbers("MAX"));
                return new(key, IsfInputType.Point, [.. new[] { "X", "Y" }.Select((axis, index) =>
                    Range(key + "." + axis, label + " · " + axis, place?.ElementAtOrDefault(index), low?.ElementAtOrDefault(index), high?.ElementAtOrDefault(index)))]);
            case "bool" or "event":
                var on = Field("DEFAULT") is { } state && (state.ValueKind == JsonValueKind.Number ? state.GetDouble() != 0 : state.ValueKind == JsonValueKind.True);
                return new(key, IsfInputType.Bool, [new(key,label,on ? 1 : 0, Type: EffectParameterType.Choice,Choices: ["Off","On"])]);
            case "long":
                var labels = Field("LABELS") is { ValueKind: JsonValueKind.Array } names ? names.EnumerateArray().Select(item => item.ToString()).ToArray() : [];
                var choices = Numbers("VALUES") is { Length: > 0 } values ? values.Select(value => (int)value).ToImmutableArray()
                    : labels.Length > 0 ? [.. Enumerable.Range(0, labels.Length)]
                    : Field("MIN")?.GetInt32() is { } from && Field("MAX")?.GetInt32() is { } to && to > from && to - from < MaximumChoices ? [.. Enumerable.Range(from, to - from + 1)] : [];
                if (choices.Length is < 1 or > MaximumChoices) throw new InvalidDataException($"An ISF choice needs 1 to {MaximumChoices} values.");
                if (choices.Length == 1) choices = [choices[0], choices[0]];
                var titles = choices.Select((choice, index) => labels.ElementAtOrDefault(index) is { Length: > 0 and <= 64 } title && !title.Any(char.IsControl)
                    ? title : choice.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                var chosen = Field("DEFAULT") is { ValueKind: JsonValueKind.Number } wanted ? Math.Max(0, choices.IndexOf((int)wanted.GetDouble())) : 0;
                return new(key, IsfInputType.Choice, [new(key,label,chosen/(double)(choices.Length-1),Type:EffectParameterType.Choice,Choices:titles)], choices);
            case "color":
                var channels = Numbers("DEFAULT") ?? [1, 1, 1, 1];
                if (channels.Length == 3) channels = [.. channels, 1];
                if (channels.Length != 4) throw new InvalidDataException("An ISF color needs three or four values.");
                string[] letters = ["R","G","B","A"];
                return new(key, IsfInputType.Color, letters.Select((channel,index) =>
                    new EffectParameterDescriptor(key+"."+channel,label+" · "+channel,Math.Clamp(channels[index],0,1))).ToImmutableArray());
            case "audio" or "audioFFT":
                throw new InvalidDataException("This ISF shader reads sound as a picture, which is not supported. Sound can drive every control of other shaders.");
            default:
                throw new InvalidDataException("This ISF shader has an unknown kind of input: " + type);
        }
    }

    /// <summary>Other GLSL files share some of the endings, so the header decides.</summary>
    public static bool IsIsf(string path, Func<string>? read = null)
    {
        var ending = Path.GetExtension(path).ToLowerInvariant();
        if (ending is ".fs" or ".isf") return true;
        if (ending is not (".frag" or ".glsl") || read is null) return false;
        var code = read().AsSpan().TrimStart("\uFEFF \t\r\n");
        return code.StartsWith("/*") && code.IndexOf("*/") is > 0 and var end && code[2..end].TrimStart().StartsWith("{") &&
            (code[..end].Contains("\"INPUTS\"", StringComparison.Ordinal) || code[..end].Contains("\"ISFVSN\"", StringComparison.Ordinal));
    }

    /// <summary>Reads a shader and, if it exists, the vertex shader with the same name beside it.</summary>
    public static IsfFilter Read(string path)
    {
        static string Text(string file)
        {
            using var stream = File.OpenRead(file);
            if (stream.Length is 0 or > MaximumBytes) throw new InvalidDataException($"Choose a local ISF shader up to {MaximumBytes / 1024} KiB.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        var vertex = Path.ChangeExtension(path, ".vs");
        return new(Path.GetFileNameWithoutExtension(path), Text(path), File.Exists(vertex) ? Text(vertex) : null);
    }
}
