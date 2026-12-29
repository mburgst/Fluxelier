using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Fluxelier.Media;

/// <summary>Two reusable buffers of pixels, or of a texture as the graphics card takes it, with an optional RGB24 cache for file video.</summary>
public sealed class VideoFrame(int width, int height)
{
    private const int Alpha128 = 0x8888;
    private const int Alpha256 = unchecked((int)0x88888888);
    private const int PackingLeaseVersions = 12;
    private static readonly Vector128<byte> RgbShuffle = Vector128.Create((byte)0, 1, 2, 4, 5, 6, 8, 9, 10, 12, 13, 14,
        128, 128, 128, 128);
    private static readonly Vector256<int> JoinRgbHalves = Vector256.Create(0, 1, 2, 4, 5, 6, 3, 7);
    private long _packedVersion = -1;
    private long _packedRequestVersion = -1;
    private bool _packedOpaque;
    private byte[]? _rgb24;
    private byte[]? _spareRgb24;
    private long _version;
    private long _evenFilePublication, _oddFilePublication;

    public object SyncRoot { get; } = new();
    public int Width { get; private set; } = width;
    public int Height { get; private set; } = height;
    /// <summary>What <see cref="Pixels"/> holds. Every publication can change it together with the size.</summary>
    public FrameFormat Format { get; private set; }
    /// <summary>Textures keep the size of their file. The renderer fits them into this canvas, as FFmpeg does with ordinary pixels.</summary>
    public (int Width, int Height) Canvas { get; } = (width, height);
    // Frozen cue previews carry the original pixel dimensions in a reduced texture.
    public (int Width, int Height)? OriginalSize { get; init; }
    public byte[] Pixels { get; private set; } = new byte[width * height * 4];
    internal void InitializeNativeSize(int nativeWidth, int nativeHeight)
    {
        lock (SyncRoot)
        {
            if (Version != 0) throw new InvalidOperationException("The frame has already been published.");
            Pixels = new byte[checked(nativeWidth * nativeHeight * 4)];
            Width = nativeWidth;
            Height = nativeHeight;
        }
    }
    // Renderers can check whether an already uploaded texture is current without taking the pixel lock.
    // Reading the pixels and their matching metadata still requires SyncRoot.
    public long Version => Volatile.Read(ref _version);
    public FileFrameDecodeSamples? DecodeSamples { get; internal init; }
    // Subscribers signal work only. This notification runs after releasing the published pixels.
    internal event Action? FileFramePublished;

    /// <summary>Returns the monotonic publication time for the matching current file version, or zero.</summary>
    public long FilePublicationTimestamp(long version)
    {
        // The producer first writes the alternate slot, then publishes the version.
        // If another version arrived during this read, let the caller use its ordinary locked path.
        var timestamp = (version & 1) == 0 ? Volatile.Read(ref _evenFilePublication) : Volatile.Read(ref _oddFilePublication);
        return Version == version ? timestamp : 0;
    }

    /// <summary>Call under SyncRoot. The packed buffer contains exactly Width × Height × 3 bytes for this version.</summary>
    public bool TryGetOpaqueRgb24(out byte[] pixels)
    {
        pixels = Array.Empty<byte>();
        if (Version == 0 || Format != FrameFormat.Rgba || !CanPack(Pixels)) return false;
        Volatile.Write(ref _packedRequestVersion, Version);
        if (_packedVersion != Version)
        {
            _packedVersion = Version;
            var reuse = _rgb24 is not null;
            if (!reuse && !HasOpaqueAlpha(Pixels))
            {
                _packedOpaque = false;
                return false;
            }
            _rgb24 ??= new byte[Width * Height * 3];
            _packedOpaque = PackRgb24(Pixels, _rgb24, verifyAlpha: reuse);
        }
        if (!_packedOpaque) return false;
        pixels = _rgb24!;
        return true;
    }

    /// <summary>Call under SyncRoot. Copies the frame as ordinary pixels, whatever its format is.</summary>
    public void CopyRgba(Span<byte> rgba) => HapCodec.ToRgba(Format, Pixels, Width, Height, rgba);

    /// <summary>A copy for still previews, not larger than given. Null before the first publication.</summary>
    public VideoFrame? Freeze(int maximumWidth, int maximumHeight)
    {
        lock (SyncRoot)
        {
            if (Version == 0) return null;
            var picture = Pixels;
            var (canvas, acrossScale, downScale) = ((Width, Height), 1d, 1d);
            if (Format != FrameFormat.Rgba)
            {
                picture = new byte[Width * Height * 4];
                CopyRgba(picture);
                // The copy holds the whole canvas, like every other frame of ordinary pixels.
                var aspect = (double)Width / Height * Canvas.Height / Canvas.Width;
                (canvas, acrossScale, downScale) = (Canvas, Math.Max(1, 1 / aspect), Math.Max(1, aspect));
            }
            var scale = Math.Min(1, Math.Min((double)maximumWidth / canvas.Width, (double)maximumHeight / canvas.Height));
            var (width, height) = (Math.Max(1, (int)(canvas.Width * scale)), Math.Max(1, (int)(canvas.Height * scale)));
            var copy = new VideoFrame(width, height) { OriginalSize = OriginalSize ?? canvas };
            for (var y = 0; y < height; y++)
            {
                var row = (int)Math.Floor((((y + .5) / height - .5) * downScale + .5) * Height);
                if (row < 0 || row >= Height) continue;
                for (var x = 0; x < width; x++)
                {
                    var column = (int)Math.Floor((((x + .5) / width - .5) * acrossScale + .5) * Width);
                    if (column >= 0 && column < Width) picture.AsSpan((row * Width + column) * 4, 4).CopyTo(copy.Pixels.AsSpan((y * width + x) * 4, 4));
                }
            }
            copy.Publish(copy.Pixels);
            return copy;
        }
    }

