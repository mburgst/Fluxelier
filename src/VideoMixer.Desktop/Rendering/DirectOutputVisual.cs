using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.Rendering.Composition;
using Avalonia.Skia;
using Microsoft.Win32.SafeHandles;
using Silk.NET.OpenGL;
using SkiaSharp;

namespace VideoMixer.Desktop.Rendering;

// Store only the predecessor's identity. Holding a reference would turn a live
// chain of successive reserves into an unbounded chain of retired frames.
internal readonly record struct DxgiTextureReserve(ulong Predecessor, long Revision, long OrderedUntil)
{
    internal bool KeepsBefore(ulong fence) => Predecessor != 0 && Predecessor == fence && Stopwatch.GetTimestamp() < OrderedUntil;
}

// Render thread records genuine no-new-image draws; the UI owner reads the
// resulting bounded period of reserve eligibility.
internal struct DxgiTextureReservePressure
{
    private static readonly long ConsecutiveMissWindow = Stopwatch.Frequency / 2;
    private static readonly long ReserveRecoveryWindow = Stopwatch.Frequency * 3 / 4;
    private long _lastMiss, _activeUntil;

    internal bool IsActive(long now) => now < Volatile.Read(ref _activeUntil);

    internal void RecordMiss(long now)
    {
        if (_lastMiss != 0 && now - _lastMiss <= ConsecutiveMissWindow)
            Volatile.Write(ref _activeUntil, now + ReserveRecoveryWindow);
        _lastMiss = now;
    }

    internal void Reset()
    {
        _lastMiss = 0;
        Volatile.Write(ref _activeUntil, 0);
    }
}

