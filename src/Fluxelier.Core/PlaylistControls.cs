using System.Diagnostics;

namespace Fluxelier.Core;

public sealed partial class MixerEngine
{
    private const double PlaylistWaitSeconds = 15, PlaylistRetrySeconds = 30;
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

    private DateTime LocalTime => _time.GetLocalNow().DateTime;
    private static bool IsScheduled(LayerState layer, ClipDefinition clip, DateTime time) =>
        layer.Playlist.Schedule?.IsActive(time) != false && clip.Slide?.Schedule?.IsActive(time) != false;

    /// <summary>Check automatic inclusion in playlist order, independently of manual starts and media readiness.</summary>
    public IReadOnlyList<FeedScheduleCheck> CheckPlaylistSchedules(DateTime local)
    {
        var result = new List<FeedScheduleCheck>();
        foreach (var layer in Project.Layers)
        {
            if (!CanPlayPlaylist(layer.Id)) continue;
            var schedule = layer.Playlist.Schedule;
            var slides = layer.Clips.OfType<ClipDefinition>().Where(clip => PlaylistSettings.Supports(clip.Kind))
                .Select(clip => new SlideScheduleCheck(clip.Name, clip.Slide?.Schedule, IsScheduled(layer, clip, local))).ToArray();
            result.Add(new(layer.Id, Project.NameOf(layer), schedule, schedule?.IsActive(local) != false, slides,
                slides.Length == 0 || slides.Any(slide => slide.Eligible) ? null : NextScheduledSlide(layer, local)));
        }
        return result;
    }

    /// <summary>
    /// Start a feed at its first slide or explicitly jump to a slide in the same row. A chosen slide appears once even outside its schedule.
    /// Without a slide for the present time the feed waits for the next one.
    /// </summary>
    public bool StartPlaylist(Guid layerId, Guid? clipId = null)
    {
        if (!CanPlayPlaylist(layerId) || Find(layerId) is not { } layer) return false;
        var slides = layer.Clips.OfType<ClipDefinition>().Where(c => PlaylistSettings.Supports(c.Kind) && (clipId is null || c.Id == clipId)).ToArray();
        if (slides.Length == 0) return false;
        var time = LocalTime;
        var clip = clipId is null ? slides.FirstOrDefault(slide => IsScheduled(layer, slide, time)) : slides[0];
        if (!_playlists.TryGetValue(layerId, out var run)) _playlists[layerId] = run = new(layer);
        run.Request = clip is null ? null : run.RetryAt is null && run.Pending is { } next && ReferenceEquals(next.Clip, clip) && next.IsCurrent(Project)
            ? next : new(Project, layer, clip);
        run.ByHand = clipId is not null;
        run.Pending = null;
        run.WaitingSince = null;
        run.Error = null;
        run.RetryAt = null;
        run.Retrying = false;
        run.Failed.Clear();
        run.Phase = clip is null ? PlaylistPhase.Scheduled : PlaylistPhase.Preparing;
        Changed?.Invoke(ChangeKind.PlaylistStatus);
        return true;
    }

    public PlaylistStatus ReadPlaylist(Guid layerId)
    {
        if (Find(layerId) is not { } layer || !CanPlayPlaylist(layerId)) return default;
        var time = LocalTime;
        if (!_playlists.TryGetValue(layerId, out var run))
            return new(PlaylistPhase.Stopped, null, NextPlaylistClip(layer, null, time), null);
        return new(run.Phase, layer.ActiveClip, run.Request?.Clip ?? NextPlaylistClip(layer, run, time), run.Error,
            run.Phase == PlaylistPhase.Scheduled ? NextScheduledSlide(layer, time) : null);
    }

    /// <summary>The next moment at which the feed and one of its slides may be shown.</summary>
    public static DateTime? NextScheduledSlide(LayerState layer, DateTime time)
    {
        DateTime? earliest = null;
        var feed = layer.Playlist.Schedule;
        foreach (var clip in layer.Clips)
        {
            if (clip is null || !PlaylistSettings.Supports(clip.Kind)) continue;
            // The later of both beginnings counts. A few rounds are enough to bring two weekly plans together.
            DateTime? moment = time;
            for (var round = 0; round < 60 && moment is { } at && !IsScheduled(layer, clip, at); round++)
                moment = feed?.IsActive(at) == false ? feed.NextStart(at) : clip.Slide!.Schedule!.NextStart(at);
            if (moment is { } found && IsScheduled(layer, clip, found) && !(found >= earliest)) earliest = found;
        }
        return earliest;
    }

