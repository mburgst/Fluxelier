using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;

namespace Fluxelier.Network;

public sealed record NodeMonitorCapability(bool Enabled,Guid? Ticket=null,int Version=1);
public sealed record NodeRenderStatus(Guid Id,Guid? Profile,string Name,int Width,int Height,long Frames,double FrameAgeMs,double Fps,double CpuMedianMs,double CpuP95Ms,int EffectPasses,string? Error=null);
public sealed record NodeDecoderStatus(string Layer,string Clip,long Frames,bool Paused,bool Ended,double? FirstFrameMs,double PipeWaitMs,string? Error=null);
public sealed record NodeHealthReport(NodeRenderStatus[] Outputs,NodeDecoderStatus[] Decoders);
public sealed record NodeMonitorRequest(long Sequence,Guid Layout,Guid Output,int Width=160,int Height=90,int Version=1)
{
    public bool Valid=>Version==1 && Sequence>0 && Layout!=Guid.Empty && Output!=Guid.Empty &&
        ((Width==160 && Height==90) || (Width==320 && Height==180));
}
public sealed record NodeMonitorFrame(Guid NodeId,Guid Layout,Guid Output,long RenderFrame,int Width,int Height,byte[] Rgb);
public sealed record NodeMonitorReply(long Sequence,bool Accepted,string? Error,NodeMonitorFrame? Frame=null);

public enum NodeCondition { Running,Blackout,Slow,MediaTime,Stalled,Error,NoOutput,NoAnswer,Offline }

public static class NodeMonitoring
{
    public const int MaximumMessageBytes=256*1024;
    public static bool ValidFrame(NodeMonitorFrame? frame,Guid node,NodeMonitorRequest request)=>frame is not null &&
        frame.NodeId==node && frame.Layout==request.Layout && frame.Output==request.Output && frame.RenderFrame>0 &&
        frame.Width==request.Width && frame.Height==request.Height && frame.Rgb is { } rgb && rgb.Length==request.Width*request.Height*3;
    /// <summary>The one thing that somebody at the controls should know first.</summary>
    public static NodeCondition Condition(NodeState state,bool connected,double ageMs)
    {
        if(!connected)return NodeCondition.Offline;
        if(!double.IsFinite(ageMs) || ageMs>3000)return NodeCondition.NoAnswer;
        if(state.Health?.Outputs is { Length:0 } || !state.Output.Open && state.Health is null)return NodeCondition.NoOutput;
        if(state.Output.Error is not null || state.Health?.Outputs.Any(o=>o.Error is not null)==true || state.Health?.Decoders.Any(d=>d.Error is not null)==true)return NodeCondition.Error;
        if(state.Health?.Outputs.Any(o=>o.Frames==0 || o.FrameAgeMs>2000)==true)return NodeCondition.Stalled;
        if(state.MediaTime?.Run?.Phase==NodeMediaTimePhase.Holdover)return NodeCondition.MediaTime;
        if(state.MediaTime?.Run is { Phase:NodeMediaTimePhase.Tracking } run && (Math.Abs(run.PhaseErrorSeconds)>.1 || run.FrameErrorSeconds is { } gap && Math.Abs(gap)>.25))return NodeCondition.MediaTime;
        if(state.Health?.Outputs.Any(o=>o.Frames>10 && o.Fps is >0 and <20)==true)return NodeCondition.Slow;
        return state.Blackout ? NodeCondition.Blackout : NodeCondition.Running;
    }
}