/// <summary>Draws a GPU-ready output texture on Avalonia's render owner.</summary>
internal sealed class DirectOutputVisual(Action<Exception> fallback, BenchmarkFrameTimeline? timeline,
    bool legacyRender, Func<bool>? holdDrawForTest, DxgiOutputPacer? dxgiPacer, Action<DxgiPacingRelease>? onDxgiPacing) : CompositionCustomVisualHandler
{
    internal sealed record View(DirectOutputFeed? Feed);
    internal sealed record Publish(DirectOutputFeed Feed, DirectOutputFrame? Frame);
    internal sealed record WakeAnimation(DirectOutputFeed Feed);
    internal sealed record DrawMailboxFrame(DirectOutputFeed Feed, DirectOutputFrame Frame);
    internal sealed record DisposeTexture(DirectOutputTexture Texture);

    private DirectOutputFeed? _feed, _requestedFeed;
    private bool _failed;
    private long _draws;
    private ulong _lastDrawnFence;
    private OutputFramePressure _drawPressure;
    internal bool HasDrawPressure(long now) => _drawPressure.IsActive(now);
    private int _dxgiPacingSuspended;
    internal TimeSpan LastDrawTick { get; private set; } = TimeSpan.MinValue;
    internal long Draws => Interlocked.Read(ref _draws);
    internal bool ExpectsFeed(DirectOutputFeed feed) => ReferenceEquals(feed, Volatile.Read(ref _requestedFeed));
    internal void SuspendDxgiPacing() => Volatile.Write(ref _dxgiPacingSuspended, 1);

    internal void RecordDxgiPacing(ulong fence, DxgiPacingRelease release)
    {
        onDxgiPacing?.Invoke(release);
        timeline?.Mark(release == DxgiPacingRelease.PeerSkipped ? BenchmarkFramePhase.DxgiPeerSkipped : BenchmarkFramePhase.DxgiPeerComplete, fence);
    }
    internal bool ExpectFeed(DirectOutputFeed? feed)
    {
        if (ReferenceEquals(feed, Volatile.Read(ref _requestedFeed))) return false;
        Volatile.Write(ref _requestedFeed, feed);
        return true;
    }

    public override void OnMessage(object message)
    {
        try
        {
            switch (message)
            {
                case View view:
                    _feed?.Remove(this);
                    _feed = view.Feed;
                    LastDrawTick = TimeSpan.MinValue;
                    _lastDrawnFence = 0;
                    _drawPressure.Reset();
                    Volatile.Write(ref _dxgiPacingSuspended, 0);
                    _feed?.Add(this);
                    Invalidate();
                    if (_feed is { UsesMailbox: true } attached) ScheduleMailboxTick(attached);
                    break;
                case Publish publication:
                    publication.Feed.SetFrame(publication.Frame);
                    break;
                case WakeAnimation wake:
                    wake.Feed.WakeObservers();
                    break;
                case DrawMailboxFrame draw:
                    draw.Feed.RequestMailboxDraw(draw.Frame);
                    break;
                case DisposeTexture disposal:
                    disposal.Texture.RequestDisposal();
                    break;
            }
        }
        catch (Exception error) when (IsOutputFailure(error)) { Fail(error); }
    }

    public override void OnRender(ImmediateDrawingContext drawingContext)
    {
        if (_failed || _feed is not { CanDraw: true } feed ||
            !ReferenceEquals(feed, Volatile.Read(ref _requestedFeed))) return;
        var tick = CompositionNow;
        if (!feed.HasFrame && !feed.CanTakeDuringDraw(tick)) return;
        if (holdDrawForTest?.Invoke() == true) return;
        timeline?.Mark(BenchmarkFramePhase.VisualRenderStart);
        timeline?.Mark(BenchmarkFramePhase.ConsumerStart);
        try
        {
            DirectOutputFrame? replaced = null;
            DirectOutputFrame? successor = null;
            try
            {
                var feature = drawingContext.TryGetFeature<ISkiaSharpApiLeaseFeature>() ??
                    throw new NotSupportedException("The Avalonia drawing context has no Skia GPU lease.");
                using (var lease = feature.Lease())
                {
                    timeline?.Mark(BenchmarkFramePhase.VisualLeaseReady);
                    var size = EffectiveSize;
                    var destination = SKRect.Create((float)size.X, (float)size.Y);
                    var canvas = lease.SkCanvas;
                    if ((feed.CanTakeDuringDraw(tick) || feed.CanPollFenceAtDraw(tick)) &&
                        RenderClipContains(default) && RenderClipContains(new(size.X, size.Y)) &&
                        canvas.IsClipRect && canvas.LocalClipBounds.Contains(destination))
                    {
                        feed.PollFenceAtDraw(tick);
                        if (feed.CanTakeDuringDraw(tick))
                            feed.TakeDuringDraw(tick);
                    }
                    var frame = feed.GetFrame(lease, tick, out replaced, out successor, out var validatedImage);
                    timeline?.Mark(BenchmarkFramePhase.ConsumerReady);
                    if (!feed.UsesMailbox && feed.HasPendingFrame) RegisterForNextAnimationFrameUpdate();
                    // This tick has one selection across all mirrors. All draws of the
                    // old image were submitted by a completed Avalonia target session.
                    if (replaced is { Texture.UsesReaderFence: true } previous)
                    {
                        replaced = null;
                        previous.Retire(submitWithTarget: true, renderContext: legacyRender || validatedImage is null ? null : lease.GrContext);
                    }
                    if (frame is null || !feed.CanDraw) return;

                    var image = (legacyRender ? null : validatedImage) ?? frame.Texture.GetImage(lease);
                    timeline?.Mark(BenchmarkFramePhase.VisualImageReady, frame.FenceValue);
                    var sampling = new SKSamplingOptions(SKFilterMode.Linear);
                    if (lease.CurrentOpacity >= 1)
                        canvas.DrawImage(image, destination, sampling);
                    else
                    {
                        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(lease.CurrentOpacity * 255)) };
                        canvas.DrawImage(image, destination, sampling, paint);
                    }
                    timeline?.Mark(BenchmarkFramePhase.VisualDrawIssued, frame.FenceValue);
                    frame.RecordDraw(tick);
                    if (_lastDrawnFence == frame.FenceValue) feed.RecordRepeatedDrawAfterFenceMiss(tick);
                    if (dxgiPacer is not null && Volatile.Read(ref _dxgiPacingSuspended) != 0)
                        Volatile.Write(ref _dxgiPacingSuspended, 0);
                    if (!legacyRender) feed.RecordDisplay(frame);
                    LastDrawTick = tick;
                    timeline?.Mark(BenchmarkFramePhase.ConsumerDrawIssued);
                    if (_lastDrawnFence != frame.FenceValue)
                    {
                        _lastDrawnFence = frame.FenceValue;
                        _drawPressure.Record(Stopwatch.GetTimestamp());
                        timeline?.Mark(BenchmarkFramePhase.WindowFrame, frame.FenceValue);
                    }
                    Interlocked.Increment(ref _draws);
                }
            }
            // Preserve the keyed transport's ordering for the reference path.
            finally
            {
                timeline?.Mark(BenchmarkFramePhase.VisualLeaseReleased);
                try { replaced?.Retire(); }
                finally
                {
                    if (dxgiPacer?.Finish(this, feed, tick, successor) != true) successor?.RequestSuccessor(tick);
                }
            }
        }
        catch (Exception error) when (IsOutputFailure(error)) { Fail(error); }
    }

    public override void OnAnimationFrameUpdate()
    {
        if (_failed || _feed is not { } feed || !ReferenceEquals(feed, Volatile.Read(ref _requestedFeed))) return;
        var started = timeline is null ? 0 : Stopwatch.GetTimestamp();
        try
        {
            if (feed.UsesMailbox)
            {
                var tick = CompositionNow;
                if (feed.PrepareTick(tick)) RegisterForNextAnimationFrameUpdate();
                if (dxgiPacer is not null && Volatile.Read(ref _dxgiPacingSuspended) == 0 && feed.ExpectsIndependentDraw(tick))
                    dxgiPacer.Expect(this, tick);
            }
            else Invalidate();
        }
        catch (Exception error) when (IsOutputFailure(error)) { Fail(error); }
        finally
        {
            if (started != 0) BenchmarkAvaloniaTiming.ObserveClock(started, Stopwatch.GetTimestamp(), BenchmarkAvaloniaClockPhase.AnimationCallback);
        }
    }
    internal void OnFrameChanged(DirectOutputFeed feed)
    {
        if (!_failed && ReferenceEquals(feed, _feed) &&
            ReferenceEquals(feed, Volatile.Read(ref _requestedFeed))) Invalidate();
    }
    internal void ScheduleMailboxTick(DirectOutputFeed feed)
    {
        if (!_failed && feed.ClockActive && ReferenceEquals(feed, _feed) &&
            ReferenceEquals(feed, Volatile.Read(ref _requestedFeed))) RegisterForNextAnimationFrameUpdate();
    }

    private void Fail(Exception error)
    {
        if (_failed) return;
        _failed = true;
        _feed?.Remove(this);
        _feed = null;
        fallback(error);
    }

    private static bool IsOutputFailure(Exception error) =>
        error is InvalidOperationException or ArgumentException or NotSupportedException or COMException or OpenGlException;
}

