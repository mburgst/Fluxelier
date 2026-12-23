namespace VideoMixer.Network;

public enum NodeCueResult { Preparing, Ready, Started, Rejected, Unconfirmed, Cancelled, Armed, Scheduled, Missed }
public sealed record NodeCueDestination(NodeClient Client,Guid CueId);
public sealed class NodeCueParticipant
{
    public NodeClient Client { get; }
    public Guid NodeId { get; }
    public string Name { get; }
    public string CueName { get; }
    public Guid Layout { get; }
    public NodeCueRequest Request { get; }
    public NodeCueResult Result { get; internal set; }=NodeCueResult.Preparing;
    public string Detail { get; internal set; }="Preparing";
    public NodeClockEstimate? ClockEstimate { get; internal set; }
    public NodeCueState? TimingResult { get; internal set; }
    public string MediaTimeDetail { get; internal set; }="";
    public bool MediaTimeEnded { get; internal set; }
    internal NodeCueSchedule? Schedule { get; set; }
    internal NodeCueParticipant(NodeCueDestination destination,Guid ticket) {
        Client=destination.Client; NodeId=Client.State.NodeId; Name=Client.State.Name; Layout=Client.State.Layout; Request=new(ticket,destination.CueId);
        CueName=Client.State.Cues!.Catalog.Single(c=>c.Id==destination.CueId).Name;
    }
}

/// <summary>UI/control-owner coordinator. Frozen participants, fresh all-ready barrier, one explicit Go attempt.</summary>
public sealed partial class NodeCueGroup
{
    public IReadOnlyList<NodeCueParticipant> Participants { get; }
    public bool Finished { get; private set; }
    public bool Busy { get; private set; }
    public bool Ready=>!Finished && !Busy && !Timed && Participants.All(p=>p.Result==NodeCueResult.Ready && p.Client.Connected);
    private bool _prepared;
    private readonly TimeProvider _clock;
    private long _started;
    public NodeCueGroup(IEnumerable<NodeCueDestination> destinations,TimeProvider? clock=null)
    {
        var targets=destinations.ToArray();
        if(targets.Length is <1 or >8 || targets.Select(t=>t.Client.State.NodeId).Distinct().Count()!=targets.Length ||
            targets.Any(t=>!t.Client.Connected || t.Client.State.Cues is not { Version:1 } cues || !cues.Catalog.Any(c=>c.Id==t.CueId)))
            throw new ArgumentException("Choose one available cue on each of 1–8 connected, compatible nodes.",nameof(destinations));
        var ticket=Guid.NewGuid(); Participants=Array.AsReadOnly(targets.Select(t=>new NodeCueParticipant(t,ticket)).ToArray()); _clock=clock??TimeProvider.System;
    }
    public async Task PrepareAsync(CancellationToken cancellation=default)
    {
        if(Busy || Finished || _prepared)return;
        Busy=true; _prepared=true; _started=_clock.GetTimestamp();
        try {
            await Task.WhenAll(Participants.Select(p=>Send(p,NodeAction.CuePrepare,cancellation)));
            if(Participants.Any(p=>p.Result==NodeCueResult.Rejected))await Abort("A participant rejected preparation; no group start.");
        } finally { Busy=false; }
    }
    public async Task RefreshAsync(CancellationToken cancellation=default)
    {
        if(Busy || Finished || !_prepared)return;
        Busy=true;
        try { if(Timed)await RefreshTimed(cancellation); else await Check(cancellation); } finally { Busy=false; }
    }
    private async Task Check(CancellationToken cancellation)
    {
        if(_clock.GetElapsedTime(_started)>TimeSpan.FromMinutes(2)) { await Abort("Preparation expired after two minutes. Prepare again."); return; }
        await Task.WhenAll(Participants.Select(p=>Send(p,NodeAction.CueCheck,cancellation)));
        if(Participants.Any(p=>p.Result==NodeCueResult.Rejected))await Abort("A participant changed or disconnected; no group start.");
    }
    public async Task GoAsync(CancellationToken cancellation=default)
    {
        if(Busy || Finished || !_prepared || Timed)return;
        Busy=true;
        try {
            await Check(cancellation);
            if(Finished || Participants.Any(p=>p.Result!=NodeCueResult.Ready))return;
            if(cancellation.IsCancellationRequested) { await Abort("Go cancelled before dispatch."); return; }
            Finished=true; // Point of no retry: all subsequent outcomes are explicit per-node results.
            await Task.WhenAll(Participants.Select(p=>Send(p,NodeAction.CueGo,cancellation)));
            await ReleasePending();
        } finally { Busy=false; }
    }
    public async Task CancelAsync()
    {
        if(Busy || Finished)return;
        Busy=true;
        try { if(Timed)await CancelTimed(); else await Abort("Group preparation cancelled; live playback continues."); } finally { Busy=false; }
    }
    private async Task Abort(string reason)
    {
        Finished=true;
        await ReleasePending();
        foreach(var p in Participants.Where(p=>p.Result is NodeCueResult.Preparing or NodeCueResult.Ready)) { p.Result=NodeCueResult.Cancelled; p.Detail=reason; }
    }
    private async Task ReleasePending()=>await Task.WhenAll(Participants.Where(p=>p.Result!=NodeCueResult.Started && p.Client.Connected).Select(async p=> {
        try { await p.Client.CueAsync(NodeAction.CueCancel,p.Request,p.Layout); }
        catch { p.Client.Dispose(); } // Disconnect releases only this connection's preparation. No retry.
    }));
    private static async Task Send(NodeCueParticipant p,NodeAction action,CancellationToken cancellation)
    {
        try {
            if(!p.Client.Connected || p.Client.State.NodeId!=p.NodeId)throw new IOException("Disconnected");
            var reply=await p.Client.CueAsync(action,p.Request,p.Layout,cancellation);
            var state=reply.State?.Cues?.Preparation;
            if(!reply.Accepted || state is null || state.Ticket!=p.Request.Ticket || state.CueId!=p.Request.CueId) {
                p.Result=NodeCueResult.Rejected; p.Detail=reply.Error??"Preparation no longer belongs to this group."; return;
            }
            p.Result=state.Phase switch { NodeCuePhase.Ready=>NodeCueResult.Ready,NodeCuePhase.Preparing=>NodeCueResult.Preparing,
                NodeCuePhase.Started when action==NodeAction.CueGo=>NodeCueResult.Started,_=>NodeCueResult.Rejected };
            p.Detail=state.Detail;
        }
        catch(Exception error) when(error is IOException or OperationCanceledException or ObjectDisposedException or System.Net.Sockets.SocketException or System.Text.Json.JsonException) {
            p.Result=action==NodeAction.CueGo ? NodeCueResult.Unconfirmed : NodeCueResult.Rejected;
            p.Detail=action==NodeAction.CueGo ? "Go unconfirmed. Inspect this node; never retry automatically." : "Connection unavailable or request cancelled. Prepare again after explicit pairing.";
        }
    }
}
