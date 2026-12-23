using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private static readonly ConditionalWeakTable<Compositor, VjOutputFrameQueue> VjOutputQueues = new();
    private static readonly long HandoffBacklogAge = Stopwatch.Frequency * 25 / 1000;
    private VjOutputFrameQueue.PendingBatch? _pendingVjHandoff;
    private Task? _oldestVjHandoff, _lastVjHandoff;
    private long _oldestVjHandoffAt, _lastVjHandoffAt;
    internal bool PaceVjOutputHandoffs { get; init; }
    internal bool IsVjOutputWaiting => _pendingVjHandoff is not null;
    internal long VjOutputBackpressureWaits { get; private set; }
    internal Func<Task, Task>? VjOutputBatchCompletionForTest { get; init; }

    private bool QueueVjOutputFrame()
    {
        if (!PaceVjOutputHandoffs || ReadyVjHandoffActive || engine.Project.Mode != SetMode.Vj || !_es || !OperatingSystem.IsWindows() ||
            TopLevel.GetTopLevel(this) is null || ElementComposition.GetElementVisual(this)?.Compositor is not { } compositor)
        {
            ResetVjOutputFrameScheduling();
            return false;
        }

        // The GL callback and Avalonia's subsequent texture export share this batch.
        // Normally the next UI update overlaps this batch's compositor work. Only
        // back off when an older export is still outstanding past the frame budget.
        var rendered = compositor.RequestCompositionBatchCommitAsync().Rendered;
        var completion = VjOutputBatchCompletionForTest?.Invoke(rendered) ?? rendered;
        var now = Stopwatch.GetTimestamp();
        if (_oldestVjHandoff is not { IsCompleted: false })
        {
            _oldestVjHandoff = _lastVjHandoff;
            _oldestVjHandoffAt = _lastVjHandoffAt;
        }
        if (!ReferenceEquals(_lastVjHandoff, completion))
        {
            _lastVjHandoff = completion;
            _lastVjHandoffAt = now;
        }
        if (_oldestVjHandoff is not { IsCompleted: false } delayed || now - _oldestVjHandoffAt < HandoffBacklogAge)
        {
            CancelQueuedVjOutputFrame();
            return false;
        }
        if (ReferenceEquals(_pendingVjHandoff?.Completion, delayed)) return true;
        CancelQueuedVjOutputFrame();
        VjOutputBackpressureWaits++;
        _pendingVjHandoff = VjOutputQueues.GetValue(compositor, _ => new()).Schedule(this, delayed);
        return true;
    }

    private void ResetVjOutputFrameScheduling()
    {
        CancelQueuedVjOutputFrame();
        _oldestVjHandoff = _lastVjHandoff = null;
        _oldestVjHandoffAt = _lastVjHandoffAt = 0;
    }

    private void CancelQueuedVjOutputFrame()
    {
        var pending = _pendingVjHandoff;
        _pendingVjHandoff = null;
        pending?.Remove(this);
    }

    // A pending successor already covers an on-demand image. Reuse it instead of
    // exporting another surface while this window's previous handoff is in flight.
    private void RequestReadbackFrame()
    {
        if (_pendingVjHandoff is null) RequestNextFrameRendering();
    }

    private sealed class VjOutputFrameQueue
    {
        private readonly Dictionary<Task, PendingBatch> _pending = [];

        internal PendingBatch Schedule(MixerSurface surface, Task completion)
        {
            if (!_pending.TryGetValue(completion, out var batch))
            {
                batch = new(this, completion);
                _pending.Add(completion, batch);
                _ = completion.ContinueWith(static (_, state) => ((PendingBatch)state!).PostCompleted(), batch,
                    CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            batch.Surfaces.Add(surface);
            return batch;
        }

        internal sealed class PendingBatch(VjOutputFrameQueue owner, Task completion)
        {
            internal Task Completion { get; } = completion;
            internal readonly List<MixerSurface> Surfaces = [];

            internal void Remove(MixerSurface surface)
            {
                Surfaces.Remove(surface);
                if (Surfaces.Count == 0) Forget();
            }

            internal void PostCompleted() => Dispatcher.UIThread.Post(Resume, DispatcherPriority.Render);

            private void Resume()
            {
                Forget();
                foreach (var surface in Surfaces)
                {
                    if (!ReferenceEquals(surface._pendingVjHandoff, this)) continue;
                    surface._pendingVjHandoff = null;
                    if (surface._gl is not null && TopLevel.GetTopLevel(surface) is not null)
                        surface.RequestLiveFrame();
                }
                Surfaces.Clear();
            }

            private void Forget()
            {
                if (owner._pending.TryGetValue(Completion, out var current) && ReferenceEquals(current, this))
                    owner._pending.Remove(Completion);
            }
        }
    }
}
