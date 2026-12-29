using System.Collections.Immutable;
using System.Diagnostics;

namespace Fluxelier.Core;

public enum AutopilotOrder { Shuffle, Random, Forward, Backward }
public enum AutopilotClock { Beats, Seconds, ClipEnd, Passes }

/// <summary>With ClipEnd the length is the shortest time in seconds. Passes counts traversals of the active range.</summary>
public sealed record AutopilotPlan(AutopilotOrder Order = AutopilotOrder.Shuffle, AutopilotClock Clock = AutopilotClock.Beats, double Length = 16)
{
    public const double MaximumBeats = 4096, MaximumSeconds = 24 * 60 * 60;
    public const int MaximumPasses = 64, PassFallbackSeconds = 10;
    public static double MaximumFor(AutopilotClock clock) => clock switch
    {
        AutopilotClock.Beats => MaximumBeats,
        AutopilotClock.Passes => MaximumPasses,
        _ => MaximumSeconds
    };
    internal bool IsValid => Enum.IsDefined(Order) && Enum.IsDefined(Clock) && Length >= 1 && Length <= MaximumFor(Clock) &&
        (Clock is not (AutopilotClock.Beats or AutopilotClock.Passes) || Length == Math.Floor(Length));
}

/// <summary>The plan of a set. Layers can follow one of their own, unless whole columns change together.</summary>
public sealed record AutopilotSettings(AutopilotPlan Plan, bool WholeColumns = false)
{
    public static AutopilotSettings Default { get; } = new(new AutopilotPlan());
    // The clips of a column end at different times.
    internal bool IsValid => Plan is { IsValid: true } && (!WholeColumns || Plan.Clock is AutopilotClock.Beats or AutopilotClock.Seconds);
}

/// <summary>Seconds until the running pass of a clip ends, and the length of a whole pass, both at the present speed.</summary>
public readonly record struct ClipPassTime(double Remaining, double Length, bool Backwards = false)
{
    /// <summary>Zero-based pass of the running decoder, including any transferred loop heads.</summary>
    public long Index { get; init; }
    /// <summary>Where the picture is between In and Out, from 0 to 1.</summary>
    public double Place => Length > 0 ? Math.Clamp(Backwards ? Remaining / Length : 1 - Remaining / Length, 0, 1) : 0;
}

/// <param name="Next">The clip that follows on this layer.</param>
/// <param name="Remaining">Beats or seconds until the change. Null while it is unknown or the autopilot leaves the layer alone.</param>
public readonly record struct AutopilotStatus(bool Active, ClipDefinition? Next, double? Remaining, bool InBeats, string? Note)
{
    /// <summary>One-based pass, or zero when there is no measured pass to show.</summary>
    public int Pass { get; init; }
    public int TotalPasses { get; init; }
}

/// <summary>
/// Launches clips without an operator. Whether it runs belongs to the application, never to a saved set or its history.
/// A launch by hand always wins, and the time counts again from there.
/// </summary>
public sealed partial class MixerEngine
{
    private const double AutopilotPreparationSeconds = 4, AutopilotRetrySeconds = 30, AutopilotIdleSeconds = 1, UnknownClipEndSeconds = 10;
    private readonly List<AutopilotRun> _autopilot = [];
    private long _columnRevision;
    public bool AutopilotRunning { get; private set; }
    /// <summary>Chooses clips and transitions. Tests replace it with a fixed sequence.</summary>
    public Random RandomSource { get; init; } = Random.Shared;
    /// <summary>The column that was launched last, by hand or by the autopilot.</summary>
    public int? CurrentColumn { get; private set; }

