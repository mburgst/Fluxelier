using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private sealed partial class ReadyAvaloniaOutput
    {
        private static readonly ConditionalWeakTable<D3d11MediaSharing, List<ReadyAvaloniaOutput>> SnapshotGroups = new();
        private List<ReadyAvaloniaOutput>? _snapshotGroup;
        private DrawingSurfaceLease? _displayedSurface;
        private ReadyAvaloniaOutput? _mirror;
        private OutputFrameScope _mirroredScope, _ownedScope;
        private OutputImageKey? _mirroredKey, _ownedKey;

        private void JoinSnapshotGroup()
        {
            if (!owner.ShareIdenticalAvaloniaImages || owner.MediaSharing is not { } sharing) return;
            _snapshotGroup = SnapshotGroups.GetValue(sharing, static _ => []);
            _snapshotGroup.Add(this);
        }

        private bool TryMirror(Slot slot, OutputFrameScope scope)
        {
            if (_snapshotGroup is null || slot.OutputImage is not { Canvas: > 0 } key) return false;
            foreach (var publisher in _snapshotGroup)
            {
                if (ReferenceEquals(publisher, this) || publisher.IsDirect != IsDirect || publisher.UsesMailbox != UsesMailbox ||
                    publisher.UsesReaderFence != UsesReaderFence ||
                    !ReferenceEquals(publisher.Compositor, compositor) ||
                    publisher._ownedKey != key || publisher._ownedScope != publisher.CurrentScope)
                    continue;

                InvalidateFollowers(null);
                ClearDirectFrame();
                _ownedKey = null;
                _mirror = publisher;
                _mirroredScope = scope;
                _mirroredKey = key;
                SelectSurface(publisher._surface!);
                return true;
            }
            return false;
        }

        private Compositor Compositor => compositor;
        private MixerSurface SurfaceOwner => owner;
        private OutputFrameScope CurrentScope => owner.ReadOutputFrameScope();

        private bool CanShowMirror(PixelSize size, OutputFrameScope scope) =>
            owner.PaceReadyOutputProduction && _mirror is { _disposed: false } publisher &&
            publisher._ownedKey is { } current && _mirroredKey is { } prior &&
            current.Size == size && SameGeometryAndMaster(current, prior) && scope == _mirroredScope &&
            publisher._ownedScope == publisher.CurrentScope;

        internal bool CanOmitCanvasCopy()
        {
            if (_snapshotGroup is not { Count: >= 2 } group || group.Count != owner.MediaSharing?.RegisteredOutputs) return false;
            foreach (var follower in group)
            {
                if (ReferenceEquals(follower, this)) continue;
                if (!ReferenceEquals(follower._mirror, this) || TopLevel.GetTopLevel(follower.SurfaceOwner) is not { } root ||
                    !follower.CanShowMirror(follower.GetPixelSize(root), follower.CurrentScope) || follower.HasLocalFrameRequest)
                    return false;
            }
            return true;
        }

        private void RecordOwnPublication(OutputImageKey? key, OutputFrameScope scope)
        {
            InvalidateFollowers(key);
            _ownedScope = scope;
            _ownedKey = key;
            _mirror = null;
            SelectSurface(_surface!);
            if (_snapshotGroup is not null && key is not null)
                foreach (var follower in _snapshotGroup)
                    if (ReferenceEquals(follower._mirror, this) && follower.SurfaceOwner.PaceReadyOutputProduction)
                    {
                        follower.SurfaceOwner.ReadyVjMirroredPublications++;
                        follower.SurfaceOwner.RecordOutputProgress();
                        if (owner.BenchmarkSamples?.AllLayersRendered == true)
                            follower.SurfaceOwner.BenchmarkSamples?.ObserveMirroredLayers();
                    }
        }

        private void InvalidateFollowers(OutputImageKey? next)
        {
            if (_snapshotGroup is null) return;
            foreach (var follower in _snapshotGroup)
            {
                if (!ReferenceEquals(follower._mirror, this) || follower._mirroredKey is not { } previous) continue;
                if (next is { } key && SameGeometryAndMaster(key, previous) &&
                    follower._mirroredScope == follower.CurrentScope)
                    continue;
                follower.InvalidateMirror();
            }
        }

        private static bool SameGeometryAndMaster(OutputImageKey first, OutputImageKey second) =>
            first.Size == second.Size && first.Aspect == second.Aspect && first.Master == second.Master;

        private void InvalidateMirror()
        {
            _mirror = null;
            _mirroredKey = null;
            _visibleProject = null;
            _directHandler?.ExpectFeed(null);
            _visual!.Opacity = 0;
            if (UsesBatchScheduler) Request();
        }

        private void SelectSurface(DrawingSurfaceLease lease)
        {
            // Scope invalidation can suspend a mirror that later binds to the same lease.
            if (_directVisual is { } direct && _directHandler!.ExpectFeed(lease.Feed))
                direct.SendHandlerMessage(new DirectOutputVisual.View(lease.Feed));
            if (ReferenceEquals(_displayedSurface, lease)) return;
            lease.AddReference();
            if (_visual is CompositionSurfaceVisual snapshot) snapshot.Surface = lease.Surface;
            _displayedSurface?.Release();
            _displayedSurface = lease;
        }

        private void LeaveSnapshotGroup()
        {
            if (_snapshotGroup is { } group)
            {
                group.Remove(this);
                foreach (var follower in group)
                    if (ReferenceEquals(follower._mirror, this))
                    {
                        follower._mirror = null;
                        if (follower.UsesBatchScheduler) follower.Request();
                    }
                _snapshotGroup = null;
            }
            if (_directVisual is { } direct)
            {
                _directHandler!.ExpectFeed(null);
                direct.SendHandlerMessage(new DirectOutputVisual.View(null));
            }
            else if (_visual is CompositionSurfaceVisual snapshot) snapshot.Surface = null;
            _displayedSurface?.Release();
            _displayedSurface = null;
            _surface?.Release();
            _surface = null;
            _mirror = null;
        }

        // A follower can hold the last snapshot after its publisher's window closes.
        // Avalonia disposes the surface in its own batch after the last visual releases it.
        private sealed class DrawingSurfaceLease
        {
            private readonly CompositionCustomVisual? _publisher;
            private int _references = 1;
            internal CompositionDrawingSurface? Surface { get; }
            internal DirectOutputFeed? Feed { get; }

            internal DrawingSurfaceLease(CompositionDrawingSurface surface) => Surface = surface;

            internal DrawingSurfaceLease(CompositionCustomVisual publisher, DirectOutputFeed feed)
            {
                _publisher = publisher;
                Feed = feed;
            }

            internal bool Publish(DirectOutputFrame? frame)
            {
                if (!Feed!.UsesMailbox)
                {
                    _publisher!.SendHandlerMessage(new DirectOutputVisual.Publish(Feed, frame));
                    return false;
                }
                try
                {
                    if (!Feed.Stage(frame)) return false;
                    _publisher!.SendHandlerMessage(new DirectOutputVisual.WakeAnimation(Feed));
                    return true;
                }
                catch
                {
                    // A frame already claimed by the render owner retires there.
                    Feed.DiscardStagedFrame();
                    throw;
                }
            }
            internal void AddReference() => _references++;
            internal void Release()
            {
                if (--_references != 0) return;
                if (Surface is { } snapshot) snapshot.Dispose();
                else
                {
                    Feed!.DiscardStagedFrame();
                    // This commit retires compositor-owned frames even if the last visual has detached.
                    _publisher!.SendHandlerMessage(new DirectOutputVisual.Publish(Feed, null));
                }
            }
        }
    }
}