// State shared only by the custom visuals of the same Avalonia compositor.
internal sealed class DirectOutputFeed(bool useMailbox, bool allowLateTake, Func<bool>? holdMailboxForTest,
    Func<bool>? skipAnimationTakeForTest, Action onEmptyTick, BenchmarkFrameTimeline? timeline,
    bool manageAnimationClock, Action onParked, bool accelerateMailbox = true,
    Action<DirectOutputFeed, bool>? observeFence = null, Func<bool>? holdAnimationTakeForTest = null, bool recordDisplayTime = false)
{
    private static readonly TimeSpan IdleGrace = TimeSpan.FromMilliseconds(120);
    private sealed record StagedFrame(long Revision, ulong FenceValue, DirectOutputFrame? Frame, bool Closed = false);

    private readonly List<DirectOutputVisual> _observers = new(4);
    private DirectOutputFrame? _current, _pending;
    private StagedFrame _mailbox = new(0, 0, null);
    private long _displayRevision;
    private TimeSpan _preparedTick = TimeSpan.MinValue, _selectedTick = TimeSpan.MinValue;
    private TimeSpan _lateDrawTick = TimeSpan.MinValue, _lateTakeTick = TimeSpan.MinValue;
    private TimeSpan _fenceDrawPollTick = TimeSpan.MinValue;
    private TimeSpan _possibleFenceMissTick = TimeSpan.MinValue;
    private TimeSpan _lastClockWork = TimeSpan.MinValue;
    private int _clockActive = 1;
    private int _lateDrawsRemaining;
    private int _observerCount;
    private ulong _displayedFence;
    private long _displayedAt;
    private DxgiTextureReservePressure _reservePressure;
    internal bool UsesMailbox { get; } = useMailbox;
    internal bool HasStagedFrame => Volatile.Read(ref _mailbox).Frame is not null;
    internal long MailboxRevision => Volatile.Read(ref _mailbox).Revision;
    internal long DrawRevision => _displayRevision;
    internal bool HasFrame => _pending is not null || _current is not null;
    internal bool HasPendingFrame => _pending is not null;
    internal bool CanDraw => _displayRevision == MailboxRevision;
    internal bool ClockActive => Volatile.Read(ref _clockActive) != 0;
    internal bool HasSingleObserver => Volatile.Read(ref _observerCount) == 1;
    internal ulong DisplayedFence => Volatile.Read(ref _displayedFence);
    internal long DisplayedAt => Volatile.Read(ref _displayedAt);
    internal ulong StagedFence => Volatile.Read(ref _mailbox).Frame?.FenceValue ?? 0;
    internal bool HasTextureReservePressure(long now) => _reservePressure.IsActive(now);
    internal void NoteUnreadyTextureAtDraw()
    {
        if (recordDisplayTime && _observers.Count == 1 && _current is not null && _pending is null && !HasStagedFrame)
            _possibleFenceMissTick = _fenceDrawPollTick;
    }

    internal void RecordRepeatedDrawAfterFenceMiss(TimeSpan tick)
    {
        if (_possibleFenceMissTick != tick) return;
        _possibleFenceMissTick = TimeSpan.MinValue;
        _reservePressure.RecordMiss(Stopwatch.GetTimestamp());
    }
    internal bool IsWaitingFor(DxgiTextureReserve reserve) =>
        reserve.Predecessor != 0 && HasSingleObserver && reserve.Revision == MailboxRevision && reserve.KeepsBefore(StagedFence);
    internal bool IsStaged(DirectOutputFrame frame) => ReferenceEquals(Volatile.Read(ref _mailbox).Frame, frame);
    internal bool ExpectsIndependentDraw(TimeSpan tick) => _pending is { Texture.UsesReaderFence: true } &&
        _current is not null && _observers.Count == 1 && _selectedTick != tick && CanDraw;

    internal void Add(DirectOutputVisual observer)
    {
        _observers.Add(observer);
        Volatile.Write(ref _observerCount, _observers.Count);
    }
    internal void Remove(DirectOutputVisual observer)
    {
        _observers.Remove(observer);
        Volatile.Write(ref _observerCount, _observers.Count);
        if (_observers.Count != 0) return;
        _lastClockWork = TimeSpan.MinValue;
    }

    internal void RecordDisplay(DirectOutputFrame frame)
    {
        if (recordDisplayTime && _displayedFence != frame.FenceValue)
            Volatile.Write(ref _displayedAt, Stopwatch.GetTimestamp());
        Volatile.Write(ref _displayedFence, frame.FenceValue);
    }

    internal void WakeObservers()
    {
        if (Volatile.Read(ref _mailbox).Closed) return;
        _lastClockWork = TimeSpan.MinValue;
        foreach (var observer in _observers) observer.ScheduleMailboxTick(this);
    }

    internal void RequestMailboxDraw(DirectOutputFrame frame)
    {
        if (!IsStaged(frame)) return;
        if (!CanDraw)
        {
            WakeObservers();
            return;
        }
        foreach (var observer in _observers) observer.OnFrameChanged(this);
    }

    // The UI opens a new display scope. The producer and fence waiter can offer
    // completed frames; only the compositor takes them for display.
    internal bool Stage(DirectOutputFrame? frame)
    {
        if (frame is null) return ClearMailbox(changeScope: true, close: false) && ActivateClock();
        if (TryStageCompleted(frame, MailboxRevision, out var wake)) return wake;
        frame.CancelUnpublished();
        return false;
    }

    internal bool TryStageCompleted(DirectOutputFrame frame, long revision, out bool wake)
    {
        wake = false;
        while (true)
        {
            var before = Volatile.Read(ref _mailbox);
            if (before.Closed || before.Revision != revision || before.FenceValue >= frame.FenceValue) return false;
            var offer = new StagedFrame(revision, frame.FenceValue, frame);
            if (!ReferenceEquals(Interlocked.CompareExchange(ref _mailbox, offer, before), before)) continue;
            before.Frame?.CancelUnpublished();
            wake = ActivateClock();
            return true;
        }
    }

    internal void DiscardStagedFrame() => ClearMailbox(changeScope: false, close: false);

    // A surviving mirror can still display the current frame while selecting
    // its next feed, but the retired producer can no longer offer an image.
    internal void CloseMailbox() => ClearMailbox(changeScope: false, close: true);

    private bool ClearMailbox(bool changeScope, bool close)
    {
        while (true)
        {
            var before = Volatile.Read(ref _mailbox);
            if (before.Closed) return false;
            var cleared = new StagedFrame(changeScope ? before.Revision + 1 : before.Revision, before.FenceValue, null, close);
            if (!ReferenceEquals(Interlocked.CompareExchange(ref _mailbox, cleared, before), before)) continue;
            before.Frame?.CancelUnpublished();
            return true;
        }
    }

    private bool ActivateClock() => manageAnimationClock && Interlocked.Exchange(ref _clockActive, 1) == 0;

    internal bool PrepareTick(TimeSpan tick)
    {
        if (_preparedTick == tick) return ClockActive;
        _preparedTick = tick;
        timeline?.Mark(BenchmarkFramePhase.AnimationPoll);

        var mailbox = Volatile.Read(ref _mailbox);
        if (mailbox.Closed)
        {
            _lateDrawsRemaining = 0;
            Interlocked.Exchange(ref _clockActive, 0);
            return false;
        }
        var revision = mailbox.Revision;
        var changed = _displayRevision != revision;
        if (changed)
        {
            _displayRevision = revision;
            Volatile.Write(ref _displayedFence, 0);
            Volatile.Write(ref _displayedAt, 0);
            _reservePressure.Reset();
            _possibleFenceMissTick = TimeSpan.MinValue;
            _lateDrawsRemaining = 0;
            ReplacePending(null);
        }

        if (!HasStagedFrame) observeFence?.Invoke(this, false);
        if (Volatile.Read(ref _mailbox) is { Frame: not null } offered && offered.Revision == revision)
        {
            if (holdMailboxForTest?.Invoke() == true || holdAnimationTakeForTest?.Invoke() == true)
                timeline?.Mark(BenchmarkFramePhase.AnimationHold);
            else if (allowLateTake && skipAnimationTakeForTest?.Invoke() == true) _lateDrawTick = tick;
            else if (TakeLatest(offered, tick, duringDraw: false)) changed = true;
        }
        else
        {
            timeline?.Mark(BenchmarkFramePhase.AnimationEmpty);
            onEmptyTick();
            // Reserve at most two full redraws for an expected successor. Once
            // the allowance runs out, ordinary invalidation can still admit it.
            if (allowLateTake && _lateDrawsRemaining > 0 && _current is not null && _pending is null)
            {
                _lateDrawsRemaining--;
                _lateDrawTick = tick;
            }
        }

        var missedLateDraw = _lateTakeTick != TimeSpan.MinValue;
        foreach (var observer in _observers)
            if (changed || _pending is not null || _lateDrawTick == tick || missedLateDraw && observer.LastDrawTick < _lateTakeTick)
                observer.OnFrameChanged(this);
        _lateTakeTick = TimeSpan.MinValue;
        if (!manageAnimationClock) return true;
        if (accelerateMailbox)
        {
            // DirectComposition can run again immediately when nothing was drawn.
            // Park once the reserved redraws are used so an empty interval cannot spin.
            if (changed || _pending is not null || _lateDrawTick == tick || missedLateDraw || HasStagedFrame) return true;
        }
        else
        {
            if (_lastClockWork == TimeSpan.MinValue || changed || _lateDrawTick == tick || HasStagedFrame) _lastClockWork = tick;
            if (tick - _lastClockWork < IdleGrace) return true;
        }

        // A producer can publish as the last subscriber is about to park. Check
        // again after clearing the flag, so either the clock or its wake sees it.
        Interlocked.Exchange(ref _clockActive, 0);
        if (HasStagedFrame || !CanDraw)
        {
            Interlocked.Exchange(ref _clockActive, 1);
            return true;
        }
        timeline?.Mark(BenchmarkFramePhase.AnimationPark);
        onParked();
        return false;
    }

    internal bool CanTakeDuringDraw(TimeSpan tick)
    {
        if (!allowLateTake || _selectedTick == tick) return false;
        if (_pending is not null && (observeFence is null || _observers.Count != 1 || !HasStagedFrame)) return false;
        return _lateDrawTick == tick || accelerateMailbox &&
            Volatile.Read(ref _mailbox) is { Frame: { } frame } offered && offered.Revision == _displayRevision &&
            !WouldReplaceReservePredecessor(frame);
    }

    internal bool CanPollFenceAtDraw(TimeSpan tick) => allowLateTake && observeFence is not null && !HasStagedFrame &&
        _selectedTick != tick && _fenceDrawPollTick != tick && (_pending is null || _observers.Count == 1);

    internal void PollFenceAtDraw(TimeSpan tick)
    {
        if (!CanPollFenceAtDraw(tick)) return;
        _fenceDrawPollTick = tick;
        observeFence?.Invoke(this, true);
    }

    internal void TakeDuringDraw(TimeSpan tick)
    {
        timeline?.Mark(BenchmarkFramePhase.DrawPoll);
        if (Volatile.Read(ref _mailbox) is { Frame: not null } offered && offered.Revision == _displayRevision &&
            holdMailboxForTest?.Invoke() != true && TakeLatest(offered, tick, duringDraw: true))
            _lateTakeTick = tick;
    }

    private bool WouldReplaceReservePredecessor(DirectOutputFrame frame) =>
        _pending is { } previous && frame.Reserve.KeepsBefore(previous.FenceValue);

    private bool TakeLatest(StagedFrame offered, TimeSpan tick, bool duringDraw)
    {
        // A faster producer can replace the offer while the animation callback
        // is selecting it. Recheck once without extending the render deadline.
        var attempts = accelerateMailbox ? 2 : 1;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (offered.Revision != _displayRevision || offered.Frame is not { } frame) return false;
            if (WouldReplaceReservePredecessor(frame)) return false;
            if (ReferenceEquals(Interlocked.CompareExchange(ref _mailbox, offered with { Frame = null }, offered), offered))
            {
                _lateDrawsRemaining = attempts;
                try { ReplacePending(frame); }
                finally { frame.RecordTake(tick, duringDraw); }
                return true;
            }
            offered = Volatile.Read(ref _mailbox);
        }
        return false;
    }

    internal void SetFrame(DirectOutputFrame? frame)
    {
        ReplacePending(frame);
        foreach (var observer in _observers) observer.OnFrameChanged(this);
    }

    private void ReplacePending(DirectOutputFrame? frame)
    {
        var superseded = _pending;
        _pending = frame;
        if (frame is null)
        {
            var old = _current;
            _current = null;
            try { old?.Retire(); }
            finally { superseded?.Retire(); }
        }
        else
        {
            frame.Texture.BeginFrame();
            superseded?.Retire();
        }
    }

    internal DirectOutputFrame? GetFrame(ISkiaSharpApiLease lease, TimeSpan renderTime,
        out DirectOutputFrame? replaced, out DirectOutputFrame? successor, out SKImage? image)
    {
        replaced = null;
        successor = null;
        image = null;
        // The first selection also governs later targets and retries in the same pass.
        if (_selectedTick == renderTime || !CanDraw) return _current;
        _selectedTick = renderTime;
        if (_pending is not { } next) return _current;
        if (!next.TryBeginRead(lease, out image))
        {
            image = null;
            next.RequestSuccessor(renderTime);
            return _current;
        }
        replaced = _current;
        _current = next;
        _pending = null;
        // Avoid waking a competing D3D submission while this owner signals the
        // previous texture's reader fence and draws the replacement.
        if (accelerateMailbox && UsesMailbox && replaced is { Texture.UsesReaderFence: true }) successor = next;
        else next.RequestSuccessor(renderTime);
        return _current;
    }
}

