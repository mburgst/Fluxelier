using VideoMixer.Core;

namespace VideoMixer.Media;

public sealed partial class MediaPool
{
    private sealed record BeatSlice(PlaybackSource Entry, ClipPlayback Original, BeatLoopClock ParentClock, int Length);
    private readonly Dictionary<Guid,BeatSlice> _beatSlices = [];

    public int? BeatSliceLength(Guid layerId) => _beatSlices.TryGetValue(layerId,out var stage) ? stage.Length : null;

    public bool CanSliceBeatLoop(LayerState layer, ClipDefinition clip) =>
        _project?.Mode == SetMode.Vj && ReferenceEquals(layer.ActiveClip,clip) && clip.Playback.LoopBeats is not null &&
        layer is { Transition: null, SharedMediaTime: null } &&
        _sources.TryGetValue(layer.Id,out var source) && ReferenceEquals(source.Layer,layer) && source.Revision == layer.PlaybackRevision &&
        source.Source is { Error: null, ActiveBeatClock: not null } &&
        source.File == FileRevision.For(clip) && source.InputFile == FileRevision.ForPath(source.Source.InputPath);

    public bool SetBeatSlice(LayerState layer, ClipDefinition clip, int beats)
    {
        if (beats is not (1 or 2 or 4) || !CanSliceBeatLoop(layer,clip) ||
            clip.Playback is not { OutSeconds: { } outSeconds, LoopBeats: { } total } original || beats > total)
            return false;
        var entry = _sources[layer.Id];
        var existing = _beatSlices.GetValueOrDefault(layer.Id);
        if (existing?.Length == beats) return true;
        var clock = existing?.ParentClock ?? entry.Source.ActiveBeatClock!;
        var phase = Phase(clock);
        var size = beats/total;
        var start = Math.Min(Math.Floor(phase/size)*size,1-size);
        var duration = outSeconds-original.InSeconds;
        var slice = original with
        {
            InSeconds = original.InSeconds+start*duration,
            OutSeconds = original.InSeconds+(start+size)*duration,
            LoopBeats = beats
        };
        var from = entry.Source.Frame.Version;
        RemoveLoop(layer.Id);
        entry.Source.HoldLoopBoundary(false);
        if (!entry.Source.ChangeRangeAt(slice,slice.InSeconds)) return false;
        _beatSlices[layer.Id] = new(entry,original,clock,beats);
        layer.MarkMediaSeek(from);
        return true;
    }

    public bool ReleaseBeatSlice(LayerState layer)
    {
        if (!_beatSlices.Remove(layer.Id,out var roll) || !_sources.TryGetValue(layer.Id,out var entry) ||
            !ReferenceEquals(entry,roll.Entry) || !ReferenceEquals(entry.Clip,layer.ActiveClip)) return false;
        var authored = entry.Clip.Playback;
        var phase = Phase(roll.ParentClock);
        var start = authored.OutSeconds is { } end && roll.Original.HasSameDecodeRange(authored)
            ? authored.InSeconds+phase*(end-authored.InSeconds) : authored.InSeconds;
        var from = entry.Source.Frame.Version;
        if (!entry.Source.ChangeRangeAt(authored,start)) return false;
        layer.MarkMediaSeek(from);
        return true;
    }

    private static double Phase(BeatLoopClock clock)
    {
        var passes = clock.Read().Passes;
        return passes-Math.Floor(passes);
    }

    private bool KeepBeatSlice(PlaybackSource entry, ClipPlayback playback, double bpm)
    {
        if (!_beatSlices.TryGetValue(entry.Layer.Id,out var roll)) return false;
        if (!ReferenceEquals(entry,roll.Entry) || !roll.Original.HasSameDecodeRange(playback) || playback.LoopBeats is not { } beats)
        {
            _beatSlices.Remove(entry.Layer.Id);
            return false;
        }
        roll.ParentClock.SetTempo(bpm);
        roll.ParentClock.SetLoopBeats(beats);
        roll.ParentClock.SetPaused(entry.Layer.HoldsFrame);
        return true;
    }
}
