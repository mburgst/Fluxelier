using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private static readonly TimeSpan ShaderCheckInterval = TimeSpan.FromMilliseconds(400);
    private readonly Dictionary<Guid, ShaderFile> _shaderFiles = [];

    private sealed class ShaderFile
    {
        public string? Source, Fingerprint, Key, Body, Error;
        public bool Bundle;
        public ShaderAsset? Asset;
        public uint[] ChannelTextures = new uint[4];
        public long Read;
        public DateTime NextCheck;
        public Task<ShaderRead>? Check;
    }

    // Asset and Error are both empty when the file still has the known fingerprint.
    private sealed record ShaderRead(string Source, long Started, string Fingerprint, ShaderAsset? Asset = null, string? Error = null, bool Unreachable = false);

    private static ShaderRead ReadShader(string source, string? known = null)
    {
        var started = Environment.TickCount64;
        var fingerprint = source + ":unavailable";
        try
        {
            var info = new FileInfo(source);
            fingerprint = source + ":" + (info.Exists ? info.LastWriteTimeUtc.Ticks + ":" + info.Length : "missing");
            if (fingerprint == known) return new(source, started, fingerprint);
            return info.Exists ? new(source, started, fingerprint, ShaderAsset.Load(source))
                : new(source, started, fingerprint, Error: "Shader file is missing.", Unreachable: true);
        }
        catch (Exception error)
        {
            // Another fingerprint than the one on disk makes the next check read the file again.
            var unreachable = error is IOException or UnauthorizedAccessException;
            return new(source, started, unreachable ? fingerprint + ":unread" : fingerprint, Error: error.Message, Unreachable: unreachable);
        }
    }

    private ShaderFile ShaderFileFor(ClipDefinition clip)
    {
        if (!_shaderFiles.TryGetValue(clip.Id, out var file)) _shaderFiles[clip.Id] = file = new();
        if (file.Source != clip.Source)
        {
            // The first image needs the program right away. Later checks run beside the frames,
            // so a slow network share cannot hold up the picture.
            file.Check = null;
            file.Body = null;
            ApplyShader(file, clip, ReadShader(clip.Source));
        }
        else if (file.Check is { } check)
        {
            if (check.IsCompleted)
            {
                file.Check = null;
                ApplyShader(file, clip, check.Result);
            }
        }
        else if (DateTime.UtcNow >= file.NextCheck)
        {
            var known = file.Fingerprint;
            file.Check = Task.Run(() => ReadShader(clip.Source, known));
        }
        return file;
    }

    private void ApplyShader(ShaderFile file, ClipDefinition clip, ShaderRead read)
    {
        file.NextCheck = DateTime.UtcNow + ShaderCheckInterval;
        if (read.Source != clip.Source || read.Started < file.Read) return;
        file.Source = read.Source;
        file.Read = read.Started;
        // A running shader keeps its picture while a share is offline or an editor holds the file.
        if (read.Fingerprint == file.Fingerprint || read.Unreachable && file.Body is not null) return;
        if (file.Key is { } oldKey)
        {
            if (_programs.Remove(oldKey, out var old)) _gl!.DeleteProgram(old.Handle);
            _failed.Remove(oldKey);
        }
        ReleaseChannels(file);
        file.Fingerprint = read.Fingerprint;
        file.Key = "shader:" + clip.Id + ":" + read.Fingerprint;
        file.Error = read.Error is null ? null : clip.Name + ": " + read.Error;
        file.Body = read.Asset?.Source;
        file.Bundle = read.Asset is not null && ShaderAsset.IsBundle(clip.Source);
        file.Asset = file.Bundle ? read.Asset : null;
    }
}