internal sealed class DirectOutputFrame(DirectOutputTexture texture, Action<long>? firstDraw, Action? onRetired,
    BenchmarkFrameTimeline? timeline, Action<bool>? onTaken, Action<TimeSpan>? requestSuccessor, bool wakeOnTake, ulong fenceValue,
    DxgiTextureReserve reserve)
{
    private readonly TaskCompletionSource _retired = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _reading;
    private int _successorRequested, _drawn;
    private long _takenAt, _takeTick;
    private long _firstBusy;
    private D3d11Fence? _readerFence;
    private bool _gpuReadCompleted;
    internal DirectOutputTexture Texture { get; } = texture;
    internal ulong FenceValue => fenceValue;
    internal DxgiTextureReserve Reserve { get; } = reserve;
    internal Task Retired => _retired.Task;
    internal bool IsRetired => _retired.Task.IsCompleted;
    // The producer reads this only after Retired has completed.
    internal ulong ReturnedKey => _reading ? 0ul : 1ul;
    internal TimeSpan LastDraw { get; private set; } = TimeSpan.MinValue;
    internal long TakenAt => Volatile.Read(ref _takenAt);
    internal TimeSpan TakeTick => TimeSpan.FromTicks(Volatile.Read(ref _takeTick));
    internal bool AwaitingFirstDraw => Volatile.Read(ref _drawn) == 0 && !_retired.Task.IsCompleted;

    // The slot owns the view and its fence until Rent or Dispose removes it.
    // Retired publishes the fence to the producer, which only reads its completion value.
    internal bool IsGpuReadComplete(Func<ulong, ulong>? filter)
    {
        if (_readerFence is not { } fence) return true;
        if (filter is null && _gpuReadCompleted) return true;
        var completed = fence.ReadCompletedValue();
        if (completed == ulong.MaxValue) throw new InvalidOperationException("The Avalonia D3D11 device was removed.");
        if (completed >= fenceValue) Texture.ReleaseReadCompletionNotification();
        if (filter is not null) return filter(completed) >= fenceValue;
        return _gpuReadCompleted = completed >= fenceValue;
    }

    // Called by the producer while its slot still owns the imported texture.
    internal bool TryArmGpuReadCompletion(SafeWaitHandle notification)
    {
        if (_gpuReadCompleted || !_retired.Task.IsCompletedSuccessfully || _readerFence is not { } fence) return false;
        return Texture.ArmReadCompletion(fence, fenceValue, notification);
    }

    internal void RecordGpuReadComplete()
    {
        if (_readerFence is not null) timeline?.Mark(BenchmarkFramePhase.ReaderFenceReturned, fenceValue);
    }
    internal void CancelUnpublished()
    {
        if (_retired.TrySetResult()) onRetired?.Invoke();
    }

    internal void RecordTake(TimeSpan tick, bool duringDraw)
    {
        Volatile.Write(ref _takeTick, tick.Ticks);
        Volatile.Write(ref _takenAt, Stopwatch.GetTimestamp());
        timeline?.Mark(BenchmarkFramePhase.MailboxTake, fenceValue);
        if (duringDraw) timeline?.Mark(BenchmarkFramePhase.LateMailboxTake, fenceValue);
        onTaken?.Invoke(duringDraw);
        if (wakeOnTake) RequestSuccessor(tick);
    }

    internal bool RequestSuccessor(TimeSpan tick)
    {
        if (requestSuccessor is null || Interlocked.Exchange(ref _successorRequested, 1) != 0) return false;
        // Let Avalonia select and prepare this texture before waking the next GL submission.
        timeline?.Mark(BenchmarkFramePhase.ProducerRequested, fenceValue);
        requestSuccessor(tick);
        return true;
    }

    internal bool TryBeginRead(ISkiaSharpApiLease lease, out SKImage? image)
    {
        if (Texture.TryBeginRead(lease, timeline, fenceValue, out image)) return _reading = true;
        if (_firstBusy == 0) _firstBusy = Stopwatch.GetTimestamp();
        if (Stopwatch.GetElapsedTime(_firstBusy) > TimeSpan.FromMilliseconds(100))
            throw new InvalidOperationException("The ready D3D11 texture could not be acquired by Avalonia.");
        return false;
    }

    internal void RecordDraw(TimeSpan renderTime)
    {
        if (LastDraw == TimeSpan.MinValue)
        {
            Volatile.Write(ref _drawn, 1);
            timeline?.Mark(BenchmarkFramePhase.DrawFrame, fenceValue);
            firstDraw?.Invoke(Stopwatch.GetTimestamp());
        }
        LastDraw = renderTime;
    }

    internal void Retire(bool submitWithTarget = false, GRContext? renderContext = null)
    {
        try
        {
            timeline?.Mark(BenchmarkFramePhase.ConsumerReleaseStart);
            _readerFence = Texture.EndFrame(_reading, submitWithTarget, renderContext, timeline, fenceValue);
            _retired.TrySetResult();
        }
        catch (Exception error)
        {
            _retired.TrySetException(error);
            throw;
        }
        finally
        {
            timeline?.Mark(BenchmarkFramePhase.ConsumerReleaseEnd);
            onRetired?.Invoke();
        }
    }
}

