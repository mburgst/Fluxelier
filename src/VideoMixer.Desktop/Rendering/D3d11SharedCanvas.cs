using System.Diagnostics;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop.Rendering;

internal sealed partial class D3d11MediaSharing
{
    private const int MaxCanvases = 2;
    private readonly List<CanvasSlot> _canvases = new(MaxCanvases);
    private MixerEngine? _canvasEngine;
    private MediaPool? _canvasMedia;
    private long _canvasRevision;
    private long _canvasSequence;
    private object? _canvasBatch;
    private CanvasSlot? _currentCanvas;
    private bool _canUseCanvas = true;
    private bool _canRenderDirectCanvas = true;
    internal long CanvasCopies { get; private set; }
    internal long CanvasDirectRenders { get; private set; }
    internal long CanvasReads { get; private set; }
    internal int ResidentCanvases => _canvases.Count;

    private sealed class CanvasSlot(SharedTexture texture)
    {
        internal SharedTexture Texture { get; } = texture;
        internal long Revision;
        internal long Sequence;
        internal BenchmarkRenderSamples? Samples;
    }

    private void TrackCanvasEngine(MixerSurface surface)
    {
        if (_canvasEngine is not null || !surface.ShareVjComposition) return;
        _canvasEngine = surface.OutputEngine;
        _canvasMedia = surface.OutputMedia;
        _canvasEngine.Changed += ChangeCanvasRevision;
    }

    private void ReleaseCanvasEngine()
    {
        if (_canvasEngine is not null) _canvasEngine.Changed -= ChangeCanvasRevision;
        _canvasEngine = null;
        _canvasMedia = null;
    }

    private void ChangeCanvasRevision(ChangeKind change) => _canvasRevision++;

    internal bool TryReadCanvas(MixerSurface surface, int width, int height, out uint canvas, out long sequence)
    {
        canvas = 0;
        sequence = 0;
        if (!BeginCanvasBatch(surface) || _currentCanvas is not { } entry || entry.Revision != _canvasRevision ||
            entry.Texture.Width != width || entry.Texture.Height != height || !_contexts.TryGetValue(surface, out var context))
            return false;
        try
        {
            var texture = entry.Texture;
            var alias = GetAlias(context, texture);
            if (texture.LastWriter is { } writer && writer != context) WaitFor(context, writer, texture.WriteSubmission);
            texture.Readers[context] = context.Sequence + 1;
            texture.LastUse = Stopwatch.GetTimestamp();
            context.Accessed = true;
            canvas = alias.Texture;
            sequence = entry.Sequence;
            if (entry.Samples is { } samples) surface.BenchmarkSamples?.SampleSharedCanvas(samples);
            CanvasReads++;
            return true;
        }
        catch (Exception error) when (IsInteropFailure(error))
        {
            DisableSharedCanvas(error);
            return false;
        }
    }

    internal long CopyCanvas(MixerSurface surface, int width, int height, int source)
    {
        if (GetCanvasWriter(surface, width, height) is not { } context) return 0;
        try
        {
            var entry = FindWritableCanvas(context, (uint)width, (uint)height);
            if (entry is null) return 0;
            var alias = GetAlias(context, entry.Texture);
            RecordCanvasWrite(context, entry);
            surface.CopyCompositionTo(source, alias.Texture);
            CanvasCopies++;
            return PublishCanvas(surface, entry);
        }
        catch (Exception error) when (IsInteropFailure(error))
        {
            DisableSharedCanvas(error);
            return 0;
        }
    }

    internal (uint Fbo, uint Texture) TryBeginDirectCanvas(MixerSurface surface, int width, int height)
    {
        if (!_canRenderDirectCanvas || GetCanvasWriter(surface, width, height) is not { } context) return default;
        try
        {
            var entry = FindWritableCanvas(context, (uint)width, (uint)height);
            if (entry is null) return default;
            var alias = GetAlias(context, entry.Texture);
            var framebuffer = alias.GetRenderFramebuffer();
            // Protect this storage even if the render fails or the result is never published.
            RecordCanvasWrite(context, entry);
            return (framebuffer, alias.Texture);
        }
        catch (Exception error) when (IsInteropFailure(error))
        {
            _canRenderDirectCanvas = false;
            AppLog.Write("D3D11 shared canvas: using composition copies. " + error.Message);
            return default;
        }
    }

