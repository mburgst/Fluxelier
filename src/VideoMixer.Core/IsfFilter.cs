using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VideoMixer.Core;

public enum IsfInputType { Float, Bool, Choice, Color }
public sealed record IsfInput(string Name, IsfInputType Type, ImmutableArray<EffectParameterDescriptor> Parameters,
    ImmutableArray<int> Choices = default);

/// <summary>Portable source and metadata for a single-pass image filter.</summary>
public sealed partial record IsfFilter
{
    public const int MaximumBytes = 32 * 1024;
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string Name { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string Code { get; }
    [JsonIgnore] public string FragmentBody { get; }
    [JsonIgnore] public ImmutableArray<IsfInput> Inputs { get; }
    [JsonIgnore] public ImmutableArray<EffectParameterDescriptor> Parameters { get; }

    [GeneratedRegex(@"^(?!gl_)(?!.*__)[A-Za-z][A-Za-z0-9_]{0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();
    [GeneratedRegex(@"(^[ \t]*#|\bdiscard\b)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex UnsupportedBody();
    private static readonly string[] Reserved = ["RENDERSIZE", "TIME", "TIMEDELTA", "FRAMEINDEX", "PASSINDEX", "DATE",
        "isf_FragNormCoord", "vUv", "iResolution", "iTime", "iTimeDelta", "iFrame", "uAmount", "uMix", "outputColor",
        "fluxRead", "fluxResult", "fluxFilter"];

    public IsfFilter(string name, string code)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(code) || System.Text.Encoding.UTF8.GetByteCount(code) > MaximumBytes)
            throw new InvalidDataException("Choose a local ISF filter up to 32 KiB.");
        Name = name;
        Code = code;
        var source = code.AsSpan().TrimStart();
        if (source.Length > 0 && source[0] == '\uFEFF') source = source[1..].TrimStart();
        var comment = source.IndexOf("*/");
        if (!source.StartsWith("/*") || comment < 2)
            throw new InvalidDataException("The ISF JSON header must be the first comment.");
        try
        {
            using var json = JsonDocument.Parse(source[2..comment].ToString(), new() { MaxDepth = 8 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("IMPORTED", out _) ||
                root.TryGetProperty("PASSES", out var passes) && !SinglePass(passes) ||
                !root.TryGetProperty("INPUTS", out var inputs) || inputs.ValueKind != JsonValueKind.Array || inputs.GetArrayLength() > 13)
                throw new InvalidDataException("Use one inputImage and a single pass without auxiliary images or buffers.");
            var controls = ImmutableArray.CreateBuilder<IsfInput>();
            var names = Reserved.ToHashSet(StringComparer.Ordinal);
            var gotImage = false;
            foreach (var input in inputs.EnumerateArray())
            {
                var key = RequiredText(input, "NAME");
                var type = RequiredText(input, "TYPE");
                if (!Identifier().IsMatch(key) || !names.Add(key))
                    throw new InvalidDataException("ISF input names must be distinct GLSL identifiers.");
                if (key == "inputImage" && type == "image") { gotImage = true; continue; }
                var label = input.TryGetProperty("LABEL", out var labelField) ? labelField.GetString() ?? key : key;
                if (label.Length is < 1 or > 64 || label.Any(char.IsControl)) throw new InvalidDataException("Invalid ISF input label.");
                controls.Add(ParseInput(input, key, label, type));
            }
            if (!gotImage) throw new InvalidDataException("An ISF effect needs one image input named inputImage.");
            Inputs = controls.ToImmutable();
            Parameters = Inputs.SelectMany(input => input.Parameters).ToImmutableArray();
            if (Parameters.Length > 24) throw new InvalidDataException("Use up to 24 effect controls.");
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {
            throw new InvalidDataException("Invalid ISF metadata.", error);
        }
        FragmentBody = source[(comment+2)..].ToString();
        if (string.IsNullOrWhiteSpace(FragmentBody) || UnsupportedBody().IsMatch(FragmentBody))
            throw new InvalidDataException("Use a single GLSL fragment body without directives or discard.");
    }

    private static bool SinglePass(JsonElement passes) => passes.ValueKind == JsonValueKind.Array &&
        (passes.GetArrayLength() == 0 || passes.GetArrayLength() == 1 && passes[0].ValueKind == JsonValueKind.Object &&
            !passes[0].EnumerateObject().Any());

    private static string RequiredText(JsonElement element, string key) =>
        element.GetProperty(key).GetString() ?? throw new InvalidDataException("Missing ISF " + key + ".");

    private static IsfInput ParseInput(JsonElement input, string key, string label, string type)
    {
        var hasDefault = input.TryGetProperty("DEFAULT", out var defaultValue);
        switch (type)
        {
            case "float":
                var min = input.TryGetProperty("MIN", out var minimum) ? minimum.GetDouble() : 0;
                var max = input.TryGetProperty("MAX", out var maximum) ? maximum.GetDouble() : 1;
                var value = hasDefault ? defaultValue.GetDouble() : min;
                if (!(min >= -10000 && max <= 10000 && max > min && value >= min && value <= max))
                    throw new InvalidDataException("Invalid ISF float range or default.");
                return new(key, IsfInputType.Float, [new(key,label,(value-min)/(max-min),min,max,"")]);
            case "bool":
                var on = hasDefault && (defaultValue.ValueKind == JsonValueKind.Number ? defaultValue.GetInt32() != 0 : defaultValue.GetBoolean());
                return new(key, IsfInputType.Bool, [new(key,label,on ? 1 : 0, Type: EffectParameterType.Choice,Choices: ["Off","On"])]);
            case "long":
                var choices = input.GetProperty("VALUES").EnumerateArray().Select(item => item.GetInt32()).ToImmutableArray();
                if (choices.Length is < 2 or > 12 || choices.Distinct().Count() != choices.Length ||
                    choices.Any(choice => choice is < -10000 or > 10000)) throw new InvalidDataException("Invalid ISF choice values.");
                var labels = input.TryGetProperty("LABELS", out var choiceLabels) ?
                    choiceLabels.EnumerateArray().Select(item => item.GetString() ?? "").ToArray() :
                    choices.Select(item => item.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                var defaultIndex = hasDefault ? choices.IndexOf(defaultValue.GetInt32()) : 0;
                if (defaultIndex < 0 || labels.Length != choices.Length || labels.Any(item => item.Length is < 1 or > 64 || item.Any(char.IsControl)))
                    throw new InvalidDataException("Invalid ISF choice default or labels.");
                return new(key, IsfInputType.Choice,
                    [new(key,label,defaultIndex/(double)(choices.Length-1),Type:EffectParameterType.Choice,Choices:labels)], choices);
            case "color":
                var channels = hasDefault ? defaultValue.EnumerateArray().Select(item => item.GetDouble()).ToArray() : [1d,1d,1d,1d];
                if (channels.Length != 4 || channels.Any(item => item is not (>= 0 and <= 1)))
                    throw new InvalidDataException("An ISF color needs four values from 0 to 1.");
                string[] letters = ["R","G","B","A"];
                return new(key, IsfInputType.Color, letters.Select((channel,index) =>
                    new EffectParameterDescriptor(key+"."+channel,label+" · "+channel,channels[index])).ToImmutableArray());
            default:
                throw new InvalidDataException("This ISF filter uses an unsupported input type: " + type);
        }
    }

    public static IsfFilter Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is 0 or > MaximumBytes) throw new InvalidDataException("Choose a local ISF filter up to 32 KiB.");
        using var reader = new StreamReader(file);
        return new(Path.GetFileName(path), reader.ReadToEnd());
    }
}
