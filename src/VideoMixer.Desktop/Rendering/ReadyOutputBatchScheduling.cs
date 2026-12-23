using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    internal bool PollReadyOutputFences { get; init; }
    internal bool UseRegisteredFenceWait { get; init; }
    internal bool UseCommitOutput { get; init; }
    internal bool UseAnimationOnlyOutput { get; init; }
    internal bool UseLegacyOutputScheduling { get; init; }
    internal bool UseLegacyDxgiPacing { get; init; }
    internal Func<bool>? ReadyVjHoldMailboxForTest { get; init; }
    internal Func<bool>? ReadyVjSkipAnimationTakeForTest { get; init; }
    internal bool ReadyVjMailboxOutput => _readyOutput?.UsesMailbox == true;
    internal bool ReadyVjMailboxPending => _readyOutput?.HasStagedFrame == true;
    internal long ReadyVjMailboxPublications { get; private set; }
    private long _readyVjMailboxTakes;
    private long _readyVjLateMailboxTakes, _readyVjMailboxEmptyTicks;
    private long _readyVjDxgiCoalescedFrames, _readyVjDxgiPacingBypasses;
    internal long ReadyVjMailboxTakes => Interlocked.Read(ref _readyVjMailboxTakes);
    internal long ReadyVjLateMailboxTakes => Interlocked.Read(ref _readyVjLateMailboxTakes);
    internal long ReadyVjMailboxEmptyTicks => Interlocked.Read(ref _readyVjMailboxEmptyTicks);
    internal long ReadyVjDxgiCoalescedFrames => Interlocked.Read(ref _readyVjDxgiCoalescedFrames);
    internal long ReadyVjDxgiPacingBypasses => Interlocked.Read(ref _readyVjDxgiPacingBypasses);
    internal Action<Action>? ReadyVjDeliverFenceWakeForTest { get; init; }
    internal Action<Action>? ReadyVjDeliverOutputWakeForTest { get; init; }
    internal long ReadyVjFenceRecoveries { get; private set; }
    internal bool ReadyVjUsesBatchScheduler => _readyOutput?.UsesBatchScheduler == true;

    private sealed partial class ReadyAvaloniaOutput
    {
        private const int FenceWake = 1, SurfaceWake = 2;
        private static readonly ConditionalWeakTable<Compositor, ReadyOutputBatchScheduler> BatchSchedulers = new();
        private ReadyOutputBatchScheduler? _batchScheduler;
        private AutoResetEvent? _fenceSignal;
        private RegisteredWaitHandle? _fenceWait;
        private OutputFenceWaiter? _fenceWaiter;
        private TopLevel? _scalingRoot;
        private Task? _waitingForSurface;
        private DispatcherTimer? _surfaceRetry, _fenceDeadline;
        private OutputFrameScope _observedScope;
        private ulong _notifiedFence, _nativeCompletedFence, _queuedFencePublication;
        private DirectOutputFrame? _readerFenceWaitFrame;
        private int _wakeForFrame, _waitingForDirectSlot;
        private bool _splitFencePublication;
        private Action? _directSlotRetired;
        private Action<bool>? _mailboxTaken;
        private Action<TimeSpan>? _requestMailboxSuccessor;
        private long _mailboxProducerTick;

        internal bool UsesBatchScheduler => _batchScheduler is not null;
        internal bool ArmsFenceOnSubmission => UsesBatchScheduler && !owner.UseRegisteredFenceWait;
        private BenchmarkFrameTimeline? FrameTimeline => owner.BenchmarkSamples?.FrameTimeline;

        private void StartBatchScheduling()
        {
            if (owner.PollReadyOutputFences || !owner.PaceReadyOutputProduction || !owner.LimitQueuedVjProduction) return;
            _splitFencePublication = UsesMailbox && !owner.UseLegacyOutputScheduling;
            _batchScheduler = GetBatchScheduler();
            if (owner.UseRegisteredFenceWait)
            {
                _fenceSignal = new(false);
                _fenceWait = ThreadPool.UnsafeRegisterWaitForSingleObject(_fenceSignal, static (state, _) =>
                    ((ReadyAvaloniaOutput)state!).OnFenceSignaled(), this, Timeout.InfiniteTimeSpan, executeOnlyOnce: false);
            }
            else
            {
                var watchDraw = UsesMailbox && UsesReaderFence && !owner.UseLegacyFenceHandoff;
                _fenceWaiter = new(OnFenceSignaled, watchDraw ? CheckMailboxDeadlines : null,
                    watchDraw ? OnGpuReaderFenceReady : null);
                _fenceSignal = _fenceWaiter.Ready;
            }
            _batchScheduler.Add(this);
            owner.SizeChanged += OnOutputSizeChanged;
            if (TopLevel.GetTopLevel(owner) is { } root)
            {
                _scalingRoot = root;
                root.ScalingChanged += OnOutputScalingChanged;
            }
        }

        private ReadyOutputBatchScheduler GetBatchScheduler() => BatchSchedulers.GetValue(compositor, static key => new(key));

        private DxgiOutputPacer? GetDxgiPacer() => DxgiRenderPass.IsInstalled && owner.ReadyVjWindowCompositor == "dxgi" && UsesReaderFence &&
            !owner.UseLegacyDxgiPacing && !owner.UseLegacyOutputScheduling && !owner.UseLegacyAvaloniaRender &&
            !owner.UseCommitOutput && !owner.UseRegisteredFenceWait && !owner.UseAnimationOnlyOutput
                ? GetBatchScheduler().GetDxgiPacer() : null;

        private void OnDxgiPacing(DxgiPacingRelease release)
        {
            if (release == DxgiPacingRelease.AllDrawn) Interlocked.Increment(ref owner._readyVjDxgiCoalescedFrames);
            else Interlocked.Increment(ref owner._readyVjDxgiPacingBypasses);
        }

        private void StopBatchScheduling()
        {
            var scheduler = Interlocked.Exchange(ref _batchScheduler, null);
            if (scheduler is null) return;
            Volatile.Write(ref _notifiedFence, 0);
            Volatile.Write(ref _queuedFencePublication, 0);
            Volatile.Write(ref _waitingForDirectSlot, 0);
            Volatile.Write(ref _readerFenceWaitFrame, null);
            scheduler.Remove(this);
            _fenceWait?.Unregister(null);
            owner.SizeChanged -= OnOutputSizeChanged;
            if (_scalingRoot is { } root) root.ScalingChanged -= OnOutputScalingChanged;
            _scalingRoot = null;
            _waitingForSurface = null;
            _surfaceRetry?.Stop();
            _fenceDeadline?.Stop();
        }

        private void ReleaseFenceWait()
        {
            // The producer fence can still refer to this handle until the fence is released.
            if (_fenceWaiter is { } waiter) waiter.Stop();
            else _fenceSignal?.Dispose();
        }

        private void OnOutputSizeChanged(object? sender, SizeChangedEventArgs args) => OnOutputGeometryChanged();
        private void OnOutputScalingChanged(object? sender, EventArgs args) => OnOutputGeometryChanged();

        private void OnOutputGeometryChanged()
        {
            InvalidateMailboxOnGeometryChange();
            Request();
        }

        private void SignalNewFrame(int reason)
        {
            Interlocked.Or(ref _wakeForFrame, reason);
            Volatile.Read(ref _batchScheduler)?.Wake();
        }

        private void OnFenceSignaled()
        {
            var fence = Volatile.Read(ref _notifiedFence);
            if (fence == 0) return;
            FrameTimeline?.Mark(BenchmarkFramePhase.FenceWake, fence);
            if (owner.ReadyVjDeliverFenceWakeForTest is { } deliver)
                deliver(() => DeliverFenceWake(fence));
            else DeliverFenceWake(fence);
        }

        private void DeliverFenceWake(ulong fence)
        {
            if (Volatile.Read(ref _notifiedFence) != fence) return;
            if (!_splitFencePublication)
            {
                FrameTimeline?.Mark(BenchmarkFramePhase.OutputWakePosted, fence);
                SignalNewFrame(FenceWake);
                return;
            }
            if (PromoteNativeMailbox(fence) && owner.ReadyVjDeliverOutputWakeForTest is { } deliver)
                deliver(() => QueueFencePublication(fence));
            else QueueFencePublication(fence);
        }

        private void QueueFencePublication(ulong fence)
        {
            if (Volatile.Read(ref _notifiedFence) != fence) return;
            while (true)
            {
                var previous = Volatile.Read(ref _queuedFencePublication);
                if (previous >= fence) return;
                if (Interlocked.CompareExchange(ref _queuedFencePublication, fence, previous) == previous) break;
            }
            FrameTimeline?.Mark(BenchmarkFramePhase.OutputWakePosted, fence);
            Volatile.Read(ref _batchScheduler)?.WakeFencePublication();
        }

        private void ClearCompletedFenceNotification(ulong completed)
        {
            if (completed > _nativeCompletedFence) FrameTimeline?.Mark(BenchmarkFramePhase.FenceReady, completed);
            _nativeCompletedFence = completed;
            if (_notifiedFence == 0 || _notifiedFence > completed) return;
            Volatile.Write(ref _notifiedFence, 0);
            _fenceDeadline?.Stop();
        }

        private void WaitForPendingGpuFrame()
        {
            if (_notifiedFence != 0 || _fenceSignal is null) return;
            var next = ulong.MaxValue;
            foreach (var slot in _slots)
                if (slot.Pending > _nativeCompletedFence) next = Math.Min(next, slot.Pending);
            if (next == ulong.MaxValue) return;
            Volatile.Write(ref _notifiedFence, next);
            FrameTimeline?.Mark(BenchmarkFramePhase.FenceArmed, next);
            _fence!.SignalEventOnCompletion(next, _fenceSignal.SafeWaitHandle);
            if (!ArmsFenceOnSubmission) return;
            owner.ReadyVjGpuWaits++;
            if (_fenceDeadline is null)
            {
                _fenceDeadline = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
                _fenceDeadline.Tick += OnFenceDeadline;
            }
            _fenceDeadline.Start();
        }

        private void OnFenceDeadline(object? sender, EventArgs args)
        {
            _fenceDeadline!.Stop();
            var pending = _notifiedFence;
            if (_disposed || pending == 0 || Volatile.Read(ref _queuedFencePublication) == pending ||
                (Volatile.Read(ref _wakeForFrame) & FenceWake) != 0) return;
            FrameTimeline?.Mark(BenchmarkFramePhase.FenceDeadline, pending);
            // Recover an already completed frame once when its event delivery is late.
            // An unready frame continues to rely on the native event.
            var completed = _fence!.ReadCompletedValue();
            if (completed < pending) return;
            if (completed != ulong.MaxValue)
            {
                FrameTimeline?.Mark(BenchmarkFramePhase.FenceRecovered, pending);
                owner.ReadyVjFenceRecoveries++;
            }
            // This timer already runs on the control owner. Recover publication now and leave
            // any resulting GL work for the regular producer callback.
            if (_splitFencePublication)
            {
                ReconcileAndRequest();
            }
            else SignalNewFrame(SurfaceWake);
        }

        private void ReconcileAndRequest()
        {
            if (ReconcileDirectOutput()) Request();
        }

        private void RetryAfterSurfaceUpdate()
        {
            if (_waitingForSurface is not null || Volatile.Read(ref _waitingForDirectSlot) != 0 || _surfaceRetry?.IsEnabled == true) return;
            foreach (var slot in _slots)
                if (slot.Pending > _nativeCompletedFence)
                {
                    WaitForPendingGpuFrame();
                    return;
                }
            if (IsDirect && !CanAttemptRent())
            {
                // A returned fenced slot can still contain GPU reads. Recheck on
                // the bounded retry, including when a lease retires as this call arms the wake.
                if (UsesReaderFence)
                {
                    if (!WaitForGpuReaderSlot()) ScheduleSurfaceRetry();
                    return;
                }
                // The visible direct slot remains leased. Any retired slot can unblock rendering.
                var readers = _slots.Select(slot => slot.Present).OfType<Task>().Where(task => !task.IsCompleted).ToArray();
                if (readers.Length > 0)
                {
                    if (ArmsFenceOnSubmission)
                    {
                        Volatile.Write(ref _waitingForDirectSlot, 1);
                        // A slot can retire between collecting the readers and arming the notification.
                        if (readers.Any(static task => task.IsCompleted)) OnDirectSlotRetired();
                    }
                    else WatchSurfaceUpdate(readers.Length == 1 ? readers[0] : Task.WhenAny(readers));
                    return;
                }
            }
            else if (!IsDirect) foreach (var slot in _slots)
            {
                if (slot.Present is not { IsCompleted: false } pending) continue;
                WatchSurfaceUpdate(pending);
                return;
            }

            // A completed slot can still be busy at the moment of a nonblocking acquire.
            ScheduleSurfaceRetry();
        }

        private bool WaitForGpuReaderSlot()
        {
            if (owner.ReadyVjReaderFenceForTest is not null || _fenceWaiter?.ReaderReady is not { } signal) return false;
            if (Volatile.Read(ref _readerFenceWaitFrame) is not null) return true;
            DirectOutputFrame? oldest = null;
            foreach (var slot in _slots)
            {
                if (slot.Pending != 0 || slot.Present is not { IsCompletedSuccessfully: true } ||
                    slot.DirectFrame is not { } frame || (oldest is not null && frame.FenceValue >= oldest.FenceValue)) continue;
                oldest = frame;
            }
            if (oldest is null) return false;
            Volatile.Write(ref _readerFenceWaitFrame, oldest);
            if (oldest.TryArmGpuReadCompletion(signal.SafeWaitHandle)) return true;
            Interlocked.CompareExchange(ref _readerFenceWaitFrame, null, oldest);
            return false;
        }

        private void OnGpuReaderFenceReady()
        {
            if (Interlocked.Exchange(ref _readerFenceWaitFrame, null) is not { } frame) return;
            FrameTimeline?.Mark(BenchmarkFramePhase.SlotRetired, frame.FenceValue);
            SignalNewFrame(SurfaceWake);
        }

        private void ScheduleSurfaceRetry()
        {
            if (_surfaceRetry is null)
            {
                _surfaceRetry = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
                _surfaceRetry.Tick += (_, _) =>
                {
                    _surfaceRetry.Stop();
                    Request();
                };
            }
            _surfaceRetry.Start();
        }

        private void OnDirectSlotRetired()
        {
            if (Interlocked.Exchange(ref _waitingForDirectSlot, 0) == 0) return;
            FrameTimeline?.Mark(BenchmarkFramePhase.SlotRetired);
            SignalNewFrame(SurfaceWake);
        }

        private void OnMailboxFrameTaken(bool takenDuringDraw)
        {
            Interlocked.Increment(ref owner._readyVjMailboxTakes);
            if (takenDuringDraw) Interlocked.Increment(ref owner._readyVjLateMailboxTakes);
        }

        private void RequestMailboxSuccessor(TimeSpan tick)
        {
            if (!owner.UseAnimationOnlyOutput) Interlocked.Exchange(ref _mailboxProducerTick, tick.Ticks);
            Interlocked.Or(ref _wakeForFrame, SurfaceWake);
            Volatile.Read(ref _batchScheduler)?.WakeSuccessor(this);
        }
        private void OnMailboxEmptyTick() => Interlocked.Increment(ref owner._readyVjMailboxEmptyTicks);

        private void WatchSurfaceUpdate(Task pending)
        {
            _waitingForSurface = pending;
            _ = pending.ContinueWith(static (_, state) => ((ReadyAvaloniaOutput)state!).SignalNewFrame(SurfaceWake), this,
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        private void ObservePublication(Task? snapshot)
        {
            if (owner.BenchmarkBatches is not { } samples) return;
            var batch = compositor.RequestCompositionBatchCommitAsync();
            owner.BenchmarkSamples?.ObserveHandoff(batch.Rendered);
            samples.ObservePublication(batch, snapshot);
        }

        private sealed class ReadyOutputBatchScheduler(Compositor compositor)
        {
            private readonly List<ReadyAvaloniaOutput> _outputs = new(4), _pending = new(4), _updating = new(4);
            private readonly List<ReadyAvaloniaOutput> _beforeCommit = new(4), _preparing = new(4);
            private readonly List<ReadyAvaloniaOutput> _reconciling = new(4), _readyToProduce = new(4);
            private readonly List<ReadyAvaloniaOutput> _dxgiWakeOrder = new(4);
            private Action? _update, _resume, _prepare, _publishFences;
            private DxgiOutputPacer? _dxgiPacer;
            private bool _mergingDxgiWakes;
            private long _lastProductionTick;
            private object? _tickProductionCycle;
            private bool _batchQueued, _preparationQueued;
            private int _wakeQueued, _fencePublicationQueued;

            internal void Add(ReadyAvaloniaOutput output)
            {
                _outputs.Add(output);
                _dxgiPacer?.Attach();
            }
            internal DxgiOutputPacer GetDxgiPacer() => _dxgiPacer ??= new(Wake);

            internal void Remove(ReadyAvaloniaOutput output)
            {
                _outputs.Remove(output);
                _pending.Remove(output);
                _beforeCommit.Remove(output);
                _dxgiWakeOrder.Remove(output);
                if (_outputs.Count == 0) _dxgiPacer?.Detach();
            }

            internal void Schedule(ReadyAvaloniaOutput output, bool prepareInCurrentOperation)
            {
                if (output.IsDirect)
                {
                    _beforeCommit.Add(output);
                    if (!_preparationQueued && !prepareInCurrentOperation)
                    {
                        _preparationQueued = true;
                        Dispatcher.UIThread.Post(_prepare ??= Prepare, DispatcherPriority.Render);
                    }
                    return;
                }
                ScheduleUpdate(output);
            }

            private void ScheduleUpdate(ReadyAvaloniaOutput output)
            {
                _pending.Add(output);
                if (_batchQueued) return;
                _batchQueued = true;
                compositor.RequestCompositionUpdate(_update ??= Update);
            }

            private void Prepare()
            {
                _preparationQueued = false;
                _preparing.AddRange(_beforeCommit);
                _beforeCommit.Clear();
                object? productionCycle = null;
                try
                {
                    foreach (var output in _preparing)
                    {
                        if (!output.PrepareDirectOutput()) output._queued = false;
                        else if (output._splitFencePublication) _readyToProduce.Add(output);
                        else if (output.UsesMailbox) ProduceMailbox(output, ref productionCycle);
                        else ScheduleUpdate(output);
                    }
                    // Finish each optimized output's ready-frame check before running any of
                    // their GL callbacks. Mirrors may have rebound in the first pass.
                    foreach (var output in _readyToProduce) ProduceMailbox(output, ref productionCycle);
                }
                finally
                {
                    _preparing.Clear();
                    _readyToProduce.Clear();
                }
            }

            private void ProduceMailbox(ReadyAvaloniaOutput output, ref object? productionCycle)
            {
                var renderTick = Interlocked.Exchange(ref output._mailboxProducerTick, 0);
                output.Produce(ProductionCycle(renderTick, ref productionCycle));
            }

            private object ProductionCycle(long renderTick, ref object? dispatchCycle)
            {
                // Targets can wake the producer in separate dispatches during the same Avalonia tick.
                if (renderTick == 0 || renderTick < _lastProductionTick) return dispatchCycle ??= new object();
                if (renderTick > _lastProductionTick)
                {
                    _lastProductionTick = renderTick;
                    _tickProductionCycle = new object();
                }
                return _tickProductionCycle!;
            }

            internal void Wake()
            {
                if (Interlocked.Exchange(ref _wakeQueued, 1) == 0)
                    Dispatcher.UIThread.Post(_resume ??= Resume, DispatcherPriority.Render);
            }

            internal void WakeSuccessor(ReadyAvaloniaOutput output)
            {
                if (_mergingDxgiWakes && Dispatcher.UIThread.CheckAccess())
                {
                    // The first window drawn has the earliest next draw deadline.
                    _dxgiWakeOrder.Add(output);
                    return;
                }
                Wake();
            }

            internal void WakeFencePublication()
            {
                if (Interlocked.Exchange(ref _fencePublicationQueued, 1) == 0)
                    Dispatcher.UIThread.Post(_publishFences ??= PublishFences, DispatcherPriority.Normal);
            }

            private void PublishFences()
            {
                Interlocked.Exchange(ref _fencePublicationQueued, 0);
                _reconciling.AddRange(_outputs);
                try
                {
                    foreach (var output in _reconciling)
                    {
                        var fence = Interlocked.Exchange(ref output._queuedFencePublication, 0);
                        if (fence == 0 || fence != output._notifiedFence) continue;
                        output.FrameTimeline?.Mark(BenchmarkFramePhase.Resume, fence);
                        output.SurfaceOwner.ReadyVjGpuWakeups++;
                        output.ReconcileAndRequest();
                    }
                }
                finally { _reconciling.Clear(); }
            }

            private void Resume()
            {
                Interlocked.Exchange(ref _wakeQueued, 0);
                if (_dxgiPacer is { } pacer)
                {
                    // This owner can merge wakes raised by the drain. A render-thread
                    // wake may still race it and must be able to post the next pass.
                    _mergingDxgiWakes = true;
                    try { pacer.Drain(); }
                    finally { _mergingDxgiWakes = false; }
                }
                try
                {
                    foreach (var output in _dxgiWakeOrder) ResumeOutput(output);
                    foreach (var output in _outputs) ResumeOutput(output);
                }
                finally { _dxgiWakeOrder.Clear(); }
                if (!_preparationQueued && _beforeCommit.Count > 0) Prepare();
            }

            private static void ResumeOutput(ReadyAvaloniaOutput output)
            {
                var wake = Interlocked.Exchange(ref output._wakeForFrame, 0);
                if (wake == 0) return;
                output.FrameTimeline?.Mark(BenchmarkFramePhase.Resume, output._notifiedFence);
                if ((wake & FenceWake) != 0) output.SurfaceOwner.ReadyVjGpuWakeups++;
                output.Request(prepareInCurrentOperation: output.ArmsFenceOnSubmission);
            }

            private void Update()
            {
                _batchQueued = false;
                _updating.AddRange(_pending);
                _pending.Clear();
                try
                {
                    foreach (var output in _updating) output.Update();
                }
                finally { _updating.Clear(); }
            }
        }
    }

    // At most one parked waiter per active output. The GPU and cancellation events
    // can release it independently of the managed pool and the UI dispatcher.
    private sealed class OutputFenceWaiter
    {
        private readonly ManualResetEvent _stop = new(false);
        private readonly AutoResetEvent? _drawDeadlineChanged;
        internal AutoResetEvent Ready { get; } = new(false);
        internal AutoResetEvent? ReaderReady { get; }

        internal OutputFenceWaiter(Action wake, Func<int>? checkDrawDeadline, Action? readerWake)
        {
            _drawDeadlineChanged = checkDrawDeadline is null ? null : new(false);
            ReaderReady = readerWake is null ? null : new(false);
            new Thread(() =>
            {
                using (_stop)
                using (Ready)
                using (_drawDeadlineChanged)
                using (ReaderReady)
                {
                    WaitHandle[] handles = _drawDeadlineChanged is { } changed && ReaderReady is { } reader
                        ? [_stop, Ready, changed, reader] : [_stop, Ready];
                    while (true)
                    {
                        var wait = checkDrawDeadline?.Invoke() ?? Timeout.Infinite;
                        var signalled = WaitHandle.WaitAny(handles, wait);
                        if (signalled == 0) return;
                        if (signalled == 1) wake();
                        else if (signalled == 3) readerWake?.Invoke();
                    }
                }
            }) { IsBackground = true, Name = "Fluxelier output fence", Priority = ThreadPriority.AboveNormal }.Start();
        }

        internal void NotifyDrawDeadline()
        {
            try { _drawDeadlineChanged?.Set(); }
            catch (ObjectDisposedException) { }
        }

        internal void Stop() => _stop.Set();
    }
}
