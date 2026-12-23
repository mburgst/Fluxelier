using System.Diagnostics;

namespace VideoMixer.Core;

public sealed partial class MixerEngine
{
    private const double PlaylistWaitSeconds = 15;
    private readonly Dictionary<Guid, PlaylistRun> _playlists = [];

    /// <summary>The feed chosen on this node when a set was activated. It belongs to the loaded set instance.</summary>
    public Guid? AssignedPlaylistFeed { get; private set; }

    public bool SetProjectMode(SetMode mode)
    {
        if (PerformanceLocked || !Enum.IsDefined(mode)) return false;
        var before = Project.Mode;
        if (before == mode) return true;
        void Apply(SetMode value)
        {
            ClearPlayback();
            AssignedPlaylistFeed = null;
            Project.Mode = value;
            Changed?.Invoke(ChangeKind.Structure);
        }
        Apply(mode);
        RecordEdit("Set mode", () => Apply(before), () => Apply(mode));
        return true;
    }

    public bool SetPlaylistDefaults(Guid layerId, PlaylistSettings settings)
    {
        if (PerformanceLocked || Project.Mode != SetMode.Presentation || settings is not { IsValid:true } || Find(layerId) is not { } layer)
            return false;
        var before = layer.Playlist;
        if (before == settings) return true;
        void Apply(PlaylistSettings value) { layer.Playlist = value; Changed?.Invoke(ChangeKind.PlaylistConfiguration); }
        Apply(settings);
        RecordEdit("Playlist defaults", () => Apply(before), () => Apply(settings));
        return true;
    }

    public bool SetPlaylistItem(Guid layerId, Guid clipId, PlaylistItemSettings? settings)
    {
        if (PerformanceLocked || Project.Mode != SetMode.Presentation ||
            Find(layerId)?.Clips.FirstOrDefault(c => c?.Id == clipId) is not { } clip ||
            !PlaylistSettings.Supports(clip.Kind) || settings?.IsValid(clip.Kind) == false)
            return false;
        var before = clip.Slide;
        if (before == settings) return true;
        void Apply(PlaylistItemSettings? value) { clip.Slide = value; Changed?.Invoke(ChangeKind.PlaylistConfiguration); }
        Apply(settings);
        RecordEdit("Playlist slide", () => Apply(before), () => Apply(settings));
        return true;
    }

    public bool CanPlayPlaylist(Guid layerId) => Project.Mode == SetMode.Presentation &&
        (AssignedPlaylistFeed is null || AssignedPlaylistFeed == layerId) && Find(layerId) is not null;

    /// <summary>Start a feed at its first slide or explicitly jump to a slide in the same row.</summary>
    public bool StartPlaylist(Guid layerId, Guid? clipId = null)
    {
        if (!CanPlayPlaylist(layerId) || Find(layerId) is not { } layer) return false;
        var clip = layer.Clips.FirstOrDefault(c => c is not null && PlaylistSettings.Supports(c.Kind) && (clipId is null || c.Id == clipId));
        if (clip is null) return false;
        if (!_playlists.TryGetValue(layerId, out var run)) _playlists[layerId] = run = new(layer);
        run.Request = run.Error is null && run.Pending is { } next && ReferenceEquals(next.Clip, clip) && next.IsCurrent(Project)
            ? next : new(Project, layer, clip);
        run.Pending = null;
        run.WaitingSince = null;
        run.Error = null;
        run.Phase = PlaylistPhase.Preparing;
        Changed?.Invoke(ChangeKind.PlaylistStatus);
        return true;
    }

    public PlaylistStatus ReadPlaylist(Guid layerId)
    {
        if (Find(layerId) is not { } layer || !CanPlayPlaylist(layerId)) return default;
        if (!_playlists.TryGetValue(layerId, out var run))
            return new(PlaylistPhase.Stopped, null, NextPlaylistClip(layer), null);
        return new(run.Phase, layer.ActiveClip, run.Request?.Clip ?? NextPlaylistClip(layer), run.Error);
    }

    public IReadOnlyList<PreparedClipTarget> PlaylistPreparations()
    {
        if (_playlists.Count == 0) return [];
        var targets = new List<PreparedClipTarget>(_playlists.Count);
        foreach (var run in _playlists.Values)
        {
            var layer = run.Layer;
            if (run.Error is not null || layer.Transition is not null) continue;
            if (run.Request is { } request)
            {
                if (!request.IsCurrent(Project)) continue;
                run.Pending = request;
            }
            else if (NextPlaylistClip(layer) is { } clip)
            {
                if (run.Pending is not { } current || !ReferenceEquals(current.Clip, clip) || !current.IsCurrent(Project))
                    run.Pending = new(Project, layer, clip);
            }
            else run.Pending = null;
            if (run.Pending is { } target) targets.Add(target);
        }
        return targets;
    }

    /// <summary>Single owner, one switch per feed per tick. Media readiness is sampled before changing playback.</summary>
    public void AdvancePlaylists(Func<PreparedClipTarget, PlaylistPreparation> preparation, Func<Guid, bool> ended,
        Func<Guid, string?> mediaError)
    {
        if (_playlists.Count == 0) return;
        var now = Transport.ReadTime().Seconds;
        var instant = Stopwatch.GetTimestamp();
        var started = false;
        var statusChanged = false;
        foreach (var run in _playlists.Values)
        {
            var before = run.Phase;
            started |= AdvancePlaylist(run, now, instant, preparation, ended, mediaError);
            statusChanged |= before != run.Phase;
        }
        if (started) Changed?.Invoke(ChangeKind.PlaybackCompleted);
        else if (statusChanged) Changed?.Invoke(ChangeKind.PlaylistStatus);
    }

