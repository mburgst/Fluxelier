namespace Fluxelier.Network;

public sealed partial class NodeCueGroup
{
    public bool Timed { get; private set; }
    public double? ControllerStartAtMs { get; private set; }
    public double RemainingMs=>ControllerStartAtMs is { } due ? Math.Max(0,due-NodeTiming.Now(_clock)) : 0;
    public bool TimingSupported=>Participants.All(p=>p.Client.State.Timing is { Version:1 } && ReferenceEquals(p.Client.Clock,_clock));

    public async Task ScheduleAsync(double leadMilliseconds=3000,CancellationToken cancellation=default,bool sharedMediaTime=false)
    {
        if(Busy || Finished || !_prepared || Timed)return;
        if(!double.IsFinite(leadMilliseconds) || leadMilliseconds is <2000 or >5000)throw new ArgumentOutOfRangeException(nameof(leadMilliseconds));
        Busy=true;
        try {
            if(!TimingSupported) { await Abort("Not every node can start at a set time. Nothing started."); return; }
            if(sharedMediaTime && !MediaTimeSupported) { await Abort("Not every node can keep media in step. Nothing started."); return; }
            await Check(cancellation);
            if(Finished || Participants.Any(p=>p.Result!=NodeCueResult.Ready))return;
            await Task.WhenAll(Participants.Select(async p=> {
                try {
                    p.ClockEstimate=await p.Client.MeasureClockAsync(cancellation);
                    if(p.ClockEstimate is null) { p.Result=NodeCueResult.Rejected; p.Detail="The network is too unsteady to compare the clocks. Nothing starts."; }
                } catch(Exception e) when(IsConnectionError(e)) { p.Result=NodeCueResult.Rejected; p.Detail="The clocks could not be compared. Nothing starts."; }
            }));
            if(Participants.Any(p=>p.Result==NodeCueResult.Rejected)) { await Abort("The clock of another node could not be compared. Nothing starts."); return; }
            var due=NodeTiming.Now(_clock)+leadMilliseconds;
            if(cancellation.IsCancellationRequested || Participants.Any(p=>p.ClockEstimate is not { } estimate || estimate.NodeId!=p.NodeId || !estimate.Usable(due))) {
                await Abort("The clocks could not be compared well enough. Try again."); return;
            }
            ControllerStartAtMs=due; Timed=true; SharedMediaTimeRequested=sharedMediaTime;
            foreach(var p in Participants) {
                var estimate=p.ClockEstimate!;
                p.Schedule=new(estimate.SampleId,due+estimate.OffsetMs,estimate.UncertaintyAt(due),SharedMediaTime:sharedMediaTime);
            }
            await Task.WhenAll(Participants.Select(p=>SendTimed(p,NodeAction.CueArm,cancellation)));
            if(Participants.Any(p=>p.Result!=NodeCueResult.Armed) || RemainingMs<500 || cancellation.IsCancellationRequested) { await CancelTimed(); return; }
            // Every Arm is acknowledged before the first Commit. Commit is attempted once, never retried.
            await Task.WhenAll(Participants.Select(p=>SendTimed(p,NodeAction.CueCommit,cancellation)));
            if(Participants.Any(p=>p.Result!=NodeCueResult.Scheduled))await CancelTimed();
        } finally { Busy=false; }
    }
    private async Task RefreshTimed(CancellationToken cancellation)
    {
        await Task.WhenAll(Participants.Where(p=>p.Result is NodeCueResult.Armed or NodeCueResult.Scheduled).Select(p=>SendTimed(p,NodeAction.CueCheck,cancellation)));
        if(Participants.All(p=>p.Result==NodeCueResult.Started)) { Finished=true; return; }
        if(Participants.Any(p=>p.Result is NodeCueResult.Rejected or NodeCueResult.Unconfirmed or NodeCueResult.Missed) ||
            NodeTiming.Now(_clock)>ControllerStartAtMs+2000) { await CancelTimed(); return; }
        Finished=Participants.All(p=>p.Result is not (NodeCueResult.Armed or NodeCueResult.Scheduled));
    }
    private async Task CancelTimed()
    {
        // Best effort cancellation of still-pending starts; an accepted start is never stopped or rolled back.
        await Task.WhenAll(Participants.Where(p=>p.Result!=NodeCueResult.Started).Select(p=>SendTimed(p,NodeAction.CueCancel,CancellationToken.None)));
        Finished=true;
    }
    private static bool IsConnectionError(Exception e)=>e is IOException or OperationCanceledException or ObjectDisposedException or
        System.Net.Sockets.SocketException or System.Text.Json.JsonException;
    private static async Task SendTimed(NodeCueParticipant p,NodeAction action,CancellationToken cancellation)
    {
        try {
            if(!p.Client.Connected || p.Client.State.NodeId!=p.NodeId)throw new IOException("Disconnected");
            var request=action is NodeAction.CueArm or NodeAction.CueCommit ? p.Request with { Schedule=p.Schedule } : p.Request;
            NodeReply reply;
            if(action is NodeAction.CueArm or NodeAction.CueCommit) {
                var budget=p.Schedule!.StartAtMs-(p.Client.ClockNowMs+p.ClockEstimate!.OffsetMs)-500;
                if(budget<=0) { p.Result=NodeCueResult.Rejected; p.Detail="There was not enough time before the start."; return; }
                reply=await p.Client.ScheduledCueAsync(action,request,p.Layout,budget,cancellation);
            } else reply=await p.Client.CueAsync(action,request,p.Layout,cancellation);
            var state=reply.State?.Cues?.Preparation;
            if(!reply.Accepted || state is null || state.Ticket!=p.Request.Ticket || state.CueId!=p.Request.CueId) {
                p.Result=action==NodeAction.CueCancel ? NodeCueResult.Unconfirmed : NodeCueResult.Rejected;
                p.Detail=reply.Error??"The node does not say what it does. Look at it."; return;
            }
            p.TimingResult=state;
            p.Result=state.Phase switch {
                NodeCuePhase.Armed=>NodeCueResult.Armed,NodeCuePhase.Scheduled=>NodeCueResult.Scheduled,NodeCuePhase.Started=>NodeCueResult.Started,
                NodeCuePhase.Cancelled=>NodeCueResult.Cancelled,NodeCuePhase.Missed=>NodeCueResult.Missed,_=>NodeCueResult.Rejected
            };
            p.Detail=state.Detail;
        } catch(Exception e) when(IsConnectionError(e)) {
            p.Result=NodeCueResult.Unconfirmed; p.Detail="It is not known whether it starts. Look at the node.";
        }
    }
}
