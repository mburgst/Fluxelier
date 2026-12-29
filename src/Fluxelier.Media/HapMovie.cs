using System.Buffers.Binary;
using Microsoft.Win32.SafeHandles;

namespace Fluxelier.Media;

/// <summary>
/// The Hap pictures of a QuickTime movie. Every one stands on its own, so a clip starts, jumps and runs backwards without a decoder
/// that would have to start first. Movies that are laid out in an unusual way return null and go through FFmpeg like every other video.
/// </summary>
internal sealed class HapMovie : IDisposable
{
    private const int MaximumIndexBytes = 64 * 1024 * 1024, MaximumFrames = 2_000_000;
    private readonly SafeFileHandle _file;
    private readonly long[] _offsets;
    private readonly int[] _sizes;
    private byte[] _packed = [];

    internal FrameFormat Format { get; }
    internal int Width { get; }
    internal int Height { get; }
    internal double FrameRate { get; }
    internal int Frames => _sizes.Length;
    internal double Seconds => Frames / FrameRate;
    internal int TextureBytes => HapCodec.TextureBytes(Format, Width, Height);

    private HapMovie(SafeFileHandle file, Track track)
    {
        (_file, _offsets, _sizes) = (file, track.Offsets, track.Sizes);
        (Format, Width, Height, FrameRate) = (track.Format, track.Width, track.Height, track.FrameRate);
    }

    /// <summary>Null for every file that this class does not read.</summary>
    internal static HapMovie? Open(string path)
    {
        if (!Path.GetExtension(path).Equals(".mov", StringComparison.OrdinalIgnoreCase)) return null;
        // The file may be moved or replaced while a clip plays it.
        var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        HapMovie? movie = null;
        try
        {
            var length = RandomAccess.GetLength(file);
            return movie = ReadIndex(file, length) is { } index && FindTrack(index, length) is { } track ? new(file, track) : null;
        }
        catch (EndOfStreamException) { return null; }
        finally { if (movie is null) file.Dispose(); }
    }

    /// <summary>The first frame that begins at this time or later.</summary>
    internal int FrameAt(double seconds) => (int)Math.Clamp(Math.Ceiling(seconds * FrameRate - .001), 0, Frames);

    /// <summary>Only one thread at a time may read.</summary>
    internal void Read(int frame, Span<byte> texture)
    {
        var size = _sizes[frame];
        if (_packed.Length < size) _packed = GC.AllocateUninitializedArray<byte>(size + size / 4);
        var packed = _packed.AsSpan(0, size);
        ReadExactly(_file, packed, _offsets[frame]);
        HapCodec.Decode(packed, Format, texture);
    }

    public void Dispose() => _file.Dispose();

    private static void ReadExactly(SafeFileHandle file, Span<byte> target, long offset)
    {
        while (target.Length > 0)
        {
            var read = RandomAccess.Read(file, target, offset);
            if (read == 0) throw new EndOfStreamException("This video ends too early.");
            target = target[read..];
            offset += read;
        }
    }

    /// <summary>Skips from one part of the file to the next and returns the one that describes its tracks.</summary>
    private static byte[]? ReadIndex(SafeFileHandle file, long length)
    {
        Span<byte> header = stackalloc byte[16];
        for (long offset = 0; length - offset >= 8;)
        {
            var available = (int)Math.Min(16, length - offset);
            ReadExactly(file, header[..available], offset);
            var (size, start) = ((long)BinaryPrimitives.ReadUInt32BigEndian(header), 8);
            if (size == 1 && available == 16) (size, start) = (BinaryPrimitives.ReadInt64BigEndian(header[8..]), 16);
            else if (size == 0) size = length - offset;
            if (size < start || size > length - offset) return null;
            if (header[4..8].SequenceEqual("moov"u8))
            {
                if (size - start > MaximumIndexBytes) return null;
                var index = new byte[size - start];
                ReadExactly(file, index, offset + start);
                return index;
            }
            offset += size;
        }
        return null;
    }

