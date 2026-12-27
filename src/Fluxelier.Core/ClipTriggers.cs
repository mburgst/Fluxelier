namespace Fluxelier.Core;

/// <summary>What a direct launch does. Columns, cues and the autopilot always start a clip normally.</summary>
public enum ClipTrigger { Normal, Hold, Toggle }

public sealed partial class MixerEngine
{
    // The bank or the mapping can change while a pad is down. Its release still belongs to the clip it has started.
    private readonly Dictionary<MidiControlKey, ControlTarget> _heldClips = [];

    public bool SetClipTrigger(Guid layerId, IReadOnlyCollection<Guid> clipIds, ClipTrigger trigger)
    {
        if (PerformanceLocked || !Enum.IsDefined(trigger) || Find(layerId) is not { } layer) return false;
        var clips = layer.Clips.OfType<ClipDefinition>().Where(clip => clipIds.Contains(clip.Id) && clip.Trigger != trigger).ToArray();
        if (clips.Length == 0) return false;
        var before = clips.Select(clip => clip.Trigger).ToArray();
        void Apply(Func<int, ClipTrigger> value)
        {
            for (var i = 0; i < clips.Length; i++) clips[i].Trigger = value(i);
            Changed?.Invoke(ChangeKind.ShowConfiguration);
        }
        Apply(_ => trigger);
        RecordEdit("Clip start", () => Apply(i => before[i]), () => Apply(_ => trigger));
        return true;
    }

    private void PressClip(LayerState layer, ClipDefinition clip)
    {
        var queued = _queued.GetValueOrDefault(layer.Id);
        if (clip.Trigger != ClipTrigger.Toggle || queued?.ClipId != clip.Id && (queued is not null || !ReferenceEquals(layer.ActiveClip, clip)))
        {
            // The hand on the key sets the timing of a held clip, so the launch grid does not delay it.
            RequestLaunches([(layer, clip)], immediate: clip.Trigger == ClipTrigger.Hold);
        }
        else if (queued is not null)
        {
            _queued.Remove(layer.Id);
            Changed?.Invoke(ChangeKind.Transport);
        }
        else Execute(new(ControlAction.StopLayer, layer.Id));
    }

    private void ReleaseClip(LayerState layer, ClipDefinition clip)
    {
        if (clip.Trigger != ClipTrigger.Hold || !ReferenceEquals(layer.ActiveClip, clip)) return;
        if (FollowActive) CancelCue();
        layer.ActiveSlot = null;
        layer.Transition = null;
        Changed?.Invoke(ChangeKind.Playback);
    }

    private void ReleaseHeldClips()
    {
        if (_heldClips.Count == 0) return;
        var held = _heldClips.Values.ToArray();
        _heldClips.Clear();
        foreach (var target in held) Execute(target, 0);
    }
}
