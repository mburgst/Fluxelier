using VideoMixer.Core;

namespace VideoMixer.Media;

public sealed partial class MediaPool
{
    private readonly LiveCapturePool _liveCapture;
    private readonly Dictionary<Guid, LiveLayer> _liveLayers = [];
    private Task _liveRetirement = Task.CompletedTask;

    /// <summary>Lists local devices without starting a capture.</summary>
    public Task<IReadOnlyList<LiveCaptureDevice>> ListLiveDevicesAsync(CancellationToken cancellation = default) =>
        _liveCapture.ListDevicesAsync(cancellation);

    /// <summary>Starts or shares a device after an explicit preview request.</summary>
    public LiveCaptureLease PreviewLiveCapture(string deviceId) => _liveCapture.Acquire(deviceId);
    public string? LiveCaptureStatus(Guid layerId) => _liveLayers.GetValueOrDefault(layerId)?.Status;

    private void SynchronizeLiveCaptures(MixerProject project)
    {
        var required = new HashSet<Guid>();
        foreach (var layer in project.Layers)
        {
            if (layer.ActiveClip is not { Kind: SourceKind.LiveCapture } clip) continue;
            required.Add(layer.Id);
            var entry = _liveLayers.GetValueOrDefault(layer.Id);
            if (entry is null || !ReferenceEquals(entry.Layer, layer) || !ReferenceEquals(entry.Clip, clip) ||
                entry.Revision != layer.PlaybackRevision || entry.DeviceId != clip.Source)
            {
                var previous = entry?.Lease;
                LiveCaptureLease? lease = null;
                string? problem = null;
                try
                {
                    // Retriggering the same healthy device preserves its capture.
                    // A new launch is required to retry a failed input.
                    lease = entry?.DeviceId == clip.Source && previous is { IsTerminal: false }
                        ? previous : _liveCapture.Acquire(clip.Source);
                }
                catch (InvalidOperationException error) { problem = error.Message; }
                catch (ArgumentException) { problem = "The live input has an invalid device binding."; }
                if (!ReferenceEquals(lease, previous)) previous?.Dispose();
                entry = new(layer, clip, lease, problem);
                _liveLayers[layer.Id] = entry;
            }
            entry.UpdatePause();
        }
        // Acquire new placements before releasing removed ones so a reused
        // device keeps running when several layers change in one owner tick.
        foreach (var id in _liveLayers.Keys.Where(id => !required.Contains(id)).ToArray())
        {
            _liveLayers[id].Lease?.Dispose();
            _liveLayers.Remove(id);
        }
    }

    private void ClearLiveCaptures()
    {
        foreach (var entry in _liveLayers.Values) entry.Lease?.Dispose();
        _liveLayers.Clear();
        _liveRetirement = _liveCapture.StopAll();
    }

    private sealed class LiveLayer(LayerState layer, ClipDefinition clip, LiveCaptureLease? lease, string? problem)
    {
        private VideoFrame? _frozen;
        public LayerState Layer { get; } = layer;
        public ClipDefinition Clip { get; } = clip;
        public string DeviceId { get; } = clip.Source;
        public long Revision { get; } = layer.PlaybackRevision;
        public LiveCaptureLease? Lease { get; } = lease;
        public string? Error => problem ?? Lease?.Error;
        public string Status => Error ?? (Layer.Paused && _frozen is not null ? "Paused · live video frame held" :
            Lease?.Status ?? "Video input unavailable");

        public VideoFrame? Frame => Lease?.Frame is { } current ? (Layer.Paused ? _frozen : current) : null;

        public void UpdatePause()
        {
            if (!Layer.Paused) { _frozen = null; return; }
            if (_frozen is not null || Lease?.Frame is not { } source) return;
            var frozen = new VideoFrame(source.Width, source.Height);
            lock (source.SyncRoot) source.Pixels.CopyTo(frozen.Pixels, 0);
            frozen.Publish(frozen.Pixels);
            _frozen = frozen;
        }
    }
}
