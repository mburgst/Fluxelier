using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Rendering.Composition;
using Silk.NET.OpenGL;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

internal sealed record D3d11MediaSharingDiagnostics(int RegisteredContexts, int ActiveContexts, int ResidentTextures,
    long SharedUploads, long SharedReads, long CrossContextReads, long LocalUploads, long FallbackReads,
    long FenceWaits, long FenceSignals, string? FallbackReason, long CompletedDependencies, long ReusedVersions,
    long StagedUploads, long DirectUploads, int ResidentStagingSlots, int PeakStagingSlotsPerContext,
    long DeferredUploads, long DeferredReads, long BusyStagingDeferrals, long BackgroundUploads, long PendingUploadReads,
    double LongestBackgroundStagingMilliseconds, double LongestBackgroundPixelCopyMilliseconds, long SharedOutputFenceSignals);

/// <summary>Source textures for the local outputs of one mixer. All access belongs to the UI/render owner.</summary>
internal sealed partial class D3d11MediaSharing(bool forceUnavailable = false, bool backgroundStaging = false)
{
    private const int MaxTextures = 32;
    private static readonly TimeSpan TrimInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan TextureIdleTime = TimeSpan.FromSeconds(1);
    private readonly Dictionary<MixerSurface, Context> _contexts = [];
    private readonly Dictionary<(VideoFrame Frame, bool Packed), SharedTexture> _textures = [];
    private readonly List<(VideoFrame Frame, bool Packed)> _unusedTextures = [];
    private readonly SharedVideoUploadPacing _pacing = new();
    private Compositor? _pacingCompositor;
    private long _lastTrim;
    private bool _canShare;
    private string? _fallbackReason;
    private long _sharedUploads, _sharedReads, _crossContextReads, _localUploads, _fallbackReads, _fenceWaits, _fenceSignals;
    private long _completedDependencies, _reusedVersions, _stagedUploads, _deferredUploads, _deferredReads, _busyStagingDeferrals;
    private long _sharedOutputFenceSignals;

    private sealed class Context(D3d11Interop? device, D3d11Fence? fence, string? unsupported, Compositor? compositor)
    {
        internal D3d11Interop? Device { get; } = device;
        internal D3d11Fence? Fence { get; } = fence;
        internal string? Unsupported { get; } = unsupported;
        internal Compositor? Compositor { get; } = compositor;
        internal D3d11UploadPool? Uploads { get; } = device is null ? null : new(device);
        internal readonly Dictionary<Context, PeerFence> PeerFences = [];
        internal readonly Dictionary<SharedTexture, D3d11Texture> Aliases = [];
        internal readonly List<SharedTexture> RetiredAliases = [];
        internal ulong Sequence, Completed, CheckedStagingThrough;
        internal long LastTrim;
        internal bool Accessed, PaceUploads;
        internal bool OutputSignalsFence;
        internal object? ProductionCycle;
    }

    private sealed class PeerFence(D3d11Fence fence)
    {
        internal D3d11Fence Fence { get; } = fence;
        internal ulong WaitedThrough;
    }

    private sealed class SharedTexture(nint handle, uint width, uint height, bool packed, long now)
    {
        internal nint Handle { get; } = handle;
        internal uint Width { get; } = width;
        internal uint Height { get; } = height;
        internal bool Packed { get; } = packed;
        internal readonly Dictionary<Context, ulong> Readers = [];
        internal long Version = -1;
        internal long LastUse = now;
        internal long LastUpload, DeferredBatch;
        internal VideoUploadScope? UploadScope;
        internal Context? LastWriter;
        internal ulong WriteSubmission;
        internal bool Retired;
        internal MediaPreparation? Preparation;
    }

    internal void Attach(MixerSurface surface, GL gl, Func<string, nint> resolve, bool isOpenGlEs, Compositor? compositor)
    {
        D3d11Interop? device = null;
        Context context;
        try
        {
            if (forceUnavailable) throw new NotSupportedException("Local texture uploads requested for validation.");
            if (!isOpenGlEs || !OperatingSystem.IsWindows())
                throw new NotSupportedException("Shared media requires the Windows ANGLE/D3D11 backend.");
            device = new(resolve, gl);
            context = new(device, device.CreateSharedFence(), null, compositor);
        }
        catch (Exception error) when (IsInteropFailure(error))
        {
            device?.Dispose();
            context = new(null, null, error.Message, compositor);
        }
        _contexts.Add(surface, context);
        TrackCanvasEngine(surface);
        UpdateTopology();
    }

