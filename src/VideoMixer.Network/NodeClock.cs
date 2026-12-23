namespace VideoMixer.Network;

public sealed record NodeTimingCapability(int Version=1);
public sealed record NodeClockRequest(Guid Id,int Version=1);
public sealed record NodeClockReply(Guid Id,double ReceivedMs,double SentMs);
public sealed record NodeCueSchedule(Guid SampleId,double StartAtMs,double UncertaintyMs,int Version=1,bool SharedMediaTime=false);

public static class NodeTiming
{
    public const double MaximumAgeMs=15000,MaximumUncertaintyMs=25,MaximumRoundTripMs=100;
    public const double MinimumArmLeadMs=750,MinimumCommitLeadMs=250,MaximumLeadMs=10000,MaximumLatenessMs=100;
    public static double Now(TimeProvider clock)=>(double)clock.GetTimestamp()/clock.TimestampFrequency*1000;
    public static bool ValidTime(double value)=>double.IsFinite(value) && Math.Abs(value)<9e12;
}
public sealed record NodeClockSample(Guid Id,double SentMs,double NodeReceivedMs,double NodeSentMs,double ReceivedMs)
{
    public double RoundTripMs=>(ReceivedMs-SentMs)-(NodeSentMs-NodeReceivedMs);
    public double OffsetMs=>((NodeReceivedMs-SentMs)+(NodeSentMs-ReceivedMs))/2;
    public double UncertaintyMs=>Math.Max(0,RoundTripMs)/2+1;
    public bool WellFormed=>Id!=Guid.Empty && new[] { SentMs,NodeReceivedMs,NodeSentMs,ReceivedMs }.All(NodeTiming.ValidTime) &&
        ReceivedMs>=SentMs && NodeSentMs>=NodeReceivedMs && RoundTripMs>=0;
    public bool Valid=>WellFormed && RoundTripMs<=NodeTiming.MaximumRoundTripMs;
}
public sealed record NodeClockEstimate(Guid NodeId,Guid SampleId,double MeasuredAtMs,double OffsetMs,double RoundTripMs,double UncertaintyMs)
{
    // Conservative aging allowance, not a measured oscillator-rate or display-latency guarantee.
    public double UncertaintyAt(double now)=>UncertaintyMs+Math.Max(0,now-MeasuredAtMs)*.0001;
    public bool Usable(double now)=>NodeTiming.ValidTime(now) && now>=MeasuredAtMs && now-MeasuredAtMs<=NodeTiming.MaximumAgeMs &&
        UncertaintyAt(now)<=NodeTiming.MaximumUncertaintyMs;
    public static NodeClockEstimate? FromSamples(Guid node,IReadOnlyList<NodeClockSample> samples)
    {
        if(samples.Count is <3 or >8 || samples.Any(s=>!s.WellFormed) || samples.Select(s=>s.Id).Distinct().Count()!=samples.Count)return null;
        var valid=samples.Where(s=>s.Valid).ToArray(); if(valid.Length<3)return null;
        var best=valid.MinBy(s=>s.RoundTripMs)!;
        if(valid.Any(s=>Math.Abs(s.OffsetMs-best.OffsetMs)>s.UncertaintyMs+best.UncertaintyMs+1))return null;
        var estimate=new NodeClockEstimate(node,best.Id,best.ReceivedMs,best.OffsetMs,best.RoundTripMs,best.UncertaintyMs);
        return estimate.Usable(samples.Max(s=>s.ReceivedMs)) ? estimate : null;
    }
}
public sealed partial class NodeClient
{
    public NodeClockEstimate? ClockEstimate { get; private set; }
    public double ClockNowMs=>NodeTiming.Now(Clock);
    public async Task<NodeClockEstimate?> MeasureClockAsync(CancellationToken cancellation=default)
    {
        ClockEstimate=null;
        if(State.Timing is not { Version:1 })return null;
        var node=State.NodeId; var samples=new List<NodeClockSample>(5);
        for(var i=0;i<5;i++) {
            var id=Guid.NewGuid(); double sent=0,received=0;
            var reply=await Exchange(new(0,NodeAction.ClockProbe,State.Layout,Clock:new(id)),TimeSpan.FromSeconds(2),cancellation,(a,b)=> { sent=a; received=b; });
            if(!reply.Accepted || reply.Clock is not { } probe || probe.Id!=id || State.NodeId!=node || State.Timing is not { Version:1 })return null;
            samples.Add(new(id,sent,probe.ReceivedMs,probe.SentMs,received));
        }
        return ClockEstimate=NodeClockEstimate.FromSamples(node,samples);
    }
}
public sealed partial class NodeSession
{
    private readonly Dictionary<Guid,double> _clockSamples=[];
    private NodeClockReply RecordClockProbe(Guid id,double received)
    {
        var sent=NodeTiming.Now(_clock);
        if(_clockSamples.Count>=16)_clockSamples.Remove(_clockSamples.MinBy(p=>p.Value).Key);
        _clockSamples[id]=sent;
        return new(id,received,sent);
    }
    private bool ValidSchedule(NodeCueSchedule schedule,double now)=>schedule.Version==1 && schedule.SampleId!=Guid.Empty &&
        NodeTiming.ValidTime(schedule.StartAtMs) && double.IsFinite(schedule.UncertaintyMs) && schedule.UncertaintyMs is >=1 and <=NodeTiming.MaximumUncertaintyMs &&
        _clockSamples.TryGetValue(schedule.SampleId,out var sampled) && now>=sampled && schedule.StartAtMs>=sampled &&
        schedule.StartAtMs-sampled<=NodeTiming.MaximumAgeMs && schedule.StartAtMs-now<=NodeTiming.MaximumLeadMs;
}
