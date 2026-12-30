using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fluxelier.Core;

namespace Fluxelier.Media;

/// <summary>Turn one local GLSL fragment into the same portable, editable stage as an ISF file.</summary>
public static partial class LocalShader
{
    // Keep file-backed mainImage clips and bundles on their existing paths.
    internal static IsfFilter? Embedded(string path)
    {
        if (IsfFilter.IsIsf(path)) return IsfFilter.Read(path);
        if (Path.GetExtension(path).ToLowerInvariant() is not (".frag" or ".glsl")) return null;

        string code;
        using (var stream = File.OpenRead(path))
        {
            // Classification must not impose the embedded stage limit on linked mainImage files.
            // Read only a bounded prefix. The linked renderer and preflight enforce their own limits.
            var prefix = new byte[(int)Math.Min(stream.Length, 128 * 1024)];
            stream.ReadExactly(prefix);
            using var reader = new StreamReader(new MemoryStream(prefix, writable: false));
            code = reader.ReadToEnd();
        }
        if (IsfFilter.IsIsf(path, () => code)) return IsfFilter.Read(path);
        if (ShaderSourceRules.HasImageEntryPoint(code)) return null;
        var clean = Comments().Replace(code, match => BlankLines(match.Value));
        if (!Main().IsMatch(clean)) return null;
        return ConvertFragment(Path.GetFileNameWithoutExtension(path), code, clean);
    }

    public static IsfFilter ReadEffect(string path) => Embedded(path) ??
        throw new InvalidDataException("Choose ISF or a GLSL fragment with main(). Add mainImage files to the matrix as clips.");

    [GeneratedRegex(@"/\*[\s\S]*?\*/|//[^\r\n]*", RegexOptions.NonBacktracking)]
    private static partial Regex Comments();
    [GeneratedRegex(@"\bvoid\s+main\s*\(")]
    private static partial Regex Main();
    [GeneratedRegex(@"^[ \t]*#[ \t]*(\w+)[^\r\n]*", RegexOptions.Multiline)]
    private static partial Regex Directive();
    [GeneratedRegex(@"\A\s*(?:layout\s*\(\s*location\s*=\s*0\s*\)\s*)?(uniform|varying|in|out)\b", RegexOptions.NonBacktracking)]
    private static partial Regex Storage();
    [GeneratedRegex(@"\A\s*(?:(?:lowp|mediump|highp)\s+)?(\w+)\s+([A-Za-z_][A-Za-z_0-9]{0,62})\s*(?:=\s*(.+?))?\s*;\z",
        RegexOptions.Singleline | RegexOptions.NonBacktracking)]
    private static partial Regex Declaration();
    [GeneratedRegex(@"\A\s*precision\s+(?:lowp|mediump|highp)\s+(?:int|float)\s*;\z")]
    private static partial Regex Precision();
    [GeneratedRegex(@"\b(?:iChannel\w*|gl_FragData|gl_FragDepth|flux\w*)\b")]
    private static partial Regex Unsupported();

    private static string BlankLines(string text) => string.Create(text.Length, text, (chars, value) =>
    {
        for (var i = 0; i < chars.Length; i++) chars[i] = value[i] is '\n' or '\r' ? value[i] : ' ';
    });