    public IReadOnlyList<PreparedClipTarget> PlaylistPreparations()
    {
        if (_playlists.Count == 0) return [];
        var time = LocalTime;
        var targets = new List<PreparedClipTarget>(_playlists.Count);
        foreach (var run in _playlists.Values)
        {
            var layer = run.Layer;
            if (run.RetryAt is not null || layer.Transition is not null) continue;
            if (run.Request is { } request)
            {
                if (!request.IsCurrent(Project)) continue;
                run.Pending = request;
            }
            else if (NextPlaylistClip(layer, run, time) is { } clip)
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
        var time = LocalTime;
        var started = false;
        var statusChanged = false;
        foreach (var run in _playlists.Values)
        {
            var before = run.Phase;
            started |= AdvancePlaylist(run, now, instant, time, preparation, ended, mediaError);
            statusChanged |= before != run.Phase;
        }
        if (started) Changed?.Invoke(ChangeKind.PlaybackCompleted);
        else if (statusChanged) Changed?.Invoke(ChangeKind.PlaylistStatus);
    }

    /// <returns>True if the picture of the feed has changed.</returns>
    private bool AdvancePlaylist(PlaylistRun run, double now, long instant, DateTime time,
        Func<PreparedClipTarget, PlaylistPreparation> preparation, Func<Guid, bool> ended, Func<Guid, string?> mediaError)
    {
        var layer = run.Layer;
        if (run.RetryAt is { } retry)
        {
            if (now < retry) return false;
            // The file can be back, for example on a network drive.
            run.RetryAt = null;
            run.Error = null;
            run.Retrying = true;
            run.Failed.Clear();
            run.Phase = PlaylistPhase.Waiting;
            return false;
        }
        if (layer.Transition is not null) return false;
        if (run.Failed.Count > 0)
        {
            foreach (var (id, until) in run.Failed) if (now >= until) run.Failed.Remove(id);
            if (run.Failed.Count == 0) run.Error = null;
        }
        var current = layer.ActiveClip;
        if (run.Request is { } request && !request.IsCurrent(Project))
        {
            BlockPlaylist(run, now, "The selected slide changed. Select it again to start.");
            return false;
        }
        var expired = false;
        if (run.Request is null && current is not null)
        {
            if (layer.Paused) return false;
            expired = !run.Forced && !IsScheduled(layer, current, time);
            if (mediaError(layer.Id) is { } error)
            {
                if (!run.Retrying && !run.Failed.ContainsKey(current.Id)) return LeaveOut(run, current, now, time, error);
            }
            else if (!expired && !layer.PlaylistHolding && !SlideDue(current, layer, now - run.StartedAt, ended)) return false;
        }
        if (run.Pending is not { } target)
        {
            run.WaitingSince = null;
            layer.HoldPlaylistFrame(false);
            if (current is not null && !expired)
            {
                run.Phase = PlaylistPhase.Playing;
                return false;
            }
            // Nothing is planned for now. An empty picture is better than an offer that has ended.
            run.Phase = PlaylistPhase.Scheduled;
            run.Current = null;
            layer.ActiveSlot = null;
            return current is not null;
        }
        var state = preparation(target);
        if (state.Error is { } failure) return LeaveOut(run, target.Clip, now, time, failure);
        if (!state.Ready)
        {
            run.WaitingSince ??= now;
            if (now - run.WaitingSince >= PlaylistWaitSeconds)
                return LeaveOut(run, target.Clip, now, time, "The next slide did not produce a frame.");
            if (current is not null)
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
        // A slide that was chosen by hand outside its schedule stays for its normal time.
        run.Forced = run.ByHand && !IsScheduled(layer, incoming, time);
        run.ByHand = run.Retrying = false;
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

    private static ClipDefinition? NextPlaylistClip(LayerState layer, PlaylistRun? run, DateTime time)
    {
        if (layer.Playlist.Schedule?.IsActive(time) == false) return null;
        var start = layer.ActiveSlot ?? -1;
        for (var step = 1; step <= layer.Clips.Count; step++)
        {
            var slot = (start + step) % layer.Clips.Count;
            if (layer.Clips[slot] is not { } clip || !PlaylistSettings.Supports(clip.Kind) || clip.Slide?.Schedule?.IsActive(time) == false ||
                run?.Failed.ContainsKey(clip.Id) == true) continue;
            // A row with a single still is already showing that still. A single video can wrap to itself.
            return slot == start && clip.Kind == SourceKind.Image ? null : clip;
        }
        return null;
    }

    /// <summary>A feed without an operator goes on with its other slides. The broken one gets another chance later.</summary>
    private static bool LeaveOut(PlaylistRun run, ClipDefinition clip, double now, DateTime time, string error)
    {
        run.Failed[clip.Id] = now + PlaylistRetrySeconds;
        run.Retrying = false;
        if (run.ByHand || NextPlaylistClip(run.Layer, run, time) is not { } next || ReferenceEquals(next, run.Layer.ActiveClip))
        {
            BlockPlaylist(run, now, error);
            return false;
        }
        run.Error = $"Left out: {clip.Name} · {error}";
        run.Request = run.Pending = null;
        run.WaitingSince = null;
        return false;
    }

    private static void BlockPlaylist(PlaylistRun run, double now, string error)
    {
        run.Error = error;
        run.RetryAt = now + PlaylistRetrySeconds;
        run.Request = run.Pending = null;
        run.ByHand = false;
        run.WaitingSince = null;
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
        if (run.RetryAt is null)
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
        layer.HoldPlaylistFrame(run.RetryAt is not null);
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
        /// <summary>Slides that could not be opened, and when they get another chance.</summary>
        public Dictionary<Guid, double> Failed { get; } = [];
        public string? Error { get; set; }
        /// <summary>Set while the feed is blocked.</summary>
        public double? RetryAt { get; set; }
        public bool Retrying { get; set; }
        /// <summary>The requested slide was chosen by the user.</summary>
        public bool ByHand { get; set; }
        /// <summary>The running slide was chosen by the user outside its schedule.</summary>
        public bool Forced { get; set; }
        public PlaylistPhase Phase { get; set; }
    }
}
