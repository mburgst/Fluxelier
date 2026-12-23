using System.Diagnostics;
using VideoMixer.Core;

namespace VideoMixer.Media;

public sealed partial class MediaPool
{
    private static readonly long PlaylistPreparationInterval = Stopwatch.Frequency * 40 / 1000;
    private long _nextPlaylistPreparation;

    private IEnumerable<Task> PlaylistRetirements(Guid? feed) => _retiring
        .Where(retirement => feed is null || retirement.Feed is null || retirement.Feed == feed ||
            retirement.Generation != _mediaGeneration)
        .Select(retirement => retirement.Completion);

    private bool TryReservePlaylistPreparation(Guid feed, long now)
    {
        if (now < _nextPlaylistPreparation || !HasCleanupRoom || PlaylistRetirements(feed).Any(task => !task.IsCompleted))
            return false;
        // Spread cold process starts and frame allocation across owner ticks. A feed can
        // prepare after its own outgoing decoder has stopped, while other feeds retire.
        _nextPlaylistPreparation = now + PlaylistPreparationInterval;
        return true;
    }

    public (ClipDefinition Clip, VideoFrame Frame)? PreparedPresentationFrame(Guid layerId) =>
        _mode == SetMode.Presentation && _prepared.TryGetValue(layerId, out var entry) &&
        entry.Source is { Error: null, Frame.Version: > 0 } decoder ? (entry.Target.Clip, decoder.Frame) : null;

    private void CompletePlaylistPlayback(MixerEngine engine)
    {
        var project = engine.Project;
        if (!ReferenceEquals(project, _project) || _mode != project.Mode ||
            FfmpegPath is not null && HasCleanupRoom && project.Layers.Any(l =>
                l.ActiveClip is { } clip && PlaylistSettings.Supports(clip.Kind) && !_sources.ContainsKey(l.Id)))
            Synchronize(project);
        var targets = engine.PlaylistPreparations();
        foreach (var id in _prepared.Keys.ToArray())
            if (!targets.Any(t => ReferenceEquals(t, _prepared[id].Target))) RemovePrepared(id);
        var now = Stopwatch.GetTimestamp();
        foreach (var target in targets)
        {
            var id = target.Layer.Id;
            if (!_prepared.TryGetValue(id, out var entry))
                _prepared[id] = entry = new(target, null, FileRevision.For(target.Clip));
            if (entry.Source is null && entry.Revision.Exists && FfmpegPath is not null && TryReservePlaylistPreparation(id, now))
                _prepared[id] = entry with { Source = Create(target.Clip, project.Resolution, true, project.Mode, id) };
        }
        engine.AdvancePlaylists(ReadPlaylistPreparation, Ended, ErrorFor);
        foreach (var entry in _sources.Values) entry.Source.SetPaused(entry.Layer.HoldsFrame);
        AdvanceHandCutout(project);
        AdvancePersonMatte(project);
    }

    private PlaylistPreparation ReadPlaylistPreparation(PreparedClipTarget target)
    {
        if (FfmpegPath is null) return new(false, "FFmpeg is unavailable. Set up FFmpeg and restart Fluxelier.");
        if (!_prepared.TryGetValue(target.Layer.Id, out var entry) || !ReferenceEquals(entry.Target, target)) return default;
        if (!entry.Revision.Exists) return new(false, "The next slide's media file is unavailable.");
        if (entry.Source?.Error is { } error) return new(false, error);
        if (entry.Source?.Frame.Version is not > 0) return default;
        return entry.Current(target.Project) ? new(true) : new(false, "The next slide's media changed. Select the slide again.");
    }
}
