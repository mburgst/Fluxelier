namespace VideoMixer.Core;

/// <summary>Bounded CPU callback samples, not GPU timer queries or end-to-end frame latency.</summary>
public sealed class FrameTimings
{
    private readonly double[] _samples=new double[120]; private int _next,_count;
    public void Add(double milliseconds) { if(!double.IsFinite(milliseconds) || milliseconds<0)return; lock(_samples) { _samples[_next]=milliseconds; _next=(_next+1)%_samples.Length; _count=Math.Min(_count+1,_samples.Length); } }
    public (int Count,double Median,double P95) Read() {
        lock(_samples) { if(_count==0)return(0,0,0); var sorted=_samples.Take(_count).Order().ToArray(); return(_count,sorted[(_count-1)/2],sorted[(int)Math.Ceiling(_count*.95)-1]); }
    }
    public void Clear() { lock(_samples) { _count=_next=0; } }
}
