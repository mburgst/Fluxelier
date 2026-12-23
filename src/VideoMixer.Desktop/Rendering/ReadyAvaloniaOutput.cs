using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Silk.NET.OpenGL;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    /// <summary>Avalonia consumes only completed GPU images. A busy producer keeps the last image on screen.</summary>
    private sealed partial class ReadyAvaloniaOutput(MixerSurface owner, Compositor compositor) : IDisposable
    {
        private const int SnapshotSlotLimit = 3, DirectSlotLimit = 4;
        private const string HandleType = KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle;
        private readonly List<Slot> _slots = new(DirectSlotLimit);
        private IGlContext? _context;
        private ICompositionGpuInterop? _interop;
        private DrawingSurfaceLease? _surface;
        private CompositionVisual? _visual;
        private CompositionCustomVisual? _directVisual;
        private DirectOutputVisual? _directHandler;
        private D3d11Interop? _device;
        private D3d11Fence? _fence;
        private bool _initialized, _disposed, _queued, _usesMediaFence;
        private bool _preparedReserve;
        private ulong _issued;
        private MixerProject? _visibleProject;
        private OutputFrameScope? _directScope;
        private PixelSize _directPixelSize;

        private sealed class Slot(D3d11Texture image, D3d11CompositionTexture? keyed, uint framebuffer, PixelSize size)
        {
            public readonly D3d11Texture Image = image;
            public readonly D3d11CompositionTexture? Keyed = keyed;
            public readonly uint Framebuffer = framebuffer;
            public readonly PixelSize Size = size;
            public ICompositionImportedGpuImage? Imported;
            public DirectOutputTexture? DirectTexture;
            public DirectOutputFrame? DirectFrame;
            public CompletedMailboxOffer? MailboxOffer;
            public Task? Present;
            public OutputFrameScope Scope;
            public OutputImageKey? OutputImage;
            public bool ReadbackOnly;
            public DxgiTextureReserve Reserve;
            public ulong Pending;
        }

        public bool Active => _fence is not null;
        internal bool IsDirect => _directVisual is not null;
        internal bool UsesReaderFence { get; private set; }
        internal string DirectTextureTransport => IsDirect ? UsesReaderFence ? "fence" : "keyed" : "none";
        internal bool UsesMailbox => _surface?.Feed?.UsesMailbox == true;
        internal bool HasStagedFrame => _surface?.Feed?.HasStagedFrame == true;
        internal long DirectDraws => _directHandler?.Draws ?? 0;
        internal bool HasDrawPressure(long now) => _directHandler?.HasDrawPressure(now) == true;
        private int SlotLimit => IsDirect ? DirectSlotLimit : SnapshotSlotLimit;

        internal async void Start()
        {
            try
            {
                var interop = await compositor.TryGetCompositionGpuInterop();
                if (_disposed) return;
                if (interop is null || !interop.GetSynchronizationCapabilities(HandleType)
                        .HasFlag(CompositionGpuImportedImageSynchronizationCapabilities.KeyedMutex))
                    throw new NotSupportedException("The compositor does not support D3D11 keyed images.");
                _interop = interop;

                _context = CreatePlatformContext();
                using (_context.MakeCurrent())
                {
                    if (_context.Version.Type != GlProfileType.OpenGLES)
                        throw new NotSupportedException("Only Windows ANGLE supports this output handoff.");
                    owner._renderVersion = _context.Version;
                    owner.OnOpenGlInit(_context.GlInterface);
                    _initialized = true;
                    if (owner._gl is null) throw new InvalidOperationException("The output OpenGL context could not initialize.");
                    _device = new(_context.GlInterface.GetProcAddress, owner._gl);
                    if (interop.DeviceLuid is not { Length: sizeof(long) } luid || BitConverter.ToInt64(luid) != _device.AdapterLuid)
                        throw new NotSupportedException("The output context and compositor use different graphics adapters.");
                    if (!owner.UseLegacyGlSubmission)
                        _fence = owner.MediaSharing?.ClaimOutputFence(owner);
                    _usesMediaFence = _fence is not null;
                    _fence ??= _device.CreateFence();
                    owner.WarmBatchedVideoProgram();
                }

                owner.ReadyVjWindowCompositor = ReadWindowCompositor();
                if (CanDrawSharedTexture())
                {
                    UsesReaderFence = !owner.UseKeyedTextureOutput && owner.ReadyVjFenceTransportFallback is null;
                    _directHandler = new(error => Dispatcher.UIThread.Post(() => owner.UseAlternateDirectOutput(this, error), DispatcherPriority.Render),
                        FrameTimeline, owner.UseLegacyAvaloniaRender, owner.ReadyVjHoldDrawForTest, GetDxgiPacer(), OnDxgiPacing);
                    _directVisual = compositor.CreateCustomVisual(_directHandler);
                    _visual = _directVisual;
                    var feed = new DirectOutputFeed(useMailbox: !owner.UseCommitOutput && !owner.UseRegisteredFenceWait,
                        allowLateTake: !owner.UseAnimationOnlyOutput, owner.ReadyVjHoldMailboxForTest,
                        owner.ReadyVjSkipAnimationTakeForTest, OnMailboxEmptyTick, FrameTimeline,
                        manageAnimationClock: !owner.UseNativeAnimationClock, OnAnimationParked,
                        accelerateMailbox: !owner.UseLegacyOutputScheduling,
                        observeFence: !owner.UseLegacyFenceHandoff && !owner.UseAnimationOnlyOutput && UsesReaderFence
                            ? ObserveMailboxFenceOnRender : null,
                        holdAnimationTakeForTest: owner.ReadyVjHoldAnimationTakeForTest,
                        recordDisplayTime: owner.ReadyVjWindowCompositor == "dxgi" && !owner.UseLegacyDxgiTexturePacing);
                    _surface = new(_directVisual, feed);
                }
                else
                {
                    _surface = new(compositor.CreateDrawingSurface());
                    _visual = compositor.CreateSurfaceVisual();
                }
                SelectSurface(_surface);
                _visual.Opacity = 0;
                ElementComposition.SetElementChildVisual(owner, _visual);
                JoinSnapshotGroup();
                owner.OutputEngine.Changed += OnOutputStateChanged;
                StartBatchScheduling();
                owner.RequestLiveFrame();
            }
            catch (Exception error) when (IsOutputFailure(error))
            {
                owner.UseStandardOutput(this, error);
            }
        }

        private bool CanDrawSharedTexture()
        {
            if (!owner.PreferDirectOutput || owner.ReadyVjDirectFallback is not null ||
                !owner.PaceReadyOutputProduction || !owner.LimitQueuedVjProduction || owner.PollReadyOutputFences)
                return false;
            // The ANGLE swapchain path also flushes the target before Present. It can
            // consume the same fenced texture when its adapter and interop checks pass.
            if (owner.ReadyVjWindowCompositor is "dcomp" or "winui" ||
                owner.ReadyVjWindowCompositor == "dxgi" && !owner.UseLegacyAvaloniaRender) return true;
            owner.ReadyVjDirectFallback = "The active Windows compositor uses the snapshot output path.";
            return false;
        }

        private string? ReadWindowCompositor()
        {
            // Avalonia 12 exposes the selected surface on Win32WindowImpl, outside its public interface.
            var window = TopLevel.GetTopLevel(owner)?.PlatformImpl;
            var surfaces = window?.GetType().GetProperty("Surfaces")?.GetValue(window) as object[];
            if (surfaces is null) return null;
            foreach (var surface in surfaces)
            {
                var name = surface.GetType().FullName switch
                {
                    "Avalonia.Win32.DComposition.DirectCompositedWindowSurface" => "dcomp",
                    "Avalonia.Win32.WinRT.Composition.WinUiCompositedWindowSurface" => "winui",
                    "Avalonia.Win32.DirectX.DxgiSwapchainWindow" => "dxgi",
                    _ => null
                };
                if (name is not null) return name;
            }
            return null;
        }

        private void OnOutputStateChanged(ChangeKind change)
        {
            if (_disposed) return;
            var scope = owner.ReadOutputFrameScope();
            HideInvalidOutput(scope);
            if (_batchScheduler is not null && _observedScope != scope) Request();
        }

        internal void OnOwnerScopeChanged()
        {
            if (!owner.UseLegacyOutputScheduling && UsesMailbox && _visual is not null)
                HideInvalidOutput(owner.ReadOutputFrameScope());
            Request();
        }

        private void HideInvalidOutput(OutputFrameScope scope)
        {
            if (_mirror is not null && _mirroredScope != scope) InvalidateMirror();
            if (IsDirect && _directScope is { } previous && previous != scope)
            {
                ClearDirectFrame();
                InvalidateFollowers(null);
                _visibleProject = null;
            }
            if (scope.Blackout || !ReferenceEquals(_visibleProject, scope.Project))
            {
                _visibleProject = null;
                _visual!.Opacity = 0;
            }
        }

        private static IGlContext CreatePlatformContext()
        {
            // Avalonia 12.1.5 does not expose the context factory through a public property.
            // Keep the lookup local and let unsupported platforms use OpenGlControlBase.
            var locator = typeof(AvaloniaLocator).GetProperty("Current")?.GetValue(null);
            var factory = locator?.GetType().GetMethod("GetService", [typeof(Type)])?
                .Invoke(locator, [typeof(IPlatformGraphicsOpenGlContextFactory)]) as IPlatformGraphicsOpenGlContextFactory;
            return factory?.CreateContext(null)
                ?? throw new NotSupportedException("The Avalonia OpenGL context factory is unavailable.");
        }

        public void Request(bool prepareInCurrentOperation = false)
        {
            if (_disposed || !Active || _queued) return;
            _queued = true;
            if (_batchScheduler is { } scheduler) scheduler.Schedule(this, prepareInCurrentOperation);
            else compositor.RequestCompositionUpdate(_update ??= Update);
        }

        private Action? _update;

        private PixelSize GetPixelSize(TopLevel root) => new(
            Math.Max(16, (int)(owner.Bounds.Width * root.RenderScaling)),
            Math.Max(16, (int)(owner.Bounds.Height * root.RenderScaling)));

        private bool HasLocalFrameRequest => owner.HasPendingOutputFrame;

        // Custom-visual messages join the next commit. Queue a finished image before
        // the commit callback that produces the next frame, so both can travel together.
        private bool PrepareDirectOutput()
        {
            _preparedReserve = false;
            if (_disposed || _context is null || TopLevel.GetTopLevel(owner) is not { } root) return false;
            FrameTimeline?.Mark(BenchmarkFramePhase.Prepare, _notifiedFence);
            if (_waitingForSurface is { IsCompleted: true }) _waitingForSurface = null;
            try
            {
                var (size, scope) = ObserveOutput(root);
                PublishCompleted(size, scope);
                if (ArmsFenceOnSubmission) WaitForPendingGpuFrame();
                var reserve = false;
                if (!HasLocalFrameRequest)
                {
                    if (UsesMailbox && scope.Blackout) return false;
                    if (UsesMailbox && HasStagedFrame)
                    {
                        reserve = PlanTextureReserve(out _).Predecessor != 0;
                        if (!reserve) return false;
                    }
                    if (CanShowMirror(size, scope))
                    {
                        owner.ReadyVjSkippedProduction++;
                        return false;
                    }
                    if (HasPendingProduction(size, scope))
                    {
                        if (!ArmsFenceOnSubmission) owner.ReadyVjGpuWaits++;
                        WaitForPendingGpuFrame();
                        return false;
                    }
                }
                if (CanAttemptRent())
                {
                    _preparedReserve = reserve;
                    return true;
                }
                if (reserve) return false;
                owner.ReadyVjDirectSlotWaits++;
                FrameTimeline?.Mark(BenchmarkFramePhase.SlotWait, _notifiedFence);
                RetryAfterSurfaceUpdate();
            }
            catch (Exception error) when (IsOutputFailure(error)) { OnProductionFailure(error); }
            return false;
        }

        // The dispatcher may reconcile a finished frame before running any GL production.
        private bool ReconcileDirectOutput()
        {
            if (_disposed || _context is null || TopLevel.GetTopLevel(owner) is not { } root) return false;
            try
            {
                var (size, scope) = ObserveOutput(root);
                PublishCompleted(size, scope);
                WaitForPendingGpuFrame();
                return HasLocalFrameRequest || !scope.Blackout && !CanShowMirror(size, scope) && !HasPendingProduction(size, scope) &&
                    (!HasStagedFrame || PlanTextureReserve(out _).Predecessor != 0);
            }
            catch (Exception error) when (IsOutputFailure(error)) { OnProductionFailure(error); }
            return false;
        }

        private bool CanAttemptRent()
        {
            if (_slots.Count < SlotLimit) return true;
            foreach (var slot in _slots)
                if (CanReuse(slot)) return true;
            return false;
        }

        private bool CanReuse(Slot slot) => slot.Pending == 0 && slot.Present is not { IsCompleted: false } &&
            (slot.DirectFrame is not { } last || last.IsGpuReadComplete(owner.ReadyVjReaderFenceForTest));

        private void OnProductionFailure(Exception error)
        {
            if (UsesReaderFence && _context is { IsLost: false }) owner.UseAlternateDirectOutput(this, error);
            else owner.UseStandardOutput(this, error);
        }

        private (PixelSize Size, OutputFrameScope Scope) ObserveOutput(TopLevel root)
        {
            var size = GetPixelSize(root);
            if ((long)size.Width * size.Height > OutputConfiguration.MaxPixels)
                throw new NotSupportedException("The output window exceeds the bounded D3D11 handoff size.");
            var scope = owner.ReadOutputFrameScope();
            if (_context!.IsLost) throw new InvalidOperationException("The output OpenGL context was lost.");
            var visualSize = new Vector(owner.Bounds.Width, owner.Bounds.Height);
            if (_visual!.Size != visualSize) _visual.Size = visualSize;
            if (UsesMailbox && _directScope is not null && _directPixelSize != size)
            {
                ClearDirectFrame();
                InvalidateFollowers(null);
            }
            _observedScope = scope;
            HideInvalidOutput(scope);
            return (size, scope);
        }

        private void Update() => Produce(null);

        private void Produce(object? productionCycle)
        {
            _queued = false;
            var preparedReserve = _preparedReserve;
            _preparedReserve = false;
            if (_disposed || _context is null || TopLevel.GetTopLevel(owner) is not { } root) return;
            var timeline = FrameTimeline;
            var frame = _issued + 1;
            timeline?.Mark(productionCycle is null ? BenchmarkFramePhase.Commit : BenchmarkFramePhase.Produce, frame);
            if (_waitingForSurface is { IsCompleted: true }) _waitingForSurface = null;
            var measure = _batchScheduler is not null && owner.BenchmarkSamples is { RecordCompositorUpdates: true };
            if (measure) owner.BenchmarkSamples!.BeginCompositorUpdate();
            try
            {
                var (size, scope) = ObserveOutput(root);
                var localRequest = HasLocalFrameRequest;
                ulong displayed = 0;
                var reserve = preparedReserve && !localRequest && !scope.Blackout ? PlanTextureReserve(out displayed) : default;
                if (preparedReserve && !localRequest && reserve.Predecessor == 0) return;
                if (!IsDirect)
                {
                    PublishCompleted(size, scope);
                    if (ArmsFenceOnSubmission) WaitForPendingGpuFrame();
                }
                var canMirror = CanShowMirror(size, scope);
                if (canMirror && !localRequest)
                {
                    owner.ReadyVjSkippedProduction++;
                    if (_batchScheduler is null) owner.RequestLiveFrame();
                    return;
                }
                if (!localRequest && owner.PaceReadyOutputProduction && owner.LimitQueuedVjProduction &&
                    HasPendingProduction(size, scope))
                {
                    if (!ArmsFenceOnSubmission) owner.ReadyVjGpuWaits++;
                    if (_batchScheduler is null) owner.RequestLiveFrame();
                    else WaitForPendingGpuFrame();
                    return;
                }
                Slot submitted;
                timeline?.Mark(BenchmarkFramePhase.GlContextStart, frame);
                using (_context.EnsureCurrent())
                {
                    timeline?.Mark(BenchmarkFramePhase.GlContextReady, frame);
                    timeline?.Mark(BenchmarkFramePhase.GlSlotRentStart, frame);
                    var slot = Rent(size);
                    timeline?.Mark(BenchmarkFramePhase.GlSlotRentEnd, frame);
                    if (slot is null)
                    {
                        if (reserve.Predecessor != 0) return;
                        owner.ReadyVjNoBuffer++;
                        FrameTimeline?.Mark(BenchmarkFramePhase.SlotWait, _notifiedFence);
                        if (_batchScheduler is null) owner.RequestLiveFrame();
                        else RetryAfterSurfaceUpdate();
                        return;
                    }

                    timeline?.Mark(BenchmarkFramePhase.GlRenderStart, frame);
                    owner.OnOpenGlRender(_context.GlInterface, (int)slot.Framebuffer, productionCycle, benchmarkFence: frame);
                    timeline?.Mark(BenchmarkFramePhase.GlRenderEnd, frame);
                    slot.Scope = scope;
                    slot.OutputImage = owner.ReadOutputImageKey(size);
                    slot.ReadbackOnly = localRequest && (canMirror || UsesMailbox && (HasStagedFrame || scope.Blackout));
                    slot.Reserve = reserve;
                    slot.Pending = ++_issued;
                    // This point covers all media reads, shared canvas work and the final output.
                    timeline?.Mark(BenchmarkFramePhase.GlFenceSignalStart, frame);
                    _device!.Signal(_fence!, slot.Pending);
                    timeline?.Mark(BenchmarkFramePhase.GlFenceSignalEnd, frame);
                    if (reserve.Predecessor != 0)
                    {
                        _lastReserveDisplay = displayed;
                        Interlocked.Increment(ref owner._readyVjDxgiTextureReserves);
                        timeline?.Mark(BenchmarkFramePhase.DxgiReserveSubmit, frame);
                    }
                    // The native waiter can take the frame as soon as the driver completes this
                    // submission, even when returning from Flush or leaving EGL is delayed.
                    if (!owner.UseLegacyGlSubmission && !localRequest) OfferForNativeMailbox(slot);
                    if (!owner.UseLegacyGlSubmission && ArmsFenceOnSubmission) WaitForPendingGpuFrame();
                    timeline?.Mark(BenchmarkFramePhase.GlFlushStart, frame);
                    _device.Flush();
                    timeline?.Mark(BenchmarkFramePhase.GlFlushEnd, frame);
                    if (_usesMediaFence) owner.MediaSharing!.RecordOutputSubmission(owner, slot.Pending);
                    submitted = slot;
                }
                timeline?.Mark(BenchmarkFramePhase.Submitted, submitted.Pending);
                if (owner.UseLegacyGlSubmission && !localRequest) OfferForNativeMailbox(submitted);
                if (owner.UseLegacyGlSubmission && ArmsFenceOnSubmission) WaitForPendingGpuFrame();
            }
            catch (Exception error) when (IsOutputFailure(error))
            {
                OnProductionFailure(error);
            }
            finally
            {
                if (measure) owner.EndMeasuredUpdate(requestBatch: productionCycle is null);
            }
        }

        private bool HasPendingProduction(PixelSize size, OutputFrameScope scope)
        {
            foreach (var slot in _slots)
                if (slot.Pending != 0 && !slot.ReadbackOnly && slot.Size == size && slot.Scope == scope) return true;
            return false;
        }

        private void PublishCompleted(PixelSize size, OutputFrameScope scope)
        {
            var completed = _fence!.ReadCompletedValue();
            if (completed == ulong.MaxValue) throw new InvalidOperationException("The output D3D11 device was removed.");
            ClearCompletedFenceNotification(completed);
            if (owner.ReadyVjFenceForTest is { } filter) completed = filter(completed);
            Slot? latest = null;
            Slot? deferredReserve = null;
            foreach (var slot in _slots)
            {
                if (slot.Pending == 0 || slot.Pending > completed || slot.ReadbackOnly || slot.Size != size || slot.Scope != scope ||
                    UsesMailbox && scope.Blackout) continue;
                if (slot.MailboxOffer is { } offer && offer.Revision != offer.Feed.MailboxRevision) continue;
                if (slot.Reserve is { Predecessor: not 0 } ticket && ticket.Revision != _surface?.Feed?.MailboxRevision) continue;
                if (IsDeferredTextureReserve(slot, size, scope))
                {
                    deferredReserve = slot;
                    continue;
                }
                if (latest is null || latest.Pending < slot.Pending) latest = slot;
            }

            var publishedFence = latest?.Pending ?? 0;
            foreach (var slot in _slots)
            {
                if (slot.Pending == 0 || slot.Pending > completed || ReferenceEquals(slot, deferredReserve)) continue;
                slot.Pending = 0;
                if (!ReferenceEquals(slot, latest))
                {
                    ReleaseMailboxOffer(slot);
                    slot.Keyed?.ReleaseTo(0);
                    owner.ReadyVjSuperseded++;
                }
            }

            if (latest is null) return;
            if (latest.MailboxOffer is null && TryMirror(latest, scope))
            {
                latest.Keyed?.ReleaseTo(0);
                owner.ReadyVjImageReuses++;
                ShowCurrentProject(scope);
                return;
            }
            FrameTimeline?.Mark(IsDirect ? BenchmarkFramePhase.Publish : BenchmarkFramePhase.SnapshotPublish, publishedFence);
            PublishOwnSurface(latest, scope, publishedFence);
            ShowCurrentProject(scope);
        }

        private void PublishOwnSurface(Slot latest, OutputFrameScope scope, ulong fenceValue)
        {
            if (IsDirect)
            {
                if (latest.MailboxOffer is { } offer)
                {
                    PromoteMailboxOffer(offer, MailboxPromotion.Control);
                    ReleaseMailboxOffer(latest);
                    owner.ReadyVjMailboxPublications++;
                }
                else PublishDirectFrame(latest, fenceValue);
                _directScope = scope;
                _directPixelSize = latest.Size;
            }
            else PublishSnapshot(latest);
            RecordOwnPublication(latest.OutputImage, scope);
            owner.ReadyVjExports++;
            if (!UsesMailbox) ObservePublication(IsDirect ? null : latest.Present);
        }

        private void PublishDirectFrame(Slot latest, ulong fenceValue)
        {
            var frame = CreateDirectFrame(latest, fenceValue);
            if (latest.Keyed is { } keyed)
            {
                FrameTimeline?.Mark(BenchmarkFramePhase.ProducerReleaseStart, fenceValue);
                try { keyed.ReleaseTo(1); }
                finally { FrameTimeline?.Mark(BenchmarkFramePhase.ProducerReleaseEnd, fenceValue); }
            }
            try
            {
                if (UsesMailbox)
                {
                    FrameTimeline?.Mark(BenchmarkFramePhase.MailboxStage, fenceValue);
                    owner.ReadyVjMailboxPublications++;
                }
                if (_surface!.Publish(frame)) owner.ReadyVjAnimationWakes++;
            }
            catch
            {
                if (!UsesMailbox) frame.CancelUnpublished();
                throw;
            }
        }

        private void OnAnimationParked() => Interlocked.Increment(ref owner._readyVjAnimationParks);

        private void PublishSnapshot(Slot latest)
        {
            if (latest.Imported is null)
            {
                var size = latest.Size;
                latest.Imported = _interop!.ImportImage(new PlatformHandle(latest.Image.Handle, HandleType), new()
                {
                    Width = size.Width, Height = size.Height, Format = PlatformGraphicsExternalImageFormat.R8G8B8A8UNorm
                });
                latest.Image.RetainForImport(latest.Imported.ImportCompleted);
            }
            // Release key 1 only after the producer fence has completed. Avalonia's snapshot
            // job can take ownership without waiting for the producer's draw and uploads.
            latest.Keyed!.ReleaseTo(1);
            latest.Present = _surface!.Surface!.UpdateWithKeyedMutexAsync(latest.Imported, 1, 0);
        }

        private void ShowCurrentProject(OutputFrameScope scope)
        {
            if (!scope.Blackout && !ReferenceEquals(_visibleProject, scope.Project))
            {
                _visibleProject = scope.Project;
                _visual!.Opacity = 1;
            }
        }

        private void ClearDirectFrame()
        {
            if (_directScope is null) return;
            _directScope = null;
            _surface!.Publish(null);
            CancelNativeMailboxOffer();
        }

        private Slot? Rent(PixelSize size)
        {
            Slot? available = null;
            for (var index = _slots.Count - 1; index >= 0; index--)
            {
                var slot = _slots[index];
                if (!CanReuse(slot)) continue;
                slot.Present?.GetAwaiter().GetResult();
                if (slot.Size == size)
                {
                    if (available is null && (slot.Keyed is null || slot.Keyed.TryAcquire(slot.DirectFrame?.ReturnedKey ?? 0)))
                    {
                        slot.DirectFrame?.RecordGpuReadComplete();
                        slot.DirectFrame = null;
                        available = slot;
                    }
                }
                else
                {
                    slot.DirectFrame?.RecordGpuReadComplete();
                    Release(slot, contextLost: false);
                    _slots.RemoveAt(index);
                }
            }
            if (available is not null) return available;
            if (_slots.Count >= SlotLimit) return null;

            var width = (uint)size.Width;
            var height = (uint)size.Height;
            var keyed = UsesReaderFence ? null : _device!.CreateCompositionTexture(width, height);
            var image = keyed?.Texture ?? _device!.CreateTexture(width, height);
            var gl = owner._gl!;
            var framebuffer = gl.GenFramebuffer();
            try
            {
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
                gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                    TextureTarget.Texture2D, image.Texture, 0);
                if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete || keyed?.TryAcquire() == false)
                    throw new InvalidOperationException("The D3D11 composition framebuffer is unavailable.");
                var slot = new Slot(image, keyed, framebuffer, size);
                _slots.Add(slot);
                owner.ReadyVjPeakSlots = Math.Max(owner.ReadyVjPeakSlots, _slots.Count);
                return slot;
            }
            catch
            {
                gl.DeleteFramebuffer(framebuffer);
                if (keyed is null) image.Dispose();
                else keyed.Dispose();
                throw;
            }
        }

        private void Release(Slot slot, bool contextLost)
        {
            if (slot.Imported is not null) _ = slot.Imported.DisposeAsync();
            if (slot.DirectTexture is { } direct)
                _directVisual!.SendHandlerMessage(new DirectOutputVisual.DisposeTexture(direct));
            if (contextLost)
            {
                if (slot.Keyed is { } keyed) keyed.Abandon();
                else slot.Image.Abandon();
                return;
            }
            owner._gl!.DeleteFramebuffer(slot.Framebuffer);
            if (slot.Keyed is { } image) image.Dispose();
            else slot.Image.Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopBatchScheduling();
            if (_visual is not null)
            {
                owner.OutputEngine.Changed -= OnOutputStateChanged;
                ElementComposition.SetElementChildVisual(owner, null);
            }
            _surface?.Feed?.CloseMailbox();
            CancelNativeMailboxOffer();
            Interlocked.Exchange(ref _mailboxFenceReference, null)?.Dispose();
            LeaveSnapshotGroup();
            if (_context is null) return;
            IDisposable? current = null;
            try
            {
                if (!_context.IsLost) current = _context.EnsureCurrent();
            }
            catch (Exception error) when (IsOutputFailure(error)) { AppLog.Write(error.Message); }
            using (current)
            {
                foreach (var slot in _slots) Release(slot, contextLost: current is null);
                _slots.Clear();
                if (_initialized)
                {
                    if (current is null) owner.OnOpenGlLost();
                    else owner.OnOpenGlDeinit(_context.GlInterface);
                }
            }
            if (!_usesMediaFence) _fence?.Dispose();
            _device?.Dispose();
            _context.Dispose();
            ReleaseFenceWait();
        }

        private static bool IsOutputFailure(Exception error) =>
            error is InvalidOperationException or ArgumentException or NotSupportedException or COMException or OpenGlException
                or TargetInvocationException;
    }
}