    /// <summary>The serial file decoder owns completeFrame and the spare until publication.</summary>
    internal byte[] PublishFileFrame(byte[] completeFrame, CancellationToken cancellation = default) =>
        PublishFileFrame(completeFrame, Width, Height, FrameFormat.Rgba, cancellation);

    internal byte[] PublishFileFrame(byte[] completeFrame, int frameWidth, int frameHeight, FrameFormat format, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var requested = Volatile.Read(ref _packedRequestVersion);
        var prepare = requested >= 0 && Version - requested < PackingLeaseVersions && format == FrameFormat.Rgba &&
            frameWidth == Width && frameHeight == Height && CanPack(completeFrame);
        var spare = prepare ? _spareRgb24 : null;
        var opaque = false;
        if (prepare)
        {
            // The spare is exclusively owned by the producer. Consumers can keep uploading
            // the previously published pixels while the next frame is checked and packed.
            if (spare is not null)
                opaque = PackRgb24(completeFrame, spare, verifyAlpha: true);
            else if (HasOpaqueAlpha(completeFrame))
            {
                spare = new byte[Width * Height * 3];
                opaque = PackRgb24(completeFrame, spare, verifyAlpha: false);
            }
        }

        byte[] reusable;
        lock (SyncRoot)
        {
            cancellation.ThrowIfCancellationRequested();
            reusable = Pixels;
            Pixels = completeFrame;
            (Width, Height, Format) = (frameWidth, frameHeight, format);
            var version = _version + 1;
            if (opaque)
            {
                _spareRgb24 = _rgb24;
                _rgb24 = spare;
            }
            else if (!prepare)
            {
                _rgb24 = null;
                _spareRgb24 = null;
            }
            _packedVersion = prepare ? version : -1;
            _packedOpaque = opaque;
            PublishVersion(version, Stopwatch.GetTimestamp());
        }
        FileFramePublished?.Invoke();
        return reusable;
    }

    private bool CanPack(byte[] rgba) => Ssse3.IsSupported && Width is >= 4 and <= 1920 && Height is >= 1 and <= 1080 &&
        Width % 4 == 0 && rgba.Length == Width * Height * 4;

    private static bool HasOpaqueAlpha(byte[] rgba)
    {
        ref var source = ref MemoryMarshal.GetArrayDataReference(rgba);
        var offset = 0;
        if (Avx2.IsSupported)
        {
            for (; offset <= rgba.Length - 32; offset += 32)
                if (!Opaque(Vector256.LoadUnsafe(ref source, (nuint)offset))) return false;
        }
        for (; offset < rgba.Length; offset += 16)
            if (!Opaque(Vector128.LoadUnsafe(ref source, (nuint)offset))) return false;
        return true;
    }

    private static bool PackRgb24(byte[] rgba, byte[] rgb, bool verifyAlpha)
    {
        ref var source = ref MemoryMarshal.GetArrayDataReference(rgba);
        ref var destination = ref MemoryMarshal.GetArrayDataReference(rgb);
        int input = 0, output = 0;
        if (Avx2.IsSupported)
        {
            var shuffle = Vector256.Create(RgbShuffle, RgbShuffle);
            for (; input <= rgba.Length - 32; input += 32, output += 24)
            {
                var group = Vector256.LoadUnsafe(ref source, (nuint)input);
                if (verifyAlpha && !Opaque(group)) return false;
                var halves = Avx2.Shuffle(group, shuffle).AsInt32();
                // Each shuffled lane holds 12 RGB bytes. Move the upper lane next to the lower one.
                var packed = Avx2.PermuteVar8x32(halves, JoinRgbHalves).AsByte();
                packed.GetLower().StoreUnsafe(ref destination, (nuint)output);
                packed.GetUpper().GetLower().StoreUnsafe(ref destination, (nuint)(output + 16));
            }
        }
        for (; input < rgba.Length; input += 16, output += 12)
        {
            var group = Vector128.LoadUnsafe(ref source, (nuint)input);
            if (verifyAlpha && !Opaque(group)) return false;
            var packed = Ssse3.Shuffle(group, RgbShuffle);
            packed.GetLower().StoreUnsafe(ref destination, (nuint)output);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref destination, output + 8), packed.AsUInt32().GetElement(2));
        }
        return true;
    }

    private static bool Opaque(Vector128<byte> group) =>
        (Sse2.MoveMask(Sse2.CompareEqual(group, Vector128<byte>.AllBitsSet)) & Alpha128) == Alpha128;

    private static bool Opaque(Vector256<byte> group) =>
        (Avx2.MoveMask(Avx2.CompareEqual(group, Vector256<byte>.AllBitsSet)) & Alpha256) == Alpha256;

    private void PublishVersion(long version, long fileTimestamp)
    {
        if ((version & 1) == 0) Volatile.Write(ref _evenFilePublication, fileTimestamp);
        else Volatile.Write(ref _oddFilePublication, fileTimestamp);
        Volatile.Write(ref _version, version);
    }

    public byte[] Publish(byte[] completeFrame) => Publish(completeFrame, Width, Height);

    // A native still has no next frame. Its decoded buffer and dimensions can be published together.
    internal byte[] Publish(byte[] completeFrame, int frameWidth, int frameHeight)
    {
        lock (SyncRoot)
        {
            var reusable = Pixels;
            Pixels = completeFrame;
            (Width, Height, Format) = (frameWidth, frameHeight, FrameFormat.Rgba);
            PublishVersion(_version + 1, 0);
            return reusable;
        }
    }
}