// One imported view per existing producer slot. No new or copied Skia texture is needed.
internal sealed class DirectOutputTexture(D3d11Texture producerTexture, PixelSize size, long adapter, bool usesReaderFence)
{
    private readonly nint _handle = producerTexture.Handle;
    // The global shared handle survives publisher close or resize until the compositor can import it.
    private readonly D3d11ResourceReference _importReference = producerTexture.Retain();
    private IGlContext? _context;
    private GRContext? _skiaContext;
    private GL? _gl;
    private D3d11Interop? _device;
    private D3d11Texture? _alias;
    private D3d11CompositionTexture? _keyedAlias;
    private D3d11Fence? _readerFence;
    private SafeWaitHandle? _readCompletionNotification;
    private SKImage? _image;
    private bool _frameActive, _disposeRequested, _viewDisposed;

    internal bool UsesReaderFence { get; } = usesReaderFence;

    internal void BeginFrame() => _frameActive = true;

    internal bool ArmReadCompletion(D3d11Fence fence, ulong value, SafeWaitHandle notification)
    {
        if (Volatile.Read(ref _readCompletionNotification) is { } registered)
            return ReferenceEquals(registered, notification);

        var retained = false;
        try
        {
            notification.DangerousAddRef(ref retained);
            fence.SignalEventOnCompletion(value, notification);
            // The producer can close its waiter before Avalonia tears down this texture.
            // The native handle stays alive until completion or reader-fence disposal.
            Volatile.Write(ref _readCompletionNotification, notification);
            retained = false;
            return true;
        }
        finally
        {
            if (retained) notification.DangerousRelease();
        }
    }

