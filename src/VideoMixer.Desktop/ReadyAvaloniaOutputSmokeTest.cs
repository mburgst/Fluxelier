using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyReadyAvaloniaOutputs(Dictionary<string, object> checks)
    {
        var engine = new MixerEngine();
        var profile = new OutputProfile { Width = 320, Height = 180 };
        var config = new OutputConfiguration { Enabled = true, CanvasWidth = 320, CanvasHeight = 180, Profiles = [profile] };
        Check(engine.ApplyOutputs(engine.Project, engine.Project.Outputs, config), "Fixture output profile is enabled");
        var hold = false;
        var holdMailbox = false;
        var holdReaderFence = false;
        var heldFenceChecks = 0;
        TaskCompletionSource<Action>? nextFenceWake = null;
        var clock = Stopwatch.StartNew();
        var first = NewSurface(value =>
        {
            if (!hold) return value;
            if (value > 0) heldFenceChecks++;
            return 0;
        }, DeliverFenceWake, holdMailboxForTest: () => Volatile.Read(ref holdMailbox),
            filterReaderFence: value => Volatile.Read(ref holdReaderFence) ? 0 : value);
        var peer = NewSurface();
        var firstWindow = Open(first, 0);
        var peerWindow = Open(peer, 1);
        Window? replacement = null;
        try
        {
            await WaitFor(() => first.TotalFrames > 2 && peer.TotalFrames > 2, "Both local windows render");
            if (first.ReadyVjWindowCompositor is { } backend)
                checks["Avalonia ready handoff · Windows compositor"] = backend;
            if (!first.ReadyVjHandoffActive || !peer.ReadyVjHandoffActive)
            {
                checks["Avalonia ready handoff · platform fallback"] = first.ReadyVjFallback ?? first.DeviceDescription;
                return;
            }

            Check(first.ReadyVjUsesBatchScheduler && peer.ReadyVjUsesBatchScheduler,
                "Both mapped outputs use the shared batch and GPU notification scheduler");
            await WaitFor(() => first.ReadyVjExports > 1 && peer.ReadyVjExports > 1, "Each compositor visual receives its own image");
            var red = await CaptureCompositedPixel(first, .07);
            Check(red.R > 220 && red.G < 20 && red.B < 20, "Avalonia draws the expected mapped color");
            var blue = await CaptureCompositedPixel(peer, .73);
            if (blue.B <= 220 || blue.R >= 20 || blue.G >= 20)
            {
                var producer = await peer.ProbeAtAsync(.73, .5);
                checks["Avalonia ready handoff · second window samples"] = new { blue.R, blue.G, blue.B,
                    Producer = producer, RenderSize = peer.Bounds.Size.ToString(), SnapshotSize = peer.CompositionPixels.ToString() };
            }
            Check(blue.B > 220 && blue.R < 20 && blue.G < 20, "The second visual preserves the source orientation");

            if (first.ReadyVjDirectFallback is null && peer.ReadyVjDirectFallback is null)
            {
                Check(first.ReadyVjDirectOutput && peer.ReadyVjDirectOutput &&
                    first.ReadyVjDirectDraws > 0 && peer.ReadyVjDirectDraws > 0,
                    "Both Avalonia targets have drawn the existing output textures");
                checks["Avalonia ready handoff · direct texture transport"] = new
                {
                    First = first.ReadyVjDirectTextureTransport, Peer = peer.ReadyVjDirectTextureTransport
                };
                Check(first.ReadyVjDirectTextureTransport is "fence" or "keyed" &&
                    peer.ReadyVjDirectTextureTransport is "fence" or "keyed",
                    "Each direct visual reports the texture synchronization in use");
                Check(first.ReadyVjPeakSlots is > 0 and <= 4 && peer.ReadyVjPeakSlots is > 0 and <= 4,
                    "The visible direct image and producer stay within the output buffer budget");
                var previousExports = first.ReadyVjExports;
                first.TestPattern = OutputTestPattern.Grid;
                await WaitFor(() => first.ReadyVjExports >= previousExports + 3, "A direct texture is overwritten and presented again");
                var top = await CaptureCompositedPixel(first, .27, .21);
                var bottom = await CaptureCompositedPixel(first, .27, .77);
                var producerTop = await first.ProbeAtAsync(.27, .21);
                Check(Math.Abs(top.G - producerTop.Green) < 20 && Math.Abs(top.G - bottom.G) > 75,
                    "The new direct frame preserves the vertical orientation of the producer");
                previousExports = first.ReadyVjExports;
                first.TestPattern = OutputTestPattern.ColorBars;
                await WaitFor(() => first.ReadyVjExports >= previousExports + 3, "The output presents the restored calibration pattern");
                if (first.ReadyVjDirectTextureTransport == "fence") await VerifyHeldReaderFence();
                await VerifyVisibilityCycle();
                await VerifyIdleAnimation();
                await VerifyHeldMailbox();
            }
            else checks["Avalonia ready handoff · direct texture fallback"] = first.ReadyVjDirectFallback ?? peer.ReadyVjDirectFallback!;

            var beforeRecovery = first.ReadyVjFenceRecoveries;
            var beforeDelayedFence = first.ReadyVjExports;
            var peerBeforeDelay = peer.ReadyVjExports;
            var delayedWake = await CaptureNextFenceWake();
            await WaitFor(() => first.ReadyVjFenceRecoveries > beforeRecovery &&
                first.ReadyVjExports > beforeDelayedFence + 2 && peer.ReadyVjExports > peerBeforeDelay + 2,
                "A one-shot fence check resumes both outputs without the delayed callback or a frame request");

            var exportCount = first.ReadyVjExports;
            var beforeHold = heldFenceChecks;
            var peerTarget = peer.ReadyVjExports + 5;
            hold = true;
            await WaitFor(() => heldFenceChecks > beforeHold && peer.ReadyVjExports >= peerTarget,
                "An unfinished GPU frame leaves the peer publishing");
            var waitingFrame = first.TotalFrames;
            var waitsAtHold = first.ReadyVjGpuWaits;
            var peerWhileHeld = peer.ReadyVjExports + 5;
            await WaitFor(() => peer.ReadyVjExports >= peerWhileHeld, "The second output keeps publishing while a fence is held");
            Check(first.ReadyVjExports == exportCount && (await CaptureCompositedPixel(first, .07)).R > 220,
                "Incomplete GPU frames keep the last displayed image");
            Check(first.TotalFrames == waitingFrame, "A waiting output does not submit another regular GPU frame");
            Check(first.ReadyVjGpuWaits <= waitsAtHold + 1, "A waiting output does not enqueue empty polling batches");
            var wakesWhileHeld = first.ReadyVjGpuWakeups;
            var peerAfterLateWake = peer.ReadyVjExports + 3;
            delayedWake();
            await WaitFor(() => peer.ReadyVjExports >= peerAfterLateWake, "The peer advances after the recovered callback is delivered late");
            Check(first.ReadyVjGpuWakeups == wakesWhileHeld && first.TotalFrames == waitingFrame,
                "A late callback for a recovered fence is ignored");
            var localProbe = await first.ProbeAtAsync(.07, .5);
            Check(localProbe.Red > 220 && first.TotalFrames == waitingFrame + 1,
                "An on-demand frame runs with a pending regular GPU frame");

            engine.Execute(new(ControlAction.Blackout));
            var dark = await CaptureCompositedPixel(first, .07);
            Check(dark.R == 0 && dark.G == 0 && dark.B == 0, "Blackout hides the retained image while GPU frames are held");
            var superseded = first.ReadyVjSuperseded;
            hold = false;
            first.RequestNextFrameRendering();
            await WaitFor(() => first.ReadyVjSuperseded > superseded, "Frames from before blackout are discarded");
            engine.Execute(new(ControlAction.Blackout));
            firstWindow.Width = 280;
            firstWindow.Height = 160;
            await WaitFor(() => first.ReadyVjExports > exportCount + 3 && first.Bounds.Width >= 270,
                "The next frame uses the resized output");
            Check((await CaptureCompositedPixel(first, .07)).R > 220, "The resized window publishes matching colors again");

            Check(engine.SetProjectMode(SetMode.Presentation), "A stopped set switches to Presentation");
            first.RefreshOutputHandoff();
            peer.RefreshOutputHandoff();
            var rendered = first.TotalFrames;
            await WaitFor(() => !first.ReadyVjHandoffActive && first.TotalFrames > rendered,
                "Presentation resumes through its standard OpenGL control");
            Check(engine.SetProjectMode(SetMode.Vj), "The set switches back to VJ");
            first.RefreshOutputHandoff();
            peer.RefreshOutputHandoff();
            await WaitFor(() => first.ReadyVjHandoffActive && first.TotalFrames > rendered + 2,
                "VJ rebuilds its output transport after mode change");

            var closingWakeTask = CaptureNextFenceWake();
            hold = true;
            // Deliberately submit a frame even if the restarted visual is between ticks.
            await first.ProbeAtAsync(.07, .5);
            var closingWake = await closingWakeTask;
            var beforeClose = first.TotalFrames;
            var exportsAtClose = first.ReadyVjExports;
            var wakesAtClose = first.ReadyVjGpuWakeups;
            var peerAtClose = peer.ReadyVjExports;
            firstWindow.Close();
            closingWake();
            hold = false;
            var reopened = NewSurface(preferDirect: false);
            replacement = Open(reopened, 0);
            await WaitFor(() => reopened.ReadyVjExports > 1 && peer.ReadyVjExports > peerAtClose + 1,
                "A replacement window publishes independently");
            Check(first.TotalFrames == beforeClose && first.ReadyVjExports == exportsAtClose && first.ReadyVjGpuWakeups == wakesAtClose &&
                (await CaptureCompositedPixel(reopened, .07)).R > 220,
                "Closing discards queued work and late fence delivery while the reopened window draws correctly");
            Check(reopened.ReadyVjUsesBatchScheduler && !reopened.ReadyVjDirectOutput && reopened.ReadyVjGpuWakeups > 0 &&
                reopened.ReadyVjDirectTextureTransport == "none",
                "A replacement window receives new GPU notifications through the snapshot path");

            var visible = peer.ReadyVjExports;
            replacement.Close();
            replacement = null;
            await WaitFor(() => peer.ReadyVjExports > visible + 1, "The peer keeps publishing when another output closes");
            if (peer.ReadyVjDirectOutput)
            {
                var testReaderFallback = peer.ReadyVjDirectTextureTransport == "fence";
                var testDxgiReserve = testReaderFallback && peer.ReadyVjWindowCompositor == "dxgi";
                if (testDxgiReserve)
                    Check(peer.ReadyVjDxgiTextureReserves == 0, "The default DXGI output uses the short texture queue");
                if (testReaderFallback) await VerifyRenderStallLookAhead();
                peerWindow.Close();
                if (testDxgiReserve) await VerifyDxgiTextureReserve();
                if (testReaderFallback)
                {
                    await VerifyNativeMailbox();
                    await VerifyRenderFenceRecoveryAndMailboxDraw();
                    await VerifyReaderFenceFallback();
                }
                await VerifyIndependentAnimation();
            }
        }
        finally
        {
            Volatile.Write(ref holdMailbox, false);
            replacement?.Close();
            if (peerWindow.PlatformImpl is not null) peerWindow.Close();
            if (firstWindow.PlatformImpl is not null) firstWindow.Close();
        }

        MixerSurface NewSurface(Func<ulong, ulong>? filter = null, Action<Action>? deliverFenceWake = null,
            bool preferDirect = true, Func<bool>? holdMailboxForTest = null,
            Func<ulong, ulong>? filterReaderFence = null, Action<Action>? deliverOutputWake = null,
            Func<bool>? holdAnimationTake = null, Func<bool>? holdDraw = null, D3d11MediaSharing? snapshotSharing = null,
            bool forceReserve = false)
            => new(engine, null, clock)
        {
            OutputProfileId = profile.Id, TestPattern = OutputTestPattern.ColorBars,
            UseReadyVjHandoff = true, PaceVjOutputHandoffs = true, ReadyVjFenceForTest = filter,
            PaceReadyOutputProduction = true, PreferDirectOutput = preferDirect, ReadyVjDeliverFenceWakeForTest = deliverFenceWake,
            ReadyVjHoldMailboxForTest = holdMailboxForTest, ReadyVjReaderFenceForTest = filterReaderFence,
            ReadyVjDeliverOutputWakeForTest = deliverOutputWake, ReadyVjHoldAnimationTakeForTest = holdAnimationTake,
            ReadyVjHoldDrawForTest = holdDraw, MediaSharing = snapshotSharing,
            ShareIdenticalAvaloniaImages = snapshotSharing is not null, UseLegacyDxgiTexturePacing = !forceReserve,
            ForceDxgiTextureReserveForTest = forceReserve
        };

        async Task VerifyHeldReaderFence()
        {
            var beforeWait = first.ReadyVjDirectSlotWaits;
            var peerBeforeHold = peer.ReadyVjDirectDraws;
            long parkedExports;
            try
            {
                Volatile.Write(ref holdReaderFence, true);
                await WaitFor(() => first.ReadyVjDirectSlotWaits > beforeWait && peer.ReadyVjDirectDraws >= peerBeforeHold + 6,
                    "A held reader fence fills the retired texture pool while the other output draws");
                parkedExports = first.ReadyVjExports;
                var parkedFrames = first.TotalFrames;
                var peerWhileHeld = peer.ReadyVjDirectDraws;
                await WaitFor(() => peer.ReadyVjDirectDraws >= peerWhileHeld + 4,
                    "The independent output advances while texture retirement is held");
                var pixel = await CaptureCompositedPixel(first, .07);
                Check(first.ReadyVjPeakSlots == 4 && first.ReadyVjExports == parkedExports && first.TotalFrames == parkedFrames &&
                    pixel.R > 220 && pixel.G < 20 && pixel.B < 20,
                    "Unfinished reader fences protect the visible image and cap the producer pool");
            }
            finally { Volatile.Write(ref holdReaderFence, false); }

            await WaitFor(() => first.ReadyVjExports >= parkedExports + 5,
                "Completed reader fences restore texture reuse without a frame request");
            Check(first.ReadyVjDirectTextureTransport == "fence" && (await CaptureCompositedPixel(first, .07)).R > 220,
                "The output keeps correct colors after recycling reader-fenced textures");
        }

        async Task VerifyReaderFenceFallback()
        {
            var failReaderFence = false;
            var surface = NewSurface(filterReaderFence: value => failReaderFence
                ? throw new NotSupportedException("Synthetic unsupported reader fence.") : value);
            var window = Open(surface, 0);
            try
            {
                await WaitFor(() => surface.ReadyVjDirectTextureTransport == "fence" && surface.ReadyVjDirectDraws > 3,
                    "The output starts with direct fenced textures before a reader failure");
                failReaderFence = true;
                await WaitFor(() => surface.ReadyVjDirectTextureTransport == "keyed" && surface.ReadyVjDirectDraws > 3,
                    "A reader fence failure restarts on keyed direct textures");
                var pixel = await CaptureCompositedPixel(surface, .07);
                Check(surface.ReadyVjFenceTransportFallback == "Synthetic unsupported reader fence." &&
                    pixel.R > 220 && pixel.G < 20 && pixel.B < 20,
                    "The fallback keeps the correct mapped image in direct output");
            }
            finally { window.Close(); }
        }

        async Task VerifyNativeMailbox()
        {
            TaskCompletionSource<Action>? nextWake = null;
            var surface = NewSurface(deliverOutputWake: wake =>
            {
                if (Interlocked.Exchange(ref nextWake, null) is { } capture) capture.SetResult(wake);
                else wake();
            });
            var window = Open(surface, 0);
            Action? delayedWake = null;
            try
            {
                await WaitFor(() => surface.ReadyVjNativeMailboxPublications >= 3 && surface.ReadyVjDirectDraws >= 3,
                    "Ready GPU images stage directly after the mapped output warms up");
                var previousPublications = surface.ReadyVjNativeMailboxPublications;
                var previousTakes = surface.ReadyVjMailboxTakes;
                var previousDraws = surface.ReadyVjDirectDraws;
                var capture = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref nextWake, capture);
                delayedWake = await capture.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await WaitFor(() => surface.ReadyVjNativeMailboxPublications > previousPublications &&
                    surface.ReadyVjMailboxTakes > previousTakes && surface.ReadyVjDirectDraws > previousDraws,
                    "Avalonia draws a ready image while its UI fence wake is withheld");

                engine.Execute(new(ControlAction.Blackout));
                delayedWake();
                delayedWake = null;
                Check(await CaptureCompositedPixel(surface, .07) is (0, 0, 0),
                    "A late wake cannot restore an image from before blackout");
                previousDraws = surface.ReadyVjDirectDraws;
                engine.Execute(new(ControlAction.Blackout));
                await WaitFor(() => surface.ReadyVjDirectDraws > previousDraws + 2,
                    "The output resumes after retiring a native mailbox frame");
                Check(await CaptureCompositedPixel(surface, .07) is (> 220, < 20, < 20),
                    "The restarted output displays the current calibration pattern");
            }
            finally
            {
                delayedWake?.Invoke();
                window.Close();
            }
        }

        async Task VerifyRenderFenceRecoveryAndMailboxDraw()
        {
            TaskCompletionSource<Action>? nextNativeWake = null;
            var holdAnimation = false;
            var surface = NewSurface(deliverFenceWake: wake =>
            {
                if (Interlocked.Exchange(ref nextNativeWake, null) is { } capture) capture.SetResult(wake);
                else wake();
            }, holdAnimationTake: () => Volatile.Read(ref holdAnimation));
            var window = Open(surface, 0);
            Action? delayedNativeWake = null;
            try
            {
                await WaitFor(() => surface.ReadyVjDirectTextureTransport == "fence" && surface.ReadyVjDirectDraws >= 3,
                    "The output warms its direct fenced texture before delaying a native notification");
                var previousPromotions = surface.ReadyVjRenderFencePromotions;
                var previousTakes = surface.ReadyVjMailboxTakes;
                var previousDraws = surface.ReadyVjDirectDraws;
                var capture = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref nextNativeWake, capture);
                delayedNativeWake = await capture.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await WaitFor(() => surface.ReadyVjRenderFencePromotions > previousPromotions &&
                    surface.ReadyVjMailboxTakes > previousTakes && surface.ReadyVjDirectDraws > previousDraws,
                    "A render pass draws a completed texture while the native fence notification is withheld");
                delayedNativeWake();
                delayedNativeWake = null;

                var previousDrawWakes = surface.ReadyVjMailboxDrawWakeups;
                previousTakes = surface.ReadyVjLateMailboxTakes;
                previousDraws = surface.ReadyVjDirectDraws;
                Volatile.Write(ref holdAnimation, true);
                await WaitFor(() => surface.ReadyVjMailboxDrawWakeups > previousDrawWakes &&
                    surface.ReadyVjLateMailboxTakes > previousTakes && surface.ReadyVjDirectDraws > previousDraws,
                    "A ready mailbox wakes an actual drawing pass when animation takes are withheld");
                Volatile.Write(ref holdAnimation, false);
                Check(await CaptureCompositedPixel(surface, .07) is (> 220, < 20, < 20),
                    "Fence recovery and the mailbox draw wake preserve the visible calibration pixels");
            }
            finally
            {
                Volatile.Write(ref holdAnimation, false);
                delayedNativeWake?.Invoke();
                window.Close();
            }
        }

        async Task VerifyRenderStallLookAhead()
        {
            // These fixtures have no shared canvas or snapshot group. The open peer
            // continues to publish its own textures when this visual skips its draw.
            var verifyDxgiPacing = peer.ReadyVjWindowCompositor == "dxgi";
            var holdDraw = false;
            var heldDrawCallbacks = 0;
            var surface = NewSurface(holdDraw: () =>
            {
                if (!Volatile.Read(ref holdDraw)) return false;
                Interlocked.Increment(ref heldDrawCallbacks);
                return true;
            });
            var window = Open(surface, 0);
            try
            {
                await WaitFor(() => surface.ReadyVjDirectTextureTransport == "fence" &&
                    surface.ReadyVjNativeMailboxPublications >= 3 && surface.ReadyVjDirectDraws >= 3,
                    "The output has drawn native fenced images before the renderer is held");
                if (verifyDxgiPacing)
                {
                    Check(surface.ReadyVjWindowCompositor == "dxgi" && surface.ReadyVjMirroredPublications == 0 &&
                        peer.ReadyVjMirroredPublications == 0, "The DXGI pacing fixture uses independent direct textures");
                    var coalescedBefore = surface.ReadyVjDxgiCoalescedFrames + peer.ReadyVjDxgiCoalescedFrames;
                    await WaitFor(() => surface.ReadyVjDxgiCoalescedFrames + peer.ReadyVjDxgiCoalescedFrames > coalescedBefore,
                        "Successor production is coalesced across two due DXGI visuals");
                }

                var previousLookAheads = surface.ReadyVjRenderLookAheads;
                var previousExports = surface.ReadyVjExports;
                var previousPacingBypasses = surface.ReadyVjDxgiPacingBypasses + peer.ReadyVjDxgiPacingBypasses;
                var holdStart = Stopwatch.GetTimestamp();
                Volatile.Write(ref holdDraw, true);
                await WaitFor(() => Volatile.Read(ref heldDrawCallbacks) > 0 &&
                    surface.ReadyVjRenderLookAheads > previousLookAheads && surface.ReadyVjExports > previousExports,
                    "A latched image waiting to draw allows the fenced producer to look one frame ahead");
                var heldDraws = surface.ReadyVjDirectDraws;
                var peerDraws = peer.ReadyVjDirectDraws;
                await WaitFor(() => Stopwatch.GetElapsedTime(holdStart) >= TimeSpan.FromMilliseconds(120) &&
                    peer.ReadyVjDirectDraws >= peerDraws + 2,
                    "The peer continues drawing through a prolonged independent render hold");
                if (verifyDxgiPacing)
                {
                    await WaitFor(() => surface.ReadyVjDxgiPacingBypasses + peer.ReadyVjDxgiPacingBypasses > previousPacingBypasses,
                        "DXGI releases a waiting successor when the other due visual skips its draw");
                    Check(peer.ReadyVjPeakSlots is > 0 and <= 4 &&
                        await CaptureCompositedPixel(peer, .73) is (< 20, < 20, > 220),
                        "The independent DXGI peer preserves its output and texture budget during recovery");
                }
                Check(surface.ReadyVjRenderLookAheads == previousLookAheads + 1 && surface.ReadyVjDirectDraws == heldDraws &&
                    surface.ReadyVjPeakSlots is > 0 and <= 4,
                    "A stalled visual allows exactly one look-ahead within its texture budget");

                Volatile.Write(ref holdDraw, false);
                await WaitFor(() => surface.ReadyVjDirectDraws >= heldDraws + 2,
                    "The held renderer resumes drawing without a frame request");
                Check(await CaptureCompositedPixel(surface, .07) is (> 220, < 20, < 20),
                    "The resumed fenced output draws its calibration colors");
            }
            finally
            {
                Volatile.Write(ref holdDraw, false);
                window.Close();
            }
        }

        async Task VerifyDxgiTextureReserve()
        {
            var pressure = new DxgiTextureReservePressure();
            var start = Stopwatch.Frequency;
            pressure.RecordMiss(start);
            Check(!pressure.IsActive(start), "One isolated late texture leaves DXGI in its short queue mode");
            pressure.RecordMiss(start + Stopwatch.Frequency);
            Check(!pressure.IsActive(start + Stopwatch.Frequency), "Widely spaced DXGI misses leave the reserve inactive");
            pressure.RecordMiss(start + Stopwatch.Frequency + Stopwatch.Frequency / 10);
            Check(pressure.IsActive(start + Stopwatch.Frequency + Stopwatch.Frequency / 10),
                "Repeated late textures enable the bounded DXGI reserve window");
            Check(!pressure.IsActive(start + Stopwatch.Frequency * 2), "The DXGI reserve expires after recovery");
            pressure.Reset();
            Check(!pressure.IsActive(start), "A scope change resets DXGI reserve pressure");

            // Exercise the real GPU reserve even when this light fixture draws on time.
            // Calibration outputs have no shareable image key even in a snapshot group.
            var sharing = new D3d11MediaSharing();
            var left = NewSurface(snapshotSharing: sharing, forceReserve: true);
            var right = NewSurface(snapshotSharing: sharing, forceReserve: true);
            var leftWindow = Open(left, 0);
            var rightWindow = Open(right, 1);
            try
            {
                await WaitFor(() => left.ReadyVjDirectTextureTransport == "fence" && right.ReadyVjDirectTextureTransport == "fence" &&
                    left.ReadyVjDirectDraws >= 3 && right.ReadyVjDirectDraws >= 3 &&
                    left.ReadyVjDxgiTextureReserves + right.ReadyVjDxgiTextureReserves > 0,
                    "Independent DXGI outputs draw after an early texture submission");
                var leftDraws = left.ReadyVjDirectDraws;
                var rightDraws = right.ReadyVjDirectDraws;
                await WaitFor(() => left.ReadyVjDirectDraws >= leftDraws + 3 && right.ReadyVjDirectDraws >= rightDraws + 3,
                    "DXGI outputs keep drawing through reserve reuse");
                Check(left.ReadyVjMirroredPublications == 0 && right.ReadyVjMirroredPublications == 0 &&
                    left.ReadyVjPeakSlots is > 0 and <= 4 && right.ReadyVjPeakSlots is > 0 and <= 4 &&
                    await CaptureCompositedPixel(left, .07) is (> 220, < 20, < 20) &&
                    await CaptureCompositedPixel(right, .73) is (< 20, < 20, > 220),
                    "The DXGI reserve preserves both calibration images within four slots per output");

                var leftExports = left.ReadyVjExports;
                rightDraws = right.ReadyVjDirectDraws;
                left.TestPattern = OutputTestPattern.Off;
                await WaitFor(() => left.ReadyVjExports >= leftExports + 3 && right.ReadyVjDirectDraws >= rightDraws + 3,
                    "Replacing one DXGI output scope keeps both windows drawing");
                Check(await CaptureCompositedPixel(left, .07) is (0, 0, 0) &&
                    await CaptureCompositedPixel(right, .73) is (< 20, < 20, > 220),
                    "A previous DXGI reserve cannot restore calibration after a scope change");

                leftExports = left.ReadyVjExports;
                left.TestPattern = OutputTestPattern.ColorBars;
                await WaitFor(() => left.ReadyVjExports >= leftExports + 3, "The reconfigured DXGI output publishes again");
                Check(await CaptureCompositedPixel(left, .07) is (> 220, < 20, < 20),
                    "The reconfigured DXGI output draws its restored calibration image");
            }
            finally
            {
                rightWindow.Close();
                leftWindow.Close();
            }
        }

        async Task VerifyHeldMailbox()
        {
            var beforeHold = first.TotalFrames;
            var movingPeer = peer.ReadyVjDirectDraws + 3;
            Volatile.Write(ref holdMailbox, true);
            await WaitFor(() => first.ReadyVjMailboxPending && peer.ReadyVjDirectDraws >= movingPeer,
                "A finished direct frame can wait for consumption while the peer keeps drawing");
            var parked = first.TotalFrames;
            Check(parked - beforeHold <= 1 && first.ReadyVjPeakSlots is > 0 and <= 4,
                "An unread direct frame limits successor production and output slots");
            movingPeer = peer.ReadyVjDirectDraws + 3;
            await WaitFor(() => peer.ReadyVjDirectDraws >= movingPeer, "The independent peer advances through a held mailbox");
            Check(first.ReadyVjMailboxPending && first.TotalFrames == parked && (await CaptureCompositedPixel(first, .07)).R > 220,
                "A held mailbox parks its producer and preserves the visible image");

            Volatile.Write(ref holdMailbox, false);
            await WaitFor(() => first.TotalFrames > parked + 2, "Taking a pending image resumes production without a frame request");

            Volatile.Write(ref holdMailbox, true);
            await WaitFor(() => first.ReadyVjMailboxPending, "A second frame waits before its output state changes");
            first.TestPattern = OutputTestPattern.Off;
            movingPeer = peer.ReadyVjDirectDraws + 3;
            await WaitFor(() => peer.ReadyVjDirectDraws >= movingPeer, "The peer advances after the other output invalidates its image");
            Check(await CaptureCompositedPixel(first, .07) is (0, 0, 0), "A scope change hides the current image while the mailbox is held");
            var beforeResume = first.ReadyVjExports;
            Volatile.Write(ref holdMailbox, false);
            await WaitFor(() => first.ReadyVjExports > beforeResume + 2, "The output publishes frames for the replacement state");
            Check(await CaptureCompositedPixel(first, .07) is (0, 0, 0), "Resuming consumption draws the replacement state");
            first.TestPattern = OutputTestPattern.ColorBars;
            beforeResume = first.ReadyVjExports;
            await WaitFor(() => first.ReadyVjExports > beforeResume + 2, "The test output restores the original calibration pattern");
        }

        async Task VerifyVisibilityCycle()
        {
            firstWindow.Hide();
            var peerBeforeHide = peer.ReadyVjDirectDraws;
            await WaitFor(() => peer.ReadyVjDirectDraws >= peerBeforeHide + 4,
                "A visible peer keeps drawing when an output is hidden");
            var firstWhileHidden = first.ReadyVjDirectDraws;
            var peerWhileHidden = peer.ReadyVjDirectDraws;
            await WaitFor(() => peer.ReadyVjDirectDraws >= peerWhileHidden + 4,
                "The peer remains active across later animation ticks");
            Check(first.ReadyVjDirectDraws == firstWhileHidden, "A hidden output stops drawing on the render clock");
            firstWindow.Show(this);
            await WaitFor(() => first.ReadyVjDirectDraws >= firstWhileHidden + 3,
                "Showing the output resumes drawing without an explicit frame request");
            Check((await CaptureCompositedPixel(first, .07)).R > 220, "The resumed output displays its calibration pattern");
        }

        async Task VerifyIndependentAnimation()
        {
            var anchor = new Border();
            var window = new Window
            {
                Title = "Fluxelier · Animation clock test", Content = anchor,
                Width = 160, Height = 96, ShowActivated = false, ShowInTaskbar = false
            };
            window.Show(this);
            try
            {
                var compositor = ElementComposition.GetElementVisual(anchor)?.Compositor ??
                    throw new IOException("No compositor for the animation clock fixture.");
                var uiThread = Environment.CurrentManagedThreadId;
                var probe = AttachProbe();
                var ticks = await probe.Samples.WaitAsync(TimeSpan.FromSeconds(5));
                Check(ticks.Zip(ticks.Skip(1), (first, next) => next.Time > first.Time).All(later => later),
                    "Avalonia advances animation time across ticks without new picture requests");
                Check(ticks[0].Thread != uiThread && ticks.All(tick => tick.Thread == ticks[0].Thread),
                    "The animation callbacks stay on one render owner after output teardown");

                ElementComposition.SetElementChildVisual(anchor, null);
                await compositor.RequestCompositionBatchCommitAsync().Rendered.WaitAsync(TimeSpan.FromSeconds(5));
                var retiredCallbacks = probe.Callbacks;
                var replacementTicks = await AttachProbe().Samples.WaitAsync(TimeSpan.FromSeconds(5));
                Check(probe.Callbacks == retiredCallbacks && replacementTicks[0].Time > ticks[^1].Time,
                    "Detaching an animation retires its callbacks while a replacement advances");

                RenderClockProbe AttachProbe()
                {
                    var probe = new RenderClockProbe();
                    var visual = compositor.CreateCustomVisual(probe);
                    visual.Size = new(1, 1);
                    ElementComposition.SetElementChildVisual(anchor, visual);
                    visual.SendHandlerMessage(probe);
                    return probe;
                }
            }
            finally { window.Close(); }
        }

        async Task VerifyIdleAnimation()
        {
            var firstParks = first.ReadyVjAnimationParks;
            var peerParks = peer.ReadyVjAnimationParks;
            engine.Execute(new(ControlAction.Blackout));
            await WaitFor(() => first.ReadyVjAnimationParks > firstParks && peer.ReadyVjAnimationParks > peerParks,
                "Both mapped outputs park their animation when blackout leaves them idle");
            Check(!first.ReadyVjMailboxPending && !peer.ReadyVjMailboxPending,
                "Parked outputs hold no unread image during blackout");

            var firstWakes = first.ReadyVjAnimationWakes;
            var peerWakes = peer.ReadyVjAnimationWakes;
            var firstDraws = first.ReadyVjDirectDraws;
            var peerDraws = peer.ReadyVjDirectDraws;
            engine.Execute(new(ControlAction.Blackout));
            await WaitFor(() => first.ReadyVjAnimationWakes > firstWakes && peer.ReadyVjAnimationWakes > peerWakes &&
                first.ReadyVjDirectDraws >= firstDraws + 3 && peer.ReadyVjDirectDraws >= peerDraws + 3,
                "Lifting blackout wakes both parked animations and resumes drawing");
            Check((await CaptureCompositedPixel(first, .07)).R > 220 && (await CaptureCompositedPixel(peer, .73)).B > 220,
                "Both waking outputs draw the current calibration pattern");
        }

        Task<Action> CaptureNextFenceWake()
        {
            var capture = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref nextFenceWake, capture);
            return capture.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }

        void DeliverFenceWake(Action wake)
        {
            if (Interlocked.Exchange(ref nextFenceWake, null) is { } capture) capture.SetResult(wake);
            else wake();
        }

        Window Open(MixerSurface surface, int index)
        {
            var area = Screens.Primary?.WorkingArea ?? new PixelRect(0, 0, 800, 600);
            var window = new Window
            {
                Title = "Fluxelier · Avalonia display test", Background = Brushes.Black, Content = surface,
                Width = 192, Height = 108, ShowActivated = false, ShowInTaskbar = false,
                Position = new(area.X + 32 + index * 205, area.Y + 40)
            };
            window.Show(this);
            return window;
        }

        async Task WaitFor(Func<bool> ready, string name)
        {
            var start = Stopwatch.GetTimestamp();
            while (!ready() && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5)) await Task.Delay(10);
            Check(ready(), name);
        }

        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Avalonia ready handoff: " + name);
            checks["Avalonia ready handoff · " + name] = true;
        }

    }

    private sealed class RenderClockProbe : CompositionCustomVisualHandler
    {
        private readonly (TimeSpan Time, int Thread)[] _ticks = new (TimeSpan, int)[12];
        private readonly TaskCompletionSource<(TimeSpan Time, int Thread)[]> _samples = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _next;
        internal Task<(TimeSpan Time, int Thread)[]> Samples => _samples.Task;
        internal int Callbacks => Volatile.Read(ref _next);

        public override void OnMessage(object message) => RegisterForNextAnimationFrameUpdate();

        public override void OnAnimationFrameUpdate()
        {
            var index = _next;
            Volatile.Write(ref _next, index + 1);
            if (index < _ticks.Length)
            {
                _ticks[index] = (CompositionNow, Environment.CurrentManagedThreadId);
                if (index + 1 == _ticks.Length) _samples.SetResult(_ticks);
            }
            RegisterForNextAnimationFrameUpdate();
        }

        public override void OnRender(ImmediateDrawingContext drawingContext) { }
    }

    private static async Task<(int R, int G, int B)> CaptureCompositedPixel(MixerSurface surface, double x, double y = .5)
    {
        var visual = ElementComposition.GetElementVisual(surface) ?? throw new IOException("No output visual.");
        using var snapshot = await visual.Compositor.CreateCompositionVisualSnapshot(visual, 1).WaitAsync(TimeSpan.FromSeconds(5));
        using var readable = new WriteableBitmap(snapshot.PixelSize, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var target = readable.Lock();
        snapshot.CopyPixels(target);
        var pixel = Marshal.ReadInt32(target.Address, target.RowBytes * (int)(snapshot.PixelSize.Height * y) +
            (int)(snapshot.PixelSize.Width * x) * 4);
        return ((pixel >> 16) & 255, (pixel >> 8) & 255, pixel & 255);
    }
}
