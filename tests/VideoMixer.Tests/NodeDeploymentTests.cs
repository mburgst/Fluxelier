using System.Net;
using System.Security.Cryptography;
using VideoMixer.Core;
using VideoMixer.Media;
using VideoMixer.Network;
using Xunit;

namespace VideoMixer.Tests;

public sealed class NodeDeploymentTests
{
    private sealed class Fixture : IAsyncDisposable
    {
        public string Root { get; }=Path.Combine(Path.GetTempPath(),"Fluxelier-deployment-test-"+Guid.NewGuid());
        public MixerEngine Engine { get; }=new();
        public NodeSession Session { get; }
        public NodeServer Server { get; }
        public bool Allowed=true;
        public int Prepared,Activated,Receivers;
        private readonly object _owner=new();
        public Fixture()
        {
            Directory.CreateDirectory(Root); Engine.SeedDemo(); Session=new(Engine,"Loopback",()=>new(true,320,180,60));
            Session.DeploymentCapability=()=>new(Allowed);
            Server=new(IPAddress.Loopback,0,(command,token)=> { lock(_owner) { token.ThrowIfCancellationRequested(); return Task.FromResult(Session.Apply(command)); } },()=> {
                Receivers++;
                return new(Path.Combine(Root,"incoming"),_=>Task.FromResult(Allowed),async (file,token)=> {
                    var ready=await SessionPackage.ImportAsync(file,Path.Combine(Root,"packages"),Engine.Limits,token,limits:new(32*1024*1024,32*1024*1024));
                    Prepared++; return new(ready.Project,ready.SessionPath,ready.Files,ready.Bytes);
                },(ready,command,token)=> {
                    lock(_owner) {
                        token.ThrowIfCancellationRequested();
                        if(command.Layout!=Session.Layout || command.Deployment!.ExpectedRevision!=Session.Revision)return Task.FromResult<string?>("Review changed node.");
                        Engine.Load(ready.Project,command.Deployment.PlaylistFeed); Activated++; return Task.FromResult<string?>(null);
                    }
                });
            });
        }
        public Task<NodeClient> Connect()=>NodeClient.ConnectAsync(Server.Invitation("127.0.0.1"));
        public async Task<string> Package()
        {
            var e=new MixerEngine(); e.Project.Name="Distributed set"; var row=e.Project.Layers[0];
            var shader=Path.Combine(Root,"wide.frag"); await File.WriteAllTextAsync(shader,"void mainImage(out vec4 c,in vec2 p){c=vec4(0.,1.,0.,1.);}\n/*"+new string('x',170000)+"*/");
            e.SetClip(row.Id,0,MediaImport.FromFile(shader)); e.SetClip(row.Id,1,new() { Name="Original generator",Kind=SourceKind.Generator,Source="Grid" });
            e.ApplyOutputs(e.Project,e.Project.Outputs,OutputConfiguration.ThreeScreens());
            var path=Path.Combine(Root,"payload.mixpack"); await SessionPackage.ExportAsync(path,e.Project,e.Limits); return path;
        }
        public async Task<string> PresentationPackage()
        {
            var engine = new MixerEngine();
            engine.SetProjectMode(SetMode.Presentation);
            var image = Path.Combine(Root, "slide.png");
            await File.WriteAllBytesAsync(image, Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jf2sAAAAASUVORK5CYII="));
            foreach (var row in engine.Project.Layers.Take(2))
                engine.SetClip(row.Id, 0, MediaImport.FromFile(image));
            var path = Path.Combine(Root, "presentation.mixpack");
            await SessionPackage.ExportAsync(path, engine.Project, engine.Limits);
            return path;
        }
        public async ValueTask DisposeAsync() { await Server.DisposeAsync(); Session.Dispose(); Directory.Delete(Root,true); }
    }
    private static async Task Wait(Func<bool> condition)
    { for(var i=0;i<150 && !condition();i++)await Task.Delay(20); Assert.True(condition()); }
    [Fact] public async Task TwoAuthenticatedNodesStageMediaIndependentlyAndActivationIsExplicit()
    {
        await using var a=new Fixture(); await using var b=new Fixture(); using var left=await a.Connect(); using var right=await b.Connect();
        var path=await a.Package(); var live=a.Engine.Project.Layers[0].ActiveClip; var revision=a.Engine.Project.Layers[0].PlaybackRevision;
        var ready=await Task.WhenAll(left.UploadAsync(path),right.UploadAsync(path));
        Assert.All(ready,s=> { Assert.Equal("Ready",s.Phase); Assert.Equal(1,s.Files); Assert.Equal(3,s.Profiles!.Length); });
        Assert.Same(live,a.Engine.Project.Layers[0].ActiveClip); Assert.Equal(revision,a.Engine.Project.Layers[0].PlaybackRevision); Assert.Equal(0,a.Activated);
        var reply=await left.DeploymentAsync(NodeAction.DeployActivate,new(ready[0].Id,ExpectedRevision:left.State.Revision));
        Assert.True(reply.Accepted); Assert.Equal("Distributed set",a.Engine.Project.Name); Assert.Equal(1,a.Activated); Assert.Equal(0,b.Activated);
        Assert.All(a.Engine.Project.Layers,l=>Assert.Null(l.ActiveClip)); Assert.True(a.Engine.Project.Outputs.Enabled);
        var local=a.Engine.Project.Resources.Single(r=>r.Kind==SourceKind.Shader).Source;
        Assert.StartsWith(Path.Combine(a.Root,"packages"),local); Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(a.Root,"wide.frag")),await File.ReadAllBytesAsync(local));
        Assert.False((await left.DeploymentAsync(NodeAction.DeployActivate,new(ready[0].Id,ExpectedRevision:left.State.Revision))).Accepted);
        var next=await left.UploadAsync(path); Assert.Equal("Ready",next.Phase); Assert.NotEqual(ready[0].Id,next.Id);
        Assert.True((await left.DeploymentAsync(NodeAction.DeployCancel,new(next.Id))).Accepted);
        Assert.True((await right.DeploymentAsync(NodeAction.DeployCancel,new(ready[1].Id))).Accepted);
        Assert.NotEmpty(Directory.GetDirectories(Path.Combine(b.Root,"packages"))); // Published media is never deleted by cancellation.
        left.Dispose(); await Wait(()=>!a.Server.ControllerConnected); Assert.True(File.Exists(local));
    }

    [Fact]
    public async Task TwoNodesActivateDifferentPresentationFeedsAndCommandsStayWithinEachAssignment()
    {
        await using var a = new Fixture();
        await using var b = new Fixture();
        using var left = await a.Connect();
        using var right = await b.Connect();
        var package = await a.PresentationPackage();
        var ready = await Task.WhenAll(left.UploadAsync(package), right.UploadAsync(package));
        var first = ready[0].Feeds![0].Id;
        var second = ready[1].Feeds![1].Id;
        Assert.False((await left.DeploymentAsync(NodeAction.DeployActivate,
            new(ready[0].Id, ExpectedRevision:left.State.Revision))).Accepted);
        Assert.False((await left.DeploymentAsync(NodeAction.DeployActivate,
            new(ready[0].Id, ExpectedRevision:left.State.Revision, PlaylistFeed:Guid.NewGuid()))).Accepted);
        Assert.True((await left.DeploymentAsync(NodeAction.DeployActivate,
            new(ready[0].Id, ExpectedRevision:left.State.Revision, PlaylistFeed:first))).Accepted);
        Assert.True((await right.DeploymentAsync(NodeAction.DeployActivate,
            new(ready[1].Id, ExpectedRevision:right.State.Revision, PlaylistFeed:second))).Accepted);

        Assert.Equal(SetMode.Presentation, left.State.Playlist!.Mode);
        Assert.Equal(first, left.State.Playlist.AssignedFeed);
        Assert.Equal(second, right.State.Playlist!.AssignedFeed);
        var assigned = Assert.Single(left.State.Layers);
        Assert.Null(assigned.Active);
        Assert.Equal(first, assigned.Id);
        Assert.Equal(second, Assert.Single(right.State.Layers).Id);
        Assert.False((await left.SendAsync(NodeAction.LaunchClip, second, assigned.Clips[0]!.Id)).Accepted);
        Assert.False((await left.SendAsync(NodeAction.LaunchColumn, slot:0)).Accepted);
        Assert.True((await left.SendAsync(NodeAction.LaunchClip, first, assigned.Clips[0]!.Id)).Accepted);
        Assert.Equal(PlaylistPhase.Preparing, Assert.Single(left.State.Playlist!.Runs).Phase);
        Assert.Equal(PlaylistPhase.Stopped, Assert.Single(right.State.Playlist!.Runs).Phase);
        left.Dispose();
        await Wait(() => !a.Server.ControllerConnected);
        Assert.Equal(PlaylistPhase.Preparing, a.Engine.ReadPlaylist(first).Phase);
    }
    [Fact] public async Task StaleRevisionAndLayoutRejectActivationAndExplicitReviewCanProceed()
    {
        await using var f=new Fixture(); using var client=await f.Connect(); var ready=await client.UploadAsync(await f.Package());
        var old=client.State; Assert.True((await client.SendAsync(NodeAction.Master,value:.37)).Accepted);
        Assert.False((await client.DeploymentAsync(NodeAction.DeployActivate,new(ready.Id,ExpectedRevision:old.Revision),expectedLayout:old.Layout)).Accepted);
        Assert.Equal(0,f.Activated); Assert.Equal(.37,f.Engine.Project.MasterOpacity);
        var current=client.State; f.Engine.SetClip(f.Engine.Project.Layers[0].Id,2,new() { Name="Local edit",Kind=SourceKind.Generator,Source="Grid" });
        Assert.False((await client.DeploymentAsync(NodeAction.DeployActivate,new(ready.Id,ExpectedRevision:current.Revision),expectedLayout:current.Layout)).Accepted);
        Assert.True((await client.DeploymentAsync(NodeAction.DeployActivate,new(ready.Id,ExpectedRevision:client.State.Revision))).Accepted);
    }
    [Fact] public async Task AuthenticationAndPermissionAreCheckedBeforeCreatingTransferFiles()
    {
        await using var f=new Fixture(); var invitation=f.Server.Invitation("127.0.0.1");
        await Assert.ThrowsAnyAsync<Exception>(()=>NodeClient.ConnectAsync(invitation with { Key=new('A',64) })); Assert.Equal(0,f.Receivers);
        f.Allowed=false; using var client=await f.Connect();
        var result=await client.DeploymentAsync(NodeAction.DeployBegin,new(Guid.NewGuid(),Size:10,Sha256:new('A',64)));
        Assert.False(result.Accepted); Assert.False(Directory.Exists(Path.Combine(f.Root,"incoming"))); Assert.Equal(0,f.Prepared);
    }
    [Theory] [InlineData(0)] [InlineData(-1)] [InlineData(2147483649)]
    public async Task ArchiveBudgetIsEnforcedBeforeDiskAllocation(long size)
    {
        await using var f=new Fixture(); using var client=await f.Connect();
        Assert.False((await client.DeploymentAsync(NodeAction.DeployBegin,new(Guid.NewGuid(),Size:size,Sha256:new('A',64)))).Accepted);
        Assert.False(Directory.Exists(Path.Combine(f.Root,"incoming")));
    }
    [Theory] [InlineData("offset")] [InlineData("empty")] [InlineData("oversized")] [InlineData("overflow")] [InlineData("id")] [InlineData("version")]
    public async Task InvalidChunksAndRequestsNeverAdvanceTheTransfer(string fault)
    {
        await using var f=new Fixture(); using var client=await f.Connect(); var id=Guid.NewGuid();
        Assert.True((await client.DeploymentAsync(NodeAction.DeployBegin,new(id,Size:4,Sha256:new('A',64)))).Accepted);
        var request=new NodeDeploymentRequest(id,Offset:fault=="offset" ? 2 : 0,Data:fault=="empty" ? [] : fault=="oversized" ? new byte[65537] : fault=="overflow" ? new byte[5] : [1]);
        if(fault=="id")request=request with { Id=Guid.NewGuid() }; if(fault=="version")request=request with { Version=2 };
        var rejected=await client.DeploymentAsync(NodeAction.DeployChunk,request); Assert.False(rejected.Accepted); Assert.Equal(0,rejected.Deployment!.Received);
        Assert.False((await client.DeploymentAsync(NodeAction.DeployVerify,new(id))).Accepted);
        Assert.True((await client.DeploymentAsync(NodeAction.DeployCancel,new(id))).Accepted); Assert.Empty(Directory.GetDirectories(Path.Combine(f.Root,"incoming")));
    }
    [Fact] public async Task CorruptArchiveHashCannotReachPackageValidationOrActivation()
    {
        await using var f=new Fixture(); using var client=await f.Connect(); var id=Guid.NewGuid();
        await client.DeploymentAsync(NodeAction.DeployBegin,new(id,Size:3,Sha256:new('A',64)));
        await client.DeploymentAsync(NodeAction.DeployChunk,new(id,Data:[1,2,3])); await client.DeploymentAsync(NodeAction.DeployVerify,new(id));
        NodeReply result; do { await Task.Delay(15); result=await client.DeploymentAsync(NodeAction.DeployStatus,new(id)); } while(result.Deployment?.Phase=="Validating");
        Assert.False(result.Accepted); Assert.Equal(0,f.Prepared); Assert.Equal(0,f.Activated); Assert.NotNull(f.Engine.Project.Layers[0].ActiveClip);
    }
    [Fact] public async Task InvalidPackageWithCorrectArchiveHashStillFailsInnerValidation()
    {
        await using var f=new Fixture(); using var client=await f.Connect(); var path=Path.Combine(f.Root,"bad.mixpack"); await File.WriteAllBytesAsync(path,[1,2,3,4]);
        await Assert.ThrowsAsync<IOException>(()=>client.UploadAsync(path)); Assert.Equal(0,f.Prepared); Assert.Equal(0,f.Activated); Assert.True(client.Connected);
    }
    [Fact] public async Task DisconnectDiscardsOnlyOwnedPartialTransferAndNeverStopsPlayback()
    {
        await using var f=new Fixture(); using var client=await f.Connect(); var id=Guid.NewGuid(); var live=f.Engine.Project.Layers[0].ActiveClip;
        var foreign=Path.Combine(f.Root,"incoming","keep-me"); Directory.CreateDirectory(foreign); await File.WriteAllTextAsync(Path.Combine(foreign,"sentinel"),"retain");
        await client.DeploymentAsync(NodeAction.DeployBegin,new(id,Size:100,Sha256:new('A',64)));
        await client.DeploymentAsync(NodeAction.DeployChunk,new(id,Data:[1,2,3])); client.Dispose(); await Wait(()=>!f.Server.ControllerConnected);
        Assert.Equal(new[] {foreign},Directory.GetDirectories(Path.Combine(f.Root,"incoming"))); Assert.Same(live,f.Engine.Project.Layers[0].ActiveClip);
        using var next=await f.Connect(); Assert.False((await next.DeploymentAsync(NodeAction.DeployStatus,new(id))).Accepted);
    }
    [Fact] public async Task ValidationDoesNotBlockStatusOrLiveControlAndHostRevocationCancelsIt()
    {
        var root=Path.Combine(Path.GetTempPath(),"Fluxelier-deploy-validation-"+Guid.NewGuid()); var allowed=true; var cancelled=false;
        var prepareStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var receiver=new NodeDeploymentReceiver(root,_=>Task.FromResult(allowed),async (_,token)=> {
            try
            {
                prepareStarted.SetResult();
                await Task.Delay(Timeout.Infinite,token);
            }
            finally { cancelled=true; }
            return new(new MixerEngine().Project,"",0,0);
        },(_,_,_)=>Task.FromResult<string?>(null));
        try {
            var bytes=new byte[] {1,2,3}; var id=Guid.NewGuid();
            Task<NodeDeploymentResult> Send(NodeAction action,NodeDeploymentRequest r)=>receiver.HandleAsync(new(1,action,Guid.Empty,Deployment:r),CancellationToken.None);
            Assert.True((await Send(NodeAction.DeployBegin,new(id,Size:3,Sha256:Convert.ToHexString(SHA256.HashData(bytes))))).Accepted);
            await Send(NodeAction.DeployChunk,new(id,Data:bytes)); await Send(NodeAction.DeployVerify,new(id));
            // "Validating" also includes archive hashing, before the injected prepare callback starts.
            await prepareStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Validating",(await Send(NodeAction.DeployStatus,new(id))).State!.Phase);
            allowed=false; Assert.False((await Send(NodeAction.DeployStatus,new(id))).Accepted); Assert.True(cancelled); Assert.Empty(Directory.GetDirectories(root));
        } finally { await receiver.DisposeAsync(); if(Directory.Exists(root))Directory.Delete(root,true); }
    }
    [Fact] public async Task LegacyControlNodesStayCompatibleAndDoNotPretendToSupportDeployment()
    {
        var e=new MixerEngine(); using var s=new NodeSession(e,"Legacy",()=>new(false,0,0,0));
        await using var host=new NodeServer(IPAddress.Loopback,0,(c,_)=>Task.FromResult(s.Apply(c)));
        using var client=await NodeClient.ConnectAsync(host.Invitation("127.0.0.1")); Assert.Null(client.State.Deployment);
        await Assert.ThrowsAsync<IOException>(()=>client.UploadAsync("not opened")); Assert.True((await client.SendAsync(NodeAction.Status)).Accepted);
    }
}
