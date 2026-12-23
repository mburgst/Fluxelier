namespace VideoMixer.Core;

public static class OutputFraming
{
    /// <summary>Centered inverse UV scale before rotation. Fit produces black margins;
    /// Fill crops. The unwarped target aspect uses average opposite edge lengths in profile pixels.</summary>
    public static OutputPoint SampleScale(OutputConfiguration config,OutputProfile? profile,OutputSlice slice)
    {
        if(profile is null || slice.Fit==OutputFit.Stretch)return new(1,1);
        var p=slice.Destination.Points();
        double Length(OutputPoint a,OutputPoint b)=>Math.Sqrt(Math.Pow((b.X-a.X)*profile.Width,2)+Math.Pow((b.Y-a.Y)*profile.Height,2));
        var destinationAspect=(Length(p[0],p[1])+Length(p[3],p[2]))/(Length(p[0],p[3])+Length(p[1],p[2]));
        var sourceAspect=config.CanvasWidth*slice.Source.Width/(config.CanvasHeight*slice.Source.Height);
        if(slice.QuarterTurns%2!=0)sourceAspect=1/sourceAspect;
        var ratio=destinationAspect/sourceAspect;
        return slice.Fit==OutputFit.Fit
            ? ratio>=1 ? new(ratio,1) : new(1,1/ratio)
            : ratio>=1 ? new(1,1/ratio) : new(ratio,1);
    }
}
