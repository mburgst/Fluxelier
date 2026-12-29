namespace Fluxelier.Core;

public sealed partial class MixerEngine
{
    // A group pause owns only the current playback. Restarting or touching the
    // individual pause control releases that layer, even if it is paused again.
    public int GroupPausedCount => Project.Mode == SetMode.Vj ? Project.Layers.Count(layer => layer.PausedTogether) : 0;
    public bool CanPauseClips => Project.Mode == SetMode.Vj && Project.Layers.Any(CanPauseTogether);

    private static bool CanPauseTogether(LayerState layer) => !layer.Paused && layer.SharedMediaTime is null &&
        layer.ActiveClip is { } clip && !clip.Kind.IsLiveInput();

    /// <summary>Pause current local VJ clips or release only the remaining group. Never relaunch a clip.</summary>
    public int ToggleGroupPause()
    {
        if (Project.Mode != SetMode.Vj) return 0;
        var resume = GroupPausedCount > 0;
        var count = 0;
        foreach (var layer in Project.Layers)
        {
            if (resume ? !layer.PausedTogether : !CanPauseTogether(layer)) continue;
            if (resume) layer.TogglePause();
            else layer.PauseTogether();
            count++;
        }
        if (count == 0) return 0;
        if (!resume)
        {
            // Drop scheduled starts. A cue prepared without Go can stay ready.
            _queued.Clear();
            if (CueQueued || FollowActive) CancelCue();
        }
        // One media sync, with no edit, project revision or dirty mark.
        Changed?.Invoke(ChangeKind.PlaybackCompleted);
        return count;
    }
}
