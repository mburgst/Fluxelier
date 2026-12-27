using System.Buffers.Binary;
using System.Net;

namespace Fluxelier.Core;

public enum LedProtocol { Ddp, ArtNet }
public enum LedCorner { TopLeft, TopRight, BottomLeft, BottomRight }
public enum LedColorOrder { Rgb, Grb, Brg, Rbg, Gbr, Bgr }

/// <summary>The part of Program that is shown, from the top left corner, in fractions of the picture.</summary>
public readonly record struct LedArea(double X, double Y, double Width, double Height)
{
    public static LedArea Full { get; } = new(0, 0, 1, 1);
    internal bool IsValid => X >= 0 && Y >= 0 && Width > 0 && Height > 0 && X + Width <= 1.0001 && Y + Height <= 1.0001;
}

/// <summary>A strip or matrix of lamps behind one network controller.</summary>
/// <param name="Universe">The first Art-Net universe. A controller needs one for every 170 lamps.</param>
/// <param name="Vertical">The cable runs along the columns first.</param>
/// <param name="Zigzag">Every second run goes back in the other direction.</param>
/// <param name="Gamma">Lamps are linear, screens are not. Without correction dark colors look washed out.</param>
public sealed record LedFixture(string Name, string Address, int Columns, int Rows, LedProtocol Protocol = LedProtocol.Ddp, int Universe = 0,
    LedCorner Start = LedCorner.TopLeft, bool Vertical = false, bool Zigzag = false, LedColorOrder Order = LedColorOrder.Rgb,
    double Brightness = 1, double Gamma = 2.2)
{
    public const int MaximumLamps = 4096, MaximumUniverse = 32767;
    public Guid Id { get; init; } = Guid.NewGuid();
    public LedArea Area { get; init; } = LedArea.Full;
    public int Lamps => Columns * Rows;
    public int Universes => (Lamps + ArtNetPacket.LampsPerUniverse - 1) / ArtNetPacket.LampsPerUniverse;

    /// <summary>A readable reason why nothing can be sent, or null.</summary>
    public string? Problem =>
        !IPAddress.TryParse(Address, out var address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ? "Enter the IP address of the controller, such as 192.168.2.40."
        : Columns < 1 || Rows < 1 || (long)Columns * Rows > MaximumLamps ? $"A controller can have 1 to {MaximumLamps} lamps here."
        : Protocol == LedProtocol.ArtNet && (Universe < 0 || Universe + Universes - 1 > MaximumUniverse) ? $"Universes go from 0 to {MaximumUniverse}."
        : !Area.IsValid || Brightness is not (>= 0 and <= 1) || Gamma is not (>= 1 and <= 3) || !Enum.IsDefined(Protocol) || !Enum.IsDefined(Start) || !Enum.IsDefined(Order)
            ? "Check the values." : null;
}

/// <summary>The lamps of this computer. They belong to the place and not to a set.</summary>
public sealed class LedSettings
{
    public const int MaximumFixtures = 8;
    public bool Enabled { get; set; }
    public List<LedFixture> Fixtures { get; set; } = [];

    internal LedSettings Checked()
    {
        Fixtures = (Fixtures ?? []).Where(fixture => fixture is { Name: not null, Address: not null, Columns: > 0, Rows: > 0 } &&
            (long)fixture.Columns * fixture.Rows <= LedFixture.MaximumLamps && fixture.Area.IsValid && fixture.Gamma is >= 1 and <= 3 && fixture.Brightness is >= 0 and <= 1)
            .DistinctBy(fixture => fixture.Id).Take(MaximumFixtures).ToList();
        return this;
    }
}

/// <summary>Turns a small picture into the colors of the lamps, in the order of the cable.</summary>
public sealed class LedSampler
{
    private readonly LedFixture _fixture;
    private readonly byte[] _curve = new byte[256];
    private readonly (int Left, int Top, int Right, int Bottom)[] _cells;
    private readonly int _width, _height;

    public byte[] Colors { get; }

    public LedSampler(LedFixture fixture, int width, int height)
    {
        (_fixture, _width, _height) = (fixture, width, height);
        for (var value = 0; value < 256; value++) _curve[value] = (byte)Math.Round(255 * fixture.Brightness * Math.Pow(value / 255d, fixture.Gamma));
        _cells = new (int, int, int, int)[fixture.Lamps];
        Colors = new byte[fixture.Lamps * 3];
        var area = fixture.Area;
        for (var index = 0; index < fixture.Lamps; index++)
        {
            var (column, row) = Place(fixture, index);
            var left = (int)Math.Floor((area.X + area.Width * column / fixture.Columns) * width);
            var right = (int)Math.Ceiling((area.X + area.Width * (column + 1) / fixture.Columns) * width);
            var top = (int)Math.Floor((area.Y + area.Height * row / fixture.Rows) * height);
            var bottom = (int)Math.Ceiling((area.Y + area.Height * (row + 1) / fixture.Rows) * height);
            left = Math.Clamp(left, 0, width - 1);
            top = Math.Clamp(top, 0, height - 1);
            _cells[index] = (left, top, Math.Clamp(right, left + 1, width), Math.Clamp(bottom, top + 1, height));
        }
    }

    /// <summary>Column and row of a lamp, counted from the top left corner.</summary>
    public static (int Column, int Row) Place(LedFixture fixture, int index)
    {
        var length = fixture.Vertical ? fixture.Rows : fixture.Columns;
        var (run, step) = (index / length, index % length);
        if (fixture.Zigzag && run % 2 == 1) step = length - 1 - step;
        var (column, row) = fixture.Vertical ? (run, step) : (step, run);
        if (fixture.Start is LedCorner.TopRight or LedCorner.BottomRight) column = fixture.Columns - 1 - column;
        if (fixture.Start is LedCorner.BottomLeft or LedCorner.BottomRight) row = fixture.Rows - 1 - row;
        return (column, row);
    }

    /// <summary>Averages the picture below each lamp.</summary>
    /// <param name="rgba">Rows from the bottom to the top, as graphics cards return them.</param>
    public void Read(ReadOnlySpan<byte> rgba)
    {
        for (var index = 0; index < _cells.Length; index++)
        {
            var (left, top, right, bottom) = _cells[index];
            int red = 0, green = 0, blue = 0;
            for (var y = top; y < bottom; y++)
            {
                var row = rgba.Slice(((_height - 1 - y) * _width + left) * 4, (right - left) * 4);
                for (var x = 0; x < row.Length; x += 4) { red += row[x]; green += row[x + 1]; blue += row[x + 2]; }
            }
            var count = (right - left) * (bottom - top);
            var (r, g, b) = (_curve[red / count], _curve[green / count], _curve[blue / count]);
            var (first, second, third) = _fixture.Order switch
            {
                LedColorOrder.Grb => (g, r, b), LedColorOrder.Brg => (b, r, g), LedColorOrder.Rbg => (r, b, g),
                LedColorOrder.Gbr => (g, b, r), LedColorOrder.Bgr => (b, g, r), _ => (r, g, b)
            };
            (Colors[index * 3], Colors[index * 3 + 1], Colors[index * 3 + 2]) = (first, second, third);
        }
    }
}

/// <summary>Distributed Display Protocol, as WLED and many pixel controllers understand it.</summary>
public static class DdpPacket
{
    public const int Port = 4048, HeaderBytes = 10, MaximumData = 1440;
    private const byte Version1 = 0x40, Push = 0x01, Rgb8 = 0x0B, DefaultDevice = 1;

    /// <summary>Splits a frame into packets. The last one tells the controller to show the frame.</summary>
    public static void Send(ReadOnlySpan<byte> colors, byte sequence, Span<byte> buffer, Action<int> send)
    {
        for (var offset = 0; offset < colors.Length; offset += MaximumData)
        {
            var data = colors[offset..Math.Min(offset + MaximumData, colors.Length)];
            buffer[0] = (byte)(Version1 | (offset + data.Length == colors.Length ? Push : 0));
            buffer[1] = (byte)(1 + sequence % 15);
            buffer[2] = Rgb8;
            buffer[3] = DefaultDevice;
            BinaryPrimitives.WriteUInt32BigEndian(buffer[4..], (uint)offset);
            BinaryPrimitives.WriteUInt16BigEndian(buffer[8..], (ushort)data.Length);
            data.CopyTo(buffer[HeaderBytes..]);
            send(HeaderBytes + data.Length);
        }
    }
}

/// <summary>Art-Net 4 lighting data: one packet for every universe of 170 lamps.</summary>
public static class ArtNetPacket
{
    public const int Port = 6454, HeaderBytes = 18, LampsPerUniverse = 170, MaximumData = 512;
    private const int ProtocolVersion = 14, OutputDmx = 0x5000;

    public static void Send(ReadOnlySpan<byte> colors, int universe, byte sequence, Span<byte> buffer, Action<int> send)
    {
        for (var offset = 0; offset < colors.Length; offset += LampsPerUniverse * 3, universe++)
        {
            var data = colors[offset..Math.Min(offset + LampsPerUniverse * 3, colors.Length)];
            // The number of channels has to be even.
            var length = data.Length + data.Length % 2;
            "Art-Net\0"u8.CopyTo(buffer);
            BinaryPrimitives.WriteUInt16LittleEndian(buffer[8..], OutputDmx);
            BinaryPrimitives.WriteUInt16BigEndian(buffer[10..], ProtocolVersion);
            buffer[12] = (byte)(1 + sequence % 255);
            buffer[13] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(buffer[14..], (ushort)universe);
            BinaryPrimitives.WriteUInt16BigEndian(buffer[16..], (ushort)length);
            buffer[HeaderBytes + data.Length] = 0;
            data.CopyTo(buffer[HeaderBytes..]);
            send(HeaderBytes + length);
        }
    }
}
