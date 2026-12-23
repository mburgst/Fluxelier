using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

public readonly record struct ClipKeyframe(double Seconds, double Level);

public sealed record ClipKeyframeTrack(Guid? EffectId, string? ParameterKey, bool Ease, ImmutableArray<ClipKeyframe> Points)
{
    public const int MaximumPoints = 8;
    [JsonIgnore] public bool IsSpeed => EffectId is null;

    public bool ValidFor(ClipDefinition clip) =>
        (!IsSpeed || ParameterKey is null && ClipPlayback.Supports(clip.Kind)) &&
        EffectId != Guid.Empty && (ParameterKey is null || ParameterKey.Length is > 0 and <= 48 && !ParameterKey.Any(char.IsControl)) &&
        !Points.IsDefault && Points.Length is >= 2 and <= MaximumPoints &&
        Points.All(point => double.IsFinite(point.Seconds) && point.Seconds is >= 0 and <= ClipPlayback.MaximumSeconds &&
            point.Level is >= 0 and <= 1) &&
        Points.Zip(Points.Skip(1)).All(pair => pair.First.Seconds < pair.Second.Seconds);

    public bool AvailableOn(ClipDefinition clip) => ValidFor(clip) &&
        (IsSpeed || clip.Effects.FirstOrDefault(effect => effect.Id == EffectId) is { } stage &&
            (ParameterKey is null || EffectParameters.Get(stage,ParameterKey)?.Type == EffectParameterType.Number));

    public double Evaluate(double seconds)
    {
        if (seconds <= Points[0].Seconds) return Points[0].Level;
        for (var index = 1; index < Points.Length; index++)
        {
            var last = Points[index];
            if (seconds >= last.Seconds) continue;
            var first = Points[index-1];
            var fraction = (seconds-first.Seconds)/(last.Seconds-first.Seconds);
            if (Ease) fraction = fraction*fraction*(3-2*fraction);
            return first.Level+(last.Level-first.Level)*fraction;
        }
        return Points[^1].Level;
    }

    public static double Speed(double level) => ClipPlayback.MinimumSpeed+level*(ClipPlayback.MaximumSpeed-ClipPlayback.MinimumSpeed);
    public static double SpeedLevel(double speed) => (speed-ClipPlayback.MinimumSpeed)/(ClipPlayback.MaximumSpeed-ClipPlayback.MinimumSpeed);
}

public sealed record ClipAutomation(ImmutableArray<ClipKeyframeTrack> Tracks)
{
    public const int MaximumTracks = 8;
    [JsonIgnore] public ClipKeyframeTrack? Speed => Tracks.FirstOrDefault(track => track.IsSpeed);

    public bool ValidFor(ClipDefinition clip) => !Tracks.IsDefault && Tracks.Length is >= 1 and <= MaximumTracks &&
        Tracks.All(track => track is not null && track.ValidFor(clip)) &&
        Tracks.Select(track => (track.EffectId,track.ParameterKey)).Distinct().Count() == Tracks.Length;

    public EffectDefinition Evaluate(EffectDefinition authored, double seconds)
    {
        EffectDefinition? adjusted = null;
        foreach (var track in Tracks)
        {
            if (track.EffectId != authored.Id) continue;
            adjusted ??= authored with { };
            EffectParameters.Set(adjusted,track.ParameterKey,track.Evaluate(seconds));
        }
        return adjusted ?? authored;
    }
}

public sealed partial class MixerEngine
{
    public bool SetClipKeyframes(Guid layerId, ClipDefinition clip, ClipAutomation? expected, Guid? effectId, string? parameterKey,
        ClipKeyframeTrack? track)
    {
        if (PerformanceLocked || clip.Automation != expected || Find(layerId)?.Clips.Any(candidate => ReferenceEquals(candidate,clip)) != true ||
            track is not null && (track.EffectId != effectId || track.ParameterKey != parameterKey || !track.AvailableOn(clip))) return false;
        var existing = expected?.Tracks ?? [];
        var next = existing.Where(candidate => candidate.EffectId != effectId || candidate.ParameterKey != parameterKey).ToImmutableArray();
        if (track is not null) next = next.Add(track);
        if (existing.SequenceEqual(next)) return true;
        var automation = next.IsEmpty ? null : new ClipAutomation(next);
        if (automation is not null && !automation.ValidFor(clip)) return false;
        void Set(ClipAutomation? value)
        {
            clip.Automation = value;
            Changed?.Invoke(effectId is null ? ChangeKind.ClipPlayback : ChangeKind.Parameter);
        }
        Set(automation);
        RecordEdit("Clip keyframes",() => Set(expected),() => Set(automation));
        return true;
    }
}
