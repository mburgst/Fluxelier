using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private static readonly ConditionalWeakTable<Compositor, PresentationFrameQueue> PresentationQueues = new();
    private PresentationFrameQueue? _queuedPresentationFrames;
    private Task? _presentationBatch;
    internal Func<Task, Task>? PresentationBatchCompletionForTest { get; init; }

    private bool QueuePresentationFrame()
    {
        if (!_es || !OperatingSystem.IsWindows() || ActivePlaylistFeed is null ||
            TopLevel.GetTopLevel(this) is null ||
            ElementComposition.GetElementVisual(this)?.Compositor is not { } compositor)
        {
            CancelQueuedPresentationFrame();
            return false;
        }

        var queue = PresentationQueues.GetValue(compositor, _ => new());
        var alreadyQueued = ReferenceEquals(queue, _queuedPresentationFrames);
        if (!alreadyQueued)
        {
            CancelQueuedPresentationFrame();
            _queuedPresentationFrames = queue;
        }
        // This callback and Avalonia's subsequent texture handoff belong to
        // the same batch. Processed fires before the compositor copies the image.
        var rendered = compositor.RequestCompositionBatchCommitAsync().Rendered;
        _presentationBatch = PresentationBatchCompletionForTest?.Invoke(rendered) ?? rendered;
        if (!alreadyQueued) queue.Schedule(this);
        return true;
    }

    private void CancelQueuedPresentationFrame()
    {
        _queuedPresentationFrames?.Remove(this);
        _queuedPresentationFrames = null;
        _presentationBatch = null;
    }

    private sealed class PresentationFrameQueue
    {
        // Each update hands Avalonia a separate GPU surface. Keep large bursts
        // from monopolizing one composition batch, in first-requested order.
        private const int UpdatesPerTick = 4;
        private readonly List<MixerSurface> _pending = [];
        private readonly HashSet<Task> _waitingBatches = [];
        private Action<TimeSpan>? _dispatch;
        private bool _scheduled;

        internal void Schedule(MixerSurface surface)
        {
            _pending.Add(surface);
            ScheduleTick();
        }

        private void ScheduleTick()
        {
            if (_scheduled || _pending.Count == 0 || TopLevel.GetTopLevel(_pending[0]) is not { } root) return;
            _scheduled = true;
            root.RequestAnimationFrame(_dispatch ??= Dispatch);
        }

        internal void Remove(MixerSurface surface) => _pending.Remove(surface);

        private void Dispatch(TimeSpan _)
        {
            _scheduled = false;
            var remaining = UpdatesPerTick;
            for (var index = 0; index < _pending.Count;)
            {
                var surface = _pending[index];
                if (surface._presentationBatch is { IsCompleted: false } batch)
                {
                    WaitForBatch(batch);
                    index++;
                    continue;
                }
                if (remaining == 0)
                {
                    ScheduleTick();
                    return;
                }
                _pending.RemoveAt(index);
                surface._queuedPresentationFrames = null;
                surface._presentationBatch = null;
                surface.RequestLiveFrame();
                remaining--;
            }
        }

        private void WaitForBatch(Task batch)
        {
            if (!_waitingBatches.Add(batch)) return;
            _ = batch.ContinueWith(static (finished, state) =>
                ((PresentationFrameQueue)state!).PostBatchCompletion(finished), this, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        private void PostBatchCompletion(Task batch)
        {
            Dispatcher.UIThread.Post(() =>
            {
                _waitingBatches.Remove(batch);
                ScheduleTick();
            }, DispatcherPriority.Render);
        }
    }
}
