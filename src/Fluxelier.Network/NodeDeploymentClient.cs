using System.Security.Cryptography;

namespace Fluxelier.Network;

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
        if(State.Deployment is not { Version:1,Allowed:true })throw new IOException("This node does not take sets. That is turned on there, under “This computer”.");
        await using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,NodeDeploymentReceiver.ChunkBytes,true);
        var length=input.Length;
        if(length is <1 or >NodeDeploymentReceiver.MaximumArchiveBytes)throw new IOException("The set and its media are larger than 2 GB. Copy them to the node by hand.");
        progress?.Report(new(0,length,"Preparing"));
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
                if(count==0)throw new IOException("The package changed while it was sent.");
                await Send(NodeAction.DeployChunk,new(id,Offset:offset,Data:buffer.AsSpan(0,count).ToArray())); offset+=count;
                progress?.Report(new(offset,length,"Sending"));
            }
            var state=await Send(NodeAction.DeployVerify,new(id));
            using var validation=CancellationTokenSource.CreateLinkedTokenSource(cancellation); validation.CancelAfter(TimeSpan.FromMinutes(10));
            while(state?.Phase=="Validating") {
                progress?.Report(new(length,length,"The node checks it"));
                await Task.Delay(250,validation.Token); state=await Send(NodeAction.DeployStatus,new(id));
            }
            if(state?.Phase!="Ready")throw new IOException("The node did not confirm the set.");
            progress?.Report(new(length,length,"Ready")); return state;
        }
        catch {
            // No retries, especially after an uncertain acknowledgement. Clean only a confirmed live connection.
            if(started && Connected)try { await DeploymentAsync(NodeAction.DeployCancel,new(id)); } catch { }
            throw;
        }
    }
}
