using System.Text.Json.Serialization;

namespace Fluxelier.Core;

public enum SetMode { Vj, Presentation }
public enum PlaylistAdvance { Default, Timed, ClipEnd }
public enum PlaylistPhase { Stopped, Preparing, Playing, Paused, Waiting, Blocked, Scheduled }

/// <summary>
/// The screen of a feed. Portrait is for a screen that Windows shows upright. A turned screen hangs upright while Windows still treats it
/// as landscape; right means clockwise, seen from the front.
/// </summary>
public enum FeedScreen { Landscape, Portrait, PortraitTurnedRight, PortraitTurnedLeft }

public sealed record PlaylistSettings(double StillSeconds = 8, TransitionStyle Transition = TransitionStyle.Dissolve,
    double TransitionSeconds = .75, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaySchedule? Schedule = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] FeedScreen Screen = FeedScreen.Landscape)
{
    public const double MinimumSeconds = .1;
    public const double MaximumTransitionSeconds = 10;
    public static PlaylistSettings Default { get; } = new();
    [JsonIgnore] public bool IsPortrait => Screen != FeedScreen.Landscape;

    public static bool Supports(SourceKind kind) => kind is SourceKind.Image or SourceKind.Video or SourceKind.Gif;
    internal static bool ValidSeconds(double seconds) => seconds is >= MinimumSeconds and <= ClipPlayback.MaximumSeconds;
    internal static bool ValidTransitionSeconds(double seconds) => seconds is >= 0 and <= MaximumTransitionSeconds;
    internal bool IsValid => ValidSeconds(StillSeconds) && Enum.IsDefined(Transition) && ValidTransitionSeconds(TransitionSeconds) &&
        Schedule?.IsValid != false && Enum.IsDefined(Screen);

    // Presentation clips make one pass. Timed video slides hold their last frame when the range ends early.
    public static ClipPlayback PlaybackFor(SetMode mode, ClipDefinition clip) =>
        mode == SetMode.Presentation && ClipPlayback.Supports(clip.Kind) &&
            (clip.Playback.Mode != ClipPlayMode.OnceHold || clip.Playback.Direction != ClipDirection.Forward)
            ? clip.Playback with { Mode = ClipPlayMode.OnceHold, LoopFadeSeconds = 0, LoopBeats = null, Direction = ClipDirection.Forward }
            : clip.Playback;
}

// The transition override describes the incoming slide.
public sealed record PlaylistItemSettings(PlaylistAdvance Advance = PlaylistAdvance.Default, double? Seconds = null,
    TransitionStyle? Transition = null, double? TransitionSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaySchedule? Schedule = null)
{
    internal bool IsValid(SourceKind kind) => PlaylistSettings.Supports(kind) && Enum.IsDefined(Advance) &&
        (Advance != PlaylistAdvance.ClipEnd || ClipPlayback.Supports(kind)) &&
        (Seconds is null || Advance == PlaylistAdvance.Timed && PlaylistSettings.ValidSeconds(Seconds.Value)) &&
        (Transition is null || Enum.IsDefined(Transition.Value)) &&
        (TransitionSeconds is null || PlaylistSettings.ValidTransitionSeconds(TransitionSeconds.Value)) && Schedule?.IsValid != false;
}

/// <param name="Error">Why the feed is blocked, or which slide it has left out.</param>
/// <param name="Resumes">When a feed without a slide for the present time continues.</param>
public readonly record struct PlaylistStatus(PlaylistPhase Phase, ClipDefinition? Current, ClipDefinition? Next, string? Error, DateTime? Resumes = null);
public readonly record struct PlaylistPreparation(bool Ready, string? Error = null);

/// <summary>Eligibility at a chosen local time. No references to live clips, decoders or playback requests.</summary>
public sealed record SlideScheduleCheck(string Name, PlaySchedule? Schedule, bool Eligible);
public sealed record FeedScheduleCheck(Guid FeedId, string Name, PlaySchedule? Schedule, bool Open,
    IReadOnlyList<SlideScheduleCheck> Slides, DateTime? Resumes);
