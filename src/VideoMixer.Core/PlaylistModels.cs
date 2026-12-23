namespace VideoMixer.Core;

public enum SetMode { Vj, Presentation }
public enum PlaylistAdvance { Default, Timed, ClipEnd }
public enum PlaylistTransition { Cut, Dissolve, Wipe, Push }
public enum PlaylistPhase { Stopped, Preparing, Playing, Paused, Waiting, Blocked }

public sealed record PlaylistSettings(double StillSeconds = 8, PlaylistTransition Transition = PlaylistTransition.Dissolve,
    double TransitionSeconds = .75)
{
    public const double MinimumSeconds = .1;
    public const double MaximumTransitionSeconds = 10;
    public static PlaylistSettings Default { get; } = new();

    public static bool Supports(SourceKind kind) => kind is SourceKind.Image or SourceKind.Video or SourceKind.Gif;
    internal static bool ValidSeconds(double seconds) => seconds is >= MinimumSeconds and <= ClipPlayback.MaximumSeconds;
    internal static bool ValidTransitionSeconds(double seconds) => seconds is >= 0 and <= MaximumTransitionSeconds;
    internal bool IsValid => ValidSeconds(StillSeconds) && Enum.IsDefined(Transition) && ValidTransitionSeconds(TransitionSeconds);

    // Presentation clips make one pass. Timed video slides hold their last frame when the range ends early.
    public static ClipPlayback PlaybackFor(SetMode mode, ClipDefinition clip) =>
        mode == SetMode.Presentation && ClipPlayback.Supports(clip.Kind) &&
            (clip.Playback.Mode != ClipPlayMode.OnceHold || clip.Playback.Direction != ClipDirection.Forward)
            ? clip.Playback with { Mode = ClipPlayMode.OnceHold, LoopFadeSeconds = 0, LoopBeats = null, Direction = ClipDirection.Forward }
            : clip.Playback;
}

// The transition override describes the incoming slide.
public sealed record PlaylistItemSettings(PlaylistAdvance Advance = PlaylistAdvance.Default, double? Seconds = null,
    PlaylistTransition? Transition = null, double? TransitionSeconds = null)
{
    internal bool IsValid(SourceKind kind) => PlaylistSettings.Supports(kind) && Enum.IsDefined(Advance) &&
        (Advance != PlaylistAdvance.ClipEnd || ClipPlayback.Supports(kind)) &&
        (Seconds is null || Advance == PlaylistAdvance.Timed && PlaylistSettings.ValidSeconds(Seconds.Value)) &&
        (Transition is null || Enum.IsDefined(Transition.Value)) &&
        (TransitionSeconds is null || PlaylistSettings.ValidTransitionSeconds(TransitionSeconds.Value));
}

public readonly record struct PlaylistStatus(PlaylistPhase Phase, ClipDefinition? Current, ClipDefinition? Next, string? Error);
public readonly record struct PlaylistPreparation(bool Ready, string? Error = null);
