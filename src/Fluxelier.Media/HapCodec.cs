using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Fluxelier.Media;

/// <summary>How the pixels of a frame are stored. All but the first stay packed until the graphics card samples them.</summary>
public enum FrameFormat { Rgba, Dxt1, Dxt5, YCoCg }

/// <summary>
/// Reads the frames of Hap videos. They hold textures for the graphics card behind the fast Snappy compression, so the processor neither
/// decodes nor converts a picture. The format is open: https://github.com/Vidvox/hap
/// </summary>
public static class HapCodec
{
    private const int None = 0xA, Snappy = 0xB, Complex = 0xC;
    private const int Instructions = 0x01, Compressors = 0x02, Sizes = 0x03, Offsets = 0x04;

    /// <summary>Hap, Hap Alpha and Hap Q. The other kinds go the ordinary way through the decoder.</summary>
    public static FrameFormat? FormatOf(string? tag) => tag switch { "Hap1" => FrameFormat.Dxt1, "Hap5" => FrameFormat.Dxt5, "HapY" => FrameFormat.YCoCg, _ => null };

    public static int TextureBytes(FrameFormat format, int width, int height) =>
        format == FrameFormat.Rgba ? checked(width * height * 4) : checked((width + 3) / 4 * ((height + 3) / 4) * (format == FrameFormat.Dxt1 ? 8 : 16));

    private static FrameFormat? StoredFormat(int type) => (type & 0xF) switch { 0xB => FrameFormat.Dxt1, 0xE => FrameFormat.Dxt5, 0xF => FrameFormat.YCoCg, _ => null };

    /// <summary>Unpacks one frame into a texture of the known size.</summary>
    public static void Decode(ReadOnlySpan<byte> frame, FrameFormat format, Span<byte> texture)
    {
        var (type, content, _) = ReadSection(frame);
        if (StoredFormat(type) != format) throw new InvalidDataException("This Hap frame has another texture format than its file.");
        switch (type >> 4)
        {
            case None:
                if (content.Length != texture.Length) throw Damaged();
                content.CopyTo(texture);
                break;
            case Snappy:
                if (SnappyBlock.Unpack(content, texture) != texture.Length) throw Damaged();
                break;
            case Complex:
                DecodeChunks(content, texture);
                break;
            default:
                throw Damaged();
        }
    }

    private static void DecodeChunks(ReadOnlySpan<byte> content, Span<byte> texture)
    {
        var (type, instructions, used) = ReadSection(content);
        if (type != Instructions) throw Damaged();
        var data = content[used..];
        ReadOnlySpan<byte> compressors = default, sizes = default, offsets = default;
        while (instructions.Length > 0)
        {
            var (kind, table, length) = ReadSection(instructions);
            if (kind == Compressors) compressors = table;
            else if (kind == Sizes) sizes = table;
            else if (kind == Offsets) offsets = table;
            instructions = instructions[length..];
        }
        if (compressors.Length == 0 || sizes.Length != compressors.Length * 4 || offsets.Length != 0 && offsets.Length != sizes.Length) throw Damaged();
        var (from, to) = (0, 0);
        for (var chunk = 0; chunk < compressors.Length; chunk++)
        {
            var size = ReadLength(sizes[(chunk * 4)..]);
            if (offsets.Length > 0) from = ReadLength(offsets[(chunk * 4)..]);
            if (from > data.Length - size) throw Damaged();
            var packed = data.Slice(from, size);
            if (compressors[chunk] == Snappy) to += SnappyBlock.Unpack(packed, texture[to..]);
            else if (compressors[chunk] == None && size <= texture.Length - to) { packed.CopyTo(texture[to..]); to += size; }
            else throw Damaged();
            from += size;
        }
        if (to != texture.Length) throw Damaged();
    }