    internal bool CanPaceUploads => _pacingCompositor is not null;
    internal int RegisteredOutputs => _contexts.Count;

    internal D3d11Fence? ClaimOutputFence(MixerSurface surface)
    {
        if (!_contexts.TryGetValue(surface, out var context) || context.Fence is not { } fence ||
            context.Sequence != 0 || context.OutputSignalsFence) return null;

        // The Ready output submits this immediate context after the GL callback.
        // The media context still owns the shareable fence and its exported handle.
        context.OutputSignalsFence = true;
        return fence;
    }

    internal void RecordOutputSubmission(MixerSurface surface, ulong sequence)
    {
        if (!_contexts.TryGetValue(surface, out var context) || !context.OutputSignalsFence || sequence != context.Sequence + 1)
            throw new InvalidOperationException("The output and shared media submission sequences diverged.");

        // Readers and writers inside the completed callback used Sequence + 1.
        // Advance on every output submission, including frames that only draw a test pattern.
        context.Sequence = sequence;
        if (context.Accessed && _canShare) _sharedOutputFenceSignals++;
        context.Accessed = false;
    }

    internal void BeginFrame(MixerSurface surface, bool paceUploads, object? productionCycle)
    {
        if (!_contexts.TryGetValue(surface, out var context)) return;
        context.PaceUploads = paceUploads && _pacingCompositor is not null;
        context.ProductionCycle = productionCycle;
        if (context.PaceUploads)
            _pacing.BeginBatch(productionCycle ?? _pacingCompositor!.RequestCompositionBatchCommitAsync());
        var now = Stopwatch.GetTimestamp();
        TrimSharedCanvases(now);
        try { CompletePreparationReads(); }
        catch (Exception error) when (IsInteropFailure(error)) { UseLocalUploads(error.Message); }
        if (context.Uploads is { ResidentSlots: > 0 } uploads)
        {
            if (!_canShare) uploads.Dispose();
            else if (Stopwatch.GetElapsedTime(context.LastTrim, now) >= TrimInterval)
            {
                context.LastTrim = now;
                try
                {
                    // Idle contexts may never submit another frame, so refresh the
                    // completion value even when their submission number is stable.
                    if (context.Completed < context.Sequence) ReadCompletedFence(context);
                    uploads.Trim(now, context.Completed);
                }
                catch (Exception error) when (IsInteropFailure(error)) { UseLocalUploads(error.Message); }
            }
        }
        if (_textures.Count != 0 && Stopwatch.GetElapsedTime(_lastTrim, now) >= TrimInterval)
        {
            _lastTrim = now;
            foreach (var (key, texture) in _textures)
            {
                TrimPreparation(texture, now);
                if (Stopwatch.GetElapsedTime(texture.LastUse, now) >= TextureIdleTime)
                    _unusedTextures.Add(key);
            }
            foreach (var key in _unusedTextures)
            {
                _textures.Remove(key, out var texture);
                texture!.Retired = true;
                RetirePreparation(texture);
            }
            _unusedTextures.Clear();
        }

        foreach (var (texture, alias) in context.Aliases)
        {
            if (!texture.Retired) continue;
            alias.Dispose();
            context.RetiredAliases.Add(texture);
        }
        foreach (var texture in context.RetiredAliases) context.Aliases.Remove(texture);
        context.RetiredAliases.Clear();
    }

