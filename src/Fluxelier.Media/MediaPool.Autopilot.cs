using System.Diagnostics;
using Fluxelier.Core;

namespace Fluxelier.Media;

public sealed partial class MediaPool
{
    private static bool IsDecoded(SourceKind kind) => kind is SourceKind.Image or SourceKind.Video or SourceKind.Gif;

    /// <summary>Time until the running pass of a layer ends. Null before its first frame or without a known end.</summary>
    public ClipPassTime? PassTime(LayerState layer) =>
        _sources.TryGetValue(layer.Id, out var entry) && ReferenceEquals(entry.Layer, layer) && entry.Revision == layer.PlaybackRevision &&
        entry.Source is { Error: null, FramesPublished: > 0 } decoder ? decoder.ReadPassTime() : null;

    /// <summary>Holds the first frame of the next clips in the extra decoder that cues and loop heads use as well.</summary>
    private void AdvanceAutopilot(MixerEngine engine)
    {
        if (!engine.AutopilotRunning && !_prepared.Values.Any(entry => entry.Autopilot)) return;
        var project = engine.Project;
        var targets = engine.AutopilotPreparations();
        foreach (var (id, entry) in _prepared.ToArray())
            if (entry.Autopilot && (!targets.Contains(entry.Target) || !entry.AppearsCurrent(project))) RemovePrepared(id);
        var now = Stopwatch.GetTimestamp();
        foreach (var target in targets)
        {
            var id = target.Layer.Id;
            if (_outgoing.ContainsKey(id) || _loops.TryGetValue(id, out var loop) && loop.Blending) continue;
            if (!_prepared.TryGetValue(id, out var entry))
            {
                RemoveLoop(id);
                _prepared[id] = entry = new(target, null, FileRevision.For(target.Clip)) { Autopilot = true };
            }
            if (entry is { Autopilot: true, Source: null, Revision.Exists: true } && IsDecoded(target.Clip.Kind) && FfmpegPath is not null &&
                TryReservePlaylistPreparation(id, now))
                _prepared[id] = entry with { Source = Create(target.Clip, project.Resolution, true, project.Mode, id) };
        }
        engine.AdvanceAutopilot(ReadAutopilotPreparation, Ended, PassTime);
    }

    private PlaylistPreparation ReadAutopilotPreparation(PreparedClipTarget target)
    {
        if (!_prepared.TryGetValue(target.Layer.Id, out var entry) || !ReferenceEquals(entry.Target, target)) return default;
        if (!entry.Revision.Exists) return new(false, "The media file is unavailable.");
        if (!IsDecoded(target.Clip.Kind)) return new(true);
        if (FfmpegPath is null) return new(false, "FFmpeg is unavailable.");
        return entry.Source?.Error is { } error ? new(false, error) : new(entry.Source?.Frame.Version > 0);
    }
}
