using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

public readonly record struct LutRgb(float Red, float Green, float Blue)
{
    internal bool IsBounded => Bounded(Red) && Bounded(Green) && Bounded(Blue);

    internal bool Precedes(LutRgb other) =>
        other.Red-Red >= 1e-8f && other.Green-Green >= 1e-8f && other.Blue-Blue >= 1e-8f;

    private static bool Bounded(float value) => value is >= -65504 and <= 65504;
}

public sealed record CubeLutData
{
    public const int MaximumSize = 33;
    private const int MaximumFileBytes = 4 * 1024 * 1024;
    private readonly byte[] _values;

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string Name { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public int Size { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public LutRgb Minimum { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public LutRgb Maximum { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string RgbHalf { get; }

    public CubeLutData(string name, int size, LutRgb minimum, LutRgb maximum, string rgbHalf)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(char.IsControl) ||
            size is < 2 or > MaximumSize || !minimum.IsBounded || !maximum.IsBounded || !minimum.Precedes(maximum))
            throw new InvalidDataException("Invalid 3D LUT name, dimensions or input domain.");
        var byteCount = size * size * size * 6;
        if (rgbHalf is null || rgbHalf.Length != byteCount / 3 * 4)
            throw new InvalidDataException("Invalid 3D LUT table length.");
        var values = new byte[byteCount];
        if (!Convert.TryFromBase64String(rgbHalf, values, out var count) || count != byteCount)
            throw new InvalidDataException("Invalid 3D LUT table.");
        for (var index = 0; index < count; index += 2)
            if (!Half.IsFinite(BinaryPrimitives.ReadHalfLittleEndian(values.AsSpan(index, 2))))
                throw new InvalidDataException("A 3D LUT contains an invalid color value.");
        Name = name;
        Size = size;
        Minimum = minimum;
        Maximum = maximum;
        RgbHalf = rgbHalf;
        _values = values;
    }

    public ushort[] CreateTexturePixels()
    {
        var rgba = new ushort[_values.Length / 6 * 4];
        for (int source = 0, target = 0; source < _values.Length; source += 6, target += 4)
        {
            rgba[target] = BinaryPrimitives.ReadUInt16LittleEndian(_values.AsSpan(source, 2));
            rgba[target + 1] = BinaryPrimitives.ReadUInt16LittleEndian(_values.AsSpan(source + 2, 2));
            rgba[target + 2] = BinaryPrimitives.ReadUInt16LittleEndian(_values.AsSpan(source + 4, 2));
            rgba[target + 3] = 0x3c00;
        }
        return rgba;
    }

    public static CubeLutData Read(string path, CancellationToken cancellation = default)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is 0 or > MaximumFileBytes)
            throw new InvalidDataException("Choose a 3D .cube file up to 4 MiB.");
        using var reader = new StreamReader(stream);
        var title = Path.GetFileNameWithoutExtension(path);
        return Parse(reader, title.Length > 128 ? title[..128] : title, cancellation);
    }

    public static CubeLutData Parse(TextReader reader, string name, CancellationToken cancellation = default)
    {
        byte[]? values = null;
        var size = 0;
        var offset = 0;
        var remaining = MaximumFileBytes;
        var headers = new HashSet<string>(StringComparer.Ordinal);
        var minimum = new LutRgb(0, 0, 0);
        var maximum = new LutRgb(1, 1, 1);
        while (reader.ReadLine() is { } line)
        {
            cancellation.ThrowIfCancellationRequested();
            remaining -= line.Length + 1;
            if (remaining < 0 || line.Length > 512)
                throw new InvalidDataException("The 3D LUT is too large or contains an oversized line.");
            line = line.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (line.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries) is not [var keyword, var rest])
                throw new InvalidDataException("Invalid 3D LUT line.");
            if (keyword is "TITLE" or "LUT_3D_SIZE" or "DOMAIN_MIN" or "DOMAIN_MAX" or "LUT_3D_INPUT_RANGE")
            {
                if (offset > 0 || !headers.Add(keyword))
                    throw new InvalidDataException("Duplicate or misplaced 3D LUT header.");
                if (keyword == "TITLE") continue; // Keep the chosen filename as the display name.
                var fields = Words(rest);
                switch (keyword)
                {
                    case "LUT_3D_SIZE":
                        if (fields.Length != 1 || !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out size) ||
                            size is < 2 or > MaximumSize)
                            throw new InvalidDataException($"Choose a .cube with one 3D table from 2 to {MaximumSize} points per side.");
                        values = new byte[size * size * size * 6];
                        break;
                    case "DOMAIN_MIN":
                        minimum = ReadRgb(fields);
                        break;
                    case "DOMAIN_MAX":
                        maximum = ReadRgb(fields);
                        break;
                    case "LUT_3D_INPUT_RANGE":
                        if (fields.Length != 2) throw new InvalidDataException("Invalid 3D LUT input range.");
                        var low = Number(fields[0]);
                        var high = Number(fields[1]);
                        minimum = new(low, low, low);
                        maximum = new(high, high, high);
                        break;
                }
                continue;
            }
            if (values is null || offset >= values.Length || keyword.StartsWith("LUT_1D", StringComparison.Ordinal))
                throw new InvalidDataException("Choose a .cube with exactly one complete 3D table.");
            var rgb = ReadRgb(Words(line));
            if (!rgb.IsBounded) throw new InvalidDataException("A 3D LUT color exceeds half-float range.");
            BinaryPrimitives.WriteHalfLittleEndian(values.AsSpan(offset, 2), (Half)rgb.Red);
            BinaryPrimitives.WriteHalfLittleEndian(values.AsSpan(offset + 2, 2), (Half)rgb.Green);
            BinaryPrimitives.WriteHalfLittleEndian(values.AsSpan(offset + 4, 2), (Half)rgb.Blue);
            offset += 6;
        }
        if (values is null || offset != values.Length ||
            headers.Contains("LUT_3D_INPUT_RANGE") && (headers.Contains("DOMAIN_MIN") || headers.Contains("DOMAIN_MAX")))
            throw new InvalidDataException("The 3D LUT table is incomplete or has conflicting input domains.");
        return new(name, size, minimum, maximum, Convert.ToBase64String(values));
    }

    private static string[] Words(string line) => line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

    private static LutRgb ReadRgb(string[] values) => values.Length == 3
        ? new(Number(values[0]), Number(values[1]), Number(values[2]))
        : throw new InvalidDataException("Each 3D LUT row needs three values.");

    private static float Number(string text) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value)
            ? value
            : throw new InvalidDataException("Invalid 3D LUT number.");
}
