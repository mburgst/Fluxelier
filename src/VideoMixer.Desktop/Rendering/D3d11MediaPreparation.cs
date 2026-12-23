using System.Diagnostics;
using VideoMixer.Media;

namespace VideoMixer.Desktop.Rendering;

internal sealed partial class D3d11MediaSharing
{
    private static readonly TimeSpan PreparationIdleTime = TimeSpan.FromMilliseconds(250);
    private const int MaximumPreparedVersionGap = 2;
    private static readonly long MaximumPreparedAge = Stopwatch.Frequency * 90 / 1000;
    private readonly List<RetiredPreparationRead> _retiredPreparationReads = [];
    private D3d11UploadPreparation? _preparation;
    private Task? _retiredPreparation;
    private bool _preparationUnavailable;
    private long _backgroundUploads, _pendingUploadReads, _maxBackgroundStaging, _maxBackgroundPixelCopy;
    internal bool UploadPreparationRunning => _preparation is { Completion.IsCompleted: false } ||
        _retiredPreparation is { IsCompleted: false };

    private sealed class MediaPreparation(D3d11UploadPreparation.Source source)
    {
        internal readonly D3d11UploadPreparation.Source Source = source;
        internal readonly Dictionary<D3d11UploadPreparation.Image, SharedTexture> Textures = new(3);
        internal D3d11UploadPreparation.Image? Current;
    }

    private readonly record struct RetiredPreparationRead(MediaPreparation Preparation, D3d11UploadPreparation.Image Image,
        SharedTexture Texture);

    private bool TryUsePrepared(Context context, VideoFrame frame, bool packed, long version, long now, VideoUploadScope scope,
        BenchmarkRenderSamples? samples, out (uint Texture, long Version, bool Packed) result)
    {
        result = default;
        if (!_textures.TryGetValue((frame, packed), out var shared) || shared.Version <= 0 ||
            shared.UploadScope != scope || frame.FilePublicationTimestamp(version) == 0) return false;
        TrackPreparation(context, frame, shared, scope, now);
        if (shared.Preparation is not { Source.Retired: false } prepared) return false;

        var minimum = Math.Max(shared.Version + 1, version - MaximumPreparedVersionGap);
        var mostRecent = prepared.Current;
        D3d11UploadPreparation.Image? available = null;
        long observedAvailable = 0;
        var candidateVersion = Math.Max(minimum - 1, mostRecent?.Version ?? 0);
        foreach (var image in prepared.Source.Images)
        {
            if (!image.TryGetReady(out var observed, out var readyVersion)) continue;
            if ((readyVersion < minimum || readyVersion <= (mostRecent?.Version ?? 0)) && image.TryDiscardReady(observed))
                _preparation?.Wake();
            else if (readyVersion > candidateVersion && readyVersion <= version)
            {
                available = image;
                observedAvailable = observed;
                candidateVersion = readyVersion;
            }
        }
        var acquired = available is not null && available.TryRead(observedAvailable) ? available : null;

        // Keep the latest completed upload briefly while the independent queue catches up.
        // Seek, pause, transitions and captures use the exact upload path.
        var current = (acquired ?? mostRecent) is { } uploaded && uploaded.Version > shared.Version ? uploaded : null;
        var displayedVersion = current?.Version ?? shared.Version;
        var age = now - (current?.ReadyAt ?? shared.LastUpload);
        if (displayedVersion < version &&
            (version - displayedVersion > MaximumPreparedVersionGap || age >= MaximumPreparedAge) &&
            !_pacing.TryKeepWhileRecovering(age))
        {
            if (acquired is not null)
            {
                acquired.Release();
                _preparation?.Wake();
            }
            return false;
        }

        if (current is null)
        {
            _pendingUploadReads++;
            result = ReadDeferred(context, shared, GetAlias(context, shared), now, samples);
            return true;
        }

        var started = samples is null ? 0 : Stopwatch.GetTimestamp();
        bool retained = false;
        var native = current!.Native!;
        try
        {
            if (!prepared.Textures.TryGetValue(current, out var texture))
            {
                native.DangerousAddRef(ref retained);
                texture = new(current.SharedHandle, shared.Width, shared.Height, packed, now);
                prepared.Textures.Add(current, texture);
            }
            // A warmed alias already owns its native resource. Retain the worker's
            // reference only while a new context opens the original shared handle.
            if (!context.Aliases.TryGetValue(texture, out var alias))
            {
                if (!retained) native.DangerousAddRef(ref retained);
                alias = GetAlias(context, texture);
            }
            if (texture.Version != current.Version)
            {
                texture.Version = current.Version;
                texture.LastUpload = current.ReadyAt;
            }
            result = Read(context, texture, alias, now);
            shared.LastUse = now;
            if (acquired is not null)
            {
                ReplacePreparedImage(prepared, acquired);
                _backgroundUploads++;
                _sharedUploads++;
                _maxBackgroundStaging = Math.Max(_maxBackgroundStaging, current.StagingTicks);
                _maxBackgroundPixelCopy = Math.Max(_maxBackgroundPixelCopy, current.PixelCopyTicks);
                samples?.RecordUpload(started, started, (long)shared.Width * shared.Height * 4, started);
                samples?.RecordPreparedUpload(started);
            }
            if (current.Version < version)
            {
                _pendingUploadReads++;
                _deferredReads++;
                samples?.RecordDeferredSource(now - current.ReadyAt);
            }
            else if (acquired is null) _reusedVersions++;
            return true;
        }
        catch (ObjectDisposedException) when (prepared.Source.Retired) { return false; }
        finally { if (retained) native.DangerousRelease(); }
    }

