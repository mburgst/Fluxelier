using System.Collections.Immutable;
using Silk.NET.OpenGL;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

internal sealed class PatchPreviewSignal(PatchPlayback playback, Guid nodeId, PatchPlan plan)
{
    public PatchPlayback Playback { get; } = playback;
    public Guid NodeId { get; } = nodeId;
    public ImmutableArray<PatchStep> Steps { get; } = UpstreamSteps(plan, nodeId);

    private static ImmutableArray<PatchStep> UpstreamSteps(PatchPlan plan, Guid nodeId)
    {
        var needed = new HashSet<Guid> { nodeId };
        // The compiled plan places every source before its consumers.
        for (var index = plan.Steps.Length - 1; index >= 0; index--)
        {
            var node = plan.Steps[index].Node;
            if (!needed.Contains(node.Id)) continue;
            foreach (var pin in node.Inputs)
                if (pin.From is { } source) needed.Add(source);
        }
        return [.. plan.Steps.Where(step => needed.Contains(step.Node.Id))];
    }
}

public sealed partial class MixerSurface
{
    private const int PatchTargetOffset = 7;
    private readonly (uint Fbo, uint Texture)[] _patchTargets = new (uint, uint)[NodePatch.MaximumTargets];
    private readonly HashSet<Guid> _sampledPatchInputs = [];
    private int _patchTargetsUsed;
    internal int LastPatchCopies { get; private set; }
    internal int ResidentPatchTargets => _patchTargets.Count(target => target.Texture != 0);
    internal PatchPreviewSignal? PreviewSignal { get; set; }

    private int? RenderPatch(LayerState layer, ClipDefinition clip)
    {
        if (engine.Project.Blackout || media?.PatchFor(layer.Id) is not { IsReady: true, Plan: { } plan } patch) return null;
        var monitor = PreviewSignal is { } signal && ReferenceEquals(signal.Playback, patch) ? signal : null;
        EnsurePatchTargets(plan.TargetCount);
        _sampledPatchInputs.Clear();
        var seconds = patch.Seconds;
        var scope = new TemporalInput(layer.Id, layer.Id, clip, clip.Source, null, layer.PlaybackRevision, null, null,
            Paused: layer.HoldsFrame);
        var working = 0;
        var previousTarget = PatchPlan.WorkingImage;
        foreach (var step in monitor?.Steps ?? plan.Steps)
        {
            switch (step.Node.Kind)
            {
                case PatchNodeKind.Input:
                    var input = patch.Input(step.Node.Id);
                    if (RenderSource(input.Clip, input.Frame, input.Clip.Id, seconds, layer, patchInput: true) is not { } source)
                        return null;
                    working = source;
                    break;
                case PatchNodeKind.Effect:
                    working = ReadPatchInput(step.Inputs[0], working, previousTarget);
                    working = ApplyChain(working, step.Effects, seconds, true, scope with { Branch = step.Node.Id });
                    break;
                case PatchNodeKind.Mix:
                    working = MixPatchInputs(step);
                    break;
                case PatchNodeKind.Output:
                    working = ReadPatchInput(step.Inputs[0], working, previousTarget);
                    if (_trackMasterTemporalSources) _masterSources.Add(scope);
                    AddGroupInput(scope);
                    var effected = ApplyChain(working, clip.Effects, seconds, clip.EffectsEnabled, scope, clip.Automation, seconds);
                    return ApplyChain(effected, layer.Effects, seconds, layer.EffectsEnabled, scope);
                default:
                    throw new InvalidOperationException("Unsupported node in the patch render plan.");
            }
            // The editor can display this exact step before its consumers apply their mix levels or effects.
            if (monitor is not null && step.Node.Id == monitor.NodeId) return working;
            if (step.Target != PatchPlan.WorkingImage)
                CopyPatchTarget(working, PatchTargetOffset + step.Target);
            previousTarget = step.Target;
        }
        return null;
    }

    private int ReadPatchInput(PatchStepInput pin, int working, int previousTarget)
    {
        if (pin.Target == PatchPlan.WorkingImage || pin.Target == previousTarget) return working;
        CopyPatchTarget(PatchTargetOffset + pin.Target, 0);
        return 0;
    }

    private int MixPatchInputs(PatchStep step)
    {
        BindTarget(0, clear: true);
        var current = 0;
        _gl!.Disable(EnableCap.Blend);
        var mode = step.Node.Blend;
        var needsBase = BlendCatalog.IsMatte(mode);
        foreach (var pin in step.Inputs)
        {
            if (pin.Level == 0) continue;
            // A matte needs a picture to cut. The first active input provides it.
            var operation = needsBase ? BlendMode.Normal : mode;
            needsBase = false;
            var key = PatchMixProgramKeys[operation];
            if (!_programs.TryGetValue(key, out var blend))
                _programs[key] = blend = Compile(BlendShaders.Fragment(_es, operation, preserveAlpha: true));
            var destination = 1 - current;
            BindTarget(destination);
            Use(blend, 0);
            BindInput(_patchTargets[pin.Target].Texture);
            _gl.ActiveTexture(TextureUnit.Texture1);
            _gl.BindTexture(TextureTarget.Texture2D, Target(current).Texture);
            _gl.Uniform1(blend.Uniform("uBackdrop"), 1);
            _gl.Uniform1(blend.Uniform("uOpacity"), (float)pin.Level);
            Draw();
            current = destination;
        }
        return current;
    }

    private void CopyPatchTarget(int source, int destination)
    {
        var copy = CachedProgram("sampling:copy", EffectShaders.Copy);
        BindTarget(destination);
        _gl!.Disable(EnableCap.Blend);
        Use(copy, 0);
        BindInput(Target(source).Texture);
        _gl.Uniform1(copy.Uniform("uOpacity"), 1f);
        Draw();
        LastPatchCopies++;
    }

    private void EnsurePatchTargets(int count)
    {
        _patchTargetsUsed = Math.Max(_patchTargetsUsed, count);
        var gl = _gl!;
        for (var index = 0; index < count; index++)
        {
            if (_patchTargets[index].Texture != 0) continue;
            var target = _patchTargets[index] = (gl.GenFramebuffer(), gl.GenTexture());
            try
            {
                AttachColorStorage(target, _width, _height, "Patch framebuffer is incomplete.");
            }
            catch
            {
                ReleasePatchTargets();
                throw;
            }
        }
    }

    private void ReleasePatchTargets(int keep = 0)
    {
        for (var index = keep; index < _patchTargets.Length; index++)
        {
            DeleteTarget(_patchTargets[index]);
            _patchTargets[index] = default;
        }
    }
}
