using Fluxelier.Core;

namespace Fluxelier.Network;

/// <summary>All calls, including disposal, belong to the engine's control owner.</summary>
public sealed partial class NodeSession : IDisposable
{
    private readonly MixerEngine _engine;
    private readonly Func<NodeOutput> _output;
    private readonly TimeProvider _clock;
    public Guid Id { get; } = Guid.NewGuid();
    public Guid Layout { get; private set; } = Guid.NewGuid();
    public string Name { get; private set; }
    public long Revision { get; private set; }
    public Func<NodeDeploymentCapability?> DeploymentCapability { get; set; }=()=>null;
    public Func<NodeMonitorCapability?> MonitorCapability { get; set; }=()=>null;
    public Func<NodeHealthReport?> HealthReport { get; set; }=()=>null;
    public void Rename(string name) => Name = NodeStartupOptions.ValidateName(name);
    public NodeSession(MixerEngine engine,string name,Func<NodeOutput> output,TimeProvider? clock=null)
    { _engine = engine; Name = NodeStartupOptions.ValidateName(name); _output = output; _clock=clock??TimeProvider.System; engine.Changed += Changed; }
    private void Changed(ChangeKind kind) {
        if (kind == ChangeKind.Structure) Layout = Guid.NewGuid();
        if(kind is not (ChangeKind.Transport or ChangeKind.PlaybackCompleted or ChangeKind.Preparation or ChangeKind.PlaylistStatus))Revision++;
        ObserveCueChange(kind);
        ObserveMediaTimeChange(kind);
    }
    private static string Short(string text) => text.Length > 96 ? text[..96] : text;
    public NodeState Snapshot()
    {
        var project = _engine.Project;
        var presentation = project.Mode == SetMode.Presentation;
        var rows = project.Layers.Where(l => !presentation || _engine.CanPlayPlaylist(l.Id)).ToArray();
        var playlists = presentation ? rows.Select(l =>
        {
            var state = _engine.ReadPlaylist(l.Id);
            return new NodePlaylistRun(l.Id, state.Phase, state.Next?.Id);
        }).ToArray() : [];
        return new(Id,Layout,Name,Short(project.Name),project.MasterOpacity,project.Blackout,
            _engine.SlotCount,project.LaunchQuantization.ToString(),project.Resolution switch {
                MediaResolution.HD720 => "720p", MediaResolution.FullHD1080 => "1080p", MediaResolution.UltraHD2160 => "2160p", _ => "360p" },
            rows.Select(l => new NodeLayer(l.Id,Short(l.Name),l.Opacity,l.ActiveClip?.Id,l.Paused,project.Hides(l),
                l.Clips.Select(c => c is null || presentation && !PlaylistSettings.Supports(c.Kind)
                    ? null : new NodeClip(c.Id,Short(c.Name),c.Kind)).ToArray())).ToArray(),
            _output(),_engine.QueuedLaunches.Count,DeploymentCapability(),Revision,CueSnapshot(),new(),MediaTimeSnapshot(),MonitorCapability(),HealthReport(),
            new(project.Mode, _engine.AssignedPlaylistFeed, playlists));
    }
    public NodeReply Apply(NodeCommand command)
    {
        string? error = null;
        var received=NodeTiming.Now(_clock);
        if (!Enum.IsDefined(command.Action) || !double.IsFinite(command.Value) || command.Value is < 0 or > 1)
            error = "Invalid command or value.";
        else if (command.Action is not (NodeAction.Status or NodeAction.CueCancel or NodeAction.ClockProbe or NodeAction.MediaTimeRelease) && command.Layout != Layout)
            error = "The set was changed on the node. Look at it and try again.";
        else if (_engine.Project.Mode == SetMode.Presentation && command.Action is
            NodeAction.LaunchColumn or NodeAction.CuePrepare or NodeAction.CueCheck or NodeAction.CueGo or NodeAction.CueArm or NodeAction.CueCommit)
            error = "This node plays feeds. Choose a slide instead.";
        else
        {
            var layer = command.Layer is { } id ? _engine.Find(id) : null;
            if (layer is not null && _engine.Project.Mode == SetMode.Presentation && !_engine.CanPlayPlaylist(layer.Id))
                layer = null;
            switch (command.Action)
            {
                case NodeAction.Status: break;
                case NodeAction.MediaTimeUpdate: case NodeAction.MediaTimeRelease: error=ApplyMediaTime(command); break;
                case NodeAction.ClockProbe:
                    if(command.Clock is not { Version:1 } probe || probe.Id==Guid.Empty)error="Invalid clock probe or timing version.";
                    break;
                case NodeAction.CuePrepare: case NodeAction.CueCheck: case NodeAction.CueGo: case NodeAction.CueCancel: case NodeAction.CueArm: case NodeAction.CueCommit:
                    error=ApplyCue(command); break;
                case NodeAction.Master: _engine.Execute(new(ControlAction.MasterOpacity),command.Value); break;
                case NodeAction.Blackout:
                    if (_engine.Project.Blackout != (command.Value >= .5)) _engine.Execute(new(ControlAction.Blackout));
                    break;
                case NodeAction.StopAll: _engine.StopAll(); break;
                case NodeAction.CancelQueued: _engine.CancelQueuedLaunches(); break;
                case NodeAction.LaunchColumn when command.Slot >= 0 && command.Slot < _engine.SlotCount:
                    if (_engine.Project.Layers.Any(l => !l.IgnoreColumnLaunch && l.Clips.ElementAtOrDefault(command.Slot)?.Kind.IsLiveInput() == true))
                        error = "The column holds a camera or another live input. Start it on the node.";
                    else _engine.LaunchColumn(command.Slot);
                    break;
                case NodeAction.LayerOpacity when layer is not null:
                    _engine.Execute(new(ControlAction.LayerOpacity,layer.Id),command.Value); break;
                case NodeAction.StopLayer when layer is not null: _engine.Execute(new(ControlAction.StopLayer,layer.Id)); break;
                case NodeAction.LaunchClip when layer is not null && command.Clip is { } clip:
                    var slot = layer.Clips.FindIndex(c => c?.Id == clip);
                    if (slot < 0) error = "The clip is not in this layer any more.";
                    else if (_engine.Project.Mode == SetMode.Presentation)
                    {
                        if (!_engine.StartPlaylist(layer.Id, clip)) error = "Choose an image, a video or a GIF of this feed.";
                    }
                    else if (layer.Clips[slot]!.Kind.IsLiveInput()) error = "Start this live input on the node.";
                    else _engine.Execute(new(ControlAction.LaunchClip,layer.Id,slot));
                    break;
                default: error = "It is not there any more."; break;
            }
        }
        var snapshot=Snapshot();
        var clock=error is null && command.Action==NodeAction.ClockProbe ? RecordClockProbe(command.Clock!.Id,received) : null;
        return new(command.Sequence,error is null,error,snapshot,Clock:clock);
    }
    public void Dispose() { ReleaseControllerCues(); _engine.Changed -= Changed; }
}