    private void TrackPreparation(Context context, VideoFrame frame, SharedTexture shared, VideoUploadScope scope, long now)
    {
        if (_preparationUnavailable || _retiredPreparation is { IsCompleted: false }) return;
        if (shared.Preparation is { Source.Retired: false } existing)
        {
            if (existing.Source.Scope == scope)
            {
                existing.Source.LastUse = now;
                return;
            }
            RetirePreparation(shared);
        }

        _preparation ??= new(context.Device!.RetainAdapter());
        if (_preparation.Completion.IsCompleted)
        {
            _preparationUnavailable = true;
            return;
        }
        if (_preparation.Register(frame, scope, shared.Width, shared.Height, shared.Packed, shared.Version, now) is { } source)
            shared.Preparation = new(source);
    }

    private void ReplacePreparedImage(MediaPreparation prepared, D3d11UploadPreparation.Image? next)
    {
        if (prepared.Current is { } previous && prepared.Textures.TryGetValue(previous, out var texture) && texture.Readers.Count > 0)
            _retiredPreparationReads.Add(new(prepared, previous, texture));
        prepared.Current = next;
    }

    private void CompletePreparationReads()
    {
        var initial = _retiredPreparationReads.Count;
        for (var index = initial - 1; index >= 0; index--)
        {
            var read = _retiredPreparationReads[index];
            if (!AllCanvasAccessCompleted(read.Texture)) continue;
            read.Texture.Readers.Clear();
            read.Image.Release();
            _retiredPreparationReads.RemoveAt(index);
        }
        if (_retiredPreparationReads.Count != initial) _preparation?.Wake();
    }

    private void TrimPreparation(SharedTexture texture, long now)
    {
        if (texture.Preparation is { } prepared &&
            (prepared.Source.Retired || Stopwatch.GetElapsedTime(prepared.Source.LastUse, now) >= PreparationIdleTime))
            RetirePreparation(texture);
    }

    private void RetirePreparation(SharedTexture texture)
    {
        if (texture.Preparation is not { } prepared) return;
        texture.Preparation = null;
        _retiredPreparationReads.RemoveAll(read => ReferenceEquals(read.Preparation, prepared));
        foreach (var alias in prepared.Textures.Values) alias.Retired = true;
        _preparation?.Retire(prepared.Source);
    }

    private void ResetPreparation()
    {
        foreach (var texture in _textures.Values) RetirePreparation(texture);
        if (_preparation is { } worker)
        {
            worker.Dispose();
            _retiredPreparation = worker.Completion;
        }
        _preparation = null;
        _preparationUnavailable = false;
    }
}
