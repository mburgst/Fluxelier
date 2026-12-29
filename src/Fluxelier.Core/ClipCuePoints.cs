using System.Text.Json.Serialization;

namespace Fluxelier.Core;

/// <summary>Up to sixteen places in the source of a clip that a pad, a key or a click jumps to.</summary>
public sealed record ClipCuePoints(double? One = null, double? Two = null, double? Three = null, double? Four = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Five = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Six = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Seven = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Eight = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Nine = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Ten = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Eleven = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Twelve = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Thirteen = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Fourteen = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Fifteen = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Sixteen = null)
{
    public const int Count = 16;

    public double? At(int index) => index switch
    {
        0 => One, 1 => Two, 2 => Three, 3 => Four, 4 => Five, 5 => Six, 6 => Seven, 7 => Eight,
        8 => Nine, 9 => Ten, 10 => Eleven, 11 => Twelve, 12 => Thirteen, 13 => Fourteen, 14 => Fifteen, 15 => Sixteen,
        _ => null
    };

    public ClipCuePoints With(int index, double? seconds) => index switch
    {
        0 => this with { One = seconds }, 1 => this with { Two = seconds }, 2 => this with { Three = seconds }, 3 => this with { Four = seconds },
        4 => this with { Five = seconds }, 5 => this with { Six = seconds }, 6 => this with { Seven = seconds }, 7 => this with { Eight = seconds },
        8 => this with { Nine = seconds }, 9 => this with { Ten = seconds }, 10 => this with { Eleven = seconds }, 11 => this with { Twelve = seconds },
        12 => this with { Thirteen = seconds }, 13 => this with { Fourteen = seconds }, 14 => this with { Fifteen = seconds }, 15 => this with { Sixteen = seconds },
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    [JsonIgnore] public bool IsEmpty => Enumerable.Range(0, Count).All(index => At(index) is null);

    public bool IsValidFor(SourceKind kind, ClipPlayback range) =>
        IsEmpty || ClipPlayback.Supports(kind) && Enumerable.Range(0,Count).All(index => Valid(range, At(index)));

    public ClipCuePoints? Inside(ClipPlayback range)
    {
        var points = this;
        for (var index = 0; index < Count; index++) if (!Valid(range, At(index))) points = points.With(index, null);
        return points.IsEmpty ? null : points;
    }

    public static bool Valid(ClipPlayback range, double? seconds) => seconds is null ||
        double.IsFinite(seconds.Value) && seconds >= range.InSeconds && seconds <= ClipPlayback.MaximumSeconds &&
        (range.OutSeconds is null || seconds < range.OutSeconds);
}

public sealed partial class MixerEngine
{
    private bool JumpToSelectedCuePoint(int index) => Project.Mode == SetMode.Vj && index is >= 0 and < ClipCuePoints.Count &&
        SelectedClipCuePointRequested?.Invoke(index) == true;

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
