using Avalonia.Controls;
using Avalonia.Threading;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Network;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private bool _allowNodeMonitor;
    private Guid _monitorPermission=Guid.NewGuid();
    internal bool AllowNodeMonitor { get=>_allowNodeMonitor; set { if(_allowNodeMonitor==value)return; _allowNodeMonitor=value; _monitorPermission=Guid.NewGuid(); } }
    private IEnumerable<(Window Window,MixerSurface Surface)> NodeOutputs()
    {
        if(_outputWindow is { } window && _outputSurface is { } surface)yield return (window,surface);
        foreach(var output in _additionalOutputs.Values)yield return output;
    }
    private NodeHealthReport NodeHealth()=>new(NodeOutputs().Select(o=> {
        var timing=o.Surface.CpuTimings.Read(); var profile=_engine.Project.Outputs.Profiles.FirstOrDefault(p=>p.Id==o.Surface.OutputProfileId);
        var name = o.Surface.ActivePlaylistFeed is { } feed ? _engine.Find(feed)?.Name ?? "Feed missing" : profile?.Name ?? "Program output";
        return new NodeRenderStatus(o.Surface.OutputInstanceId,o.Surface.OutputProfileId,name,
            (int)(o.Surface.Bounds.Width*o.Window.RenderScaling),(int)(o.Surface.Bounds.Height*o.Window.RenderScaling),o.Surface.OutputFrameCount,o.Surface.RenderFrameAgeMs,
            o.Surface.FramesPerSecond,timing.Median,timing.P95,o.Surface.LastEffectPasses,ShortHealth(o.Surface.RenderError));
    }).Take(4).ToArray(),_media.Diagnostics().Take(8).Select(d=>new NodeDecoderStatus(d.Layer,d.Clip,d.Frames,d.Paused,d.Ended,d.FirstFrameMilliseconds,d.PipeWaitMilliseconds,ShortHealth(d.Error))).ToArray());
    private static string? ShortHealth(string? text)=>text?.Length>160 ? text[..160] : text;
    private async Task<NodeMonitorReply> CaptureNodeMonitor(NodeSession session,NodeMonitorRequest request,CancellationToken token)
    {
        return await await Dispatcher.UIThread.InvokeAsync(async ()=> {
            token.ThrowIfCancellationRequested();
            if(_closing || !ReferenceEquals(_nodeSession,session) || !AllowNodeMonitor)return new NodeMonitorReply(request.Sequence,false,"Host preview permission is off.");
            if(request.Layout!=session.Layout)return new NodeMonitorReply(request.Sequence,false,"Node layout changed; request a new image.");
            var output=NodeOutputs().FirstOrDefault(o=>o.Surface.OutputInstanceId==request.Output);
            if(output.Surface is null)return new NodeMonitorReply(request.Sequence,false,"Output was closed; choose an available output.");
            var permission=_monitorPermission; var project=_engine.Project; var config=project.Outputs; var profile=output.Surface.OutputProfileId;
            var feed = output.Surface.ActivePlaylistFeed;
            try {
                var pixels=await output.Surface.CaptureOutputAsync(request.Width,request.Height,token);
                token.ThrowIfCancellationRequested();
                if(_closing || !ReferenceEquals(_nodeSession,session) || !AllowNodeMonitor || permission!=_monitorPermission || request.Layout!=session.Layout ||
                    !ReferenceEquals(project,_engine.Project) || !ReferenceEquals(config,project.Outputs) || profile!=output.Surface.OutputProfileId || feed!=output.Surface.ActivePlaylistFeed ||
                    !NodeOutputs().Any(o=>ReferenceEquals(o.Surface,output.Surface)))return new NodeMonitorReply(request.Sequence,false,"Output changed; old image discarded.");
                return new NodeMonitorReply(request.Sequence,true,null,new(session.Id,request.Layout,request.Output,pixels.Frame,pixels.Width,pixels.Height,pixels.Rgb));
            } catch(OperationCanceledException) when(!token.IsCancellationRequested) { return new(request.Sequence,false,"No rendered frame within 750 ms; output may be stalled."); }
            catch(IOException e) { return new(request.Sequence,false,ShortHealth(e.Message)); }
            catch(InvalidOperationException e) { return new(request.Sequence,false,ShortHealth(e.Message)); }
        },DispatcherPriority.Background,token);
    }
}
