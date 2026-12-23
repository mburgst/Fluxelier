using System.Security.Cryptography;

namespace VideoMixer.Network;

public sealed record NodeTransferProgress(long Bytes,long Total,string Phase);
public sealed partial class NodeClient
{
    public Task<NodeReply> DeploymentAsync(NodeAction action,NodeDeploymentRequest request,CancellationToken cancellation=default,Guid? expectedLayout=null)
    {
        if(!NodeDeploymentReceiver.IsDeployment(action))throw new ArgumentOutOfRangeException(nameof(action));
        return Exchange(new(0,action,expectedLayout ?? State.Layout,Deployment:request),TimeSpan.FromSeconds(45),cancellation);
    }
    public async Task<NodeDeploymentState> UploadAsync(string path,IProgress<NodeTransferProgress>? progress=null,CancellationToken cancellation=default)
    {
        if(State.Deployment is not { Version:1,Allowed:true })throw new IOException("Node does not allow deployment version 1. Enable it on a compatible node.");
        await using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,NodeDeploymentReceiver.ChunkBytes,true);
        var length=input.Length;
        if(length is <1 or >NodeDeploymentReceiver.MaximumArchiveBytes)throw new IOException("Deployment package must be at most 2 GiB.");
        progress?.Report(new(0,length,"Hashing package"));
        var hash=Convert.ToHexString(await SHA256.HashDataAsync(input,cancellation)); input.Position=0;
        var id=Guid.NewGuid(); var started=false;
        async Task<NodeDeploymentState?> Send(NodeAction action,NodeDeploymentRequest request) {
            var reply=await DeploymentAsync(action,request,cancellation);
            if(!reply.Accepted)throw new IOException(reply.Error ?? "Deployment rejected."); return reply.Deployment;
        }
        try {
            await Send(NodeAction.DeployBegin,new(id,Size:length,Sha256:hash)); started=true;
            var buffer=new byte[NodeDeploymentReceiver.ChunkBytes]; long offset=0;
            while(offset<length) {
                var count=await input.ReadAsync(buffer.AsMemory(0,(int)Math.Min(buffer.Length,length-offset)),cancellation);
                if(count==0)throw new IOException("Package changed during transfer.");
                await Send(NodeAction.DeployChunk,new(id,Offset:offset,Data:buffer.AsSpan(0,count).ToArray())); offset+=count;
                progress?.Report(new(offset,length,"Transferring"));
            }
            var state=await Send(NodeAction.DeployVerify,new(id));
            using var validation=CancellationTokenSource.CreateLinkedTokenSource(cancellation); validation.CancelAfter(TimeSpan.FromMinutes(10));
            while(state?.Phase=="Validating") {
                progress?.Report(new(length,length,"Validating on node · current output continues"));
                await Task.Delay(250,validation.Token); state=await Send(NodeAction.DeployStatus,new(id));
            }
            if(state?.Phase!="Ready")throw new IOException("Node did not confirm a ready package.");
            progress?.Report(new(length,length,"Ready · activation is separate")); return state;
        }
        catch {
            // No retries, especially after an uncertain acknowledgement. Clean only a confirmed live connection.
            if(started && Connected)try { await DeploymentAsync(NodeAction.DeployCancel,new(id)); } catch { }
            throw;
        }
    }
}
