using Avalonia.Controls;
using Avalonia.Layout;
using VideoMixer.Network;

namespace VideoMixer.Desktop;

internal sealed partial class NodesWindow
{
    private NodeCueGroup? _cueGroup;
    private readonly List<NodeCueGroup> _mediaGroups=[];
    private readonly CheckBox _sharedTime=new() { Name="SharedNodeMediaTime",Content="Shared media time",MinHeight=40 };
    private Button _releaseTime=null!;
    private bool _cueBusy;
    private Button _prepareCues=null!,_goCues=null!,_cancelCues=null!;
    private Button _timedCues=null!,_measureClocks=null!;
    private readonly ComboBox _startLead=new() { ItemsSource=new[] { "2 seconds","3 seconds","5 seconds" },SelectedIndex=1,Width=135 };
    private readonly TextBlock _cueNotice=Ui.Help("Choose a cue on each selected node below, then prepare the group. Current output keeps playing.");
    internal NodeCueGroup? CueGroup=>_cueGroup;
    private Control BuildCues()
    {
        _prepareCues=Ui.Button("Prepare selected cues",()=>_ = PrepareNodeCues(),"primary");
        _goCues=Ui.Button("Go prepared cues",()=>_ = GoNodeCues(),"primary");
        _cancelCues=Ui.Button("Cancel preparation",()=>_ = CancelNodeCues());
        _timedCues=Ui.Button("Timed Go",()=>_ = ScheduleNodeCues(),"primary");
        _measureClocks=Ui.Button("Measure clocks",()=>_ = MeasureNodeClocks());
        _releaseTime=Ui.Button("Release shared time",()=>_ = ReleaseNodeMediaTime());
        _sharedTime.IsCheckedChanged+=(_,_)=>UpdateCues();
        _goCues.IsEnabled=_cancelCues.IsEnabled=_timedCues.IsEnabled=false;
        return Ui.Card(Ui.Stack(Ui.Text("PREPARED NODE CUES",11,StudioColors.Muted,true),_cueNotice,
            Ui.Row(_prepareCues,_timedCues,_goCues,_cancelCues),Ui.Row(Ui.Text("Timed start lead",12),_startLead,_measureClocks),
            Ui.Row(_sharedTime,_releaseTime),Ui.Help("Shared media time keeps video/GIF, shaders and generators on one cue timeline. Turn off Follow, Loop fade and Set tempo. Release keeps local playback running. Global beat, fades and display scanout remain local."),
            Ui.Help("Timed Go measures clocks, arms every node, then commits one future start. Go prepared cues starts immediately. Both bypass the local beat grid. No frame lock; partial or unconfirmed starts remain possible. Cancel affects pending starts only.")),12);
    }
    private bool CueSelectionMatches()=>_cueGroup is { } group &&
        _nodes.Where(n=>n.Selected.IsChecked==true).Select(n=>(n.Client,n.CueId)).ToHashSet().SetEquals(group.Participants.Select(p=>(p.Client,(Guid?)p.Request.CueId)));
    internal async Task PrepareNodeCues()
    {
        if(_cueBusy || _cueGroup is { Finished:false })return;
        try {
            var selected=_nodes.Where(n=>n.Selected.IsChecked==true).ToArray();
            _cueGroup=null;
            _cueGroup=new(selected.Select(n=>new NodeCueDestination(n.Client,n.CueId??Guid.Empty)));
            _cueBusy=true; UpdateCues();
            await _cueGroup.PrepareAsync(_stop.Token);
        } catch(ArgumentException) { _cueNotice.Text="Select 1–8 connected nodes and choose an available cue on every node. Prepared cues require Fluxelier 0.35+."; }
        finally { _cueBusy=false; UpdateCues(); }
    }
    private async Task PollCues()
    {
        if(_cueBusy || _closed)return;
        if(_cueGroup is { Finished:false } group) {
            _cueBusy=true;
            try { if(!CueSelectionMatches())await group.CancelAsync(); else await group.RefreshAsync(_stop.Token); }
            finally { _cueBusy=false; }
        }
        _cueBusy=true;
        try {
            foreach(var active in _mediaGroups.ToArray())await active.MaintainMediaTimeAsync(_stop.Token);
            _mediaGroups.RemoveAll(g=>g.Finished && !g.HasSharedMediaTime);
        } finally { _cueBusy=false; }
        UpdateCues();
    }
    internal async Task GoNodeCues()
    {
        if(_cueBusy || _cueGroup is not { Finished:false } group)return;
        _cueBusy=true; UpdateCues();
        try { if(!CueSelectionMatches())await group.CancelAsync(); else await group.GoAsync(_stop.Token); }
        finally { _cueBusy=false; UpdateCues(); }
    }
    internal async Task CancelNodeCues()
    {
        if(_cueBusy || _cueGroup is not { } group)return;
        _cueBusy=true;
        try { await group.CancelAsync(); } finally { _cueBusy=false; UpdateCues(); }
    }
    internal async Task ScheduleNodeCues()
    {
        if(_cueBusy || _cueGroup is not { Finished:false } group)return;
        _cueBusy=true; UpdateCues();
        try {
            if(!CueSelectionMatches())await group.CancelAsync();
            else {
                await group.ScheduleAsync(new[] { 2000d,3000d,5000d }[Math.Clamp(_startLead.SelectedIndex,0,2)],_stop.Token,_sharedTime.IsChecked==true);
                if(group.HasSharedMediaTime && !_mediaGroups.Contains(group))_mediaGroups.Add(group);
            }
        }
        finally { _cueBusy=false; UpdateCues(); }
    }
    internal async Task ReleaseNodeMediaTime()
    {
        if(_cueBusy)return;
        _cueBusy=true;
        try { foreach(var group in _mediaGroups.ToArray())await group.ReleaseMediaTimeAsync(); }
        finally { _cueBusy=false; UpdateCues(); }
    }
    private async Task MeasureNodeClocks()
    {
        if(_cueBusy || _cueGroup is { Timed:true,Finished:false })return;
        _cueBusy=true; UpdateCues();
        try {
            await Task.WhenAll(_nodes.Where(n=>n.Selected.IsChecked==true && n.Client.Connected).Select(async n=> {
                try { await n.Client.MeasureClockAsync(_stop.Token); } catch(Exception) { n.Client.Dispose(); }
            }));
        } finally { _cueBusy=false; UpdateCues(); }
    }
    private void UpdateCues()
    {
        var pending=_cueGroup is { Finished:false };
        _prepareCues.IsEnabled=!_cueBusy && !pending;
        _goCues.IsEnabled=!_cueBusy && _cueGroup?.Ready==true && CueSelectionMatches();
        _timedCues.IsEnabled=_goCues.IsEnabled && _cueGroup?.TimingSupported==true && (_sharedTime.IsChecked!=true || _cueGroup.MediaTimeSupported);
        _sharedTime.IsEnabled=!_cueBusy && _cueGroup is not { Timed:true,Finished:false };
        _releaseTime.IsEnabled=!_cueBusy && _mediaGroups.Any(g=>g.Participants.Any(p=>p.Result==NodeCueResult.Started && !p.MediaTimeEnded));
        _measureClocks.IsEnabled=!_cueBusy && _cueGroup is not { Timed:true,Finished:false };
        _startLead.IsEnabled=_measureClocks.IsEnabled;
        _cancelCues.IsEnabled=!_cueBusy && pending;
        if(_cueGroup is { } group) {
            var started=group.Participants.Count(p=>p.Result==NodeCueResult.Started);
            _cueNotice.Text=_cueBusy ? "Checking the frozen participant group…" : group is { Timed:true,Finished:false } ?
                $"Scheduled · {group.RemainingMs/1000:0.0} s to shared deadline · awaiting actual start reports · Cancel releases pending starts" : !group.Finished ?
                $"{group.Participants.Count(p=>p.Result==NodeCueResult.Ready)} / {group.Participants.Count} nodes ready · live output unchanged · preparation expires after 2 minutes" :
                started==group.Participants.Count ? $"{started} / {group.Participants.Count} nodes confirmed started. "+(group.SharedMediaTimeRequested ? "Shared media-time status appears below; keep this control window open." : "Each node runs its own timeline and follow actions.") :
                group.Participants.Any(p=>p.Result==NodeCueResult.Unconfirmed) || started>0 ?
                    $"{started} / {group.Participants.Count} starts confirmed. Partial or unconfirmed outcome — inspect every node. Nothing will be retried." :
                    "Group preparation ended without a confirmed group start. Review the node results, then prepare again.";
        }
        foreach(var node in _nodes)node.RefreshCueControls();
    }
    private sealed partial class NodeView
    {
        private readonly ComboBox _cueChoice=new() { Name="NodeCueChoice",Width=440,HorizontalAlignment=HorizontalAlignment.Left };
        private readonly TextBlock _cueResult=Ui.Help("");
        private readonly TextBlock _clockResult=Ui.Help("");
        private readonly TextBlock _mediaTimeResult=Ui.Help("");
        private NodeCueInfo[] _catalog=[];
        public Guid? CueId=>(_cueChoice.SelectedItem as CueChoice)?.Cue.Id;
        private sealed record CueChoice(NodeCueInfo Cue) { public override string ToString()=>$"{Cue.Name} · {Cue.Layers} layer(s)"+(Cue.Follows ? " · follow" : ""); }
        private Control BuildCueControls()=>Ui.Stack(Ui.Text("GROUP CUE",11,StudioColors.Muted,true),_cueChoice,_cueResult,_clockResult,_mediaTimeResult);
        public void RefreshCueControls()
        {
            var catalog=Client.State.Cues is { Version:1 } cues ? cues.Catalog : [];
            if(!_catalog.SequenceEqual(catalog)) {
                var selected=CueId; _catalog=catalog;
                var choices=catalog.Select(c=>new CueChoice(c)).ToArray(); _cueChoice.ItemsSource=choices;
                // A removed selection is never silently replaced with a different cue.
                _cueChoice.SelectedIndex=selected is null ? (choices.Length==1 ? 0 : -1) : Array.FindIndex(choices,c=>c.Cue.Id==selected);
            }
            _cueChoice.IsEnabled=Client.Connected && catalog.Length>0 && !_window._cueBusy && _window._cueGroup is not { Finished:false };
            var participant=_window._cueGroup?.Participants.FirstOrDefault(p=>ReferenceEquals(p.Client,Client));
            _cueResult.Text=participant is not null ? $"{participant.CueName} · {participant.Result} · {participant.Detail}" :
                Client.State.Cues is not { Version:1 } ? "Update this node to 0.35+ to prepare group cues." :
                catalog.Length==0 ? "No cues in this set. Author cues in Show on the node, or deploy a set containing cues." : "Choose this node’s cue before preparing the selected group.";
            _clockResult.Text=!Client.Connected ? "Clock unavailable · disconnected" : Client.State.Timing is not { Version:1 } ? "Timed starts require a 0.36+ node; immediate Go remains available." :
                Client.ClockEstimate is not { } estimate ? "Clock not measured or outside timing limits. Timed Go takes five fresh samples." :
                $"Clock {(estimate.Usable(Client.ClockNowMs) ? "measured" : "stale")} · offset {estimate.OffsetMs:+0.0;-0.0;0.0} ms · RTT {estimate.RoundTripMs:0.0} ms · ±{estimate.UncertaintyAt(Client.ClockNowMs):0.0} ms · age {Math.Max(0,Client.ClockNowMs-estimate.MeasuredAtMs)/1000:0.0} s";
            _mediaTimeResult.Text=Client.State.MediaTime is not { Version:1 } ? "Shared media time requires a 0.37+ node." :
                Client.State.MediaTime.Run is not { } run ? "Media time · local" :
                $"Media time · {(Client.Connected ? run.Phase.ToString() : "Disconnected · last report")} · {run.Seconds:0.00} s · rate {run.Rate:0.0000}× · phase error {run.PhaseErrorSeconds*1000:+0.0;-0.0;0.0} ms · {run.Corrections} corrections\n"+
                (run.FrameErrorSeconds is { } frame ? $"Decoded frame gap {frame*1000:+0.0;-0.0;0.0} ms · " : "")+$"update age {run.AgeMs/1000:0.0} s · {run.Detail}";
        }
    }
}
