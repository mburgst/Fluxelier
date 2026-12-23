using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using VideoMixer.Network;
using Xunit;

namespace VideoMixer.Tests;

public sealed class LocalOscTests
{
    [Fact]
    public async Task LoopbackPublishesOscQueryAndReceivesTypedControls()
    {
        await using var host = new LocalOscHost(0);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
        var uri = $"http://127.0.0.1:{host.Port}/";
        using var info = JsonDocument.Parse(await http.GetStringAsync(uri+"?HOST_INFO", cancellation.Token));
        Assert.Equal(host.Port, info.RootElement.GetProperty("OSC_PORT").GetInt32());
        using var schema = JsonDocument.Parse(await http.GetStringAsync(uri+"fluxelier/clip/beats", cancellation.Token));
        Assert.Equal("i", schema.RootElement.GetProperty("TYPE").GetString());
        Assert.Equal(2, schema.RootElement.GetProperty("ACCESS").GetInt32());
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        await udp.SendAsync(Packet("/fluxelier/clip/beats", 'i', 8), new IPEndPoint(IPAddress.Loopback,host.Port), cancellation.Token);
        OscControl received;
        while (!host.TryRead(out received)) await Task.Delay(10,cancellation.Token);
        Assert.Equal(new OscControl("/fluxelier/clip/beats", 8), received);
    }

    [Fact]
    public void ParserRejectsUnknownRoutesAndInvalidValues()
    {
        Assert.True(LocalOscHost.TryParse(Packet("/fluxelier/master",'f',BitConverter.SingleToInt32Bits(.25f)), out var command));
        Assert.Equal(.25, command.Value);
        Assert.False(LocalOscHost.TryParse(Packet("/fluxelier/master",'f',BitConverter.SingleToInt32Bits(float.NaN)),out _));
        Assert.False(LocalOscHost.TryParse(Packet("/fluxelier/clip/beats",'i',6),out _));
        Assert.False(LocalOscHost.TryParse(Packet("/fluxelier/new-path",'i',1),out _));
    }

    private static byte[] Packet(string address, char type, int payload)
    {
        var start = (address.Length+4)&~3;
        var bytes = new byte[start+8];
        Encoding.ASCII.GetBytes(address,bytes);
        bytes[start] = (byte)',';
        bytes[start+1] = (byte)type;
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(start+4),payload);
        return bytes;
    }
}