    private static IsfFilter ConvertFragment(string name, string code, string clean)
    {
        if (Encoding.UTF8.GetByteCount(code) > IsfFilter.MaximumBytes)
            throw new InvalidDataException("A GLSL fragment saved in the set can be up to 64 KiB including controls.");
        if (Unsupported().Match(clean) is { Success: true } unsupported)
            throw new InvalidDataException($"Unsupported or reserved GLSL name '{unsupported.Value}'. Use a single color output and at most one source image.");

        var body = code.ToCharArray();
        var declarations = Directive().Replace(clean, match =>
        {
            var command = match.Groups[1].Value;
            if (command is not ("version" or "define" or "undef" or "ifdef" or "ifndef" or "if" or "else" or "elif" or "endif")
                || match.Value.EndsWith('\\'))
                throw new InvalidDataException($"GLSL directive #{command} is unsupported. Use a single self-contained fragment.");
            return BlankLines(match.Value);
        });
        var names = new HashSet<string>(StringComparer.Ordinal);
        var inputs = new List<object>();
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        var output = false;
        var image = false;

        // Only top-level statements can define inputs or outputs. Skip function bodies and
        // parameter lists, including helper functions that take their own out vec4.
        int start = 0, braces = 0, parentheses = 0;
        for (var i = 0; i < declarations.Length; i++)
        {
            switch (declarations[i])
            {
                case '{': braces++; break;
                case '}': if (--braces == 0) start = i + 1; break;
                case '(' when braces == 0: parentheses++; break;
                case ')' when braces == 0: parentheses--; break;
                case ';' when braces == 0 && parentheses == 0:
                    var statement = declarations[start..(i + 1)];
                    var storage = Storage().Match(statement);
                    if (storage.Success || Precision().IsMatch(statement))
                    {
                        if (storage.Success)
                        {
                            var declaration = Declaration().Match(statement[storage.Length..]);
                            if (!declaration.Success)
                                throw new InvalidDataException("Declare one GLSL input or output per statement, without arrays or blocks.");
                            Add(storage.Groups[1].Value, declaration.Groups[1].Value, declaration.Groups[2].Value, declaration.Groups[3].Value.Trim());
                        }
                        // Preserve original comments, including attribution, and line breaks.
                        for (var j = start; j <= i; j++) if (!char.IsWhiteSpace(declarations[j])) body[j] = ' ';
                    }
                    start = i + 1;
                    break;
            }
        }

        if (output == Regex.IsMatch(clean, @"\bgl_FragColor\b"))
            throw new InvalidDataException("Write gl_FragColor or declare one out vec4 for the final picture.");
        if (image) aliases.Add("texture", "fluxRead"); // The input in the renderer is premultiplied.
        var metadata = JsonSerializer.Serialize(new { ISFVSN = "2", FLUXELIER_SOURCE = "GLSL", INPUTS = inputs });
        var result = new StringBuilder().Append("/*").Append(metadata).AppendLine("*/");
        foreach (var (key, value) in aliases) result.Append("#define ").Append(key).Append(' ').AppendLine(value);
        result.Append(body).AppendLine();
        foreach (var key in aliases.Keys) result.Append("#undef ").AppendLine(key);
        var converted = result.ToString();
        if (Encoding.UTF8.GetByteCount(converted) > IsfFilter.MaximumBytes)
            throw new InvalidDataException("The GLSL fragment and generated controls exceed 64 KiB.");
        return new IsfFilter(name, converted);

        void Add(string storage, string type, string key, string initial)
        {
            if (!names.Add(key) || key.StartsWith("gl_", StringComparison.Ordinal) || key.Contains("__", StringComparison.Ordinal))
                throw new InvalidDataException($"Duplicate or reserved GLSL name '{key}'.");
            if (storage != "uniform")
            {
                if (initial.Length != 0) throw new InvalidDataException("Only controls may have default values.");
                if (storage == "out" && type == "vec4" && !output)
                {
                    aliases.Add(key, "gl_FragColor");
                    output = true;
                }
                else if (storage is "in" or "varying" && type == "vec2" && key is "vUv" or "v_uv" or "v_texcoord" or "uv" or "texCoord")
                {
                    if (key != "vUv") aliases.Add(key, "vUv");
                }
                else throw new InvalidDataException($"Unsupported GLSL {storage} '{key}'. Use one out vec4 and normalized vec2 UV coordinates.");
                return;
            }

            var builtin = key switch
            {
                "iResolution" or "resolution" or "u_resolution" => type switch { "vec2" => "RENDERSIZE", "vec3" => "iResolution", _ => "" },
                "iTime" or "time" or "u_time" => type == "float" ? "iTime" : "",
                "iTimeDelta" or "u_delta" or "u_timeDelta" => type == "float" ? "iTimeDelta" : "",
                "iFrame" or "u_frame" => type switch { "int" => "iFrame", "float" => "float(iFrame)", _ => "" },
                "u_mouse" or "mouse" or "iMouse" => "",
                _ => null
            };
            if (builtin is not null)
            {
                if (builtin.Length == 0 || initial.Length != 0 || key is "iFrame" && type != "int" || key is "iResolution" && type != "vec3")
                    throw new InvalidDataException($"Unsupported GLSL uniform '{type} {key}'. Use vec2 u_resolution, float u_time, float u_delta or int u_frame.");
                if (builtin != key) aliases.Add(key, builtin);
                return;
            }
            if (type == "sampler2D")
            {
                if (image || initial.Length != 0 || key is not ("inputImage" or "u_texture" or "uTexture" or "tex0" or "u_tex0"))
                    throw new InvalidDataException("Only one sampler2D source image is supported. Name it inputImage, u_tex0, tex0, uTexture or u_texture.");
                image = true;
                inputs.Add(new { NAME = "inputImage", TYPE = "image" });
                if (key != "inputImage") aliases.Add(key, "inputImage");
                return;
            }

            if (inputs.Count >= IsfFilter.MaximumInputs) throw new InvalidDataException("Too many GLSL controls.");
            if (type == "bool" && initial is "" or "true" or "false")
                inputs.Add(new { NAME = key, TYPE = "bool", DEFAULT = initial == "true" });
            else if (type == "float")
            {
                var value = initial.Length == 0 ? .5 : Number(initial, key);
                inputs.Add(new { NAME = key, TYPE = "float", DEFAULT = value, MIN = Math.Min(0, value), MAX = Math.Max(1, value) });
            }
            else if (type is "vec2" or "vec3" or "vec4")
            {
                var values = Vector(type, initial, key);
                if (type == "vec2")
                    inputs.Add(new { NAME = key, TYPE = "point2D", DEFAULT = values });
                else if (type == "vec4")
                    inputs.Add(new { NAME = key, TYPE = "color", DEFAULT = values });
                else
                {
                    // A three-channel color should not expose an unused alpha control.
                    var channels = new string[3];
                    for (var i = 0; i < 3; i++)
                    {
                        channels[i] = $"rgb{inputs.Count}_{i}";
                        inputs.Add(new { NAME = channels[i], LABEL = key + " · " + "RGB"[i], TYPE = "float", DEFAULT = values[i] });
                    }
                    aliases.Add(key, $"vec3({string.Join(',', channels)})");
                }
            }
            else throw new InvalidDataException($"Unsupported GLSL uniform '{type} {key}'. Use float, bool, vec2, vec3 or vec4 controls.");
        }
    }

    private static double Number(string value, string key) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number is >= -1e6 and <= 1e6
            ? number : throw new InvalidDataException($"'{key}' needs a finite number between -1000000 and 1000000.");

    private static double[] Vector(string type, string initial, string key)
    {
        var count = type[^1] - '0';
        if (initial.Length == 0) return Enumerable.Repeat(count == 2 ? .5 : 1, count).ToArray();
        var start = initial.IndexOf('(');
        if (start > 0 && initial[..start].Trim() == type && initial.EndsWith(')'))
        {
            var values = initial[(start + 1)..^1].Split(',');
            if (values.Length == 1 || values.Length == count)
            {
                var channels = Enumerable.Range(0, count).Select(i => Number(values[i % values.Length], key)).ToArray();
                if (channels.All(c => c is >= 0 and <= 1)) return channels;
            }
        }
        throw new InvalidDataException($"'{key}' needs a {type} of literal values between 0 and 1.");
    }
}