    private static int ReadLength(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32LittleEndian(bytes) is <= int.MaxValue and var length ? (int)length : throw Damaged();

    private readonly ref struct Section(int type, ReadOnlySpan<byte> content, int length)
    {
        private readonly ReadOnlySpan<byte> _content = content;
        public void Deconstruct(out int kind, out ReadOnlySpan<byte> bytes, out int total)
        {
            kind = type;
            bytes = _content;
            total = length;
        }
    }

    /// <summary>A section starts with its size in three bytes and its type. A size of zero says that the real one follows in four bytes.</summary>
    private static Section ReadSection(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 4) throw Damaged();
        var (header, size) = (4, bytes[0] | bytes[1] << 8 | bytes[2] << 16);
        if (size == 0)
        {
            if (bytes.Length < 8) throw Damaged();
            (header, size) = (8, ReadLength(bytes[4..]));
        }
        return size > bytes.Length - header ? throw Damaged() : new(bytes[3], bytes.Slice(header, size), header + size);
    }

    internal static InvalidDataException Damaged() => new("A frame of this Hap video is damaged.");

    /// <summary>The picture as ordinary pixels, for the few parts of the program that look at them without a graphics card.</summary>
    public static void ToRgba(FrameFormat format, ReadOnlySpan<byte> texture, int width, int height, Span<byte> rgba)
    {
        if (format == FrameFormat.Rgba) { texture[..(width * height * 4)].CopyTo(rgba); return; }
        var blockBytes = format == FrameFormat.Dxt1 ? 8 : 16;
        Span<byte> alpha = stackalloc byte[8];
        Span<int> colors = stackalloc int[12];
        for (int y = 0, block = 0; y < height; y += 4)
        {
            for (var x = 0; x < width; x += 4, block += blockBytes)
            {
                var data = texture.Slice(block, blockBytes);
                ulong alphaPlaces = 0;
                if (blockBytes == 16)
                {
                    ReadAlpha(data, alpha);
                    alphaPlaces = BinaryPrimitives.ReadUInt64LittleEndian(data) >> 16;
                    data = data[8..];
                }
                ReadColors(data, colors, alwaysFour: blockBytes == 16);
                var places = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
                for (var pixel = 0; pixel < 16; pixel++)
                {
                    var (column, row) = (x + (pixel & 3), y + (pixel >> 2));
                    if (column >= width || row >= height) continue;
                    var color = (int)(places >> 2 * pixel & 3) * 3;
                    var target = rgba.Slice((row * width + column) * 4, 4);
                    var opacity = blockBytes == 16 ? alpha[(int)(alphaPlaces >> 3 * pixel & 7)] : (byte)255;
                    if (format == FrameFormat.YCoCg) FromYCoCg(colors[color], colors[color + 1], colors[color + 2], opacity, target);
                    else (target[0], target[1], target[2], target[3]) = ((byte)colors[color], (byte)colors[color + 1], (byte)colors[color + 2], opacity);
                }
            }
        }
    }

    private static void ReadAlpha(ReadOnlySpan<byte> block, Span<byte> steps)
    {
        int first = block[0], last = block[1];
        (steps[0], steps[1]) = ((byte)first, (byte)last);
        if (first > last) for (var step = 1; step < 7; step++) steps[step + 1] = (byte)(((7 - step) * first + step * last) / 7);
        else
        {
            for (var step = 1; step < 5; step++) steps[step + 1] = (byte)(((5 - step) * first + step * last) / 5);
            (steps[6], steps[7]) = (0, 255);
        }
    }

    private static void ReadColors(ReadOnlySpan<byte> block, Span<int> colors, bool alwaysFour)
    {
        int first = BinaryPrimitives.ReadUInt16LittleEndian(block), last = BinaryPrimitives.ReadUInt16LittleEndian(block[2..]);
        for (var end = 0; end < 2; end++)
        {
            var packed = end == 0 ? first : last;
            var (red, green, blue) = (packed >> 11, packed >> 5 & 63, packed & 31);
            (colors[end * 3], colors[end * 3 + 1], colors[end * 3 + 2]) = (red << 3 | red >> 2, green << 2 | green >> 4, blue << 3 | blue >> 2);
        }
        for (var channel = 0; channel < 3; channel++)
        {
            var (a, b) = (colors[channel], colors[3 + channel]);
            (colors[6 + channel], colors[9 + channel]) = alwaysFour || first > last ? ((2 * a + b) / 3, (a + 2 * b) / 3) : ((a + b) / 2, 0);
        }
    }

