using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using VideoMixer.Network;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private NodeServer? _nodeServer;
    private NodeSession? _nodeSession;
    private NodeDiscoveryHost? _nodeDiscovery;
    internal bool NodeDiscoverable => _nodeDiscovery is not null;
    private string? _nodeDiscoveryError;
    internal string? NodeDiscoveryError => _nodeDiscoveryError ?? _nodeDiscovery?.Error;
    private NodesWindow? _nodesWindow;
    private Button? _nodesButton;
    internal NodeServer? NodeHost => _nodeServer;
    internal string? NodeHostName => _nodeSession?.Name;
    private void OpenNodes()
    {
        if (_nodesWindow is not null) { _nodesWindow.Activate(); return; }
        _nodesWindow = new(this); _nodesWindow.Closed += (_,_) => _nodesWindow = null; _nodesWindow.ShowTool(this);
    }
    private void StartNodeInstance(NodeStartupOptions options,IPAddress? listenAddress = null)
    {
        string? failure = null;
        try { StartNodeHost(options.Name, options.Port, listenAddress, options.Discoverable); OpenOutput(); }
        catch (Exception error) { failure = "Node could not start: " + error.Message; SetStatus(failure); }
        OpenNodes(); _nodesWindow!.ShowHost(options,failure);
    }
    internal void RenameNode(string name)
    {
        _nodeSession?.Rename(name); _nodeDiscovery?.Rename(name);
        if (Program.NodeOptions is not null) Title = $"{Program.ProductName} · Node · {_nodeSession?.Name}";
    }
    internal async Task SetNodeDiscovery(bool enabled)
    {
        _nodeDiscoveryError = null;
        var old = _nodeDiscovery; _nodeDiscovery = null;
        if (old is not null) await old.DisposeAsync();
        if (enabled && _nodeServer is { } server && _nodeSession is { } session)
            try { _nodeDiscovery = new(new(session.Id, session.Name, server.Port)); }
            catch (Exception error) when (error is System.Net.Sockets.SocketException or IOException or System.Net.NetworkInformation.NetworkInformationException)
            { _nodeDiscoveryError = error.Message; }
    }
    internal void StartNodeHost(string name,int port,IPAddress? listenAddress = null,bool discoverable = true)
    {
        if (_nodeServer is not null) return;
        var session = new NodeSession(_engine,name,() => {
            var surface = _outputSurface; var scale = _outputWindow?.RenderScaling ?? 1;
            return new(surface is not null,(int)((surface?.Bounds.Width ?? 0)*scale),(int)((surface?.Bounds.Height ?? 0)*scale),
                surface?.FramesPerSecond ?? 0,surface?.RenderError ?? _engine.Project.Layers.Select(l => _media.ErrorFor(l.Id)).FirstOrDefault(e => e is not null));
        });
        session.DeploymentCapability=()=>new(AllowNodeDeployment);
        session.MonitorCapability=()=>new(AllowNodeMonitor);
        session.HealthReport=NodeHealth;
        session.CuePreparationDetail=plan=>string.Join(" · ",plan.Clips.Select(t=>_media.PreparationStatus(t)).Distinct());
        session.MediaTimeStarted=_media.BindMediaTime;
        session.MediaTimeReleased=_media.ReleaseMediaTime;
        session.MediaTimeSourcesCurrent=_media.MediaTimeSourcesCurrent;
        session.MediaTimeFrameError=_media.MediaTimeFrameError;
        try
        {
            _nodeServer = new(listenAddress ?? IPAddress.Any,port,async (command,token) => await Dispatcher.UIThread.InvokeAsync(() => {
                token.ThrowIfCancellationRequested();
                if (_closing || !ReferenceEquals(_nodeSession,session)) throw new OperationCanceledException("Node host has stopped.");
                return session.Apply(command);
            },DispatcherPriority.Normal,token),()=>CreateNodeDeployment(session),async ()=>await Dispatcher.UIThread.InvokeAsync(session.ReleaseControllerCues),
                (request,token)=>CaptureNodeMonitor(session,request,token));
            _nodeSession = session; if (_nodesButton is not null) _nodesButton.Content = "Nodes · hosting";
            RenameNode(name);
            // Tests bind loopback explicitly and never announce themselves on the LAN.
            if (discoverable && listenAddress is null) _ = SetNodeDiscovery(true);
            SetStatus("Node control enabled · use Nodes to pair or stop hosting");
        }
        catch { session.Dispose(); throw; }
    }
    internal async Task StopNodeHost()
    {
        var server = _nodeServer; _nodeServer = null;
        AllowNodeDeployment=false;
        AllowNodeMonitor=false;
        if (_nodesButton is not null) _nodesButton.Content = "Nodes";
        _nodeSession?.Dispose(); _nodeSession = null;
        await SetNodeDiscovery(false);
        if (server is not null)
        {
            await server.DisposeAsync();
            if (!_closing) SetStatus("Node hosting stopped · local playback continues");
        }
    }
    internal string[] OutputDisplays() => Screens.All.Select((s,i) => $"{i+1:00} · {s.Bounds.Width} × {s.Bounds.Height}"+(s.IsPrimary ? " · primary" : "")).ToArray();
    internal void ShowOutputOn(int index,bool fullscreen)
    {
        if (index < 0 || index >= Screens.All.Count) return;
        OpenOutput(); var screen = Screens.All[index]; var window = _outputWindow!;
        window.WindowState = WindowState.Normal;
        window.Position = new PixelPoint(screen.Bounds.X,screen.Bounds.Y);
        if (fullscreen) window.WindowState = WindowState.FullScreen;
        SetStatus($"Output on display {index+1} · {screen.Bounds.Width} × {screen.Bounds.Height} · Esc leaves fullscreen");
    }
}
