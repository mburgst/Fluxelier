namespace VideoMixer.Core;

/// <summary>Runtime media clock. The control owner replaces immutable anchors; renderer/decoder reads are thread safe.</summary>
public sealed class MediaTimeline
{
    public const double MaximumCorrectionSeconds=.5,MaximumRateAdjustment=.02;
    private sealed record Anchor(long Tick,double Seconds,double Rate,double Error,long Corrections);
    private readonly TimeProvider _time;
    private Anchor _anchor;
    public MediaTimeline(double seconds=0,TimeProvider? time=null)
    {
        if(!double.IsFinite(seconds) || seconds<0)throw new ArgumentOutOfRangeException(nameof(seconds));
        _time=time??TimeProvider.System; _anchor=new(_time.GetTimestamp(),seconds,1,0,0);
    }
    private double Read(Anchor anchor,long now)=>anchor.Seconds+Math.Max(0,_time.GetElapsedTime(anchor.Tick,now).TotalSeconds)*anchor.Rate;
    public double Seconds=>Read(Volatile.Read(ref _anchor),_time.GetTimestamp());
    public double Rate=>Volatile.Read(ref _anchor).Rate;
    public double ErrorSeconds=>Volatile.Read(ref _anchor).Error;
    public long Corrections=>Volatile.Read(ref _anchor).Corrections;
    public bool Correct(double referenceSeconds)
    {
        if(!double.IsFinite(referenceSeconds) || referenceSeconds<0)return false;
        var now=_time.GetTimestamp(); var old=Volatile.Read(ref _anchor); var current=Read(old,now); var error=referenceSeconds-current;
        if(Math.Abs(error)>MaximumCorrectionSeconds)return false;
        var rate=Math.Abs(error)<.002 ? 1 : 1+Math.Clamp(error/4,-MaximumRateAdjustment,MaximumRateAdjustment);
        Volatile.Write(ref _anchor,new(now,current,rate,error,old.Corrections+1)); return true;
    }
    public void FreeRun()
    {
        var now=_time.GetTimestamp(); var old=Volatile.Read(ref _anchor);
        Volatile.Write(ref _anchor,new(now,Read(old,now),1,0,old.Corrections));
    }
}