    private readonly record struct Track(FrameFormat Format, int Width, int Height, double FrameRate, long[] Offsets, int[] Sizes);

    /// <summary>The content of the named box within another one. Empty when there is none.</summary>
    private static ReadOnlySpan<byte> Box(ReadOnlySpan<byte> parent, ReadOnlySpan<byte> name, int number = 0)
    {
        while (parent.Length >= 8)
        {
            var size = BinaryPrimitives.ReadUInt32BigEndian(parent);
            if (size < 8 || size > parent.Length) break;
            if (parent[4..8].SequenceEqual(name) && number-- == 0) return parent[8..(int)size];
            parent = parent[(int)size..];
        }
        return default;
    }

    private static uint Number(ReadOnlySpan<byte> box, int offset) => box.Length - offset >= 4 ? BinaryPrimitives.ReadUInt32BigEndian(box[offset..]) : 0;

    /// <summary>The number of entries after the version, or zero when the table does not hold them all.</summary>
    private static int Entries(ReadOnlySpan<byte> table, int bytes, int start = 8)
    {
        var count = Number(table, start - 4);
        return count <= MaximumFrames && start + (long)count * bytes <= table.Length ? (int)count : 0;
    }

    private static Track? FindTrack(ReadOnlySpan<byte> index, long length)
    {
        for (var number = 0; Box(index, "trak"u8, number) is { Length: > 0 } track; number++)
        {
            var media = Box(track, "mdia"u8);
            if (Box(media, "hdlr"u8) is not { Length: >= 12 } handler || !handler[8..12].SequenceEqual("vide"u8)) continue;
            // Like in FFmpeg, the first picture track counts.
            return HasIdentityTransform(Box(track, "tkhd"u8)) && StartsAtOnce(Box(Box(track, "edts"u8), "elst"u8)) ? ReadTrack(media, length) : null;
        }
        return null;
    }

    private static bool HasIdentityTransform(ReadOnlySpan<byte> header)
    {
        // The texture path uses the stored orientation. A half turn or a mirror also has zero off-diagonal entries.
        if (header.IsEmpty || header[0] > 1) return false;
        var matrix = header[0] == 1 ? 52 : 40;
        ReadOnlySpan<byte> identity = [
            0, 1, 0, 0,   0, 0, 0, 0,   0, 0, 0, 0,
            0, 0, 0, 0,   0, 1, 0, 0,   0, 0, 0, 0,
            0, 0, 0, 0,   0, 0, 0, 0,   0x40, 0, 0, 0
        ];
        return header.Length >= matrix + identity.Length && header.Slice(matrix, identity.Length).SequenceEqual(identity);
    }

    private static bool StartsAtOnce(ReadOnlySpan<byte> edits)
    {
        if (edits.Length == 0) return true;
        var time = edits[0] == 1 ? 16 : 12;
        return Number(edits, 4) == 1 && edits.Length >= time + 8 && Number(edits, time) == 0 && (edits[0] == 0 || Number(edits, time + 4) == 0);
    }

    private static Track? ReadTrack(ReadOnlySpan<byte> media, long length)
    {
        var clock = Box(media, "mdhd"u8);
        var ticks = Number(clock, clock.Length > 0 && clock[0] == 1 ? 20 : 12);
        var samples = Box(Box(media, "minf"u8), "stbl"u8);
        var description = Box(samples, "stsd"u8);
        if (ticks == 0 || Number(description, 4) != 1 || description.Length < 8 + 36 || Box(samples, "ctts"u8).Length > 0) return null;
        var entry = description[8..];
        if (HapCodec.FormatOf(System.Text.Encoding.ASCII.GetString(entry[4..8])) is not { } format) return null;
        int width = BinaryPrimitives.ReadUInt16BigEndian(entry[32..]), height = BinaryPrimitives.ReadUInt16BigEndian(entry[34..]);
        if (width is 0 or > DecodeSettings.NativeEdgeLimit || height is 0 or > DecodeSettings.NativeEdgeLimit ||
            (long)width * height > DecodeSettings.NativePixelLimit || width % 4 != 0 || height % 4 != 0) return null;

        if (ReadSizes(Box(samples, "stsz"u8), HapCodec.TextureBytes(format, width, height)) is not { } sizes ||
            ReadRate(Box(samples, "stts"u8), ticks, sizes.Length) is not { } rate ||
            ReadOffsets(samples, sizes, length) is not { } offsets) return null;
        return new(format, width, height, rate, offsets, sizes);
    }

