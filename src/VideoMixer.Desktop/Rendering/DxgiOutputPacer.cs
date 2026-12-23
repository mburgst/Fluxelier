namespace VideoMixer.Desktop.Rendering;

internal enum DxgiPacingRelease { AllDrawn, PeerSkipped }

// Render callbacks announce and finish targets. The UI drains successor requests
// together, before its existing two-phase output preparation. No GPU call or wait
// runs under this gate.
internal sealed class DxgiOutputPacer(Action wake)
{
    private const int TargetLimit = 4;
    private readonly object _gate = new();
    private readonly List<DirectOutputVisual> _expected = new(TargetLimit);
    private readonly List<Successor> _waiting = new(TargetLimit);
    private readonly List<Successor> _ready = new(TargetLimit);
    private readonly List<Successor> _dispatch = new(TargetLimit);
    private TimeSpan _tick = TimeSpan.MinValue;
    private bool _hasPeers, _tracking;

    private readonly record struct Successor(DirectOutputVisual Visual, DirectOutputFeed Feed, long Revision,
        DirectOutputFrame Frame, TimeSpan Tick, DxgiPacingRelease Release = DxgiPacingRelease.AllDrawn);

    internal void Attach()
    {
        if (_tracking) return;
        lock (_gate) _tracking = true;
        DxgiRenderPass.Completed += PassCompleted;
    }

    internal void Detach()
    {
        DxgiRenderPass.Completed -= PassCompleted;
        lock (_gate)
        {
            _tracking = false;
            _expected.Clear();
            _waiting.Clear();
            _ready.Clear();
            _tick = TimeSpan.MinValue;
            _hasPeers = false;
        }
    }

    internal void Expect(DirectOutputVisual visual, TimeSpan tick)
    {
        bool released = false;
        lock (_gate)
        {
            if (!_tracking) return;
            if (_tick != tick)
            {
                released = Advance(_expected.Count > 0 ? DxgiPacingRelease.PeerSkipped : DxgiPacingRelease.AllDrawn);
                _tick = tick;
            }
            if (_expected.Count < TargetLimit && !_expected.Contains(visual))
            {
                _expected.Add(visual);
                _hasPeers |= _expected.Count > 1;
            }
        }
        if (released) wake();
    }

    // A late or unannounced draw keeps its ordinary successor path.
    internal bool Finish(DirectOutputVisual visual, DirectOutputFeed feed, TimeSpan tick, DirectOutputFrame? successor)
    {
        lock (_gate)
        {
            if (_tick != tick || !_expected.Remove(visual)) return false;
            if (!_hasPeers) return false;
            if (successor is not null)
                _waiting.Add(new(visual, feed, feed.DrawRevision, successor, tick));
            return true;
        }
    }

    private void PassCompleted()
    {
        bool released;
        lock (_gate)
            released = _tracking && Advance(_expected.Count > 0 ? DxgiPacingRelease.PeerSkipped : DxgiPacingRelease.AllDrawn);
        if (released) wake();
    }

    private bool Advance(DxgiPacingRelease release)
    {
        var released = _waiting.Count > 0;
        if (release != DxgiPacingRelease.AllDrawn && released)
            foreach (var target in _expected) target.SuspendDxgiPacing();
        foreach (var successor in _waiting)
        {
            // If the UI was held across ticks, one pending request per target is
            // enough to restart its current production path.
            var old = 0;
            while (old < _ready.Count && !ReferenceEquals(_ready[old].Visual, successor.Visual)) old++;
            if (old < _ready.Count) _ready[old] = successor with { Release = release };
            else if (_ready.Count < TargetLimit) _ready.Add(successor with { Release = release });
        }
        _waiting.Clear();
        _expected.Clear();
        _hasPeers = false;
        return released;
    }

    // Called on the UI owner after the DXGI render callback has finished.
    internal void Drain()
    {
        lock (_gate)
        {
            _dispatch.AddRange(_ready);
            _ready.Clear();
        }
        try
        {
            foreach (var entry in _dispatch)
                if (entry.Visual.ExpectsFeed(entry.Feed) && entry.Feed.MailboxRevision == entry.Revision &&
                    !entry.Frame.IsRetired && entry.Frame.RequestSuccessor(entry.Tick))
                    entry.Visual.RecordDxgiPacing(entry.Frame.FenceValue, entry.Release);
        }
        finally { _dispatch.Clear(); }
    }
}
