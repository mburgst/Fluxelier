using System.Collections.Immutable;

namespace Fluxelier.Core;

public sealed partial class MixerEngine
{
    public Guid? SelectedCueId { get; private set; }
    public Guid? CurrentCueId { get; private set; }
    public CueLaunchPlan? PreparedCue { get; private set; }
    private (CueLaunchPlan Plan,double Beat)? _pendingCue;
    public bool CueQueued=>_pendingCue is not null || _loopExit is not null;
    public const string CueHint = "Select a cue, Prepare, then Go.", CueCancelled = "Cancelled. Nothing starts.";
    public string CueStatus { get; private set; }=CueHint;
    // The host checks its bounded media pool on the control owner; Core never decodes media.
    public Func<CueLaunchPlan,bool>? CueReady { get; set; }
    public Func<CueLaunchPlan,bool>? CueCanPrepare { get; set; }

    public bool SetLayerTransition(Guid id,double seconds)
    {
        if (PerformanceLocked) return false;
        if(Find(id) is not { } layer || !double.IsFinite(seconds) || seconds is <0 or >10)return false;
        var before=layer.TransitionSeconds; if(before==seconds)return true;
        void Apply(double value) { layer.TransitionSeconds=value; Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(seconds); RecordEdit("Layer transition",()=>Apply(before),()=>Apply(seconds)); return true;
    }
    public bool SetLayerTransitionStyle(Guid id, TransitionStyle style)
    {
        if (PerformanceLocked || !Enum.IsDefined(style) || Find(id) is not { } layer) return false;
        var before = layer.TransitionStyle;
        if (before == style) return true;
        void Apply(TransitionStyle value) { layer.TransitionStyle = value; Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(style);
        RecordEdit("Layer transition", () => Apply(before), () => Apply(style));
        return true;
    }
    public bool SetLayerGroup(Guid id,Guid? group)
    {
        if (PerformanceLocked) return false;
        if(Find(id) is not { } layer || group is { } gid && gid!=Project.Show.A.Id && gid!=Project.Show.B.Id)return false;
        var before=layer.GroupId; if(before==group)return true;
        void Apply(Guid? value) { layer.GroupId=value; Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(group); RecordEdit("Layer A/B routing",()=>Apply(before),()=>Apply(group)); return true;
    }
    public void SetCrossfadeEnabled(bool enabled)
    {
        if (PerformanceLocked) return;
        var s=Project.Show; var before=s.CrossfadeEnabled; if(before==enabled)return;
        void Apply(bool value) { s.CrossfadeEnabled=value; Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(enabled); RecordEdit("Enable A/B mixer",()=>Apply(before),()=>Apply(enabled));
    }
    public bool RenameGroup(Guid id,string name)
    {
        if (PerformanceLocked) return false;
        if(!ShowState.ValidName(name))return false;
        var s=Project.Show; var a=s.A.Id==id; if(!a && s.B.Id!=id)return false;
        var before=(a ? s.A : s.B).Name; var after=name.Trim();
        if(before==after)return true;
        void Apply(string value) { if(a)s.A=s.A with { Name=value }; else s.B=s.B with { Name=value }; Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(after); RecordEdit("Rename group",()=>Apply(before),()=>Apply(after)); return true;
    }
    public bool SaveCue(ShowCue cue)
    {
        if (PerformanceLocked) return false;
        if(!ShowState.ValidCue(cue))return false;
        var s=Project.Show; var before=s.Cues; var at=before.IndexOf(before.FirstOrDefault(c=>c.Id==cue.Id)!);
        if(at<0 && before.Length>=ShowState.MaxCues)return false;
        var after=at<0 ? before.Add(cue) : before.SetItem(at,cue);
        void Apply(ImmutableArray<ShowCue> value) { s.Cues=value; Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(after); RecordEdit(at<0 ? "Add cue" : "Edit cue",()=>Apply(before),()=>Apply(after)); SelectedCueId=cue.Id; return true;
    }
    public bool RemoveCue(Guid id)
    {
        if (PerformanceLocked) return false;
        var s=Project.Show; var before=s.Cues; var after=before.Where(c=>c.Id!=id).ToImmutableArray(); if(after.Length==before.Length)return false;
        void Apply(ImmutableArray<ShowCue> value) { s.Cues=value; Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(after); RecordEdit("Remove cue",()=>Apply(before),()=>Apply(after)); return true;
    }
    public bool MoveCue(Guid id,int direction)
    {
        if (PerformanceLocked) return false;
        var s=Project.Show; var before=s.Cues; var at=before.IndexOf(before.FirstOrDefault(c=>c.Id==id)!); var next=at+Math.Sign(direction);
        if(at<0 || next<0 || next>=before.Length || at==next)return false;
        var after=before.RemoveAt(at).Insert(next,before[at]);
        void Apply(ImmutableArray<ShowCue> value) { s.Cues=value; Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(after); RecordEdit("Move cue",()=>Apply(before),()=>Apply(after)); return true;
    }
    public void SelectCue(Guid id) { if(Project.Show.Cues.Any(c=>c.Id==id)) { SelectedCueId=id; Changed?.Invoke(ChangeKind.Transport); } }
    public void StepCue(int direction)
    {
        var cues=Project.Show.Cues; if(cues.IsEmpty)return;
        var at=cues.IndexOf(cues.FirstOrDefault(c=>c.Id==SelectedCueId)!); var next=at<0 ? 0 : Math.Clamp(at+Math.Sign(direction),0,cues.Length-1);
        SelectCue(cues[next].Id);
    }
    public bool PrepareCue(Guid id)
    {
        if (Project.Mode == SetMode.Presentation) return false;
        CancelCue();
        var cue=Project.Show.Cues.FirstOrDefault(c=>c.Id==id); if(cue is null)return false;
        var plan=BuildCuePlan(cue); if(plan is null)return false;
        if(!CanPrepareCue(plan)) { CueStatus="Wait for the current fade, then Prepare again."; return false; }
        SetPreparedCue(plan); return true;
    }
    private CueLaunchPlan? BuildCuePlan(ShowCue cue)
    {
        var targets=ImmutableArray.CreateBuilder<PreparedClipTarget>();
        foreach(var row in cue.Clips) {
            if(Find(row.LayerId) is not { } layer || layer.Clips.FirstOrDefault(c=>c?.Id==row.ClipId) is not { } clip) {
                CueStatus="Missing cue clip; nothing was prepared."; return null;
            }
            if (clip.Kind.IsLiveInput()) {
                CueStatus = "Live video inputs launch from the matrix and cannot be prepared in a cue.";
                return null;
            }
            if (clip.Kind == SourceKind.Patch)
            {
                CueStatus = "Node patches launch from the matrix. Choose a clip supported by cue preparation.";
                return null;
            }
            targets.Add(new(Project,layer,clip));
        }
        var look=cue.LookId is { } lookId ? Project.Performance.Looks.FirstOrDefault(l=>l.Id==lookId) : null;
        if(cue.LookId is not null && (look is null || look.Values.Any(v=>!PerformanceTargets.Available(Project,v.Target,true)))) { CueStatus="Missing look or look target."; return null; }
        return new(Project,cue,targets.ToImmutable(),look);
    }
    private bool CanPrepareCue(CueLaunchPlan plan)=>plan.Clips.All(t=>t.Layer.Transition is null) && CueCanPrepare?.Invoke(plan)!=false;
    private void SetPreparedCue(CueLaunchPlan plan)
    {
        _pendingCue=null; PreparedCue=plan; SelectedCueId=plan.Cue.Id; CueStatus="Preparing "+plan.Cue.Name;
        Changed?.Invoke(ChangeKind.Preparation);
    }
    public bool GoCue()=>GoCueCore(false);
    /// <summary>Explicit coordinated command; no local beat-grid delay and no implicit preparation.</summary>
    public bool GoPreparedCueImmediately(CueLaunchPlan expected)=>ReferenceEquals(PreparedCue,expected) && GoCueCore(true);
    private bool GoCueCore(bool immediate)
    {
        if(Project.Mode == SetMode.Presentation || PreparedCue is not { } plan || !plan.IsCurrent(this) || IsRecordingGesture || CueReady?.Invoke(plan)==false) {
            CueStatus="Cue is not ready, has changed, or a gesture is recording. Prepare again."; return false;
        }
        if(CueQueued)return false;
        _follow=null;
        foreach(var target in plan.Clips)_queued.Remove(target.Layer.Id);
        if(immediate || Project.LaunchQuantization==LaunchQuantization.Immediate)return CommitCue(plan);
        else { _pendingCue=(plan,Transport.NextBoundary(Project.LaunchQuantization)); CueStatus="Queued · "+plan.Cue.Name; Changed?.Invoke(ChangeKind.Transport); }
        return true;
    }
    public void CancelCue()
    {
        _follow=null; _pendingCue=null; _loopExit=null; PreparedCue=null; CueStatus=CueCancelled; Changed?.Invoke(ChangeKind.Preparation);
    }
    private bool CommitCue(CueLaunchPlan plan)
    {
        // Validate every target before changing any layer or look value.
        if(!plan.IsCurrent(this) || IsRecordingGesture || CueReady?.Invoke(plan)==false) { CancelCue(); CueStatus="Cue changed or media no longer ready; no partial start."; return false; }
        _follow=null; _pendingCue=null; _loopExit=null;
        if(plan.Look is { } look)foreach(var value in look.Values) { TakeManual(value.Target); WritePerformanceValue(value.Target,value.Value); }
        var instant=System.Diagnostics.Stopwatch.GetTimestamp();
        foreach(var target in plan.Clips) { _queued.Remove(target.Layer.Id); StartLayer(target.Layer,target.Clip,instant); }
        CurrentCueId=plan.Cue.Id; PreparedCue=null; CueStatus="Now · "+plan.Cue.Name;
        var cueIndex=Project.Show.Cues.IndexOf(plan.Cue); SelectedCueId=Project.Show.Cues.ElementAtOrDefault(cueIndex+1)?.Id;
        Changed?.Invoke(ChangeKind.Playback); Changed?.Invoke(ChangeKind.Preparation);
        ArmFollow(plan);
        return true;
    }
    private void StartLayer(LayerState layer,ClipDefinition clip,long instant,
        double? fade = null, TransitionStyle? style = null)
    {
        var look = style ?? layer.TransitionStyle;
        if (look == TransitionStyle.Random) look = TransitionCatalog.Varied[RandomSource.Next(TransitionCatalog.Varied.Count)];
        var seconds=Transport.ReadTime().Seconds;
        var duration = fade ?? layer.TransitionSeconds;
        layer.Transition=duration>0 && look!=TransitionStyle.Cut && !clip.Kind.IsLiveInput() && clip.Kind != SourceKind.Patch &&
            layer.ActiveClip is { } old && !old.Kind.IsLiveInput() && old.Kind != SourceKind.Patch
            ? new(old,layer.PlaybackRevision,layer.TimeSeconds,layer.HoldsFrame,seconds,duration,clip,look) : null;
        layer.ActiveSlot=layer.Clips.FindIndex(c=>ReferenceEquals(c,clip)); layer.RestartPlayback(instant);
        // Playlist starts transfer an already prepared first frame.
        if((fade is not null || clip.Kind is SourceKind.Generator or SourceKind.Shader) && layer.Transition is { } transition)transition.Started=seconds;
    }
    public void MarkTransitionReady(Guid layerId,long revision)
    {
        if(Find(layerId) is { } layer && layer.PlaybackRevision==revision && layer.Transition is { Started:null } transition)
            transition.Started=Transport.ReadTime().Seconds;
    }
    public void AdvanceShow()
    {
        AdvanceCrossfade();
        if(_pendingCue is { } pending && Transport.Position+1e-9>=pending.Beat)CommitCue(pending.Plan);
        AdvanceLoopExit();
        var seconds=Transport.ReadTime().Seconds; var ended=false;
        foreach(var layer in Project.Layers)if(layer.Transition is { } t && t.Progress(seconds)>=1) { layer.Transition=null; ended=true; }
        if(ended)Changed?.Invoke(ChangeKind.PlaybackCompleted);
        AdvanceFollow();
    }
    private void MaintainShowState(ChangeKind kind)
    {
        if(_follow is { } follow && !follow.IsCurrent(this)) {
            _follow=null; PreparedCue=null; _pendingCue=null; CueStatus="Follow target or running cue changed; automatic sequence stopped.";
        }
        if(kind is ChangeKind.Structure or ChangeKind.ClipPlayback or ChangeKind.ShowConfiguration or ChangeKind.Performance or ChangeKind.Effects) {
            if(PreparedCue is { } plan && !plan.IsCurrent(this)) { PreparedCue=null; _pendingCue=null; _loopExit=null; CueStatus="Prepared cue changed; prepare again."; }
            foreach(var layer in Project.Layers)if(layer.Transition is { } t &&
                (!ReferenceEquals(layer.ActiveClip,t.Incoming) || t.IncomingSource!=t.Incoming.Source || !t.IncomingRange.HasSameDecodeRange(t.Incoming.Playback) ||
                    !layer.Clips.Any(c=>ReferenceEquals(c,t.Clip)) || t.Source!=t.Clip.Source || !t.Range.HasSameDecodeRange(t.Clip.Playback)))
                layer.Transition=null;
        }
    }
    private void ResetShow()
    {
        _crossfade=null; _follow=null; _pendingCue=null; _loopExit=null; PreparedCue=null; SelectedCueId=null; CurrentCueId=null; CueStatus=CueHint;
        foreach(var layer in Project.Layers)layer.Transition=null;
    }
}

