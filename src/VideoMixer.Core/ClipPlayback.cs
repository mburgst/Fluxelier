using System.Globalization;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

public enum ClipPlayMode { Loop, OnceHold, OnceClear }
public enum ClipDirection { Forward, Reverse, PingPong }

/// <summary>Immutable, placement-specific settings; Out is exclusive, null means source EOF.</summary>
public sealed record ClipPlayback(double InSeconds = 0, double? OutSeconds = null, ClipPlayMode Mode = ClipPlayMode.Loop,
    double LoopFadeSeconds = 0, double Speed = 1, double? LoopBeats = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ClipDirection Direction = ClipDirection.Forward)
{
    public const double MaximumSeconds = 7 * 24 * 60 * 60;
    public const double MinimumSpeed = .25, MaximumSpeed = 4;
    public const double MinimumLoopBeats = 1, MaximumLoopBeats = 128, DefaultLoopBeats = 4;
    public static bool Supports(SourceKind kind) => kind is SourceKind.Video or SourceKind.Gif;
    [JsonIgnore] public bool IsValid => double.IsFinite(InSeconds) && InSeconds is >= 0 and <= MaximumSeconds && Enum.IsDefined(Mode) &&
        (OutSeconds is null || double.IsFinite(OutSeconds.Value) && OutSeconds > InSeconds && OutSeconds <= MaximumSeconds) &&
        Enum.IsDefined(Direction) && (Direction == ClipDirection.Forward || OutSeconds is not null && LoopBeats is null &&
            LoopFadeSeconds == 0 && (Direction != ClipDirection.PingPong || Mode == ClipPlayMode.Loop)) &&
        double.IsFinite(Speed) && Speed is >= MinimumSpeed and <= MaximumSpeed &&
        (LoopBeats is null || LoopBeats is >= MinimumLoopBeats and <= MaximumLoopBeats &&
            Mode == ClipPlayMode.Loop && OutSeconds is not null && LoopFadeSeconds == 0) &&
        double.IsFinite(LoopFadeSeconds) && (LoopFadeSeconds == 0 || Mode == ClipPlayMode.Loop && LoopFadeSeconds is >= .1 and <= 5 &&
            OutSeconds is { } end && LoopFadeSeconds <= (end-InSeconds)/2);
    [JsonIgnore] public string ModeLabel => Mode switch { ClipPlayMode.OnceHold => "One-shot · hold", ClipPlayMode.OnceClear => "One-shot · clear", _ => "Loop" };
    [JsonIgnore] public string RangeLabel => ClipTime.Format(InSeconds) + " → " + (OutSeconds is { } end ? ClipTime.Format(end) : "End");

    public double SpeedAtTempo(double bpm) => LoopBeats is { } beats && OutSeconds is { } end
        ? (end - InSeconds) * (bpm / 60) / beats : Speed;

    public bool HasSameDecodeRange(ClipPlayback other) => InSeconds == other.InSeconds && OutSeconds == other.OutSeconds &&
        Mode == other.Mode && LoopFadeSeconds == other.LoopFadeSeconds && LoopBeats.HasValue == other.LoopBeats.HasValue &&
        Direction == other.Direction;
}

public static class ClipTime
{
    public static string Format(double seconds)
    {
        var milliseconds = (long)Math.Round(seconds * 1000);
        return FormattableString.Invariant($"{milliseconds / 3600000:00}:{milliseconds / 60000 % 60:00}:{milliseconds / 1000 % 60:00}.{milliseconds % 1000:000}");
    }
    public static bool TryParse(string? text, out double seconds)
    {
        seconds = 0;
        var parts = (text ?? "").Trim().Replace(',', '.').Split(':');
        if (parts.Length is < 1 or > 3) return false;
        for (var i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ||
                !double.IsFinite(value) || value < 0 || (i > 0 && value >= 60) || (i < parts.Length - 1 && value != Math.Floor(value))) return false;
            seconds = seconds * 60 + value;
        }
        return seconds <= ClipPlayback.MaximumSeconds;
    }
}

public sealed partial class MixerEngine
{
    public bool SetClipPlayback(Guid layerId, Guid clipId, ClipPlayback playback)
    {
        if (PerformanceLocked) return false;
        if (playback is null || !playback.IsValid || Find(layerId)?.Clips.FirstOrDefault(c => c?.Id == clipId) is not { } clip ||
            !ClipPlayback.Supports(clip.Kind)) return false;
        var before = clip.Playback;
        if (before == playback) return true;
        var poster=clip.PosterSeconds;
        var nextPoster=ClipPoster.IsValid(clip.Kind,playback,poster) ? poster : null;
        var points = clip.CuePoints;
        var nextPoints = points?.Inside(playback);
        void Apply(ClipPlayback value, double? image, ClipCuePoints? cues)
        {
            clip.Playback = value; clip.PosterSeconds = image; clip.CuePoints = cues;
            Changed?.Invoke(ChangeKind.ClipPlayback);
        }
        Apply(playback,nextPoster,nextPoints);
        RecordEdit("Clip range / playback", () => Apply(before,poster,points), () => Apply(playback,nextPoster,nextPoints));
        return true;
    }

    /// <summary>Apply a live beat preset to an existing beat loop, including under edit lock.</summary>
    public bool SetLiveClipBeatLength(Guid layerId, Guid clipId, int beats)
    {
        if (Project.Mode != SetMode.Vj || beats is not (4 or 8) ||
            Find(layerId)?.Clips.FirstOrDefault(c => c?.Id == clipId) is not { Playback: { IsValid: true, LoopBeats: not null } } clip ||
            !ClipPlayback.Supports(clip.Kind)) return false;
        if (clip.Playback.LoopBeats == beats) return true;

        clip.Playback = clip.Playback with { LoopBeats = beats };
        Changed?.Invoke(ChangeKind.ClipPlayback);
        return true;
    }

    // Called by the control owner after a decoder finishes. A stale completion
    // cannot stop a retriggered/replaced clip, and natural EOF preserves queued starts.
    public bool CompleteClipPlayback(Guid layerId, Guid clipId, long revision)
    {
        var layer = Find(layerId);
        if (Project.Mode == SetMode.Presentation || layer?.ActiveClip is not { } clip || clip.Id != clipId || layer.PlaybackRevision != revision || layer.Paused ||
            clip.Playback.Mode != ClipPlayMode.OnceClear) return false;
        layer.ActiveSlot = null; layer.Transition=null; Changed?.Invoke(ChangeKind.PlaybackCompleted); return true;
    }
}
