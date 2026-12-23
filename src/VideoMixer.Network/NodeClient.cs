using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;

namespace VideoMixer.Network;

public sealed partial class NodeClient : IDisposable
{
    private readonly TcpClient _client;
    private readonly SslStream _tls;
    private readonly SemaphoreSlim _serial = new(1,1);
    private long _sequence;
    private bool _disposed;
    internal TimeProvider Clock { get; }
    public NodeState State { get; private set; }
    public bool Connected => !_disposed;
    private NodeClient(TcpClient client,SslStream tls,NodeState state,TimeProvider clock) { _client = client; _tls = tls; State = state; Clock=clock; _lastStateAt=ClockNowMs; }
    public static async Task<NodeClient> ConnectAsync(NodeInvitation invitation,CancellationToken cancellation = default,TimeProvider? clock=null)
    {
        invitation = NodeInvitation.Parse(invitation.ToString());
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation); deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var client = new TcpClient { NoDelay = true }; SslStream? tls = null;
        try
        {
            await client.ConnectAsync(invitation.Host,invitation.Port,deadline.Token);
            tls = new(client.GetStream(),false,(_,certificate,_,_) => certificate is not null &&
                NodeInvitation.Matches(Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData())),invitation.Fingerprint));
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = invitation.Host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 },deadline.Token);
            await NodeWire.Write(tls,new NodeHello(NodeWire.Version,invitation.Key),deadline.Token);
            var reply = await NodeWire.Read<NodeReply>(tls,deadline.Token);
            if (!reply.Accepted || reply.State is null || reply.Sequence != 0) throw new IOException(reply.Error ?? "Node did not supply its state.");
            return new(client,tls,reply.State,clock??TimeProvider.System) { _monitorInvitation=invitation };
        }
        catch { tls?.Dispose(); client.Dispose(); throw; }
    }
    public async Task<NodeReply> SendAsync(NodeAction action,Guid? layer = null,Guid? clip = null,int slot = 0,double value = 0,
        CancellationToken cancellation = default,Guid? expectedLayout = null)
    {
        var layout = expectedLayout ?? State.Layout; // The view the caller acted on; queued status replies must not retarget it.
        return await Exchange(new(0,action,layout,layer,clip,slot,value),TimeSpan.FromSeconds(4),cancellation);
    }
    private async Task<NodeReply> Exchange(NodeCommand command,TimeSpan timeout,CancellationToken cancellation,Action<double,double>? timing=null)
    {
        await _serial.WaitAsync(cancellation);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed,this);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation); deadline.CancelAfter(timeout);
            var sequence = ++_sequence;
            var sent=NodeTiming.Now(Clock); // Inside the serial gate: queued client work is not network latency.
            await NodeWire.Write(_tls,command with { Sequence=sequence },deadline.Token);
            var reply = await NodeWire.Read<NodeReply>(_tls,deadline.Token);
            var received=NodeTiming.Now(Clock);
            if (reply.Sequence != sequence || reply.State is null && command.Action!=NodeAction.DeployChunk) throw new IOException(reply.Error ?? "Invalid node reply.");
            // Chunk acknowledgements confirm a transfer, not fresh renderer/clock diagnostics.
            if(reply.State is not null) { State=reply.State; _lastStateAt=received; }
            LastRequestMs=Math.Max(0,received-sent); timing?.Invoke(sent,received); return reply;
        }
        catch { Dispose(); throw; } // Never replay a command after an uncertain acknowledgement.
        finally { _serial.Release(); }
    }
    public void Dispose() { if (_disposed) return; _disposed = true; ClockEstimate=null; _monitorInvitation=null; _monitorStop.Cancel(); _monitor?.Dispose(); _monitorStop.Dispose(); _client.Dispose(); _tls.Dispose(); }
}