    private static int[]? ReadSizes(ReadOnlySpan<byte> table, int textureBytes)
    {
        var fixedSize = Number(table, 4);
        var count = fixedSize > 0 ? (int)Math.Min(Number(table, 8), MaximumFrames) : Entries(table, 4, 12);
        // Snappy adds at most a sixth to data that does not get smaller.
        var largest = textureBytes + textureBytes / 4 + 65536;
        if (count == 0) return null;
        var sizes = new int[count];
        for (var frame = 0; frame < count; frame++)
        {
            var size = fixedSize > 0 ? fixedSize : Number(table, 12 + frame * 4);
            if (size < 4 || size > largest) return null;
            sizes[frame] = (int)size;
        }
        return sizes;
    }

    /// <summary>All frames must last equally long. Only the last one may differ.</summary>
    private static double? ReadRate(ReadOnlySpan<byte> table, uint ticks, int frames)
    {
        var entries = Entries(table, 8);
        long counted = 0, time = 0;
        uint shortest = uint.MaxValue, longest = 0;
        for (var entry = 0; entry < entries; entry++)
        {
            var (count, duration) = (Number(table, 8 + entry * 8), Number(table, 12 + entry * 8));
            var regular = Math.Min(count, frames - 1 - counted);
            if (regular > 0)
            {
                (shortest, longest) = (Math.Min(shortest, duration), Math.Max(longest, duration));
                time += regular * duration;
            }
            counted += count;
            if (frames == 1) (shortest, longest, time) = (duration, duration, duration);
        }
        if (counted != frames || shortest == 0 || longest - shortest > longest / 50 + 1) return null;
        var rate = (double)Math.Max(1, frames - 1) * ticks / time;
        return rate is >= 1 and <= 240 ? rate : null;
    }

    private static long[]? ReadOffsets(ReadOnlySpan<byte> samples, int[] sizes, long length)
    {
        var wide = Box(samples, "co64"u8);
        var chunks = wide.Length > 0 ? wide : Box(samples, "stco"u8);
        var chunkCount = Entries(chunks, wide.Length > 0 ? 8 : 4);
        var groups = Box(samples, "stsc"u8);
        var groupCount = Entries(groups, 12);
        var offsets = new long[sizes.Length];
        var frame = 0;
        for (var group = 0; group < groupCount; group++)
        {
            var first = (int)Number(groups, 8 + group * 12) - 1;
            var perChunk = Number(groups, 12 + group * 12);
            var end = group + 1 < groupCount ? (int)Number(groups, 20 + group * 12) - 1 : chunkCount;
            if (first < 0 || end > chunkCount || end < first || perChunk == 0) return null;
            for (var chunk = first; chunk < end; chunk++)
            {
                var offset = wide.Length > 0 ? BinaryPrimitives.ReadInt64BigEndian(chunks[(8 + chunk * 8)..]) : Number(chunks, 8 + chunk * 4);
                for (var part = 0; part < perChunk && frame < sizes.Length; part++)
                {
                    if (offset < 8 || offset > length - sizes[frame]) return null;
                    offsets[frame] = offset;
                    offset += sizes[frame++];
                }
            }
        }
        return frame == sizes.Length ? offsets : null;
    }
}