/// <summary>Read-only, separately pinned TLS channel. One bounded request/image in flight; never changes control state.</summary>
public sealed class NodeMonitorClient : IDisposable
{
    private readonly TcpClient _socket;
    private readonly SslStream _tls;
    private readonly NodeClient _owner;
    private readonly SemaphoreSlim _serial=new(1,1);
    private readonly CancellationTokenSource _stop;
    private long _sequence;
    private bool _disposed;
    private NodeMonitorClient(TcpClient socket,SslStream tls,NodeClient owner,CancellationToken stop)
    { _socket=socket; _tls=tls; _owner=owner; _stop=CancellationTokenSource.CreateLinkedTokenSource(stop); }
    internal static async Task<NodeMonitorClient> Connect(NodeClient owner,NodeInvitation invitation,Guid ticket,CancellationToken stop,CancellationToken cancellation)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop,cancellation); deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var socket=new TcpClient { NoDelay=true }; SslStream? tls=null;
        try {
            await socket.ConnectAsync(invitation.Host,invitation.Port,deadline.Token);
            tls=new(socket.GetStream(),false,(_,certificate,_,_)=>certificate is not null &&
                NodeInvitation.Matches(Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData())),invitation.Fingerprint));
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost=invitation.Host,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13 },deadline.Token);
            await NodeWire.Write(tls,new NodeHello(1,invitation.Key,ticket),deadline.Token);
            var reply=await NodeWire.Read<NodeMonitorReply>(tls,deadline.Token,4096);
            if(!reply.Accepted || reply.Sequence!=0)throw new IOException("The node refused the picture.");
            return new(socket,tls,owner,stop);
        } catch { tls?.Dispose(); socket.Dispose(); throw; }
    }
    public async Task<NodeMonitorReply> PollAsync(Guid output,int width=160,int height=90,CancellationToken cancellation=default)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(_stop.Token,cancellation); deadline.CancelAfter(TimeSpan.FromSeconds(2));
        await _serial.WaitAsync(deadline.Token);
        try {
            ObjectDisposedException.ThrowIf(_disposed,this);
            if(!_owner.Connected)throw new IOException("Control connection ended.");
            var request=new NodeMonitorRequest(++_sequence,_owner.State.Layout,output,width,height);
            if(!request.Valid)throw new ArgumentException("Unsupported preview size or target.");
            await NodeWire.Write(_tls,request,deadline.Token);
            var reply=await NodeWire.Read<NodeMonitorReply>(_tls,deadline.Token,NodeMonitoring.MaximumMessageBytes);
            if(reply.Sequence!=request.Sequence || reply.Accepted && !NodeMonitoring.ValidFrame(reply.Frame,_owner.State.NodeId,request))throw new IOException("Invalid monitor frame.");
            if(_owner.State.Layout!=request.Layout)return new(reply.Sequence,false,"Layout changed; old image discarded.");
            return reply;
        } catch { Dispose(); throw; }
        finally { _serial.Release(); }
    }
    public void Dispose() { if(_disposed)return; _disposed=true; _stop.Cancel(); _socket.Dispose(); _tls.Dispose(); _stop.Dispose(); }
}

public sealed partial class NodeClient
{
    private NodeInvitation? _monitorInvitation;
    private readonly CancellationTokenSource _monitorStop=new();
    private NodeMonitorClient? _monitor;
    private bool _openingMonitor;
    private double _lastStateAt;
    public double StatusAgeMs=>Math.Max(0,ClockNowMs-_lastStateAt);
    public double? LastRequestMs { get; private set; }
    public async Task<NodeMonitorClient> OpenMonitorAsync(CancellationToken cancellation=default)
    {
        if(_openingMonitor)throw new InvalidOperationException("A monitor connection is already opening.");
        if(!Connected || State.Monitor is not { Enabled:true,Version:1,Ticket:{ } ticket } || _monitorInvitation is not { } invitation)
            throw new InvalidOperationException("Enable monitor images on the paired 0.38+ node first.");
        _openingMonitor=true; _monitor?.Dispose(); _monitor=null;
        try {
            var channel=await NodeMonitorClient.Connect(this,invitation,ticket,_monitorStop.Token,cancellation);
            if(!Connected || State.Monitor is not { Enabled:true } || State.Monitor.Ticket!=ticket) { channel.Dispose(); throw new IOException("Monitor owner or host permission changed."); }
            return _monitor=channel;
        }
        finally { _openingMonitor=false; }
    }
}