    public bool SetAutopilot(AutopilotSettings settings)
    {
        if (PerformanceLocked || settings is not { IsValid: true }) return false;
        var before = Project.Autopilot;
        if (before == settings) return true;
        void Apply(AutopilotSettings value) { Project.Autopilot = value; Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(settings);
        RecordEdit("Autopilot", () => Apply(before), () => Apply(settings));
        return true;
    }

    /// <summary>Without a plan of its own the layer follows the set.</summary>
    public bool SetLayerAutopilot(Guid layerId, AutopilotPlan? plan)
    {
        if (PerformanceLocked || plan?.IsValid == false || Find(layerId) is not { } layer) return false;
        var before = layer.Autopilot;
        if (before == plan) return true;
        void Apply(AutopilotPlan? value) { layer.Autopilot = value; Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(plan);
        RecordEdit("Layer autopilot", () => Apply(before), () => Apply(plan));
        return true;
    }

    public bool SetClipAutopilot(Guid layerId, IReadOnlyCollection<Guid> clipIds, bool included)
    {
        if (PerformanceLocked || Find(layerId) is not { } layer) return false;
        var clips = layer.Clips.OfType<ClipDefinition>().Where(clip => clipIds.Contains(clip.Id) && clip.SkipAutopilot == included).ToArray();
        if (clips.Length == 0) return false;
        void Apply(bool skip) { foreach (var clip in clips) clip.SkipAutopilot = skip; Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(!included);
        RecordEdit(included ? "Include in autopilot" : "Leave out of autopilot", () => Apply(included), () => Apply(!included));
        return true;
    }

    /// <summary>A live control like Mute: it works under edit lock and has no place in the history.</summary>
    public void ToggleLayerAutopilot(Guid layerId)
    {
        if (Find(layerId) is not { } layer) return;
        layer.SkipAutopilot = !layer.SkipAutopilot;
        Changed?.Invoke(ChangeKind.Parameter);
    }

    /// <summary>Whether there is another clip or column to change to.</summary>
    public bool CanRunAutopilot => Project.Mode == SetMode.Vj && (Project.Autopilot.WholeColumns
        ? AutopilotColumns(null).Any(column => column != CurrentColumn)
        : Project.Layers.Any(layer => !layer.SkipAutopilot && AutopilotSlots(layer, null).Any(slot => slot != layer.ActiveSlot)));

    public bool SetAutopilotRunning(bool running)
    {
        if (AutopilotRunning == running) return true;
        if (running && !CanRunAutopilot) return false;
        AutopilotRunning = running;
        _autopilot.Clear();
        Changed?.Invoke(ChangeKind.Transport);
        return true;
    }

    /// <summary>Makes the next change now, on the launch grid like a launch by hand.</summary>
    public bool AdvanceAutopilotNow(Guid? layerId = null)
    {
        var changed = false;
        foreach (var run in _autopilot)
        {
            if (run.Next.IsEmpty || run.Held || run.Suspended || layerId is not null && run.Layer is not null && run.Layer.Id != layerId) continue;
            run.LaunchBeat = Transport.NextBoundary(Project.LaunchQuantization);
            changed = true;
        }
        if (changed) Changed?.Invoke(ChangeKind.Transport);
        return changed;
    }

    public AutopilotStatus ReadAutopilot(Guid layerId)
    {
        if (!AutopilotRunning || Find(layerId) is not { } layer) return default;
        foreach (var run in _autopilot)
        {
            if (run.Layer is null ? layer.IgnoreColumnLaunch : !ReferenceEquals(run.Layer, layer)) continue;
            if (run.Error is { } error) return new(true, null, null, false, error);
            if (run.Suspended) return new(true, null, null, false, "Stopped by hand · launch a clip to continue");
            if (run.RetryAt is not null) return new(true, null, null, false, "There is no other clip for the autopilot");
            ClipDefinition? next = null;
            foreach (var target in run.Next) if (ReferenceEquals(target.Layer, layer) && EligibleNext(run, target)) next = target.Clip;
            if (run.Held) return new(true, next, null, false, "Waiting for a cue, a queued launch or the end of a pause");
            return new(true, next, next is null ? null : run.Remaining is { } left ? Math.Max(0, left) : null, run.InBeats, null)
            {
                Pass = run.Pass,
                TotalPasses = run.Plan.Clock == AutopilotClock.Passes && run.LaunchBeat is null
                    ? layer.ActiveClip?.Playback.Mode == ClipPlayMode.Loop ? (int)run.Plan.Length : 1 : 0
            };
        }
        return default;
    }

    /// <summary>Clips whose first frame should be ready soon.</summary>
    public IReadOnlyList<PreparedClipTarget> AutopilotPreparations()
    {
        if (!AutopilotRunning || _autopilot.Count == 0) return [];
        var targets = new List<PreparedClipTarget>(_autopilot.Count);
        foreach (var run in _autopilot)
        {
            if (run.Held || run.Suspended || run.Next.IsEmpty) continue;
            var seconds = run.InBeats ? run.Remaining * 60 / Transport.Bpm : run.Remaining;
            if (run.LaunchBeat is not null || seconds <= AutopilotPreparationSeconds)
                targets.AddRange(run.Next.Where(target => EligibleNext(run, target) && target.Clip.Kind != SourceKind.Patch &&
                    target.Layer.Transition is null && !KeepsPicture(target.Layer)));
        }
        return targets;
    }

    /// <summary>Called by the single control owner. At most one change per run and tick. Missed changes are not caught up.</summary>
    public void AdvanceAutopilot(Func<PreparedClipTarget, PlaylistPreparation> preparation, Func<Guid, bool> ended,
        Func<LayerState, ClipPassTime?> passTime)
    {
        if (!AutopilotRunning) return;
        SynchronizeAutopilotRuns();
        var started = false;
        var changed = false;
        var groupPaused = GroupPausedCount > 0;
        foreach (var run in _autopilot)
        {
            if (HoldAutopilot(run, groupPaused)) continue;
            // The operator may have protected a clip after its next tile was chosen or prepared.
            if (run.Next.Any(target => !EligibleNext(run, target)))
            {
                run.Next = [.. run.Next.Where(target => EligibleNext(run, target))];
                changed = true;
            }
            if (run.Next.IsEmpty || run.Next.Any(target => !target.IsCurrent(Project)))
            {
                if (!ChooseNext(run)) continue;
                changed = true;
            }
            started |= AdvanceAutopilotRun(run, preparation, ended, passTime);
        }
        if (started) Changed?.Invoke(ChangeKind.PlaybackCompleted);
        else if (changed) Changed?.Invoke(ChangeKind.Transport);
    }

    private void SynchronizeAutopilotRuns()
    {
        var settings = Project.Autopilot;
        _autopilot.RemoveAll(run => run.Layer is null ? !settings.WholeColumns
            : settings.WholeColumns || run.Layer.SkipAutopilot || !ReferenceEquals(Find(run.Layer.Id), run.Layer));
        if (settings.WholeColumns)
        {
            if (_autopilot.Count == 0) AddAutopilotRun(null, settings.Plan);
        }
        else foreach (var layer in Project.Layers)
            if (!layer.SkipAutopilot && !_autopilot.Any(run => ReferenceEquals(run.Layer, layer)))
                AddAutopilotRun(layer, layer.Autopilot ?? settings.Plan);
        foreach (var run in _autopilot)
        {
            var plan = run.Layer?.Autopilot ?? settings.Plan;
            if (run.Plan == plan) continue;
            run.Plan = plan;
            run.Next = [];
            run.Bag.Clear();
            ArmAutopilot(run);
        }
    }

    private void AddAutopilotRun(LayerState? layer, AutopilotPlan plan)
    {
        var run = new AutopilotRun(layer, plan);
        ArmAutopilot(run);
        // Something is visible at once. An empty layer does not wait for a whole round.
        if (layer is not null ? layer.ActiveClip is null : CurrentColumn is null) run.LaunchBeat = Transport.NextBoundary(Project.LaunchQuantization);
        _autopilot.Add(run);
    }

    private void ArmAutopilot(AutopilotRun run, bool resume = false)
    {
        var (beat, seconds) = Transport.ReadTime();
        run.Revision = RevisionOf(run);
        run.LaunchBeat = null;
        run.LastEndPass = null;
        if (!resume)
        {
            run.FirstPass = null;
            run.Pass = 0;
        }
        // Changes fall on multiples of the length, so layers with the same length change together, on the bar.
        // A clip launched by hand shortly before such a point stays for the round after it.
        var length = run.Plan.Length;
        run.Due = run.Plan.Clock switch
        {
            AutopilotClock.Beats => Transport.RoundAt(beat + length / 2, length),
            AutopilotClock.Passes => seconds + AutopilotPlan.PassFallbackSeconds,
            _ => seconds + length
        };
        run.InBeats = run.Plan.Clock == AutopilotClock.Beats;
        run.Remaining = run.Plan.Clock switch { AutopilotClock.Beats => run.Due - beat, AutopilotClock.Seconds => length, _ => null };
    }

    private long RevisionOf(AutopilotRun run) => run.Layer?.PlaybackRevision ?? _columnRevision;

    private bool HoldAutopilot(AutopilotRun run, bool groupPaused)
    {
        if (run.Revision != RevisionOf(run))
        {
            // Launched by hand, by a cue or from a controller. The order continues from there.
            run.Suspended = false;
            run.Next = [];
            if ((run.Layer is null ? CurrentColumn : run.Layer.ActiveSlot) is { } slot) run.Bag.Remove(slot);
            ArmAutopilot(run);
        }
        var held = false;
        if (run.Layer is { } layer) held = KeepsPicture(layer) || OperatorOwns(layer);
        else foreach (var row in Project.Layers) held |= !row.IgnoreColumnLaunch && OperatorOwns(row);
        held |= groupPaused;
        if (run.Held && !held) ArmAutopilot(run, resume: true);
        run.Held = held;
        if (run.RetryAt is { } retry && Transport.ReadTime().Seconds >= retry)
        {
            run.RetryAt = null;
            run.Error = null;
            run.Failed.Clear();
        }
        return held || run.Suspended || run.RetryAt is not null;
    }

    /// <summary>A paused layer keeps its picture when the column changes.</summary>
    private static bool KeepsPicture(LayerState layer) => layer.Paused && layer.ActiveClip is not null;

    private bool OperatorOwns(LayerState layer) => layer.SharedMediaTime is not null || _queued.ContainsKey(layer.Id) ||
        PreparedCue?.Uses(layer) == true || _follow?.Uses(layer) == true;

    private bool AdvanceAutopilotRun(AutopilotRun run, Func<PreparedClipTarget, PlaylistPreparation> preparation, Func<Guid, bool> ended,
        Func<LayerState, ClipPassTime?> passTime)
    {
        var (beat, seconds) = Transport.ReadTime();
        // A one-shot that has cleared its layer, or a released clip, does not leave it empty until the end of the round.
        if (run.Plan.Clock != AutopilotClock.ClipEnd && run.Layer is { ActiveClip: null }) run.LaunchBeat ??= Transport.NextBoundary(Project.LaunchQuantization);
        run.InBeats = run.LaunchBeat is not null || run.Plan.Clock == AutopilotClock.Beats;
        run.Remaining = run.LaunchBeat - beat ?? run.Plan.Clock switch
        {
            AutopilotClock.Beats => run.Due - beat,
            AutopilotClock.ClipEnd when run.Layer is { } layer => UntilClipEnd(run, layer, run.Due - seconds, ended, passTime),
            AutopilotClock.Passes when run.Layer is { } layer => UntilPasses(run, layer, seconds, ended, passTime),
            _ => run.Due - seconds
        };
        if (run.Remaining is not <= 1e-9 || run.Next.Any(target => target.Layer.Transition is not null)) return false;
        run.LaunchBeat ??= run.Plan.Clock == AutopilotClock.Beats ? run.Due : beat;

        var ready = new List<PreparedClipTarget>(run.Next.Length);
        foreach (var target in run.Next)
        {
            if (KeepsPicture(target.Layer)) continue;
            var state = target.Clip.Kind == SourceKind.Patch ? new(true) : preparation(target);
            if (state.Error is not null) run.Failed.Add(target.Clip.Id);
            else if (state.Ready) ready.Add(target);
            else
            {
                // Late media starts on the beat after it is ready, not somewhere in between.
                if (run.Plan.Clock == AutopilotClock.Beats || Project.LaunchQuantization != LaunchQuantization.Immediate)
                    run.LaunchBeat = Transport.NextBoundary(LaunchQuantization.Beat);
                return false;
            }
        }
        var column = run.NextColumn;
        run.Next = [];
        if (ready.Count == 0) return false;

        var instant = Stopwatch.GetTimestamp();
        foreach (var target in ready) StartLayer(target.Layer, target.Clip, instant);
        if (run.Layer is null) MarkColumn(column);
        ArmAutopilot(run);
        // The next clip is known at once, so no display has to show a gap in between.
        ChooseNext(run);
        return true;
    }

    private static double UntilPasses(AutopilotRun run, LayerState layer, double seconds, Func<Guid, bool> ended,
        Func<LayerState, ClipPassTime?> passTime)
    {
        if (layer.ActiveClip is not { } clip) return 0;
        var once = clip.Playback.Mode != ClipPlayMode.Loop;
        if (once && ended(layer.Id)) return 0;
        if (!ClipPlayback.Supports(clip.Kind) || passTime(layer) is not { Length: > 0 } pass)
        {
            run.Pass = 0;
            return run.Due - seconds;
        }
        run.Due = seconds + AutopilotPlan.PassFallbackSeconds;
        // Arming mid-loop counts the current pass. A range edit or a decoder rewind starts a fresh count.
        if (run.FirstPass is null || pass.Index < run.LastPass || run.Source != clip.Source ||
            run.Range?.HasSameDecodeRange(clip.Playback) != true)
        {
            run.FirstPass = pass.Index;
            run.Source = clip.Source;
            run.Range = clip.Playback;
        }
        run.LastPass = pass.Index;
        var count = once ? 1 : (int)run.Plan.Length;
        var completed = pass.Index - run.FirstPass.Value;
        if (completed >= count) return 0;
        run.Pass = (int)completed + 1;
        // The estimate only warms the next decoder. Wait for the actual boundary even if the speed changes.
        return Math.Max(.001, pass.Remaining + (count - run.Pass) * pass.Length);
    }

    private static double? UntilClipEnd(AutopilotRun run, LayerState layer, double shortest, Func<Guid, bool> ended, Func<LayerState, ClipPassTime?> passTime)
    {
        // A one-shot has cleared the layer at its end.
        if (layer.ActiveClip is not { } clip) return 0;
        if (!ClipPlayback.Supports(clip.Kind)) return shortest;
        var once = clip.Playback.Mode != ClipPlayMode.Loop;
        if (once && ended(layer.Id)) return 0;
        if (passTime(layer) is not { Length: > 0 } pass) return shortest > -UnknownClipEndSeconds ? null : 0;
        // A busy control tick can miss the last frame of a loop. Accept one freshly
        // observed wrap only. Never catch up older passes or shorten the minimum.
        var age = Math.Max(0, pass.Length - pass.Remaining);
        var justWrapped = !once && run.LastEndPass is { } previous && pass.Index == previous + 1 &&
            run.Source == clip.Source && run.Range?.HasSameDecodeRange(clip.Playback) == true;
        run.LastEndPass = pass.Index;
        run.Source = clip.Source;
        run.Range = clip.Playback;
        if (justWrapped && age <= .25 && shortest + age <= .001) return 0;
        // A fade is over when the clip ends. Without one the change happens on the last frame instead of the first one of the next pass.
        var lead = Math.Max(layer.TransitionSeconds, .05);
        var passes = once ? 0 : Math.Max(0, Math.Ceiling((shortest - .1 - pass.Remaining) / pass.Length));
        return pass.Remaining + passes * pass.Length - lead;
    }

    private static IEnumerable<int> AutopilotSlots(LayerState layer, AutopilotRun? run)
    {
        for (var slot = 0; slot < layer.Clips.Count; slot++) if (IsAutopilotClip(layer.Clips[slot], run)) yield return slot;
    }

    private IEnumerable<int> AutopilotColumns(AutopilotRun? run)
    {
        for (var slot = 0; slot < SlotCount; slot++)
            if (Project.Layers.Any(layer => IsColumnCandidate(layer, layer.Clips.ElementAtOrDefault(slot), run))) yield return slot;
    }

    private static bool IsColumnCandidate(LayerState layer, ClipDefinition? clip, AutopilotRun? run) =>
        !layer.IgnoreColumnLaunch && clip is { IgnoreColumnLaunch: false } && IsAutopilotClip(clip, run);

    private static bool EligibleNext(AutopilotRun run, PreparedClipTarget target) => run.Layer is null
        ? IsColumnCandidate(target.Layer, target.Clip, run) : IsAutopilotClip(target.Clip, run);

    // A camera opens its device only when it starts, so nothing could be ready in time.
    private static bool IsAutopilotClip(ClipDefinition? clip, AutopilotRun? run) =>
        clip is { SkipAutopilot: false } && !clip.Kind.IsLiveInput() && run?.Failed.Contains(clip.Id) != true;

    private bool ChooseNext(AutopilotRun run)
    {
        run.Next = [];
        var candidates = (run.Layer is null ? AutopilotColumns(run) : AutopilotSlots(run.Layer, run)).ToArray();
        if (ChooseSlot(run, candidates, run.Layer is null ? CurrentColumn : run.Layer.ActiveSlot) is { } slot)
        {
            run.NextColumn = slot;
            run.Next = run.Layer is { } single ? [new(Project, single, single.Clips[slot]!)]
                : [.. Project.Layers.Where(layer => !KeepsPicture(layer) &&
                    IsColumnCandidate(layer, layer.Clips.ElementAtOrDefault(slot), run)).Select(layer => new PreparedClipTarget(Project, layer, layer.Clips[slot]!))];
        }
        if (!run.Next.IsEmpty) return true;
        // The running clip stays. Missing media can come back, for example on a network drive.
        run.Remaining = null;
        run.Error = run.Failed.Count > 0 ? "No other clip could be opened · trying again" : null;
        run.RetryAt = Transport.ReadTime().Seconds + (run.Error is null ? AutopilotIdleSeconds : AutopilotRetrySeconds);
        return false;
    }

    private int? ChooseSlot(AutopilotRun run, int[] candidates, int? current)
    {
        var others = candidates.Where(slot => slot != current).ToArray();
        if (others.Length == 0) return null;
        switch (run.Plan.Order)
        {
            case AutopilotOrder.Random: return others[RandomSource.Next(others.Length)];
            case AutopilotOrder.Forward: return others.Cast<int?>().FirstOrDefault(slot => slot > current) ?? others[0];
            case AutopilotOrder.Backward: return others.Cast<int?>().LastOrDefault(slot => slot < current) ?? others[^1];
            default:
                // Each clip once, then a new order that does not begin with the running clip.
                run.Bag.RemoveAll(slot => !others.Contains(slot));
                if (run.Bag.Count == 0)
                {
                    RandomSource.Shuffle(candidates);
                    run.Bag.AddRange(candidates);
                }
                var choice = run.Bag.Find(slot => slot != current);
                run.Bag.Remove(choice);
                return choice;
        }
    }

    private void MarkColumn(int slot)
    {
        CurrentColumn = slot;
        _columnRevision++;
    }

    /// <summary>A layer that was stopped by hand stays empty until a clip is launched on it.</summary>
    private void SuspendAutopilot(LayerState layer)
    {
        foreach (var run in _autopilot) if (ReferenceEquals(run.Layer, layer)) run.Suspended = true;
    }

    /// <summary>The beat has moved. With Sync 1 a new phrase begins, and with it a new round.</summary>
    private void MoveAutopilot(bool newPhrase)
    {
        foreach (var run in _autopilot)
        {
            if (run.LaunchBeat is not null) run.LaunchBeat = Transport.NextBoundary(Project.LaunchQuantization);
            else if (newPhrase && run.Plan.Clock == AutopilotClock.Beats)
                run.Due = Transport.RoundAt(Transport.Position + run.Plan.Length / 2, run.Plan.Length);
        }
    }

    private void ResetAutopilot()
    {
        AutopilotRunning = false;
        _autopilot.Clear();
        CurrentColumn = null;
    }

    /// <summary>Without a layer the run changes whole columns.</summary>
    private sealed class AutopilotRun(LayerState? layer, AutopilotPlan plan)
    {
        public LayerState? Layer { get; } = layer;
        public AutopilotPlan Plan { get; set; } = plan;
        public ImmutableArray<PreparedClipTarget> Next { get; set; } = [];
        public int NextColumn { get; set; }
        /// <summary>Beats or seconds, depending on the plan.</summary>
        public double Due { get; set; }
        /// <summary>Set once a change is due or requested. It then waits for this beat and for its media.</summary>
        public double? LaunchBeat { get; set; }
        public double? Remaining { get; set; }
        public bool InBeats { get; set; }
        public long? FirstPass { get; set; }
        public long LastPass { get; set; }
        public long? LastEndPass { get; set; }
        public int Pass { get; set; }
        public ClipPlayback? Range { get; set; }
        public string? Source { get; set; }
        public long Revision { get; set; }
        public bool Held { get; set; }
        public bool Suspended { get; set; }
        /// <summary>The slots that are left in this shuffled round.</summary>
        public List<int> Bag { get; } = [];
        public HashSet<Guid> Failed { get; } = [];
        public double? RetryAt { get; set; }
        public string? Error { get; set; }
    }
}
