namespace VideoMixer.Network;

public sealed partial class NodeCueGroup
{
    public bool SharedMediaTimeRequested { get; private set; }
    public bool MediaTimeSupported=>Participants.All(p=>p.Client.State.MediaTime is { Version:1 });
    public bool HasSharedMediaTime=>SharedMediaTimeRequested && Participants.Any(p=>!p.MediaTimeEnded &&
        p.Result is NodeCueResult.Started or NodeCueResult.Armed or NodeCueResult.Scheduled);
    private double _nextMediaMeasurement;

    /// <summary>Called by the controller owner while its window is open. Never launches, reconnects or reattaches.</summary>
    public async Task MaintainMediaTimeAsync(CancellationToken cancellation=default)
    {
        if(Busy || !HasSharedMediaTime || NodeTiming.Now(_clock)<_nextMediaMeasurement)return;
        Busy=true;
        try {
            await Task.WhenAll(Participants.Where(p=>p.Result==NodeCueResult.Started && !p.MediaTimeEnded).Select(async p=> {
                try {
                    if(!p.Client.Connected || p.Client.State.NodeId!=p.NodeId)throw new IOException("Disconnected");
                    var state=p.Client.State.MediaTime?.Run;
                    if(state is null || state.Ticket!=p.Request.Ticket || state.CueId!=p.Request.CueId || state.Phase==NodeMediaTimePhase.Local) {
                        p.MediaTimeEnded=true; p.MediaTimeDetail="Shared run ended or changed; local playback continues."; return;
                    }
                    var estimate=await p.Client.MeasureClockAsync(cancellation); var now=NodeTiming.Now(_clock);
                    if(estimate is null || estimate.NodeId!=p.NodeId || !estimate.Usable(now)) {
                        p.MediaTimeDetail="No usable measurement · bounded holdover on node"; return;
                    }
                    p.ClockEstimate=estimate;
                    var reply=await p.Client.MediaTimeAsync(new(p.Request.Ticket,p.Request.CueId,estimate.SampleId,
                        ControllerStartAtMs!.Value+estimate.OffsetMs,estimate.UncertaintyAt(now)),p.Layout,cancellation:cancellation);
                    p.MediaTimeDetail=reply.Accepted ? "Fresh media-time correction acknowledged" : reply.Error??"Correction rejected";
                    // Rejection never becomes a retry or a reattachment, even if a later undo restores the old layout.
                    if(!reply.Accepted)p.MediaTimeEnded=true;
                } catch(Exception e) when(IsConnectionError(e)) {
                    p.MediaTimeEnded=true; p.MediaTimeDetail="Connection lost · local playback continues; no replay"; p.Client.Dispose();
                }
            }));
        } finally { _nextMediaMeasurement=NodeTiming.Now(_clock)+2000; Busy=false; }
    }
    public async Task ReleaseMediaTimeAsync()
    {
        if(Busy || !SharedMediaTimeRequested)return;
        Busy=true;
        try {
            await Task.WhenAll(Participants.Where(p=>p.Result==NodeCueResult.Started && !p.MediaTimeEnded).Select(async p=> {
                p.MediaTimeEnded=true; // Release is attempted once. No stopped playback and no replay after uncertain acknowledgement.
                try {
                    if(!p.Client.Connected)throw new IOException("Disconnected");
                    var reply=await p.Client.MediaTimeAsync(new(p.Request.Ticket,p.Request.CueId,Guid.Empty),p.Layout,release:true);
                    p.MediaTimeDetail=reply.Accepted ? "Shared time released · local playback continues" : reply.Error??"Run already changed";
                } catch(Exception e) when(IsConnectionError(e)) { p.Client.Dispose(); p.MediaTimeDetail="Release unconfirmed · connection closed; inspect node"; }
            }));
        } finally { Busy=false; }
    }
}
