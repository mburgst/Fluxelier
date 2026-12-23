using Avalonia.Threading;
using VideoMixer.Core;
using VideoMixer.Media;
using VideoMixer.Network;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    internal bool AllowNodeDeployment { get; set; }
    internal string NodeDeploymentCache { get; set; }=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VideoMixer","NodeDeployments");
    internal static readonly PackageLimits DeploymentLimits=new(NodeDeploymentReceiver.MaximumArchiveBytes-32*1024*1024,NodeDeploymentReceiver.MaximumArchiveBytes-32*1024*1024);
    internal string? LastDeploymentBackup { get; private set; }
    private NodeDeploymentReceiver CreateNodeDeployment(NodeSession session)
    {
        (string Path,long Length,DateTime Modified)[] stamps=[];
        return new(Path.Combine(NodeDeploymentCache,"Incoming"),
        async token=>await Dispatcher.UIThread.InvokeAsync(()=>!_closing && ReferenceEquals(_nodeSession,session) && AllowNodeDeployment,DispatcherPriority.Normal,token),
        async (path,token)=> {
            var ready=await SessionPackage.ImportAsync(path,Path.Combine(NodeDeploymentCache,"Packages"),_engine.Limits,token,limits:DeploymentLimits);
            stamps=ready.Project.Resources.Where(r=>r.Kind.IsFileBacked()).Select(r=> { var info=new FileInfo(r.Source); return (r.Source,info.Length,info.LastWriteTimeUtc); }).ToArray();
            return new(ready.Project,ready.SessionPath,ready.Files,ready.Bytes);
        },async (ready,command,token)=> {
            // A locally edited/deleted cache file invalidates readiness; never silently use a new source version.
            if(stamps.Any(s=> { var info=new FileInfo(s.Path); return !info.Exists || info.Length!=s.Length || info.LastWriteTimeUtc!=s.Modified; }))return "Staged media changed locally. Discard and transfer again.";
            return await ActivateNodeDeployment(session,ready,command,token);
        });
    }
    private async Task<string?> ActivateNodeDeployment(NodeSession session,PreparedNodeDeployment ready,NodeCommand command,CancellationToken token)
    {
        MixerProject? original=null,backup=null; string? reason=null; long editRevision=0;
        string? Validate() {
            if(_closing || !ReferenceEquals(_nodeSession,session) || !AllowNodeDeployment)return "Node deployment is disabled or hosting stopped.";
            if(_engine.PerformanceLocked)return MixerEngine.PerformanceLockMessage;
            if(_importing || _fileDialogOpen || _confirmingClose || _recoveryDialog)return "Node has an active local edit/import dialog. Finish it before activation.";
            if(command.Layout!=session.Layout || command.Deployment!.ExpectedRevision!=session.Revision)return "Node changed since review. Refresh and explicitly activate again.";
            if(command.Deployment!.Profile is { } id && (!ready.Project.Outputs.Enabled || !ready.Project.Outputs.Profiles.Any(p=>p.Id==id)))return "Selected output profile is missing from the staged set.";
            return null;
        }
        await Dispatcher.UIThread.InvokeAsync(()=> {
            token.ThrowIfCancellationRequested(); reason=Validate(); if(reason is not null)return;
            editRevision=_engine.PerformanceLockRevision;
            original=_engine.Project; backup=ProjectStorage.CreateSnapshot(original);
            foreach(var layer in backup.Layers)layer.ActiveSlot=null;
        },DispatcherPriority.Normal,token);
        if(reason is not null)return reason;
        var backups=Path.Combine(NodeDeploymentCache,"Backups"); Directory.CreateDirectory(backups);
        var path=Path.Combine(backups,"before-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".mix.json");
        await ProjectStorage.SaveAsync(path,backup!); token.ThrowIfCancellationRequested();
        return await Dispatcher.UIThread.InvokeAsync(()=> {
            token.ThrowIfCancellationRequested(); if(Validate() is { } error)return error;
            if(editRevision!=_engine.PerformanceLockRevision)return "Performance lock changed. Review again before activation.";
            if(!ReferenceEquals(original,_engine.Project))return "Local project changed. Review again before activation.";
            // All media is already immutable and validated. No await between final validation and commit.
            _engine.Load(ready.Project, command.Deployment!.PlaylistFeed); _learnTarget=null; _cutClips=null; _projectPath=null; _dirty=false;
            LastDeploymentBackup=path;
            if(_outputSurface is { } surface)surface.OutputProfileId=command.Deployment!.Profile;
            Refresh();
            var assignment = _engine.AssignedPlaylistFeed is { } feed ? " · feed "+_engine.Find(feed)?.Name : "";
            SetStatus("Deployed "+ready.Project.Name+assignment+" · stopped · prior set backed up locally");
            return (string?)null;
        },DispatcherPriority.Normal,token);
    }
    internal Task CreateDeploymentPackage(string path,CancellationToken token,IProgress<PackageProgress>? progress=null)=>
        SessionPackage.ExportAsync(path,_engine.Project,_engine.Limits,token,progress,limits:DeploymentLimits);
}
