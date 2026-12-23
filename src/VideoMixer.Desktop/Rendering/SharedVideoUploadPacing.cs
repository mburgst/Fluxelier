using System.Diagnostics;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

internal readonly record struct VideoUploadScope(Guid LayerId, long PlaybackRevision, ClipPlayback Playback);

/// <summary>One upload budget for the local outputs participating in an Avalonia composition batch.</summary>
internal sealed class SharedVideoUploadPacing
{
    internal const int BatchByteLimit = 24 * 1024 * 1024;
    internal const int MaximumNewDeferrals = 4;
    private static readonly long BatchCpuLimit = Stopwatch.Frequency * 4 / 1000;
    private static readonly long MaximumTextureAge = Stopwatch.Frequency * 50 / 1000;
    private static readonly long MaximumNewFrameAge = Stopwatch.Frequency * 12 / 1000;
    private object? _batch;
    private long _number, _bytes, _uploadTicks;
    private int _newDeferrals;
    private bool _inlineRecoveryUsed;

    internal void BeginBatch(object batch)
    {
        if (ReferenceEquals(_batch, batch)) return;
        _batch = batch;
        _number++;
        _bytes = _uploadTicks = 0;
        _newDeferrals = 0;
        _inlineRecoveryUsed = false;
    }

    internal void Reset()
    {
        _batch = null;
        _bytes = _uploadTicks = 0;
        _newDeferrals = 0;
        _inlineRecoveryUsed = false;
    }

    internal void RecordUpload(long bytes, long elapsedTicks)
    {
        _bytes += bytes;
        _uploadTicks += elapsedTicks;
    }

    internal bool TryKeepWhileRecovering(long age)
    {
        if (_batch is null) return false;
        if (!_inlineRecoveryUsed || age >= Stopwatch.Frequency * 120 / 1000)
        {
            _inlineRecoveryUsed = true;
            return false;
        }
        return true;
    }

    internal bool TryDefer(long uploadedVersion, long requestedVersion, long lastUpload, long publishedAt, long now, int bytes,
        ref long deferredBatch, out bool newDeferral, bool stagingBusy = false)
    {
        newDeferral = false;
        if (_batch is null || uploadedVersion <= 0 || requestedVersion != uploadedVersion + 1 ||
            now - lastUpload >= MaximumTextureAge) return false;

        // A second output can reuse the same version in this batch. The next batch
        // uploads the latest version even when its ordinary budget has been spent.
        if (deferredBatch != 0) return deferredBatch == _number;
        // Leave time for the next display callback before a 30 Hz source advances again.
        if (publishedAt <= 0 || publishedAt > now || now - publishedAt > MaximumNewFrameAge) return false;
        if (_newDeferrals >= MaximumNewDeferrals || !stagingBusy && _bytes + bytes <= BatchByteLimit && _uploadTicks < BatchCpuLimit)
            return false;
        deferredBatch = _number;
        _newDeferrals++;
        newDeferral = true;
        return true;
    }
}
