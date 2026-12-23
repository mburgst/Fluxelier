using System.Security.Cryptography;
using VideoMixer.Core;

namespace VideoMixer.Network;

// Optional, explicitly versioned extension to control protocol 1. No filenames or paths on the wire.
public sealed record NodeDeploymentCapability(bool Allowed,int Version=1,long MaximumBytes=NodeDeploymentReceiver.MaximumArchiveBytes,int ChunkBytes=NodeDeploymentReceiver.ChunkBytes);
public sealed record NodeDeploymentRequest(Guid Id,int Version=1,long Size=0,string? Sha256=null,long Offset=0,byte[]? Data=null,long ExpectedRevision=0,Guid? Profile=null,Guid? PlaylistFeed=null);
public sealed record NodeDeploymentProfile(Guid Id,string Name,int Width,int Height);
public sealed record NodeDeploymentFeed(Guid Id,string Name);
public sealed record NodeDeploymentState(Guid Id,string Phase,long Received,long Total,string? Project=null,int Files=0,NodeDeploymentProfile[]? Profiles=null,NodeDeploymentFeed[]? Feeds=null);
public sealed record PreparedNodeDeployment(MixerProject Project,string SessionPath,int Files,long Bytes);
public sealed record NodeDeploymentResult(bool Accepted,string? Error,NodeDeploymentState? State);

