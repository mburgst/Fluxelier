using System.Text.Json.Serialization;

namespace VideoMixer.Core;

public sealed record ClipCuePoints(double? One = null, double? Two = null, double? Three = null, double? Four = null)
{
    public const int Count = 4;

    public double? At(int index) => index switch { 0 => One, 1 => Two, 2 => Three, 3 => Four, _ => null };
    [JsonIgnore] public bool IsEmpty => One is null && Two is null && Three is null && Four is null;

    public bool IsValidFor(SourceKind kind, ClipPlayback range) =>
        IsEmpty || ClipPlayback.Supports(kind) && Enumerable.Range(0,Count).All(index => Valid(range, At(index)));

    public ClipCuePoints? Inside(ClipPlayback range)
    {
        double? Filter(double? value) => Valid(range, value) ? value : null;
        var points = new ClipCuePoints(Filter(One), Filter(Two), Filter(Three), Filter(Four));
        return points.IsEmpty ? null : points;
    }

    public static bool Valid(ClipPlayback range, double? seconds) => seconds is null ||
        double.IsFinite(seconds.Value) && seconds >= range.InSeconds && seconds <= ClipPlayback.MaximumSeconds &&
        (range.OutSeconds is null || seconds < range.OutSeconds);
}

public sealed partial class MixerEngine
{
    public bool SetClipCuePoints(Guid layerId, ClipDefinition clip, ClipCuePoints? expected, ClipCuePoints next)
    {
        if (PerformanceLocked || !ClipPlayback.Supports(clip.Kind) || !next.IsValidFor(clip.Kind, clip.Playback) ||
            clip.CuePoints != expected || Find(layerId)?.Clips.Any(candidate => ReferenceEquals(candidate, clip)) != true) return false;
        var after = next.IsEmpty ? null : next;
        if (expected == after) return true;
        void Set(ClipCuePoints? value)
        {
            clip.CuePoints = value;
            Changed?.Invoke(ChangeKind.Presentation);
        }
        Set(after);
        RecordEdit("Edit clip cue points", () => Set(expected), () => Set(after));
        return true;
    }
}