    /// <summary>Hap Q keeps the brightness in the exact alpha channel and scales the two color differences up where they are small.</summary>
    private static void FromYCoCg(int orange, int green, int scale, int brightness, Span<byte> target)
    {
        var factor = scale / 8 + 1d;
        var (co, cg) = ((orange - 128) / factor, (green - 128) / factor);
        static byte Channel(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
        (target[0], target[1], target[2], target[3]) = (Channel(brightness + co - cg), Channel(brightness + cg), Channel(brightness - co - cg), 255);
    }
}

/// <summary>The raw Snappy format without a frame around it.</summary>
internal static class SnappyBlock
{
    /// <summary>Unpacks a block and returns the number of bytes it wrote.</summary>
    public static int Unpack(ReadOnlySpan<byte> source, Span<byte> target)
    {
        var (read, length) = (0, 0);
        for (var shift = 0; ; shift += 7)
        {
            if (read >= source.Length || shift > 28) throw HapCodec.Damaged();
            var part = source[read++];
            length |= (part & 0x7F) << shift;
            if (part < 0x80) break;
        }
        if (length < 0 || length > target.Length) throw HapCodec.Damaged();
        target = target[..length];
        ref var input = ref MemoryMarshal.GetReference(source);
        ref var output = ref MemoryMarshal.GetReference(target);
        var written = 0;
        while (read < source.Length)
        {
            var tag = source[read++];
            int count, distance;
            switch (tag & 3)
            {
                case 0:
                    count = tag >> 2;
                    if (count >= 60)
                    {
                        var bytes = count - 59;
                        if (bytes > source.Length - read) throw HapCodec.Damaged();
                        count = 0;
                        for (var index = 0; index < bytes; index++) count |= source[read + index] << 8 * index;
                        read += bytes;
                    }
                    count++;
                    if (count <= 0 || count > source.Length - read || count > length - written) throw HapCodec.Damaged();
                    // Most pieces are short. A whole vector is quicker than an exact copy, and the next piece overwrites what is too much.
                    if (count <= 16 && source.Length - read >= 16 && length - written >= 16)
                        Vector128.LoadUnsafe(ref input, (nuint)read).StoreUnsafe(ref output, (nuint)written);
                    else source.Slice(read, count).CopyTo(target[written..]);
                    (read, written) = (read + count, written + count);
                    continue;
                case 1:
                    if (read >= source.Length) throw HapCodec.Damaged();
                    (count, distance) = ((tag >> 2 & 7) + 4, tag >> 5 << 8 | source[read++]);
                    break;
                case 2:
                    if (source.Length - read < 2) throw HapCodec.Damaged();
                    (count, distance) = ((tag >> 2) + 1, BinaryPrimitives.ReadUInt16LittleEndian(source[read..]));
                    read += 2;
                    break;
                default:
                    if (source.Length - read < 4) throw HapCodec.Damaged();
                    (count, distance) = ((tag >> 2) + 1, BinaryPrimitives.ReadInt32LittleEndian(source[read..]));
                    read += 4;
                    break;
            }
            if (distance <= 0 || distance > written || count > length - written) throw HapCodec.Damaged();
            var spare = length - written - count;
            if (distance >= 16 && spare >= 15)
                for (var index = 0; index < count; index += 16) Vector128.LoadUnsafe(ref output, (nuint)(written - distance + index)).StoreUnsafe(ref output, (nuint)(written + index));
            else if (distance >= 8 && spare >= 7)
                for (var index = 0; index < count; index += 8)
                    Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, written + index), Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref output, written - distance + index)));
            // The copy reaches into its own output, which repeats a short pattern.
            else for (var index = 0; index < count; index++) target[written + index] = target[written - distance + index];
            written += count;
        }
        return written == length ? written : throw HapCodec.Damaged();
    }
}
