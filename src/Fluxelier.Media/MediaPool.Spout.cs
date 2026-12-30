using Fluxelier.Core;

namespace Fluxelier.Media;

public sealed partial class MediaPool
{
    private const int MaxSpoutInputs = 4;
    private readonly Dictionary<string, SpoutInput> _spoutInputs = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, SpoutLayer> _spoutLayers = [];
    private readonly List<Task> _spoutRetiring = [];
    private string? _spoutOutputName;

    internal void SetSpoutOutputName(string? name) => _spoutOutputName = name;
    public string? LiveInputStatus(Guid layer) => _spoutLayers.TryGetValue(layer, out var spout) ? spout.Status : LiveCaptureStatus(layer);

    private void SynchronizeSpoutInputs(MixerProject project)
    {
        _spoutRetiring.RemoveAll(task => task.IsCompletedSuccessfully);
        var layers = project.Layers.Where(layer => layer.ActiveClip?.Kind == SourceKind.Spout).ToArray();
        foreach (var id in _spoutLayers.Keys.Where(id => !layers.Any(layer => layer.Id == id)).ToArray()) _spoutLayers.Remove(id);
        foreach (var (name, input) in _spoutInputs)
        {
            if (layers.Any(layer => layer.ActiveClip!.Source == name)) continue;
            RetireSpoutInput(input);
            _spoutInputs.Remove(name);
        }
        foreach (var layer in layers)
        {
            var clip = layer.ActiveClip!;
            var existing = _spoutLayers.GetValueOrDefault(layer.Id);
            if (existing is null || !existing.Matches(layer, clip))
            {
                var name = clip.Source;
                var receiver = _spoutInputs.GetValueOrDefault(name);
                if (name == _spoutOutputName)
                    existing = new(layer, clip, null, "Select a different sender · this is the local Program output.");
                else if (receiver is null && _spoutInputs.Count + _spoutRetiring.Count >= MaxSpoutInputs)
                    existing = new(layer, clip, null, $"At most {MaxSpoutInputs} Spout inputs are active or stopping.");
                else
                {
                    if (receiver is null || receiver.IsTerminal)
                    {
                        if (receiver is not null) RetireSpoutInput(receiver);
                        var pending = _spoutRetiring.Count == 0 ? Task.CompletedTask : Task.WhenAll(_spoutRetiring);
                        _spoutInputs[name] = receiver = new(name, pending);
                    }
                    existing = new(layer, clip, receiver, null);
                    // A deliberate retry of a shared sender restores its other placements too.
                    foreach (var other in layers)
                        if (other.Id != layer.Id && other.ActiveClip!.Source == name &&
                            _spoutLayers.GetValueOrDefault(other.Id) is { } previous && !ReferenceEquals(receiver, previous.Receiver))
                            _spoutLayers[other.Id] = new(other, other.ActiveClip!, receiver, null);
                }
                _spoutLayers[layer.Id] = existing;
            }
            existing.UpdatePause();
        }
    }

    private void ClearSpoutInputs()
    {
        foreach (var input in _spoutInputs.Values) RetireSpoutInput(input);
        _spoutInputs.Clear();
        _spoutLayers.Clear();
    }

    private void RetireSpoutInput(SpoutInput input)
    {
        input.Stop();
        if (!input.Completion.IsCompletedSuccessfully) _spoutRetiring.Add(input.Completion);
    }

    private sealed class SpoutLayer(LayerState layer, ClipDefinition clip, SpoutInput? receiver, string? problem)
    {
        private readonly long _revision = layer.PlaybackRevision;
        private readonly string _sender = clip.Source;
        private VideoFrame? _held;

        internal DecoderDiagnostic Diagnostic => new(layer.Name, clip.Name, null, 0,
            Frame?.Version ?? 0, layer.Paused, false, Error) { Decoder = "Spout" };
        internal SpoutInput? Receiver => receiver;
        internal string? Error => problem ?? receiver?.Error;
        internal string Status => Error ?? (layer.Paused && _held is not null ? "Paused · Spout frame held" : receiver?.Status ?? "Spout unavailable");
        internal VideoFrame? Frame => receiver?.Frame is { } current ? (layer.Paused ? _held : current) : null;
        internal bool Matches(LayerState candidate, ClipDefinition placement) => ReferenceEquals(candidate, layer) && ReferenceEquals(placement, clip) &&
            candidate.PlaybackRevision == _revision && placement.Source == _sender;

        internal void UpdatePause()
        {
            if (!layer.Paused) { _held = null; return; }
            if (_held is not null || receiver?.Frame is not { } current) return;
            var snapshot = new VideoFrame(current.Width, current.Height);
            lock (current.SyncRoot) current.Pixels.CopyTo(snapshot.Pixels, 0);
            snapshot.Publish(snapshot.Pixels);
            _held = snapshot;
        }
    }
}