    private bool AdvancePlaylist(PlaylistRun run, double now, long instant,
        Func<PreparedClipTarget, PlaylistPreparation> preparation, Func<Guid, bool> ended, Func<Guid, string?> mediaError)
    {
        var layer = run.Layer;
        if (run.Error is not null || layer.Transition is not null) return false;
        var current = layer.ActiveClip;
        if (run.Request is { } request && !request.IsCurrent(Project))
        {
            BlockPlaylist(run, "The selected slide changed. Select it again to start.");
            return false;
        }
        if (run.Request is null && current is not null)
        {
            if (layer.Paused) return false;
            if (mediaError(layer.Id) is { } error)
            {
                BlockPlaylist(run, error);
                return false;
            }
            if (!layer.PlaylistHolding && !SlideDue(current, layer, now - run.StartedAt, ended)) return false;
        }
        if (run.Pending is not { } target)
        {
            layer.HoldPlaylistFrame(false);
            run.WaitingSince = null;
            run.Phase = PlaylistPhase.Playing;
            return false;
        }
        var state = preparation(target);
        if (state.Error is { } failure)
        {
            BlockPlaylist(run, failure);
            return false;
        }
        if (!state.Ready)
        {
            run.WaitingSince ??= now;
            if (now - run.WaitingSince >= PlaylistWaitSeconds)
                BlockPlaylist(run, "The next slide did not produce a frame. Select a slide to try again.");
            else if (current is not null)
            {
                layer.HoldPlaylistFrame(true);
                run.Phase = PlaylistPhase.Waiting;
            }
            return false;
        }
        var incoming = target.Clip;
        var style = incoming.Slide?.Transition ?? layer.Playlist.Transition;
        var duration = incoming.Slide?.TransitionSeconds ?? layer.Playlist.TransitionSeconds;
        StartLayer(layer, incoming, instant, duration, style);
        run.Current = incoming;
        run.Request = run.Pending = null;
        run.StartedAt = now;
        run.PausedAt = run.WaitingSince = null;
        run.Phase = PlaylistPhase.Playing;
        return true;
    }

    private static bool SlideDue(ClipDefinition clip, LayerState layer, double elapsed, Func<Guid, bool> ended)
    {
        var advance = clip.Slide?.Advance ?? PlaylistAdvance.Default;
        var onePass = advance == PlaylistAdvance.ClipEnd || advance == PlaylistAdvance.Default && ClipPlayback.Supports(clip.Kind);
        return onePass ? ended(layer.Id) : elapsed >= (clip.Slide?.Seconds ?? layer.Playlist.StillSeconds);
    }

    private static ClipDefinition? NextPlaylistClip(LayerState layer)
    {
        var start = layer.ActiveSlot ?? -1;
        for (var step = 1; step <= layer.Clips.Count; step++)
        {
            var slot = (start + step) % layer.Clips.Count;
            if (layer.Clips[slot] is not { } clip || !PlaylistSettings.Supports(clip.Kind)) continue;
            // A row with a single still is already showing that still. A single video can wrap to itself.
            return slot == start && clip.Kind == SourceKind.Image ? null : clip;
        }
        return null;
    }

    private static void BlockPlaylist(PlaylistRun run, string error)
    {
        run.Error = error;
        run.Phase = PlaylistPhase.Blocked;
        run.Layer.HoldPlaylistFrame(run.Layer.ActiveClip is not null);
    }

    private void TogglePlaylistPause(LayerState layer)
    {
        if (!_playlists.TryGetValue(layer.Id, out var run)) return;
        var now = Transport.ReadTime().Seconds;
        layer.TogglePause();
        if (layer.Paused) run.PausedAt = now;
        else if (run.PausedAt is { } paused)
        {
            run.StartedAt += now - paused;
            if (run.WaitingSince is { } waiting) run.WaitingSince = waiting + now - paused;
            run.PausedAt = null;
        }
        if (run.Error is null)
            run.Phase = layer.Paused ? PlaylistPhase.Paused : layer.PlaylistHolding ? PlaylistPhase.Waiting : PlaylistPhase.Playing;
        Changed?.Invoke(ChangeKind.PlaybackCompleted);
    }

    private void StopPlaylist(LayerState layer)
    {
        if (!_playlists.Remove(layer.Id)) return;
        layer.ActiveSlot = null;
        layer.Transition = null;
        layer.HoldPlaylistFrame(false);
        Changed?.Invoke(ChangeKind.PlaybackCompleted);
    }

    private void RestartPlaylistTiming(LayerState layer)
    {
        if (!_playlists.TryGetValue(layer.Id, out var run)) return;
        run.StartedAt = Transport.ReadTime().Seconds;
        run.PausedAt = layer.Paused ? run.StartedAt : null;
        run.WaitingSince = null;
        layer.HoldPlaylistFrame(run.Error is not null);
    }

    private void MaintainPlaylists(ChangeKind kind)
    {
        if (kind != ChangeKind.Structure || _playlists.Count == 0) return;
        foreach (var run in _playlists.Values.ToArray())
        {
            var layer = run.Layer;
            if (ReferenceEquals(Find(layer.Id), layer) && (run.Current is null || ReferenceEquals(layer.ActiveClip, run.Current))) continue;
            layer.Transition = null;
            layer.HoldPlaylistFrame(false);
            _playlists.Remove(layer.Id);
        }
    }

    private sealed class PlaylistRun(LayerState layer)
    {
        public LayerState Layer { get; } = layer;
        public ClipDefinition? Current { get; set; }
        public PreparedClipTarget? Request { get; set; }
        public PreparedClipTarget? Pending { get; set; }
        public double StartedAt { get; set; }
        public double? WaitingSince { get; set; }
        public double? PausedAt { get; set; }
        public string? Error { get; set; }
        public PlaylistPhase Phase { get; set; }
    }
}
