using System.Globalization;
using VideoMixer.Core;

namespace VideoMixer.Media;

/// <summary>A short input lead-in plus presentation-time trimming, shared by live playback and source previews.</summary>
internal sealed record FfmpegSeek(double Start,double? Duration,string Filter)
{
    public static FfmpegSeek For(ClipPlayback playback)
    {
        if(!playback.IsValid) throw new InvalidDataException("Invalid clip playback range.");
        static string Number(double value) => value.ToString("R",CultureInfo.InvariantCulture);
        var start=Math.Max(0,playback.InSeconds-1);
        var duration=playback.OutSeconds is { } end ? end-start : (double?)null;
        var filter=playback.InSeconds>0 || duration is not null
            ? "trim=start="+Number(playback.InSeconds-start)+(duration is { } stop ? ":end="+Number(stop) : "")+",setpts=PTS-STARTPTS,"
            : "";
        return new(start,duration,filter);
    }
}