    internal void ReleaseReadCompletionNotification()
    {
        if (Volatile.Read(ref _readCompletionNotification) is not null)
            Interlocked.Exchange(ref _readCompletionNotification, null)?.DangerousRelease();
    }

    internal SKImage GetImage(ISkiaSharpApiLease lease)
    {
        if (_image is null) Import(lease);
        if (!ReferenceEquals(_skiaContext, lease.GrContext) || _context is not { IsLost: false })
            throw new InvalidOperationException("The Avalonia GPU context changed while drawing a shared texture.");
        return _image!;
    }

    internal bool TryBeginRead(ISkiaSharpApiLease lease, BenchmarkFrameTimeline? timeline, ulong fenceValue, out SKImage? image)
    {
        image = GetImage(lease);
        if (_keyedAlias is null) return true;
        timeline?.Mark(BenchmarkFramePhase.AcquireStart, fenceValue);
        try
        {
            if (_keyedAlias.TryAcquire(1)) return true;
            image = null;
            return false;
        }
        finally { timeline?.Mark(BenchmarkFramePhase.AcquireEnd, fenceValue); }
    }

    private void Import(ISkiaSharpApiLease lease)
    {
        if (_viewDisposed || lease.GrContext is not { } skiaContext)
            throw new NotSupportedException("The direct output texture requires a current GPU-backed Skia surface.");
        using var platform = lease.TryLeasePlatformGraphicsApi();
        if (platform?.Context is not IGlContext { Version.Type: GlProfileType.OpenGLES } context)
            throw new NotSupportedException("The Avalonia compositor is not using an ANGLE OpenGL context.");

        _context = context;
        using (context.EnsureCurrent())
        {
            try
            {
                _gl = GL.GetApi(context.GlInterface.GetProcAddress);
                _device = new(context.GlInterface.GetProcAddress, _gl);
                if (_device.AdapterLuid != adapter)
                    throw new NotSupportedException("The producer and the Avalonia drawing context use different GPU adapters.");
                var width = (uint)size.Width;
                var height = (uint)size.Height;
                if (UsesReaderFence)
                {
                    _alias = _device.OpenTexture(_handle, width, height);
                    _readerFence = _device.CreateFence();
                }
                else
                {
                    _keyedAlias = _device.OpenCompositionTexture(_handle, width, height);
                    _alias = _keyedAlias.Texture;
                }
                using var texture = new GRBackendTexture(size.Width, size.Height, false,
                    new GRGlTextureInfo((uint)TextureTarget.Texture2D, _alias.Texture, (uint)InternalFormat.Rgba8));
                _image = SKImage.FromAdoptedTexture(skiaContext, texture, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888,
                    SKAlphaType.Premul) ?? throw new InvalidOperationException("Skia could not draw the shared ANGLE texture.");
                _alias.TransferGlOwnership();
                _skiaContext = skiaContext;
                _importReference.Dispose();
            }
            catch
            {
                DisposeNative();
                throw;
            }
        }
    }