    internal bool TryUse(MixerSurface surface, VideoFrame frame, bool allowPacked, BenchmarkRenderSamples? samples,
        out (uint Texture, long Version, bool Packed) result, VideoUploadScope? uploadScope = null)
    {
        result = default;
        if (!_canShare || !_contexts.TryGetValue(surface, out var context) || frame.Width is < 1 or > 1920 ||
            frame.Height is < 1 or > 1080 || frame.Format != FrameFormat.Rgba)
            return false;

        try
        {
            var version = frame.Version;
            var now = Stopwatch.GetTimestamp();
            // A published GPU version is safe to draw without acquiring the decoder's pixel lock.
            // A current RGBA copy also serves effects that could have used the packed layout.
            if ((allowPacked && IsCurrent(frame, true, version, out var current)) || IsCurrent(frame, false, version, out current))
            {
                var existingAlias = GetAlias(context, current!);
                if (context.PaceUploads && backgroundStaging && uploadScope is { } currentScope && current!.UploadScope == currentScope)
                    TrackPreparation(context, frame, current, currentScope, now);
                result = Read(context, current!, existingAlias, now);
                _reusedVersions++;
                return true;
            }

            if (context.PaceUploads && backgroundStaging && uploadScope is { } preparationScope &&
                ((allowPacked && TryUsePrepared(context, frame, packed: true, version, now, preparationScope, samples, out result)) ||
                 TryUsePrepared(context, frame, packed: false, version, now, preparationScope, samples, out result)))
                return true;

            if (context.PaceUploads && uploadScope is { } scope &&
                ((allowPacked && TryDefer(frame, true, version, now, scope, out current)) ||
                 TryDefer(frame, false, version, now, scope, out current)))
            {
                result = ReadDeferred(context, current!, GetAlias(context, current!), now, samples);
                return true;
            }

            SharedTexture shared;
            D3d11Texture alias;
            nint staging = 0;
            var started = samples is null ? 0 : now;
            long locked, nativeStarted = 0, bytes = 0;
            var created = false;
            var deferred = false;
            lock (frame.SyncRoot)
            {
                locked = samples is null ? 0 : Stopwatch.GetTimestamp();
                version = frame.Version;
                if (version == 0 || frame.Format != FrameFormat.Rgba) return false;
                byte[] pixels = [];
                var packed = allowPacked && frame.TryGetOpaqueRgb24(out pixels);
                if (!packed) pixels = frame.Pixels;
                var key = (frame, packed);
                nativeStarted = samples is null ? 0 : Stopwatch.GetTimestamp();
                if (!_textures.TryGetValue(key, out var existing))
                {
                    if (_textures.Count >= MaxTextures) return false;
                    var width = (uint)(packed ? frame.Width / 4 * 3 : frame.Width);
                    var height = (uint)frame.Height;
                    alias = context.Device!.CreateTexture(width, height);
                    shared = new(alias.Handle, width, height, packed, now);
                    context.Aliases.Add(shared, alias);
                    _textures.Add(key, shared);
                    created = true;
                }
                else
                {
                    shared = existing;
                    alias = GetAlias(context, shared);
                }

                if (shared.Version != version)
                {
                    if (shared.Preparation is { } preparation) preparation.Source.Commit(version);
                    bytes = pixels.Length;
                    var stagingStarted = samples is null ? 0 : Stopwatch.GetTimestamp();
                    var completed = CheckStagingCompletion(context);
                    staging = context.Uploads!.Stage(shared.Width, shared.Height, pixels, context.Sequence + 1, completed, now, out var busy, samples);
                    samples?.RecordStaging(stagingStarted);
                    if (staging == 0)
                    {
                        if (busy && context.PaceUploads && uploadScope is { } upload &&
                            TryDefer(shared, frame, version, Stopwatch.GetTimestamp(), upload, stagingBusy: true)) deferred = true;
                        else
                        {
                            var directStarted = samples is null ? 0 : Stopwatch.GetTimestamp();
                            WaitForReaders(context, shared);
                            alias.Upload(pixels);
                            samples?.RecordDirectSharedUpload(directStarted);
                        }
                    }
                }
            }
            if (deferred)
            {
                var retainedAt = Stopwatch.GetTimestamp();
                _pacing.RecordUpload(0, retainedAt - now);
                samples?.RecordUpload(started, locked, 0, nativeStarted);
                result = ReadDeferred(context, shared, alias, retainedAt, samples);
                return true;
            }
            // The staging slot owns the bytes now. Keep the driver's copy and the cross-device
            // fences outside the decoder lock so it can publish its next frame.
            if (staging != 0)
            {
                var copyStarted = samples is null ? 0 : Stopwatch.GetTimestamp();
                WaitForReaders(context, shared);
                alias.CopyUpload(staging);
                samples?.RecordSharedCopy(copyStarted);
                _stagedUploads++;
            }
            if (bytes != 0)
            {
                var uploadedAt = Stopwatch.GetTimestamp();
                RecordSharedUpload(context, shared, version, uploadedAt, bytes, now, uploadScope);
                if (context.PaceUploads && uploadScope is { } activeScope && backgroundStaging)
                    TrackPreparation(context, frame, shared, activeScope, uploadedAt);
                samples?.RecordUpload(started, locked, bytes, nativeStarted, created);
            }
            result = Read(context, shared, alias, now);
            return true;
        }
        catch (Exception error) when (IsInteropFailure(error))
        {
            UseLocalUploads(error.Message);
            return false;
        }
    }

