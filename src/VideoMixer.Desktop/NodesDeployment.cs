using Avalonia.Controls;
using Avalonia.Layout;
using VideoMixer.Core;
using VideoMixer.Media;
using VideoMixer.Network;

namespace VideoMixer.Desktop;

internal sealed partial class NodesWindow
{
    private CancellationTokenSource? _deploymentJob;
    private Button _stageDeployment=null!,_cancelDeployment=null!;
    private readonly TextBlock _deploymentNotice=Ui.Help("Stage a snapshot of the current set and its entire media library. Activation is a separate action on each node.");
    internal bool DeploymentBusy=>_deploymentJob is not null;
    internal int ReadyDeployments=>_nodes.Count(n=>n.Ready is not null);
    private Control BuildDeployment()
    {
        var stage=_stageDeployment=Ui.Button("Stage current set on selected nodes",()=>_ = DeploySelected(),"primary");
        var cancel=_cancelDeployment=Ui.Button("Cancel transfer",()=>_deploymentJob?.Cancel()); cancel.IsEnabled=false;
        _timer.Tick+=(_,_)=> { stage.IsEnabled=!DeploymentBusy; cancel.IsEnabled=DeploymentBusy; };
        return Ui.Card(Ui.Stack(Ui.Text("DEPLOY SET & MEDIA",11,StudioColors.Muted,true),_deploymentNotice,Ui.Row(stage,cancel),
            Ui.Help("Up to two transfers at once · 2 GiB package limit · receive permission is set on each host. Live control remains available. No automatic activation or retry.")),12);
    }
    internal async Task DeploySelected()
    {
        if(DeploymentBusy)return;
        var targets=_nodes.Where(n=>n.Selected.IsChecked==true && n.Client.Connected).ToArray();
        if(targets.Length==0) { _deploymentNotice.Text="Select connected destination nodes first."; return; }
        var presentation = _owner.IsPresentationSet;
        if (!targets.Any(n => n.CanStage(presentation)))
        {
            _deploymentNotice.Text = presentation ? "Select a node with Presentation support and enable deployment on that host."
                : "No selected node is ready to receive. Enable deployment on the host or discard its previous staged set.";
            return;
        }
        using var job=CancellationTokenSource.CreateLinkedTokenSource(_stop.Token); _deploymentJob=job;
        _stageDeployment.IsEnabled=false; _cancelDeployment.IsEnabled=true;
        var root=Path.Combine(Path.GetTempPath(),"Fluxelier-deploy-"+Guid.NewGuid().ToString("N"));
        try {
            Directory.CreateDirectory(root);
            var package=Path.Combine(root,"set.mixpack");
            _deploymentNotice.Text="Preparing one immutable set snapshot and media package…";
            await _owner.CreateDeploymentPackage(package,job.Token,new Progress<PackageProgress>(p=> {
                if(!_closed && ReferenceEquals(_deploymentJob,job))_deploymentNotice.Text=$"Packaging · {p.Files}/{p.TotalFiles} files · {p.Bytes/1048576d:N1}/{p.TotalBytes/1048576d:N1} MiB";
            }));
            using var slots=new SemaphoreSlim(2);
            var results=await Task.WhenAll(targets.Select(async node=> {
                await slots.WaitAsync(job.Token);
                try { return await node.Stage(package,presentation,job.Token); } finally { slots.Release(); }
            }));
            _deploymentNotice.Text=$"{results.Count(r=>r)} / {targets.Length} nodes ready. " + (presentation
                ? "Choose one feed on each node, then activate the set."
                : "Choose each output profile below, then activate the set.");
        }
        catch(Exception error) { _deploymentNotice.Text=error is OperationCanceledException ? "Transfer cancelled. Review each node; already ready packages remain staged until discarded/disconnected." : "Deployment preparation failed: "+error.Message; }
        finally {
            _deploymentJob=null;
            _stageDeployment.IsEnabled=true; _cancelDeployment.IsEnabled=false;
            // This random temporary directory belongs exclusively to this export job.
            if(Path.GetDirectoryName(Path.GetFullPath(root))==Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) && Path.GetFileName(root).StartsWith("Fluxelier-deploy-",StringComparison.Ordinal))
                try { Directory.Delete(root,true); } catch(Exception error) when(error is IOException or UnauthorizedAccessException) { /* Keep owned files if an external process still holds them. */ }
        }
    }
    private sealed partial class NodeView
    {
        public NodeDeploymentState? Ready { get; private set; }
        private bool _deployBusy;
        private readonly TextBlock _deployState=Ui.Help("");
        private readonly ProgressBar _progress=new() { Minimum=0,Maximum=1,Height=5,HorizontalAlignment=HorizontalAlignment.Stretch };
        private readonly ComboBox _profile=new() { Name="DeploymentProfile",HorizontalAlignment=HorizontalAlignment.Stretch };
        private readonly ComboBox _feed = new() { Name = "DeploymentFeed", HorizontalAlignment = HorizontalAlignment.Stretch,
            IsVisible = false, PlaceholderText = "Choose a feed for this node" };
        private Button _activate=null!,_discard=null!;
        private sealed record ProfileChoice(Guid? Id,string Name) { public override string ToString()=>Name; }
        private Control BuildDeploymentControls()
        {
            _activate=Ui.Button("Activate staged set",()=>_ = Activate(),"primary");
            _discard=Ui.Button("Discard staged set",()=>_ = Discard());
            _feed.MinHeight = 40;
            _feed.SelectionChanged += (_, _) => RefreshDeployment();
            _profile.ItemsSource=new[] { new ProfileChoice(null,"Full canvas · keep local monitor") }; _profile.SelectedIndex=0;
            return new Expander { Header="Deployment & output profile",IsExpanded=true,HorizontalAlignment=HorizontalAlignment.Stretch,
                Content=Ui.Stack(_deployState,_progress,
                    Ui.Help("Activation backs up the previous set and opens the new one stopped. The monitor is configured on the node."),
                    _feed,_profile,Ui.Row(_activate,_discard)) };
        }
        private void RefreshDeployment()
        {
            _activate.IsEnabled=_discard.IsEnabled=Ready is not null && !_deployBusy && Client.Connected;
            _activate.IsEnabled &= Client.State.Deployment is { Version:1,Allowed:true };
            _activate.IsEnabled &= Ready?.Feeds is null || _feed.SelectedItem is ProfileChoice;
            _profile.IsEnabled=Ready is not null && !_deployBusy;
            _feed.IsVisible = Ready?.Feeds is not null;
            _feed.IsEnabled = Ready is not null && !_deployBusy;
            if(!_deployBusy && Ready is null)_deployState.Text=Client.State.Deployment switch {
                null=>"This node does not support deployment. Update it to 0.34+.",
                { Allowed:false }=>"Receive disabled · enable Allow session deployment on the host.",
                _=>"Ready to receive a set · current playback is independent."
            };
        }
        public bool CanStage(bool presentation) => Ready is null && !_deployBusy &&
            Client.State.Deployment is { Version:1,Allowed:true } && (!presentation || Client.State.Playlist is { Version:1 });

        public async Task<bool> Stage(string path,bool presentation,CancellationToken token)
        {
            if(_deployBusy || Ready is not null) { _result.Text="Discard or activate this node’s existing staged set first."; return false; }
            if(Client.State.Deployment is not { Version:1,Allowed:true }) { _result.Text="Node needs 0.34+ and Allow session deployment enabled."; return false; }
            if (presentation && Client.State.Playlist is not { Version:1 }) { _result.Text = "Update this node to a release with Presentation support."; return false; }
            _deployBusy=true; RefreshDeployment();
            try {
                Ready=await Client.UploadAsync(path,new Progress<NodeTransferProgress>(p=> {
                    if(!_window._closed && _deployBusy) { _progress.Value=p.Total>0 ? p.Bytes/(double)p.Total : 0; _deployState.Text=$"{p.Phase} · {p.Bytes/1048576d:N1}/{p.Total/1048576d:N1} MiB"; }
                }),token);
                _profile.ItemsSource=new[] { new ProfileChoice(null,"Full canvas · keep local monitor") }.Concat((Ready.Profiles ?? []).Select(p=>new ProfileChoice(p.Id,$"{p.Name} · {p.Width} × {p.Height}"))).ToArray(); _profile.SelectedIndex=0;
                _feed.ItemsSource = (Ready.Feeds ?? []).Select((f, i) => new ProfileChoice(f.Id, $"{i + 1:00} · {f.Name}")).ToArray();
                _feed.SelectedIndex = -1;
                _deployState.Text = $"Staged: {Ready.Project} · {Ready.Files} media files · verified" +
                    (Ready.Feeds is { Length:0 } ? " · no playable feeds" : ""); Refresh(); return true;
            }
            catch(Exception error) { _result.Text=error is OperationCanceledException ? "Transfer cancelled; playback retained." : error.Message; return false; }
            finally { _deployBusy=false; RefreshDeployment(); }
        }
        private async Task Activate()
        {
            var feed = (_feed.SelectedItem as ProfileChoice)?.Id;
            if(_deployBusy || Ready is not { } ready || ready.Feeds is not null && feed is null)return; _deployBusy=true; RefreshDeployment();
            try {
                var reply=await Client.DeploymentAsync(NodeAction.DeployActivate,new(ready.Id,ExpectedRevision:Client.State.Revision,
                    Profile:(_profile.SelectedItem as ProfileChoice)?.Id,PlaylistFeed:ready.Feeds is null ? null : feed),_window._stop.Token,Client.State.Layout);
                if(reply.Accepted) { Ready=null; _result.Text=ready.Feeds is null ? "Activated · clips stopped · prior set backed up on node"
                    : "Feed assigned · choose a slide and press Play from slide to start."; }
                else { _result.Text=reply.Error; if(reply.Deployment is null)Ready=null; }
                Refresh();
            }
            catch { Ready=null; _result.Text="Disconnected · activation may have completed. Inspect the node and pair explicitly; do not replay automatically."; }
            finally { _deployBusy=false; RefreshDeployment(); }
        }
        private async Task Discard()
        {
            if(_deployBusy || Ready is not { } ready)return; _deployBusy=true;
            try { var reply=await Client.DeploymentAsync(NodeAction.DeployCancel,new(ready.Id),_window._stop.Token); if(reply.Accepted) { Ready=null; _progress.Value=0; } else _result.Text=reply.Error; }
            catch { Ready=null; _result.Text="Disconnected · completed cached media is retained; current playback continues."; }
            finally { _deployBusy=false; RefreshDeployment(); }
        }
    }
}
