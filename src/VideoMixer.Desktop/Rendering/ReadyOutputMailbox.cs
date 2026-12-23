using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private long _readyVjNativeMailboxPublications;
    private long _readyVjRenderFencePromotions, _readyVjMailboxDrawWakeups, _readyVjRenderLookAheads;
    private long _readyVjDxgiTextureReserves;
    // Benchmark and smoke fixtures can select the reserve for a controlled comparison.
    internal bool UseLegacyDxgiTexturePacing { get; init; } = true;
    internal bool ForceDxgiTextureReserveForTest { get; init; }
    internal long ReadyVjDxgiTextureReserves => Interlocked.Read(ref _readyVjDxgiTextureReserves);
    internal long ReadyVjNativeMailboxPublications => Interlocked.Read(ref _readyVjNativeMailboxPublications);
    internal long ReadyVjRenderFencePromotions => Interlocked.Read(ref _readyVjRenderFencePromotions);
    internal long ReadyVjMailboxDrawWakeups => Interlocked.Read(ref _readyVjMailboxDrawWakeups);
    internal long ReadyVjRenderLookAheads => Interlocked.Read(ref _readyVjRenderLookAheads);
    internal Func<bool>? ReadyVjHoldAnimationTakeForTest { get; init; }
    internal Func<bool>? ReadyVjHoldDrawForTest { get; init; }

    private sealed partial class ReadyAvaloniaOutput
    {
        private CompletedMailboxOffer? _nativeMailboxOffer;
        private CompletedMailboxOffer? _drawDeadline, _queuedDrawWake, _lookAheadDeadline, _queuedLookAhead;
        private D3d11ResourceReference? _mailboxFenceReference;
        private Action? _wakeMailboxClock, _sendDrawWake, _submitLookAhead;
        private static readonly TimeSpan MailboxDrawGrace = TimeSpan.FromMilliseconds(24);
        private static readonly TimeSpan MinimumDrawWakeSpacing = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan LookAheadDelay = TimeSpan.FromMilliseconds(28);
        private static readonly long ReserveSubmissionWindow = Stopwatch.Frequency * 12 / 1000;
        private static readonly long ReserveOrderWindow = Stopwatch.Frequency * 50 / 1000;
        private long _lastDrawWake;
        private ulong _lastLookAheadDisplay;
        private ulong _lastReserveDisplay;
        private enum MailboxPromotion { Control, Waiter, Render }

        // Only the UI builds offers. The waiter can validate GPU completion and transfer
        // the immutable frame to the mailbox without touching UI, playback or GL state.
        private sealed class CompletedMailboxOffer(DirectOutputFeed feed, long revision, DirectOutputFrame frame)
        {
            private int _claimed;
            internal DirectOutputFeed Feed { get; } = feed;
            internal long Revision { get; } = revision;
            internal DirectOutputFrame Frame { get; } = frame;
            internal long ReadyAt { get; set; }
            internal bool IsClaimed => Volatile.Read(ref _claimed) != 0;
            internal bool WaitingForPredecessor => Feed.IsWaitingFor(Frame.Reserve);
            internal bool TryClaim() => Interlocked.Exchange(ref _claimed, 1) == 0;
            internal void Cancel()
            {
                if (TryClaim()) Frame.CancelUnpublished();
            }
        }

        private DirectOutputFrame CreateDirectFrame(Slot slot, ulong fenceValue)
        {
            slot.DirectTexture ??= new(slot.Image, slot.Size, _device!.AdapterLuid, UsesReaderFence);
            var retirementWake = ArmsFenceOnSubmission ? _directSlotRetired ??= OnDirectSlotRetired : null;
            var taken = UsesMailbox ? _mailboxTaken ??= OnMailboxFrameTaken : null;
            var requestSuccessor = UsesMailbox ? _requestMailboxSuccessor ??= RequestMailboxSuccessor : null;
            var frame = new DirectOutputFrame(slot.DirectTexture, owner.BenchmarkBatches?.TrackDirectFrame(), retirementWake,
                FrameTimeline, taken, requestSuccessor, owner.UseAnimationOnlyOutput, fenceValue, slot.Reserve);
            slot.DirectFrame = frame;
            slot.Present = frame.Retired;
            return frame;
        }

        private void OfferForNativeMailbox(Slot slot)
        {
            if (owner.UseLegacyOutputScheduling || owner.UseAnimationOnlyOutput || !UsesReaderFence || !ArmsFenceOnSubmission ||
                owner.ReadyVjFenceForTest is not null || owner.ReadyVjReaderFenceForTest is not null ||
                _surface?.Feed is not { UsesMailbox: true, ClockActive: true } feed ||
                (feed.HasStagedFrame && slot.Reserve.Predecessor == 0) ||
                _nativeMailboxOffer is not null || slot.Scope.Blackout || slot.Scope != _directScope || slot.Size != _directPixelSize ||
                !ReferenceEquals(_visibleProject, slot.Scope.Project) || _mirror is not null || !CanOfferOwnImage(slot)) return;

            _mailboxFenceReference ??= _fence!.Retain();
            var offer = new CompletedMailboxOffer(feed, feed.MailboxRevision, CreateDirectFrame(slot, slot.Pending));
            slot.MailboxOffer = offer;
            Volatile.Write(ref _nativeMailboxOffer, offer);
        }

        // A ready mailbox image can cover the upcoming tick while the existing
        // spare slot gets a head start on its successor. Each drawn image grants
        // one such submission, and the ring still admits one writer at a time.
        private DxgiTextureReserve PlanTextureReserve(out ulong displayed)
        {
            displayed = 0;
            if (!CanReserveTexture() || DxgiRenderPass.IsRendering || _mirror is not null ||
                _surface?.Feed is not { HasSingleObserver: true } feed || !HasIndependentSnapshotStream()) return default;

            var predecessor = feed.StagedFence;
            displayed = feed.DisplayedFence;
            var lastDraw = feed.DisplayedAt;
            if (predecessor == 0 || displayed == 0 || displayed == _lastReserveDisplay || lastDraw == 0) return default;
            var now = Stopwatch.GetTimestamp();
            return now - lastDraw < ReserveSubmissionWindow && (owner.ForceDxgiTextureReserveForTest || feed.HasTextureReservePressure(now))
                ? new(predecessor, feed.MailboxRevision, now + ReserveOrderWindow) : default;
        }

        private bool CanReserveTexture() => owner.ReadyVjWindowCompositor == "dxgi" && DxgiRenderPass.IsInstalled &&
            !owner.UseLegacyDxgiTexturePacing && !owner.UseLegacyDxgiPacing && !owner.UseLegacyOutputScheduling &&
            !owner.UseLegacyAvaloniaRender && !owner.UseLegacyFenceHandoff && !owner.UseAnimationOnlyOutput &&
            !owner.UseLegacyGlSubmission && !HasLocalFrameRequest && UsesMailbox && UsesReaderFence && ArmsFenceOnSubmission &&
            owner.ReadyVjFenceForTest is null && owner.ReadyVjReaderFenceForTest is null &&
            owner.ReadyVjHoldMailboxForTest is null && owner.ReadyVjHoldAnimationTakeForTest is null &&
            owner.ReadyVjHoldDrawForTest is null && owner.ReadyVjSkipAnimationTakeForTest is null &&
            owner.ReadyVjDeliverFenceWakeForTest is null && owner.ReadyVjDeliverOutputWakeForTest is null;

        private bool HasIndependentSnapshotStream()
        {
            if (_snapshotGroup is not { Count: >= 2 } group) return true;
            if (_ownedScope != CurrentScope) return false;
            foreach (var other in group)
            {
                if (ReferenceEquals(other, this) || other._disposed || !ReferenceEquals(other.Compositor, compositor) ||
                    other.UsesReaderFence != UsesReaderFence || other.UsesMailbox != UsesMailbox) continue;
                if (ReferenceEquals(other._mirror, this) || other._ownedScope != other.CurrentScope ||
                    _ownedKey is { } ownKey && other._ownedKey is { } otherKey && SameGeometryAndMaster(ownKey, otherKey))
                    return false;
            }
            return true;
        }

        private bool IsDeferredTextureReserve(Slot slot, PixelSize size, OutputFrameScope scope) =>
            slot.Reserve.Predecessor != 0 && !scope.Blackout && slot.Scope == scope && slot.Size == size && _mirror is null &&
            _surface?.Feed is { HasSingleObserver: true } feed && feed.IsWaitingFor(slot.Reserve);

        private bool CanOfferOwnImage(Slot slot)
        {
            if (_snapshotGroup is not { Count: >= 2 } group) return true;
            if (slot.OutputImage is not { } key) return _ownedKey is null;
            if (_ownedKey is not { } last || !SameGeometryAndMaster(last, key)) return false;
            // Once all followers use this output, its next GL pass can omit the
            // shared canvas copy. Canvas zero still describes the same mirror image.
            if (key.Canvas == 0) return true;
            foreach (var other in group)
            {
                if (ReferenceEquals(other, this) || ReferenceEquals(other._mirror, this) || other._disposed ||
                    !ReferenceEquals(other.Compositor, compositor) || other.UsesReaderFence != UsesReaderFence ||
                    other.UsesMailbox != UsesMailbox) continue;
                if (other._ownedKey is not { } owned || SameGeometryAndMaster(owned, key)) return false;
            }
            return true;
        }

        private bool PromoteNativeMailbox(ulong fence)
        {
            return Volatile.Read(ref _nativeMailboxOffer) is { IsClaimed: false } offer &&
                offer.Frame.FenceValue == fence && IsMailboxFenceComplete(fence) &&
                PromoteMailboxOffer(offer, MailboxPromotion.Waiter);
        }

        private void ObserveMailboxFenceOnRender(DirectOutputFeed feed, bool lastChance)
        {
            if (Volatile.Read(ref _nativeMailboxOffer) is not { IsClaimed: false } offer ||
                !ReferenceEquals(offer.Feed, feed) || offer.Revision != feed.MailboxRevision) return;
            var fence = offer.Frame.FenceValue;
            FrameTimeline?.Mark(BenchmarkFramePhase.FenceObservedOnRender, fence);
            if (IsMailboxFenceComplete(fence))
            {
                if (PromoteMailboxOffer(offer, MailboxPromotion.Render)) QueueFencePublication(fence);
            }
            else if (lastChance) feed.NoteUnreadyTextureAtDraw();
        }

        private bool IsMailboxFenceComplete(ulong fence)
        {
            if (Volatile.Read(ref _mailboxFenceReference) is not { } reference) return false;

            // A device removal can wake the event as well. Keep the COM reference alive
            // through this CPU-only query, including when the UI is closing the producer.
            var retained = false;
            try
            {
                reference.DangerousAddRef(ref retained);
                var completed = D3d11Fence.ReadCompletedValue(reference.DangerousGetHandle());
                return completed != ulong.MaxValue && completed >= fence;
            }
            catch (ObjectDisposedException) { return false; }
            finally { if (retained) reference.DangerousRelease(); }
        }

        private bool PromoteMailboxOffer(CompletedMailboxOffer offer, MailboxPromotion origin)
        {
            if (offer.WaitingForPredecessor || !offer.TryClaim()) return false;
            var fence = offer.Frame.FenceValue;
            FrameTimeline?.Mark(BenchmarkFramePhase.MailboxStage, fence);
            if (origin == MailboxPromotion.Waiter) FrameTimeline?.Mark(BenchmarkFramePhase.NativeMailboxStage, fence);
            if (origin == MailboxPromotion.Render) FrameTimeline?.Mark(BenchmarkFramePhase.FencePollGpuReady, fence);
            if (!offer.Feed.TryStageCompleted(offer.Frame, offer.Revision, out var wake))
            {
                offer.Frame.CancelUnpublished();
                return false;
            }
            if (origin == MailboxPromotion.Waiter) Interlocked.Increment(ref owner._readyVjNativeMailboxPublications);
            if (origin == MailboxPromotion.Render) Interlocked.Increment(ref owner._readyVjRenderFencePromotions);
            if (!owner.UseLegacyFenceHandoff && offer.Feed.IsStaged(offer.Frame))
            {
                offer.ReadyAt = Stopwatch.GetTimestamp();
                ArmMailboxDrawWake(offer, origin != MailboxPromotion.Waiter || owner.ReadyVjDeliverFenceWakeForTest is not null);
            }
            if (wake)
            {
                if (origin != MailboxPromotion.Control)
                    Dispatcher.UIThread.Post(_wakeMailboxClock ??= WakeMailboxClock, DispatcherPriority.Normal);
                else WakeMailboxClock();
            }
            return true;
        }

        private void ArmMailboxDrawWake(CompletedMailboxOffer offer, bool notifyWaiter)
        {
            CompletedMailboxOffer? previous;
            do
            {
                previous = Volatile.Read(ref _drawDeadline);
                if (previous is not null && previous.Frame.FenceValue >= offer.Frame.FenceValue) return;
            } while (Interlocked.CompareExchange(ref _drawDeadline, offer, previous) != previous);
            if (!owner.UseLegacyAvaloniaRender && offer.Feed.HasSingleObserver && offer.Feed.DisplayedFence != 0)
            {
                do
                {
                    previous = Volatile.Read(ref _lookAheadDeadline);
                    if (previous is not null && previous.Frame.FenceValue >= offer.Frame.FenceValue) break;
                } while (Interlocked.CompareExchange(ref _lookAheadDeadline, offer, previous) != previous);
            }
            if (notifyWaiter) _fenceWaiter?.NotifyDrawDeadline();
        }

        private int CheckMailboxDeadlines()
        {
            var draw = CheckMailboxDrawDeadline();
            var lookAhead = CheckLookAheadDeadline();
            return draw == Timeout.Infinite ? lookAhead : lookAhead == Timeout.Infinite ? draw : Math.Min(draw, lookAhead);
        }

        private int CheckLookAheadDeadline()
        {
            while (Volatile.Read(ref _lookAheadDeadline) is { } offer)
            {
                if (!offer.Frame.AwaitingFirstDraw || offer.Revision != offer.Feed.MailboxRevision || !offer.Feed.HasSingleObserver)
                {
                    Interlocked.CompareExchange(ref _lookAheadDeadline, null, offer);
                    continue;
                }

                var taken = offer.Frame.TakenAt;
                var elapsed = Stopwatch.GetElapsedTime(taken == 0 ? offer.ReadyAt : taken);
                if (taken == 0 && elapsed < TimeSpan.FromMilliseconds(120))
                    return Math.Min(16, 120 - (int)elapsed.TotalMilliseconds);
                if (taken != 0 && elapsed < LookAheadDelay)
                    return Math.Max(1, (int)Math.Ceiling((LookAheadDelay - elapsed).TotalMilliseconds));
                if (Interlocked.CompareExchange(ref _lookAheadDeadline, null, offer) != offer) continue;
                if (taken != 0 && Interlocked.Exchange(ref _queuedLookAhead, offer) is null)
                    Dispatcher.UIThread.Post(_submitLookAhead ??= SubmitLookAhead, DispatcherPriority.Render);
            }
            return Timeout.Infinite;
        }

        private void SubmitLookAhead()
        {
            var offer = Interlocked.Exchange(ref _queuedLookAhead, null);
            if (_disposed || offer is null || _mirror is not null || !ReferenceEquals(_surface?.Feed, offer.Feed) ||
                _directScope is not { Blackout: false } scope || scope != owner.ReadOutputFrameScope() || HasLocalFrameRequest ||
                !offer.Feed.HasSingleObserver || offer.Revision != offer.Feed.MailboxRevision || offer.Feed.HasStagedFrame ||
                !offer.Frame.AwaitingFirstDraw) return;

            // A completed draw grants one opportunity to prepare its replacement's successor.
            // Repeated animation callbacks alone cannot grow the producer queue during a target stall.
            var displayed = offer.Feed.DisplayedFence;
            if (displayed == 0 || displayed == _lastLookAheadDisplay) return;
            try
            {
                if (!CanAttemptRent() || !offer.Frame.RequestSuccessor(offer.Frame.TakeTick)) return;
                _lastLookAheadDisplay = displayed;
                Interlocked.Increment(ref owner._readyVjRenderLookAheads);
                FrameTimeline?.Mark(BenchmarkFramePhase.RenderStallLookAhead, offer.Frame.FenceValue);
            }
            catch (Exception error) when (IsOutputFailure(error)) { OnProductionFailure(error); }
        }

        private int CheckMailboxDrawDeadline()
        {
            while (Volatile.Read(ref _drawDeadline) is { } offer)
            {
                if (!offer.Feed.IsStaged(offer.Frame))
                {
                    Interlocked.CompareExchange(ref _drawDeadline, null, offer);
                    continue;
                }
                var remaining = MailboxDrawGrace - Stopwatch.GetElapsedTime(offer.ReadyAt);
                var previousWake = Volatile.Read(ref _lastDrawWake);
                if (previousWake != 0)
                {
                    var spacing = MinimumDrawWakeSpacing - Stopwatch.GetElapsedTime(previousWake);
                    if (spacing > remaining) remaining = spacing;
                }
                if (remaining > TimeSpan.Zero) return Math.Max(1, (int)Math.Ceiling(remaining.TotalMilliseconds));
                if (Interlocked.CompareExchange(ref _drawDeadline, null, offer) != offer) continue;

                if (Interlocked.Exchange(ref _queuedDrawWake, offer) is null)
                    Dispatcher.UIThread.Post(_sendDrawWake ??= SendMailboxDrawWake, DispatcherPriority.Render);
            }
            return Timeout.Infinite;
        }

        private void SendMailboxDrawWake()
        {
            var offer = Interlocked.Exchange(ref _queuedDrawWake, null);
            if (_disposed || _directVisual is null || offer is null || !offer.Feed.IsStaged(offer.Frame)) return;
            Volatile.Write(ref _lastDrawWake, Stopwatch.GetTimestamp());
            FrameTimeline?.Mark(BenchmarkFramePhase.MailboxDrawWake, offer.Frame.FenceValue);
            Interlocked.Increment(ref owner._readyVjMailboxDrawWakeups);
            _directVisual.SendHandlerMessage(new DirectOutputVisual.DrawMailboxFrame(offer.Feed, offer.Frame));
        }

        private void WakeMailboxClock()
        {
            if (_disposed || _directVisual is null || _surface?.Feed is not { } feed) return;
            _directVisual.SendHandlerMessage(new DirectOutputVisual.WakeAnimation(feed));
            owner.ReadyVjAnimationWakes++;
        }

        private void ReleaseMailboxOffer(Slot slot)
        {
            if (slot.MailboxOffer is not { } offer) return;
            Interlocked.CompareExchange(ref _nativeMailboxOffer, null, offer);
            offer.Cancel();
            slot.MailboxOffer = null;
        }

        private void CancelNativeMailboxOffer()
        {
            Interlocked.Exchange(ref _nativeMailboxOffer, null)?.Cancel();
            Interlocked.Exchange(ref _drawDeadline, null);
            Interlocked.Exchange(ref _queuedDrawWake, null);
            Interlocked.Exchange(ref _lookAheadDeadline, null);
            Interlocked.Exchange(ref _queuedLookAhead, null);
        }

        private void InvalidateMailboxOnGeometryChange()
        {
            if (owner.UseLegacyOutputScheduling || !UsesMailbox || _directScope is null) return;
            if (TopLevel.GetTopLevel(owner) is { } root && GetPixelSize(root) == _directPixelSize) return;
            ClearDirectFrame();
            InvalidateFollowers(null);
        }
    }
}
