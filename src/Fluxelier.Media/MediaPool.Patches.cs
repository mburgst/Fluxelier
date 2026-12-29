using System.Diagnostics;
using Fluxelier.Core;

namespace Fluxelier.Media;

public sealed partial class MediaPool
{
    public const int MaximumPatchDecoders = 8;
    private readonly Dictionary<Guid, PatchPlayback> _patches = [];

    public PatchPlayback? PatchFor(Guid layerId) => _patches.GetValueOrDefault(layerId);

    public int PatchDecoderCount => _patches.Values.Sum(patch => patch.Sources.Count(input => input.Decoder is not null));

    public bool IsPatchTexture(Guid id) =>
        _patches.Values.Any(patch => patch.IsReady && patch.Sources.Any(input => input.Clip.Id == id));

    private void SynchronizePatches(MixerProject project)
    {
        foreach (var (id, patch) in _patches.ToArray())
        {
            var layer = project.Layers.FirstOrDefault(layer => layer.Id == id);
            if (ReferenceEquals(layer, patch.Layer) && ReferenceEquals(layer!.ActiveClip, patch.Clip) &&
                layer.PlaybackRevision == patch.Revision)
                continue;
            ReleasePatchInputs(patch);
            _patches.Remove(id);
        }
        if (project.Mode != SetMode.Vj) return;
        foreach (var layer in project.Layers)
        {
            if (layer.ActiveClip is not { Kind: SourceKind.Patch, Patch: { } graph } clip || _patches.ContainsKey(layer.Id)) continue;
            var patch = new PatchPlayback(layer, clip);
            _patches.Add(layer.Id, patch);
            try
            {
                var resources = project.Resources.ToDictionary(resource => resource.Id);
                patch.Plan = graph.Compile(resources);
                // Every input in this launch uses the same full-loop clock and quality.
                var inputs = patch.Plan.Steps.Select(step => step.Node).Where(node => node.Kind == PatchNodeKind.Input)
                    .GroupBy(node => (node.ResourceId, node.Generator))
                    .Select(group => (Nodes: group, Clip: group.Key.ResourceId is { } resource
                        ? resources[resource].CreateClip()
                        : new ClipDefinition { Kind = SourceKind.Generator, Source = group.Key.Generator!, Name = group.Key.Generator! }))
                    .ToArray();
                var files = inputs.Count(input => input.Clip.Kind.IsFileBacked());
                if (files > 0)
                {
                    if (FfmpegPath is null) throw new InvalidDataException("FFmpeg is missing.");
                    if (inputs.FirstOrDefault(input => input.Clip.Kind.IsFileBacked() && !File.Exists(input.Clip.Source)).Clip is { } missing)
                        throw new InvalidDataException($"Missing patch input · {missing.Name}");
                    if (PatchDecoderCount + files > MaximumPatchDecoders || RetiringCount + files > 16)
                        throw new InvalidDataException("Patch decoder limit reached. Stop another patch or allow cleanup, then launch again.");
                }
                var resolution = project.Resolution == MediaResolution.Preview360 ? MediaResolution.Preview360 : MediaResolution.HD720;
                foreach (var (nodes, clipSource) in inputs)
                {
                    var decoder = clipSource.Kind.IsFileBacked() ? Create(clipSource, resolution, paused: true, textures: false) : null;
                    var input = new PatchMediaInput(clipSource, decoder);
                    patch.Sources.Add(input);
                    foreach (var node in nodes) patch.Inputs.Add(node.Id, input);
                }
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                FailPatch(patch, error.Message);
            }
        }
        AdvancePatches();
    }

    private void AdvancePatches()
    {
        foreach (var patch in _patches.Values)
        {
            if (patch.Error is not null) continue;
            var waiting = false;
            foreach (var input in patch.Sources)
            {
                if (input.Decoder is not { } decoder) continue;
                if (decoder.Error is { } error)
                {
                    FailPatch(patch, $"{input.Clip.Name} · {error}");
                    break;
                }
                waiting |= decoder.Frame.Version == 0;
            }
            if (patch.Error is not null) continue;
            if (waiting)
            {
                if (Stopwatch.GetElapsedTime(patch.Requested) > TimeSpan.FromSeconds(15))
                    FailPatch(patch, "Patch inputs did not become ready. Check the media and launch again.");
                continue;
            }
            patch.StartSeconds ??= patch.Layer.TimeSeconds;
            foreach (var input in patch.Sources) input.Decoder?.SetPaused(patch.Layer.HoldsFrame);
        }
    }

    private void FailPatch(PatchPlayback patch, string error)
    {
        patch.Error = error;
        ReleasePatchInputs(patch);
    }

    private void ReleasePatchInputs(PatchPlayback patch)
    {
        foreach (var input in patch.Sources)
            if (input.Decoder is { } decoder) Retire(decoder, patch.Layer.Id);
        patch.Inputs.Clear();
        patch.Sources.Clear();
    }

    private void ClearPatches()
    {
        foreach (var patch in _patches.Values) ReleasePatchInputs(patch);
        _patches.Clear();
    }
}

public sealed class PatchPlayback
{
    internal PatchPlayback(LayerState layer, ClipDefinition clip)
    {
        Layer = layer;
        Clip = clip;
        Revision = layer.PlaybackRevision;
    }

    internal LayerState Layer { get; }
    internal ClipDefinition Clip { get; }
    internal long Revision { get; }
    internal long Requested { get; } = Stopwatch.GetTimestamp();
    internal double? StartSeconds { get; set; }
    internal Dictionary<Guid, PatchMediaInput> Inputs { get; } = [];
    internal List<PatchMediaInput> Sources { get; } = [];
    public PatchPlan? Plan { get; internal set; }
    public string? Error { get; internal set; }
    public bool IsReady => StartSeconds.HasValue && Error is null;
    public double Seconds => Math.Max(0, Layer.TimeSeconds - StartSeconds.GetValueOrDefault());
    public PatchMediaInput Input(Guid id) => Inputs[id];
}

public sealed record PatchMediaInput(ClipDefinition Clip, FfmpegFrameSource? Decoder)
{
    public VideoFrame? Frame => Decoder?.Frame;
}
