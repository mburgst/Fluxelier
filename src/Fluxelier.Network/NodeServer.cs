using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Fluxelier.Network;

/// <summary>Optional TLS control endpoint with a connection-owned, opt-in package deployment extension.</summary>
public sealed class NodeServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly X509Certificate2 _certificate;
    private readonly Func<NodeCommand,CancellationToken,Task<NodeReply>> _dispatch;
    private readonly Func<NodeDeploymentReceiver>? _deployment;
    private readonly Func<Task>? _controllerLeft;
    private readonly Func<NodeMonitorRequest,CancellationToken,Task<NodeMonitorReply>>? _monitorDispatch;
    private sealed class MonitorLease
    {
        public Guid Id { get; }=Guid.NewGuid();
        public Guid NodeId;
        public CancellationTokenSource Stop { get; }=new();
        public TcpClient? Socket;
    }
    private MonitorLease? _monitorLease;
    private readonly ConcurrentDictionary<TcpClient,Task> _clients = new();
    private readonly Task _accept;
    private readonly string _key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private int _controller;
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public bool ControllerConnected => Volatile.Read(ref _controller) != 0;
    public string? LastConnectionError { get; private set; }
    public NodeInvitation Invitation(string host) => new(host,Port,_key,Convert.ToHexString(SHA256.HashData(_certificate.RawData)));
    public NodeServer(IPAddress address,int port,Func<NodeCommand,CancellationToken,Task<NodeReply>> dispatch,Func<NodeDeploymentReceiver>? deployment=null,Func<Task>? controllerLeft=null,
        Func<NodeMonitorRequest,CancellationToken,Task<NodeMonitorReply>>? monitor=null)
    {
        _dispatch = dispatch; _deployment=deployment; _controllerLeft=controllerLeft; _monitorDispatch=monitor;
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=VideoMixer node",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddDays(2));
        // Schannel needs a key container. DefaultKeySet creates a temporary container owned by this certificate;
        // no certificate store or trust-root installation, and no PersistKeySet flag.
        var pfx = generated.Export(X509ContentType.Pfx);
        try { _certificate = X509CertificateLoader.LoadPkcs12(pfx,null,X509KeyStorageFlags.DefaultKeySet); }
        finally { CryptographicOperations.ZeroMemory(pfx); }
        _listener = new(address,port);
        try { _listener.Start(4); }
        catch { _certificate.Dispose(); _stop.Dispose(); throw; }
        _accept = Task.Run(Accept);
    }
    private async Task Accept()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                foreach (var (closed,task) in _clients.Where(p => p.Value.IsCompleted).ToArray())
                { await Observe(task); _clients.TryRemove(closed,out _); }
                if (_clients.Count >= 4) { client.Dispose(); continue; }
                // Keep the task until observed; each accepted client gets a bounded handshake deadline.
                _clients[client] = Serve(client);
            }
            catch (Exception) when (_stop.IsCancellationRequested) { return; }
            // A peer can reset its connection while it is still queued. Keep listening for the controller.
            catch (SocketException) { await Task.Delay(20,_stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); }
        }
    }
    private async Task Observe(Task task)
    {
        try { await task; }
        catch (Exception error) when (error is not OperationCanceledException) { LastConnectionError = error.Message; }
        catch (OperationCanceledException) { }
    }
    private async Task Serve(TcpClient client)
    {
        var ownsControl = false;
        try
        {
            client.NoDelay = true;
            using (client)
            using (var tls = new SslStream(client.GetStream(),false))
            {
                using var handshake = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token); handshake.CancelAfter(TimeSpan.FromSeconds(5));
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions {
                    ServerCertificate = _certificate, EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false },handshake.Token);
                var hello = await NodeWire.Read<NodeHello>(tls,handshake.Token,1024);
                if (hello.Version != NodeWire.Version || !NodeInvitation.Matches(hello.Key,_key))
                { await NodeWire.Write(tls,new NodeReply(0,false,"The node does not know this invitation. Copy a new one there.",null),handshake.Token); return; }
                if(hello.Monitor is { } monitorId) { await ServeMonitor(client,tls,monitorId,handshake.Token); return; }
                ownsControl = Interlocked.CompareExchange(ref _controller,1,0) == 0;
                if (!ownsControl)
                { await NodeWire.Write(tls,new NodeReply(0,false,"Somebody else controls this node already.",null),handshake.Token); return; }
                var lease=new MonitorLease(); Volatile.Write(ref _monitorLease,lease);
                var welcome = AttachMonitor(await _dispatch(new(0,NodeAction.Status,Guid.Empty),handshake.Token),lease);
                lease.NodeId=welcome.State?.NodeId??Guid.Empty;
                LastConnectionError = null;
                await NodeWire.Write(tls,welcome,handshake.Token);
                await using var deployment=_deployment?.Invoke();
                long sequence = 0;
                while (!_stop.IsCancellationRequested)
                {
                    using var request = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token); request.CancelAfter(TimeSpan.FromSeconds(60));
                    var command = await NodeWire.Read<NodeCommand>(tls,request.Token,100000);
                    if (command.Sequence != ++sequence)
                    { await NodeWire.Write(tls,new NodeReply(command.Sequence,false,"Invalid command sequence; reconnect explicitly.",null),request.Token); return; }
                    NodeReply result;
                    if(NodeDeploymentReceiver.IsDeployment(command.Action) && deployment is not null) {
                        var transfer=await deployment.HandleAsync(command,request.Token);
                        var status=command.Action==NodeAction.DeployChunk ? new NodeReply(command.Sequence,true,null,null) : await _dispatch(new(command.Sequence,NodeAction.Status,Guid.Empty),request.Token);
                        result=status with { Accepted=transfer.Accepted,Error=transfer.Error,Deployment=transfer.State };
                    } else result = await _dispatch(command,request.Token);
                    await NodeWire.Write(tls,AttachMonitor(result,lease),request.Token);
                    await Task.Delay(5,_stop.Token);
                }
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or SocketException or AuthenticationException or OperationCanceledException or
            System.Text.Json.JsonException or ObjectDisposedException or InvalidOperationException)
        { if (error is AuthenticationException) LastConnectionError = error.Message; }
        finally {
            if(ownsControl && Interlocked.Exchange(ref _monitorLease,null) is { } lease) { lease.Stop.Cancel(); Interlocked.Exchange(ref lease.Socket,null)?.Dispose(); lease.Stop.Dispose(); }
            try { if(ownsControl && _controllerLeft is not null)await _controllerLeft(); }
            finally { if (ownsControl) Interlocked.Exchange(ref _controller,0); client.Dispose(); }
        }
    }
    private NodeReply AttachMonitor(NodeReply reply,MonitorLease lease)=>reply.State?.Monitor is { Version:1 } capability && _monitorDispatch is not null ?
        reply with { State=reply.State with { Monitor=capability with { Ticket=capability.Enabled ? lease.Id : null } } } : reply;
    private async Task ServeMonitor(TcpClient client,SslStream tls,Guid id,CancellationToken handshake)
    {
        var lease=Volatile.Read(ref _monitorLease);
        if(_monitorDispatch is null || lease is null || lease.Id!=id || Interlocked.CompareExchange(ref lease.Socket,client,null) is not null) {
            await NodeWire.Write(tls,new NodeMonitorReply(0,false,"No matching control connection or monitor already in use."),handshake); return;
        }
        try {
            using var stopped=CancellationTokenSource.CreateLinkedTokenSource(_stop.Token,lease.Stop.Token);
            var state=await _dispatch(new(0,NodeAction.Status,Guid.Empty),handshake);
            if(state.State?.Monitor is not { Enabled:true,Version:1 } || !ReferenceEquals(lease,Volatile.Read(ref _monitorLease))) {
                await NodeWire.Write(tls,new NodeMonitorReply(0,false,"The node does not share its picture."),handshake); return;
            }
            await NodeWire.Write(tls,new NodeMonitorReply(0,true,null),handshake);
            long sequence=0;
            while(!stopped.IsCancellationRequested) {
                using var request=CancellationTokenSource.CreateLinkedTokenSource(stopped.Token); request.CancelAfter(TimeSpan.FromSeconds(60));
                var command=await NodeWire.Read<NodeMonitorRequest>(tls,request.Token,2048);
                if(!command.Valid || command.Sequence!=++sequence) {
                    await NodeWire.Write(tls,new NodeMonitorReply(command.Sequence,false,"Invalid monitor request."),request.Token); return;
                }
                request.CancelAfter(TimeSpan.FromSeconds(2));
                var before=await _dispatch(new(0,NodeAction.Status,Guid.Empty),request.Token);
                NodeMonitorReply reply;
                if(before.State?.Monitor is not { Enabled:true,Version:1 } || before.State.Layout!=command.Layout)
                    reply=new(command.Sequence,false,"Something changed on the node.");
                else reply=await _monitorDispatch(command,request.Token);
                if(!ReferenceEquals(lease,Volatile.Read(ref _monitorLease)))return;
                if(reply.Accepted) {
                    var after=await _dispatch(new(0,NodeAction.Status,Guid.Empty),request.Token);
                    if(after.State?.Monitor is not { Enabled:true,Version:1 } || after.State.Layout!=command.Layout)
                        reply=new(command.Sequence,false,"Something changed on the node.");
                    else if(!NodeMonitoring.ValidFrame(reply.Frame,lease.NodeId,command))throw new IOException("Invalid captured frame.");
                }
                await NodeWire.Write(tls,reply,request.Token);
                // Maximum two readbacks / images per second. Control uses another TLS stream and owner work stays short.
                await Task.Delay(command.Width==160 ? 1000 : 500,stopped.Token);
            }
        } finally { Interlocked.CompareExchange(ref lease.Socket,null,client); }
    }
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync(); _listener.Stop();
        foreach (var client in _clients.Keys) client.Dispose();
        await _accept;
        foreach (var task in _clients.Values) await Observe(task);
        _certificate.Dispose(); _stop.Dispose();
    }
}
