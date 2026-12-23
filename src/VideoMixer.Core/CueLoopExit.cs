namespace VideoMixer.Core;

public sealed partial class MixerEngine
{
    private sealed record LoopExit(CueLaunchPlan Cue, LayerState Layer, ClipDefinition Clip, ClipPlayback Playback,
        long Revision, long Pass, string Source);
    private LoopExit? _loopExit;
    public Func<LayerState, long?>? ReadLoopPass { get; set; }

    public bool CanGoCueAfterLoop(Guid layerId) =>
        !CueQueued && !IsRecordingGesture && PreparedCue is { } cue && cue.IsCurrent(this) &&
        cue.Clips.Any(target => target.Layer.Id == layerId) &&
        Find(layerId) is { Paused: false, SharedMediaTime: null, ActiveClip: { } clip } layer &&
        CanTrackLoop(clip) && !_queued.ContainsKey(layerId) &&
        CueReady?.Invoke(cue) != false && ReadLoopPass?.Invoke(layer) is not null;

    public bool GoCueAfterLoop(Guid layerId)
    {
        if (!CanGoCueAfterLoop(layerId) || PreparedCue is not { } cue ||
            Find(layerId) is not { ActiveClip: { } clip } layer || ReadLoopPass?.Invoke(layer) is not { } pass) return false;
        _follow = null;
        foreach (var target in cue.Clips) _queued.Remove(target.Layer.Id);
        _loopExit = new(cue, layer, clip, clip.Playback, layer.PlaybackRevision, pass, clip.Source);
        CueStatus = $"Queued after loop · {layer.Name} → {cue.Cue.Name}";
        Changed?.Invoke(ChangeKind.Transport);
        return true;
    }

    private static bool CanTrackLoop(ClipDefinition clip) =>
        ClipPlayback.Supports(clip.Kind) && clip.Playback is { Mode: ClipPlayMode.Loop, LoopFadeSeconds: 0, Direction: not ClipDirection.PingPong } range &&
        (range.OutSeconds is not null || range.InSeconds > 0);

    private void AdvanceLoopExit()
    {
        if (_loopExit is not { } exit) return;
        var layer = exit.Layer;
        if (!ReferenceEquals(PreparedCue, exit.Cue) || !exit.Cue.IsCurrent(this) || IsRecordingGesture ||
            !ReferenceEquals(Find(layer.Id), layer) || !ReferenceEquals(layer.ActiveClip, exit.Clip) ||
            layer.PlaybackRevision != exit.Revision || layer.Paused || layer.SharedMediaTime is not null ||
            exit.Clip.Source != exit.Source || !exit.Playback.HasSameDecodeRange(exit.Clip.Playback) ||
            ReadLoopPass?.Invoke(layer) is not { } pass || pass < exit.Pass)
        {
            CancelCue();
            CueStatus = "Go after loop stopped · the running loop or prepared cue changed.";
            return;
        }
        if (pass > exit.Pass) CommitCue(exit.Cue);
    }
}