    private void RecordSharedUpload(Context context, SharedTexture shared, long version, long uploadedAt, long bytes, long started,
        VideoUploadScope? uploadScope)
    {
        shared.Version = version;
        shared.LastWriter = context;
        shared.LastUpload = uploadedAt;
        shared.DeferredBatch = 0;
        shared.UploadScope = uploadScope;
        shared.WriteSubmission = context.Sequence + 1;
        shared.Readers.Clear();
        _sharedUploads++;
        if (context.PaceUploads) _pacing.RecordUpload(bytes, uploadedAt - started);
        if (shared.Preparation is { } prepared)
        {
            if (prepared.Current is { } current && current.Version <= version) ReplacePreparedImage(prepared, null);
            prepared.Source.Commit(version);
        }
    }

    private bool IsCurrent(VideoFrame frame, bool packed, long version, out SharedTexture? shared) =>
        _textures.TryGetValue((frame, packed), out shared) && shared.Version == version;

    private bool TryDefer(VideoFrame frame, bool packed, long version, long now, VideoUploadScope scope, out SharedTexture? current)
        => _textures.TryGetValue((frame, packed), out current) && TryDefer(current, frame, version, now, scope);

    private bool TryDefer(SharedTexture current, VideoFrame frame, long version, long now, VideoUploadScope scope, bool stagingBusy = false)
    {
        if (current.UploadScope != scope ||
            !_pacing.TryDefer(current.Version, version, current.LastUpload, frame.FilePublicationTimestamp(version), now,
                checked((int)(current.Width * current.Height * 4)),
                ref current.DeferredBatch, out var newDeferral, stagingBusy)) return false;
        if (newDeferral)
        {
            _deferredUploads++;
            if (stagingBusy) _busyStagingDeferrals++;
        }
        return true;
    }

    private (uint Texture, long Version, bool Packed) ReadDeferred(Context context, SharedTexture shared, D3d11Texture alias,
        long now, BenchmarkRenderSamples? samples)
    {
        var result = Read(context, shared, alias, now);
        _deferredReads++;
        samples?.RecordDeferredSource(now - shared.LastUpload);
        return result;
    }

    private static D3d11Texture GetAlias(Context context, SharedTexture shared)
    {
        if (!context.Aliases.TryGetValue(shared, out var alias))
        {
            alias = context.Device!.OpenTexture(shared.Handle, shared.Width, shared.Height);
            context.Aliases.Add(shared, alias);
        }
        return alias;
    }

    private (uint Texture, long Version, bool Packed) Read(Context context, SharedTexture shared, D3d11Texture alias, long now)
    {
        if (shared.LastWriter is { } writer && writer != context)
        {
            WaitFor(context, writer, shared.WriteSubmission);
            _crossContextReads++;
        }
        shared.Readers[context] = context.Sequence + 1;
        shared.LastUse = now;
        context.Accessed = true;
        _sharedReads++;
        return (alias.Texture, shared.Version, shared.Packed);
    }

    private void WaitForReaders(Context context, SharedTexture texture)
    {
        foreach (var (reader, submission) in texture.Readers)
            if (reader != context) WaitFor(context, reader, submission);
    }

    private void WaitFor(Context context, Context peer, ulong submission)
    {
        context.PeerFences.TryGetValue(peer, out var dependency);
        if (dependency is not null && dependency.WaitedThrough >= submission) return;
        if (peer.Completed < submission) ReadCompletedFence(peer);
        if (peer.Completed >= submission)
        {
            _completedDependencies++;
            return;
        }
        if (dependency is null)
        {
            dependency = new(context.Device!.OpenFence(peer.Fence!.SharedHandle));
            context.PeerFences.Add(peer, dependency);
        }
        // All other callbacks have already signalled and submitted their recorded sequences.
        context.Device!.Wait(dependency.Fence, submission);
        dependency.WaitedThrough = submission;
        _fenceWaits++;
    }

    private static ulong CheckStagingCompletion(Context context)
    {
        if (context.Completed < context.Sequence && context.CheckedStagingThrough != context.Sequence)
        {
            context.CheckedStagingThrough = context.Sequence;
            ReadCompletedFence(context);
        }
        return context.Completed;
    }

