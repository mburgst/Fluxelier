using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class LedOutputTests
{
    private static LedFixture Strip(int columns, int rows = 1) => new("Bar", "192.168.2.40", columns, rows, Gamma: 1);

    [Theory]
    [InlineData(LedCorner.TopLeft, false, false, "00 10 20 01 11 21")]
    [InlineData(LedCorner.TopLeft, false, true, "00 10 20 21 11 01")]
    [InlineData(LedCorner.TopRight, false, true, "20 10 00 01 11 21")]
    [InlineData(LedCorner.BottomLeft, true, false, "01 00 11 10 21 20")]
    [InlineData(LedCorner.BottomRight, true, true, "21 20 10 11 01 00")]
    public void LampsFollowTheCable(LedCorner start, bool vertical, bool zigzag, string places)
    {
        var fixture = Strip(3, 2) with { Start = start, Vertical = vertical, Zigzag = zigzag };
        Assert.Equal(places, string.Join(' ', Enumerable.Range(0, 6).Select(index => LedSampler.Place(fixture, index)).Select(place => $"{place.Column}{place.Row}")));
    }

    [Fact]
    public void EachLampShowsTheAverageBelowItInItsColorOrder()
    {
        // 4 × 2 pixels: the left half red, the right half blue at half brightness, the lower row black.
        var picture = new byte[4 * 2 * 4];
        for (var x = 0; x < 4; x++)
        {
            var top = (1 * 4 + x) * 4; // Rows start at the bottom.
            if (x < 2) picture[top] = 200; else picture[top + 2] = 100;
        }
        var sampler = new LedSampler(Strip(2), 4, 2);
        sampler.Read(picture);
        Assert.Equal(new byte[] { 100, 0, 0, 0, 0, 50 }, sampler.Colors);

        sampler = new(Strip(2) with { Order = LedColorOrder.Gbr, Area = new(0, 0, 1, .5), Brightness = .5 }, 4, 2);
        sampler.Read(picture);
        Assert.Equal(new byte[] { 0, 0, 100, 0, 50, 0 }, sampler.Colors);

        // More lamps than pixels: neighbors share a pixel, and nothing is read outside the picture.
        sampler = new(Strip(16, 9) with { Area = new(.5, 0, .5, 1), Gamma = 2.2 }, 4, 2);
        sampler.Read(picture);
        Assert.Equal((byte)Math.Round(255 * Math.Pow(100 / 255d, 2.2)), sampler.Colors[2]);
        Assert.Equal(0, sampler.Colors[^1]);
    }

    [Fact]
    public void DdpSplitsAFrameAndShowsItWithTheLastPacket()
    {
        var colors = Enumerable.Range(0, 1000 * 3).Select(value => (byte)value).ToArray();
        var buffer = new byte[DdpPacket.HeaderBytes + DdpPacket.MaximumData];
        var packets = new List<byte[]>();
        DdpPacket.Send(colors, 14, buffer, length => packets.Add(buffer[..length]));
        Assert.Equal([1450, 1450, 130], packets.Select(packet => packet.Length));
        Assert.Equal([0x40, 0x40, 0x41], packets.Select(packet => (int)packet[0]));
        Assert.Equal(new byte[] { 0x41, 15, 0x0B, 1, 0, 0, 0x0B, 0x40, 0, 120 }, packets[2][..10]);
        Assert.Equal(colors, packets.SelectMany(packet => packet[10..]));
    }

    [Fact]
    public void ArtNetFillsUniversesOf170Lamps()
    {
        var colors = Enumerable.Range(0, 171 * 3).Select(value => (byte)(value + 1)).ToArray();
        var buffer = new byte[ArtNetPacket.HeaderBytes + ArtNetPacket.MaximumData];
        var packets = new List<byte[]>();
        ArtNetPacket.Send(colors, 0x1FF, 254, buffer, length => packets.Add(buffer[..length]));
        Assert.Equal([528, 22], packets.Select(packet => packet.Length));
        Assert.Equal("Art-Net\0"u8.ToArray().Concat(new byte[] { 0, 0x50, 0, 14, 255, 0, 0xFF, 1, 1, 0xFE }), packets[0][..18]);
        Assert.Equal(new byte[] { 0, 2, 0, 4 }, packets[1][14..18]);
        Assert.Equal(colors, packets[0][18..].Concat(packets[1][18..21]));
        Assert.Equal(0, packets[1][21]);
    }

    [Fact]
    public void ProblemsAreNamedBeforeAnythingIsSent()
    {
        Assert.Null(Strip(60).Problem);
        Assert.Contains("IP address", (Strip(60) with { Address = "wled.local" }).Problem);
        Assert.Contains("IP address", (Strip(60) with { Address = "::1" }).Problem);
        Assert.Contains("lamps", Strip(65, 64).Problem);
        Assert.Contains("Universes", (Strip(171) with { Protocol = LedProtocol.ArtNet, Universe = LedFixture.MaximumUniverse }).Problem);
        Assert.NotNull((Strip(1) with { Area = new(.5, 0, .6, 1) }).Problem);
        Assert.Equal(2, Strip(171).Universes);
    }
}
