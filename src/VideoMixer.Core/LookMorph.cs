namespace VideoMixer.Core;

public enum LookMorphArmResult { Armed, ChooseDifferentLooks, NoSharedTargets, MissingTarget, Locked }

public readonly record struct LookMorphState(Guid StartId, Guid EndId, string StartName, string EndName, int SharedTargets,
    double Position, bool IsRunning);

public sealed partial class MixerEngine
{
    public const int LookMorphBeats = 4;
    private static readonly ControlTarget LookMorphMidiTarget = new(ControlAction.LookMorph);
    private sealed record MorphTarget(ControlTarget Target, object Identity, double Start, double End);
    private sealed record MorphPair(MixerProject Project, LookSnapshot Start, LookSnapshot End, MorphTarget[] Targets)
    {
        public double Position { get; set; }
    }
    private sealed record AutomaticLookMorph(double StartBeat, ControlGesture Edit);
    private MorphPair? _lookMorph;
    private AutomaticLookMorph? _automaticLookMorph;

    public LookMorphState? CurrentLookMorph => _lookMorph is { } pair
        ? new(pair.Start.Id, pair.End.Id, pair.Start.Name, pair.End.Name, pair.Targets.Length,
            pair.Position, _automaticLookMorph is not null)
        : null;

    public LookMorphArmResult ArmLookMorph(Guid startId, Guid endId)
    {
        var selection = new LookMorphSelection(startId, endId);
        var alreadySaved = Project.Performance.LookMorphPair == selection;
        if (!alreadySaved && PerformanceLocked) return LookMorphArmResult.Locked;
        if (alreadySaved && _lookMorph is not null) return LookMorphArmResult.Armed;

        var result = ResolveLookMorphPair(selection, out var pair);
        if (pair is null) return result;

        if (alreadySaved)
        {
            RestoreLookMorphPair(pair);
            Changed?.Invoke(ChangeKind.Transport);
        }
        else EditLookMorphSelection(selection, "Select look morph pair", pair);
        return LookMorphArmResult.Armed;
    }

    public bool RemoveLookMorphPair()
    {
        if (PerformanceLocked || Project.Performance.LookMorphPair is null) return false;
        EditLookMorphSelection(null, "Clear look morph pair");
        return true;
    }

    private void EditLookMorphSelection(LookMorphSelection? selection, string label, MorphPair? prepared = null)
    {
        var performance = Project.Performance;
        var previous = performance.LookMorphPair;
        void Apply(LookMorphSelection? value, MorphPair? resolved = null)
        {
            performance.LookMorphPair = value;
            RestoreLookMorphPair(resolved);
            Changed?.Invoke(ChangeKind.Performance);
        }
        Apply(selection, prepared);
        RecordEdit(label, () => Apply(previous), () => Apply(selection));
    }

    private LookMorphArmResult ResolveLookMorphPair(LookMorphSelection selection, out MorphPair? pair)
    {
        pair = null;
        var looks = Project.Performance.Looks;
        var start = looks.FirstOrDefault(look => look.Id == selection.StartId);
        var end = looks.FirstOrDefault(look => look.Id == selection.EndId);
        if (start is null || end is null || selection.StartId == selection.EndId) return LookMorphArmResult.ChooseDifferentLooks;

        var ends = end.Values.ToDictionary(value => value.Target, value => value.Value);
        var targets = new List<MorphTarget>();
        foreach (var value in start.Values)
        {
            if (!ends.TryGetValue(value.Target, out var endValue)) continue;
            if (!PerformanceTargets.Available(Project, value.Target, true) ||
                PerformanceTargets.Identity(Project, value.Target) is not { } identity)
                return LookMorphArmResult.MissingTarget;
            targets.Add(new(value.Target, identity, value.Value, endValue));
        }
        if (targets.Count == 0) return LookMorphArmResult.NoSharedTargets;

        pair = new(Project, start, end, targets.ToArray());
        return LookMorphArmResult.Armed;
    }

    private void RestoreLookMorphPair(MorphPair? pair = null)
    {
        ClearLookMorph();
        if (Project.Performance.LookMorphPair is not { } selection) return;
        if (pair is null) ResolveLookMorphPair(selection, out pair);
        if (pair is null) return;
        pair.Position = EstimateLookMorphPosition(pair);
        _lookMorph = pair;
        ResetLookMorphPickup();
    }