    private static void ReadCompletedFence(Context context)
    {
        var completed = context.Fence!.ReadCompletedValue();
        if (completed == ulong.MaxValue)
            throw new InvalidOperationException("The shared D3D11 fence reports a removed device.");
        context.Completed = completed;
    }

    internal void EndFrame(MixerSurface surface, bool flush = true)
    {
        if (!_contexts.TryGetValue(surface, out var context)) return;
        context.ProductionCycle = null;
        if (context.OutputSignalsFence) return;
        if (!context.Accessed) return;
        context.Accessed = false;
        if (!_canShare) return;
        var samples = surface.BenchmarkSamples;
        var started = samples is null ? 0 : Stopwatch.GetTimestamp();
        try
        {
            // ANGLE draws and the fence use this same D3D11 immediate context.
            context.Device!.Signal(context.Fence!, ++context.Sequence);
            if (flush) context.Device.Flush();
            context.Device.CheckDevice();
            _fenceSignals++;
        }
        catch (Exception error) when (IsInteropFailure(error)) { UseLocalUploads(error.Message); }
        finally { samples?.RecordSharedSubmission(started); }
    }

    internal void Detach(MixerSurface surface, bool contextLost)
    {
        if (!_contexts.Remove(surface, out var context)) return;
        UpdateTopology();
        if (_contexts.Count == 0) ReleaseCanvasEngine();
        foreach (var alias in context.Aliases.Values)
        {
            if (contextLost) alias.Abandon();
            else alias.Dispose();
        }
        ClosePeerFences(context);
        context.Uploads?.Dispose();
        context.Fence?.Dispose();
        context.Device?.Dispose();
    }

    internal void RecordFallbackRead() => _fallbackReads++;
    internal void RecordLocalUpload() => _localUploads++;

    internal D3d11MediaSharingDiagnostics ReadDiagnostics() => new(_contexts.Count, _canShare ? _contexts.Count : 0,
        _textures.Count, _sharedUploads, _sharedReads, _crossContextReads, _localUploads, _fallbackReads,
        _fenceWaits, _fenceSignals, _fallbackReason, _completedDependencies, _reusedVersions,
        _stagedUploads, _sharedUploads - _stagedUploads - _backgroundUploads, _contexts.Values.Sum(context => context.Uploads?.ResidentSlots ?? 0),
        _contexts.Values.Select(context => context.Uploads?.PeakSlots ?? 0).DefaultIfEmpty().Max(),
        _deferredUploads, _deferredReads, _busyStagingDeferrals, _backgroundUploads, _pendingUploadReads,
        Stopwatch.GetElapsedTime(0, _maxBackgroundStaging).TotalMilliseconds,
        Stopwatch.GetElapsedTime(0, _maxBackgroundPixelCopy).TotalMilliseconds, _sharedOutputFenceSignals);

    private void UpdateTopology()
    {
        RetireSharedTextures();
        _fallbackReason = null;
        _canShare = false;
        if (_contexts.Count < 2) return;
        long? adapter = null;
        foreach (var context in _contexts.Values)
        {
            if (context.Device is not { } device)
            {
                UseLocalUploads(context.Unsupported ?? "D3D11 texture sharing is unavailable.");
                return;
            }
            if (adapter is not null && adapter != device.AdapterLuid)
            {
                UseLocalUploads("The output contexts are on different graphics adapters.");
                return;
            }
            adapter = device.AdapterLuid;
        }
        _canShare = true;
        var compositor = _contexts.Values.First().Compositor;
        if (compositor is not null && _contexts.Values.All(context => ReferenceEquals(context.Compositor, compositor)))
            _pacingCompositor = compositor;
    }

    private void UseLocalUploads(string reason)
    {
        _canShare = false;
        RetireSharedTextures();
        if (_fallbackReason == reason) return;
        _fallbackReason = reason;
        AppLog.Write("D3D11 shared media: using local uploads. " + reason);
    }

    private void RetireSharedTextures()
    {
        ResetPreparation();
        _pacingCompositor = null;
        _pacing.Reset();
        ResetSharedCanvases();
        foreach (var texture in _textures.Values) texture.Retired = true;
        _textures.Clear();
        foreach (var context in _contexts.Values) ClosePeerFences(context);
    }

    private static void ClosePeerFences(Context context)
    {
        foreach (var peer in context.PeerFences.Values) peer.Fence.Dispose();
        context.PeerFences.Clear();
    }

    private static bool IsInteropFailure(Exception error) => error is NotSupportedException or InvalidOperationException or COMException;
}
