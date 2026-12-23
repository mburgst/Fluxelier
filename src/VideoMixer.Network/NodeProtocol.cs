using System.Buffers.Binary;
using System.Text.Json;
using VideoMixer.Core;

namespace VideoMixer.Network;

public enum NodeAction { Status, LaunchClip, LaunchColumn, StopLayer, StopAll, Master, LayerOpacity, Blackout, CancelQueued,
    DeployBegin, DeployChunk, DeployVerify, DeployStatus, DeployActivate, DeployCancel,
    CuePrepare, CueCheck, CueGo, CueCancel, ClockProbe, CueArm, CueCommit, MediaTimeUpdate, MediaTimeRelease }
public sealed record NodeHello(int Version,string Key,Guid? Monitor=null);
public sealed record NodeCommand(long Sequence,NodeAction Action,Guid Layout,Guid? Layer = null,Guid? Clip = null,int Slot = 0,double Value = 0,NodeDeploymentRequest? Deployment = null,NodeCueRequest? Cue = null,NodeClockRequest? Clock = null,NodeMediaTimeRequest? MediaTime = null);
public sealed record NodeClip(Guid Id,string Name,SourceKind Kind);
public sealed record NodeLayer(Guid Id,string Name,double Opacity,Guid? Active,bool Paused,bool Muted,NodeClip?[] Clips);
public sealed record NodeOutput(bool Open,int Width,int Height,double Fps,string? Error = null);
public sealed record NodePlaylistRun(Guid Feed, PlaylistPhase Phase, Guid? Next);
public sealed record NodePlaylistCapability(SetMode Mode, Guid? AssignedFeed, NodePlaylistRun[] Runs, int Version = 1);
public sealed record NodeState(Guid NodeId,Guid Layout,string Name,string Project,double Master,bool Blackout,int Slots,
    string Quantization,string MediaQuality,NodeLayer[] Layers,NodeOutput Output,int Queued,NodeDeploymentCapability? Deployment = null,long Revision = 0,NodeCueCapability? Cues = null,NodeTimingCapability? Timing = null,NodeMediaTimeCapability? MediaTime = null,NodeMonitorCapability? Monitor=null,NodeHealthReport? Health=null,
    NodePlaylistCapability? Playlist = null);
public sealed record NodeReply(long Sequence,bool Accepted,string? Error,NodeState? State,NodeDeploymentState? Deployment = null,NodeClockReply? Clock = null);

internal static class NodeWire
{
    internal const int Version = 1;
    internal const int MaximumBytes = 1024*1024;
    private static readonly JsonSerializerOptions Json = new() { MaxDepth = 16 };
    internal static async Task Write<T>(Stream stream,T value,CancellationToken cancellation)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value,Json);
        if (bytes.Length > MaximumBytes) throw new IOException("Node message exceeds its size limit.");
        var header = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(header,bytes.Length);
        await stream.WriteAsync(header,cancellation); await stream.WriteAsync(bytes,cancellation);
    }
    internal static async Task<T> Read<T>(Stream stream,CancellationToken cancellation,int maximum = MaximumBytes)
    {
        var header = new byte[4]; await stream.ReadExactlyAsync(header,cancellation);
        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length <= 0 || length > maximum) throw new IOException("Invalid node message length.");
        var bytes = new byte[length]; await stream.ReadExactlyAsync(bytes,cancellation);
        return JsonSerializer.Deserialize<T>(bytes,Json) ?? throw new IOException("Empty node message.");
    }
}