/// <summary>One connection-owned transfer. Serial requests; validation runs separately from live control.
/// Only generated cache paths are written. Completed imported media is retained for other sets/rollback.</summary>
public sealed class NodeDeploymentReceiver : IAsyncDisposable
{
    public const long MaximumArchiveBytes=2L*1024*1024*1024;
    public const int ChunkBytes=65536;
    private readonly string _root;
    private readonly Func<CancellationToken,Task<bool>> _allowed;
    private readonly Func<string,CancellationToken,Task<PreparedNodeDeployment>> _prepare;
    private readonly Func<PreparedNodeDeployment,NodeCommand,CancellationToken,Task<string?>> _activate;
    private FileStream? _file;
    private string? _stage;
    private string? _hash;
    private NodeDeploymentState? _state;
    private CancellationTokenSource? _job;
    private Task<PreparedNodeDeployment>? _validation;
    private PreparedNodeDeployment? _ready;
    public NodeDeploymentReceiver(string root,Func<CancellationToken,Task<bool>> allowed,
        Func<string,CancellationToken,Task<PreparedNodeDeployment>> prepare,
        Func<PreparedNodeDeployment,NodeCommand,CancellationToken,Task<string?>> activate)
    { _root=Path.GetFullPath(root); _allowed=allowed; _prepare=prepare; _activate=activate; }
    public static bool IsDeployment(NodeAction action)=>action is >=NodeAction.DeployBegin and <=NodeAction.DeployCancel;
    private sealed class Rejected(string message) : Exception(message);
    public async Task<NodeDeploymentResult> HandleAsync(NodeCommand command,CancellationToken cancellation)
    {
        try {
            var request=command.Deployment ?? throw new Rejected("Missing deployment request.");
            if(request.Version!=1 || request.Id==Guid.Empty)throw new Rejected("Unsupported deployment version or ID.");
            if(command.Action==NodeAction.DeployCancel) {
                if(_state?.Id!=request.Id)throw new Rejected("Transfer no longer belongs to this connection.");
                await Clear(); return new(true,null,null);
            }
            if(!await _allowed(cancellation)) { await Clear(); throw new Rejected("Enable Allow session deployment on the node first."); }
            if(command.Action==NodeAction.DeployBegin) {
                if(_state?.Phase=="Activated")await Clear();
                if(_state is not null)throw new Rejected("Cancel the current transfer before beginning another.");
                if(request.Size is <1 or >MaximumArchiveBytes || request.Sha256 is not { Length:64 } hash || !hash.All(Uri.IsHexDigit))throw new Rejected("Invalid package size or SHA256. Limit: 2 GiB.");
                Directory.CreateDirectory(_root); _stage=Path.Combine(_root,".transfer-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_stage);
                _file=new(Path.Combine(_stage,"set.mixpack"),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,ChunkBytes,true);
                _hash=hash.ToUpperInvariant(); _job=new(); _state=new(request.Id,"Receiving",0,request.Size);
                return new(true,null,_state);
            }
            if(_state is null || _state.Id!=request.Id)throw new Rejected("Transfer no longer belongs to this connection.");
            await ObserveValidation();
            switch(command.Action) {
                case NodeAction.DeployStatus: break;
                case NodeAction.DeployChunk:
                    if(_file is null || _state.Phase!="Receiving" || request.Data is not { Length:>0 and <=ChunkBytes } bytes ||
                        request.Offset!=_state.Received || bytes.Length>_state.Total-_state.Received)throw new Rejected("Invalid chunk size, offset or transfer phase.");
                    await _file.WriteAsync(bytes,cancellation); _state=_state with { Received=_state.Received+bytes.Length }; break;
                case NodeAction.DeployVerify:
                    if(_file is null || _state.Phase!="Receiving" || _state.Received!=_state.Total)throw new Rejected("Package is incomplete or already submitted.");
                    await _file.FlushAsync(cancellation); await _file.DisposeAsync(); _file=null;
                    _state=_state with { Phase="Validating" }; _validation=Validate(_job!.Token); break;
                case NodeAction.DeployActivate:
                    if(_state.Phase!="Ready" || _ready is null)throw new Rejected("A fully validated package is required before activation.");
                    if (_state.Feeds is { } feeds && !feeds.Any(f => f.Id == request.PlaylistFeed))
                        throw new Rejected("Choose a playable feed from the staged presentation set.");
                    if (_state.Feeds is null && request.PlaylistFeed is not null)
                        throw new Rejected("Choose a feed only for a presentation set.");
                    if(await _activate(_ready,command,cancellation) is { } error)throw new Rejected(error);
                    _ready=null; _state=_state with { Phase="Activated" }; break;
                default: throw new Rejected("Unknown deployment operation.");
            }
            return new(true,null,_state);
        }
        catch(Rejected error) { return new(false,error.Message,_state); }
        catch(OperationCanceledException) { await Clear(); throw; }
        catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) {
            await Clear(); return new(false,"Deployment storage or validation failed; current playback is unchanged.",null);
        }
    }
    private async Task<PreparedNodeDeployment> Validate(CancellationToken token)
    {
        var path=Path.Combine(_stage!,"set.mixpack");
        await using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,ChunkBytes,true)) {
            var actual=Convert.ToHexString(await SHA256.HashDataAsync(input,token));
            if(actual!=_hash)throw new InvalidDataException("Package checksum mismatch.");
        }
        return await _prepare(path,token);
    }
    private async Task ObserveValidation()
    {
        if(_validation is not { IsCompleted:true } task)return;
        _validation=null; _ready=await task;
        var name=_ready.Project.Name ?? "Untitled";
        _state=_state! with { Phase="Ready",Project=name[..Math.Min(96,name.Length)],Files=_ready.Files,
            Profiles=_ready.Project.Outputs.Enabled ? _ready.Project.Outputs.Profiles.Select(p=>new NodeDeploymentProfile(p.Id,p.Name,p.Width,p.Height)).ToArray() : [],
            Feeds=_ready.Project.Mode == SetMode.Presentation ? _ready.Project.Layers
                .Where(l => l.Clips.Any(c => c is not null && PlaylistSettings.Supports(c.Kind)))
                .Select(l => new NodeDeploymentFeed(l.Id, l.Name[..Math.Min(96, l.Name.Length)])).ToArray() : null };
    }
    private async Task Clear()
    {
        _job?.Cancel();
        if(_validation is { } task)try { await task; } catch { /* Observe and retire this job only. */ }
        if(_file is { } file)await file.DisposeAsync(); _file=null; _validation=null; _ready=null; _state=null;
        _job?.Dispose(); _job=null;
        if(_stage is { } path) {
            if(Path.GetDirectoryName(Path.GetFullPath(path))!=_root || !Path.GetFileName(path).StartsWith(".transfer-",StringComparison.Ordinal))throw new IOException("Invalid transfer cleanup path.");
            if(Directory.Exists(path))Directory.Delete(path,true); _stage=null;
        }
    }
    public async ValueTask DisposeAsync()=>await Clear();
}