    internal D3d11Fence? EndFrame(bool readByConsumer, bool submitWithTarget, GRContext? renderContext,
        BenchmarkFrameTimeline? timeline, ulong fenceValue)
    {
        try
        {
            if (!readByConsumer) return null;
            if (_keyedAlias is { } keyed)
            {
                timeline?.Mark(BenchmarkFramePhase.MutexReleaseStart, fenceValue);
                try { keyed.ReleaseTo(0); }
                finally { timeline?.Mark(BenchmarkFramePhase.MutexReleaseEnd, fenceValue); }
                return null;
            }

            // A replacement drawn by the same live Skia context already checked EGL.
            // D3D11 Signal still checks its native result, including after device loss.
            var sameTarget = submitWithTarget && renderContext is not null && ReferenceEquals(renderContext, _skiaContext);
            if (_context is not { } context || _readerFence is not { } fence || _device is not { } device ||
                (!sameTarget && context.IsLost))
                throw new InvalidOperationException("The Avalonia reader fence is unavailable.");
            timeline?.Mark(BenchmarkFramePhase.ReaderSignalStart, fenceValue);
            try
            {
                device.Signal(fence, fenceValue);
                // In a draw the ANGLE target flush submits this signal.
                // A scope change or detach may have no following draw.
                if (!submitWithTarget) device.Flush();
            }
            finally { timeline?.Mark(BenchmarkFramePhase.ReaderSignalEnd, fenceValue); }
            return fence;
        }
        finally
        {
            _frameActive = false;
            if (_disposeRequested) DisposeView();
        }
    }

    internal void RequestDisposal()
    {
        if (_disposeRequested) return;
        _disposeRequested = true;
        if (!_frameActive) DisposeView();
    }

    private void DisposeView()
    {
        IDisposable? current = null;
        try
        {
            if (_context is { IsLost: false } context) current = context.EnsureCurrent();
        }
        catch (Exception error) when (error is InvalidOperationException or OpenGlException or NotSupportedException)
        {
            AppLog.Write("Avalonia direct output context retired. " + error.Message);
        }
        using (current)
        {
            if (current is null)
            {
                if (_keyedAlias is { } keyed) keyed.Abandon();
                else _alias?.Abandon();
            }
            DisposeNative();
        }
    }

    private void DisposeNative()
    {
        _viewDisposed = true;
        _image?.Dispose();
        if (_keyedAlias is { } keyed) keyed.Dispose();
        else _alias?.Dispose();
        _readerFence?.Dispose();
        ReleaseReadCompletionNotification();
        _device?.Dispose();
        _gl?.Dispose();
        _image = null;
        _alias = null;
        _keyedAlias = null;
        _readerFence = null;
        _device = null;
        _gl = null;
        _context = null;
        _skiaContext = null;
        _importReference.Dispose();
    }
}