    internal long CommitDirectCanvas(MixerSurface surface, uint textureName, bool copied)
    {
        if (_currentCanvas is not null || !_contexts.TryGetValue(surface, out var context)) return 0;
        foreach (var entry in _canvases)
        {
            var texture = entry.Texture;
            if (entry.Revision != _canvasRevision || texture.LastWriter != context || texture.WriteSubmission != context.Sequence + 1 ||
                !context.Aliases.TryGetValue(texture, out var alias) || alias.Texture != textureName)
                continue;

            if (copied) CanvasCopies++;
            else CanvasDirectRenders++;
            return PublishCanvas(surface, entry);
        }
        return 0;
    }

    private Context? GetCanvasWriter(MixerSurface surface, int width, int height)
    {
        if (!BeginCanvasBatch(surface) || _currentCanvas is not null) return null;
        foreach (var peer in _contexts.Keys)
            if (!ReferenceEquals(surface, peer) && peer.AcceptsSharedComposition(width, height)) return _contexts[surface];
        return null;
    }

    private void RecordCanvasWrite(Context context, CanvasSlot entry)
    {
        var texture = entry.Texture;
        texture.LastWriter = context;
        texture.WriteSubmission = context.Sequence + 1;
        texture.LastUse = Stopwatch.GetTimestamp();
        texture.Readers.Clear();
        context.Accessed = true;
        entry.Revision = _canvasRevision;
    }

    private long PublishCanvas(MixerSurface surface, CanvasSlot entry)
    {
        entry.Sequence = ++_canvasSequence;
        entry.Samples = surface.BenchmarkSamples;
        _currentCanvas = entry;
        return entry.Sequence;
    }

    private bool BeginCanvasBatch(MixerSurface surface)
    {
        if (!_canUseCanvas || _pacingCompositor is null || !ReferenceEquals(_canvasEngine, surface.OutputEngine) ||
            !ReferenceEquals(_canvasMedia, surface.OutputMedia) || !_contexts.TryGetValue(surface, out var context)) return false;
        var batch = context.ProductionCycle ?? _pacingCompositor.RequestCompositionBatchCommitAsync();
        if (!ReferenceEquals(_canvasBatch, batch))
        {
            _canvasBatch = batch;
            _currentCanvas = null;
        }
        return true;
    }

    private CanvasSlot? FindWritableCanvas(Context context, uint width, uint height)
    {
        for (var index = _canvases.Count - 1; index >= 0; index--)
        {
            var slot = _canvases[index];
            var texture = slot.Texture;
            if (!AllCanvasAccessCompleted(texture)) continue;
            if (texture.Width == width && texture.Height == height) return slot;
            texture.Retired = true;
            _canvases.RemoveAt(index);
        }
        if (_canvases.Count >= MaxCanvases) return null;

        var alias = context.Device!.CreateTexture(width, height);
        var shared = new SharedTexture(alias.Handle, width, height, packed: false, Stopwatch.GetTimestamp());
        var entry = new CanvasSlot(shared);
        context.Aliases.Add(shared, alias);
        _canvases.Add(entry);
        return entry;
    }

    private static bool AllCanvasAccessCompleted(SharedTexture texture)
    {
        if (texture.LastWriter is { } writer && CheckStagingCompletion(writer) < texture.WriteSubmission) return false;
        foreach (var (reader, sequence) in texture.Readers)
            if (CheckStagingCompletion(reader) < sequence) return false;
        return true;
    }

    private void TrimSharedCanvases(long now)
    {
        for (var index = _canvases.Count - 1; index >= 0; index--)
        {
            var slot = _canvases[index];
            if (Stopwatch.GetElapsedTime(slot.Texture.LastUse, now) < TextureIdleTime) continue;
            if (ReferenceEquals(_currentCanvas, slot)) _currentCanvas = null;
            slot.Texture.Retired = true;
            _canvases.RemoveAt(index);
        }
    }

    private void DisableSharedCanvas(Exception error)
    {
        ResetSharedCanvases();
        _canUseCanvas = false;
        AppLog.Write("D3D11 shared canvas: using per-window composition. " + error.Message);
    }

    private void ResetSharedCanvases()
    {
        foreach (var entry in _canvases) entry.Texture.Retired = true;
        _canvases.Clear();
        _canvasBatch = null;
        _currentCanvas = null;
        _canUseCanvas = true;
        _canRenderDirectCanvas = true;
    }
}