    // Project the authored values onto the blend between the two looks without applying either look.
    private static double EstimateLookMorphPosition(MorphPair pair)
    {
        double weightedPosition = 0, totalWeight = 0;
        foreach (var target in pair.Targets)
        {
            var span = target.End - target.Start;
            if (Math.Abs(span) < 1e-9 || PerformanceTargets.Read(pair.Project, target.Target) is not { } current) continue;
            weightedPosition += (current - target.Start) * span;
            totalWeight += span * span;
        }
        return totalWeight > 0 ? Math.Clamp(weightedPosition / totalWeight, 0, 1) : 0;
    }

    public bool StartLookMorph()
    {
        if (IsRecordingGesture || _automaticLookMorph is not null) return false;
        if (_lookMorph is null) RestoreLookMorphPair();
        if (_lookMorph is not { } pair ||
            BeginControlGesture(pair.Targets.Select(target => target.Target)) is not { } edit) return false;

        _automaticLookMorph = new(Transport.ElapsedBeats, edit);
        ResetLookMorphPickup();
        WriteLookMorphValues(pair, 0);
        Changed?.Invoke(ChangeKind.Parameter);
        return true;
    }

    public bool StopLookMorph()
    {
        if (_lookMorph is not { } pair || _automaticLookMorph is not { } run) return false;
        FinishLookMorph(pair, run);
        Changed?.Invoke(ChangeKind.Transport);
        return true;
    }

    public bool SetLookMorphPosition(double position)
    {
        if (!PerformanceTargets.Unit(position) || IsRecordingGesture || _lookMorph is not { } pair) return false;

        _automaticLookMorph = null;
        WriteLookMorphValues(pair, position);
        Changed?.Invoke(ChangeKind.Parameter);
        return true;
    }

    private void AdvanceLookMorph()
    {
        if (_lookMorph is not { } pair || _automaticLookMorph is not { } run) return;
        var position = Math.Clamp((Transport.ElapsedBeats - run.StartBeat) / LookMorphBeats, pair.Position, 1);
        if (position == pair.Position) return;

        WriteLookMorphValues(pair, position);
        if (position >= 1) FinishLookMorph(pair, run);
        Changed?.Invoke(position >= 1 ? ChangeKind.Parameter : ChangeKind.LookMorphValues);
    }

    private void WriteLookMorphValues(MorphPair pair, double position)
    {
        pair.Position = position;
        foreach (var target in pair.Targets)
        {
            SetDriverOverride(target.Target, true);
            StopPlayingMacro(target.Target);
            var value = position switch { 0 => target.Start, 1 => target.End, _ => target.Start + (target.End - target.Start) * position };
            WritePerformanceValue(target.Target, value, target.Identity);
        }
    }

    private void FinishLookMorph(MorphPair pair, AutomaticLookMorph run)
    {
        _automaticLookMorph = null;
        run.Edit.Commit("Morph " + pair.Start.Name + " → " + pair.End.Name);
    }

    private void InterruptLookMorph(ControlTarget target)
    {
        if (_automaticLookMorph is null || _lookMorph is not { } pair) return;
        var canonical = PerformanceTargets.Canonical(target);
        if (pair.Targets.Any(entry => entry.Target == canonical)) _automaticLookMorph = null;
    }

    private void ValidateLookMorph()
    {
        if (_lookMorph is not { } pair) return;
        var looks = Project.Performance.Looks;
        if (!ReferenceEquals(Project, pair.Project) ||
            !looks.Any(look => ReferenceEquals(look, pair.Start)) || !looks.Any(look => ReferenceEquals(look, pair.End)) ||
            pair.Targets.Any(entry => !ReferenceEquals(PerformanceTargets.Identity(Project, entry.Target), entry.Identity)))
            ClearLookMorph();
    }

    private void ClearLookMorph()
    {
        if (_lookMorph is null) return;
        _automaticLookMorph = null;
        _lookMorph = null;
        ResetLookMorphPickup();
    }

    private void ResetLookMorphPickup()
    {
        foreach (var entry in _midiPickup.Where(entry => entry.Value.Binding.Target == LookMorphMidiTarget).ToArray())
            _midiPickup.Remove(entry.Key);
        if (LastMidiFeedback?.Target == LookMorphMidiTarget) LastMidiFeedback = null;
    }
}
