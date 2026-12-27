using System.Text;

namespace Fluxelier.Core;

/// <summary>
/// QR code for links, written from the published standard (ISO/IEC 18004): byte mode, error correction level M, versions 1 to 10.
/// </summary>
public sealed class QrCode
{
    // Per version: error correction bytes per block, then the number of blocks and the data bytes of each, for both block sizes.
    private static readonly (int Correction, int Blocks, int Data, int LongBlocks)[] Versions =
    [
        (10, 1, 16, 0), (16, 1, 28, 0), (26, 1, 44, 0), (18, 2, 32, 0), (24, 2, 43, 0),
        (16, 4, 27, 0), (18, 4, 31, 0), (22, 2, 38, 2), (22, 3, 36, 2), (26, 4, 43, 1)
    ];
    private static readonly int[][] Alignment =
        [[], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34], [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50]];
    public const int MaximumBytes = 213;

    private readonly bool[] _dark;
    private readonly bool[] _reserved;
    public int Size { get; }
    /// <summary>Outside the code everything is light, so a border can be read as well.</summary>
    public bool this[int x, int y] => x >= 0 && y >= 0 && x < Size && y < Size && _dark[y * Size + x];

    private QrCode(int version)
    {
        Size = 17 + 4 * version;
        _dark = new bool[Size * Size];
        _reserved = new bool[Size * Size];
        DrawPatterns(version);
    }

    /// <param name="mask">Only for comparisons with other encoders. Normally the most readable mask is chosen.</param>
    public static QrCode Encode(string text, int? mask = null)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length is 0 or > MaximumBytes) throw new ArgumentException($"A QR code holds 1–{MaximumBytes} bytes.", nameof(text));
        var version = 1;
        while (Capacity(version) < bytes.Length) version++;
        var codewords = Interleave(version, DataCodewords(version, bytes));
        QrCode? best = null;
        var lowest = int.MaxValue;
        for (var pattern = mask ?? 0; pattern <= (mask ?? 7); pattern++)
        {
            var code = new QrCode(version);
            code.Place(codewords, pattern);
            code.DrawFormat(pattern);
            var penalty = code.Penalty();
            if (penalty >= lowest) continue;
            (best, lowest) = (code, penalty);
        }
        return best!;
    }

    private static int DataBytes(int version)
    {
        var (_, blocks, data, longBlocks) = Versions[version - 1];
        return blocks * data + longBlocks * (data + 1);
    }
    // Four bits for the mode, eight or sixteen for the length.
    private static int Capacity(int version) => DataBytes(version) - (version < 10 ? 2 : 3);

    private static byte[] DataCodewords(int version, byte[] bytes)
    {
        var bits = new List<bool>();
        void Append(int value, int count) { for (var bit = count - 1; bit >= 0; bit--) bits.Add((value >> bit & 1) != 0); }
        Append(4, 4);
        Append(bytes.Length, version < 10 ? 8 : 16);
        foreach (var value in bytes) Append(value, 8);
        var result = new byte[DataBytes(version)];
        Append(0, Math.Min(4, result.Length * 8 - bits.Count));
        for (var bit = 0; bit < bits.Count; bit++) if (bits[bit]) result[bit / 8] |= (byte)(128 >> bit % 8);
        for (var (index, first) = ((bits.Count + 7) / 8, true); index < result.Length; index++, first = !first) result[index] = first ? (byte)0xEC : (byte)0x11;
        return result;
    }

    private static byte[] Interleave(int version, byte[] data)
    {
        var (correction, blocks, length, longBlocks) = Versions[version - 1];
        var parts = new List<(byte[] Data, byte[] Correction)>();
        for (var (block, offset) = (0, 0); block < blocks + longBlocks; block++)
        {
            var size = length + (block < blocks ? 0 : 1);
            var part = data.AsSpan(offset, size).ToArray();
            parts.Add((part, Remainder(part, correction)));
            offset += size;
        }
        var result = new List<byte>();
        for (var index = 0; index <= length; index++) foreach (var part in parts) if (index < part.Data.Length) result.Add(part.Data[index]);
        for (var index = 0; index < correction; index++) foreach (var part in parts) result.Add(part.Correction[index]);
        return [.. result];
    }

    /// <summary>Reed–Solomon remainder over GF(256) with the polynomial 0x11D.</summary>
    private static byte[] Remainder(byte[] data, int degree)
    {
        var generator = new byte[degree];
        generator[^1] = 1;
        byte root = 1;
        for (var step = 0; step < degree; step++, root = Multiply(root, 2))
            for (var index = 0; index < degree; index++)
                generator[index] = (byte)(Multiply(generator[index], root) ^ (index + 1 < degree ? generator[index + 1] : 0));
        var result = new byte[degree];
        foreach (var value in data)
        {
            var factor = (byte)(value ^ result[0]);
            Array.Copy(result, 1, result, 0, degree - 1);
            result[^1] = 0;
            for (var index = 0; index < degree; index++) result[index] ^= Multiply(generator[index], factor);
        }
        return result;
    }
    private static byte Multiply(byte x, byte y)
    {
        var result = 0;
        for (var bit = 7; bit >= 0; bit--)
        {
            result = result << 1 ^ (result >> 7) * 0x11D;
            result ^= (y >> bit & 1) * x;
        }
        return (byte)result;
    }

    private void Set(int x, int y, bool dark)
    {
        _dark[y * Size + x] = dark;
        _reserved[y * Size + x] = true;
    }

    private void DrawPatterns(int version)
    {
        for (var index = 0; index < Size; index++)
        {
            Set(6, index, index % 2 == 0);
            Set(index, 6, index % 2 == 0);
        }
        foreach (var (centerX, centerY) in new[] { (3, 3), (Size - 4, 3), (3, Size - 4) })
            for (var y = -4; y <= 4; y++)
                for (var x = -4; x <= 4; x++)
                    if (centerX + x is var column && centerY + y is var row && column >= 0 && row >= 0 && column < Size && row < Size)
                        Set(column, row, Math.Max(Math.Abs(x), Math.Abs(y)) is not (2 or 4));
        var places = Alignment[version - 1];
        foreach (var centerY in places)
            foreach (var centerX in places)
            {
                if ((centerX, centerY) == (6, 6) || (centerX, centerY) == (6, Size - 7) || (centerX, centerY) == (Size - 7, 6)) continue;
                for (var y = -2; y <= 2; y++)
                    for (var x = -2; x <= 2; x++) Set(centerX + x, centerY + y, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);
            }
        DrawFormat(0); // Reserves the place.
        if (version < 7) return;
        var bits = version;
        for (var step = 0; step < 12; step++) bits = bits << 1 ^ (bits >> 11) * 0x1F25;
        bits |= version << 12;
        for (var index = 0; index < 18; index++)
        {
            var dark = (bits >> index & 1) != 0;
            Set(Size - 11 + index % 3, index / 3, dark);
            Set(index / 3, Size - 11 + index % 3, dark);
        }
    }

    private void DrawFormat(int mask)
    {
        var bits = mask; // Level M has the indicator 00.
        for (var step = 0; step < 10; step++) bits = bits << 1 ^ (bits >> 9) * 0x537;
        bits = (mask << 10 | bits) ^ 0x5412;
        bool Bit(int index) => (bits >> index & 1) != 0;
        for (var index = 0; index < 6; index++) Set(8, index, Bit(index));
        Set(8, 7, Bit(6));
        Set(8, 8, Bit(7));
        Set(7, 8, Bit(8));
        for (var index = 9; index < 15; index++) Set(14 - index, 8, Bit(index));
        for (var index = 0; index < 8; index++) Set(Size - 1 - index, 8, Bit(index));
        for (var index = 8; index < 15; index++) Set(8, Size - 15 + index, Bit(index));
        Set(8, Size - 8, true);
    }

    private void Place(byte[] codewords, int mask)
    {
        var bit = 0;
        for (var right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5; // The vertical timing pattern has no data.
            for (var step = 0; step < Size; step++)
                for (var column = 0; column < 2; column++)
                {
                    var x = right - column;
                    var y = (right + 1 & 2) == 0 ? Size - 1 - step : step;
                    if (_reserved[y * Size + x]) continue;
                    var dark = bit < codewords.Length * 8 && (codewords[bit / 8] >> 7 - bit % 8 & 1) != 0;
                    bit++;
                    _dark[y * Size + x] = dark ^ Masked(mask, x, y);
                }
        }
    }

    private static bool Masked(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => (x / 3 + y / 2) % 2 == 0,
        5 => x * y % 2 + x * y % 3 == 0,
        6 => (x * y % 2 + x * y % 3) % 2 == 0,
        _ => ((x + y) % 2 + x * y % 3) % 2 == 0
    };

    /// <summary>Long runs, blocks, shapes similar to a corner and an uneven share of dark cells are hard to read.</summary>
    private int Penalty()
    {
        var result = 0;
        ReadOnlySpan<bool> corner = [true, false, true, true, true, false, true, false, false, false, false];
        for (var line = 0; line < Size; line++)
            foreach (var upright in new[] { false, true })
            {
                bool Cell(int index) => upright ? this[line, index] : this[index, line];
                var run = 0;
                for (var index = 0; index < Size; index++)
                {
                    run = index > 0 && Cell(index) == Cell(index - 1) ? run + 1 : 1;
                    if (run == 5) result += 3;
                    else if (run > 5) result++;
                    if (index + corner.Length > Size) continue;
                    var (forwards, backwards) = (true, true);
                    for (var place = 0; place < corner.Length; place++)
                    {
                        forwards &= Cell(index + place) == corner[place];
                        backwards &= Cell(index + place) == corner[^(place + 1)];
                    }
                    if (forwards) result += 40;
                    if (backwards) result += 40;
                }
            }
        for (var y = 0; y + 1 < Size; y++)
            for (var x = 0; x + 1 < Size; x++)
                if (this[x, y] == this[x + 1, y] && this[x, y] == this[x, y + 1] && this[x, y] == this[x + 1, y + 1]) result += 3;
        var share = _dark.Count(dark => dark) * 100d / _dark.Length;
        return result + (int)(Math.Abs(share - 50) / 5) * 10;
    }
}
