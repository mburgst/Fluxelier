using Silk.NET.OpenGL;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private const string PresentationMediaFadeKey = "presentation:media-fade";
    private readonly record struct MediaTexture(uint Name, long Version, bool Packed);
    private static readonly Dictionary<EffectKind, string> MediaCompositeKeys = Enum.GetValues<EffectKind>()
        .Where(EffectShaders.SupportsMediaComposite).ToDictionary(kind => kind, kind => "media:composite:" + kind);
    private static readonly Dictionary<EffectKind, string> MediaOnBlackKeys = Enum.GetValues<EffectKind>()
        .Where(EffectShaders.SupportsMediaComposite).ToDictionary(kind => kind, kind => "media:on-black:" + kind);

    private bool TryCompositeMedia(LayerState layer, ClipDefinition clip, VideoFrame? frame,
        int backdrop, double opacity, ref bool needsBlackBackdrop, out int destination)
    {
        destination = backdrop;
        if (frame is { Format: not FrameFormat.Rgba } || !TryFindMediaCompositeStage(layer, clip, out var stage)) return false;
        if (frame is null || frame.Version == 0) return true;
        destination = needsBlackBackdrop ? backdrop : backdrop == 2 ? 3 : 2;
        CompositeMedia(layer.Id, clip.Kind, frame, backdrop, destination, opacity, stage,
            onBlack: needsBlackBackdrop, uploadScope: ReadUploadScope(layer, clip));
        needsBlackBackdrop = false;
        return true;
    }

    private VideoUploadScope? ReadUploadScope(LayerState layer, ClipDefinition clip) =>
        _paceSharedUploads && clip.Kind == SourceKind.Video && !layer.HoldsFrame && layer.SharedMediaTime is null &&
        layer.Transition is null && clip.Playback is { Mode: ClipPlayMode.Loop, InSeconds: 0, OutSeconds: null }
            ? new(layer.Id, layer.PlaybackRevision, clip.Playback) : null;

    private bool TryCompositeMediaFade(LayerState layer, ClipDefinition clip, VideoFrame? frame,
        ClipTransition transition, double progress, int backdrop, double opacity, out int destination)
    {
        destination = backdrop;
        if (!TryFindMediaCompositeStage(layer, transition.Clip, out var outgoingStage) ||
            !TryFindMediaCompositeStage(layer, clip, out var incomingStage)) return false;

        var outgoing = media?.OutgoingFrameFor(layer.Id);
        if (frame is { Format: not FrameFormat.Rgba } || outgoing is { Format: not FrameFormat.Rgba }) return false;
        var hasOutgoing = outgoing is { Version: > 0 };
        var hasIncoming = frame is { Version: > 0 };
        if (!hasOutgoing && !hasIncoming) return true;
        var alternate = backdrop == 2 ? 3 : 2;
        if (hasOutgoing) TransferOutgoingTexture(layer.Id, transition.Id, outgoing!);
        var feed = engine.Project.Mode == SetMode.Presentation;
        if (hasOutgoing && hasIncoming && feed && !TransitionCatalog.Treats(transition.Style) &&
            outgoingStage is null && incomingStage is null)
        {
            CompositePresentationFade(layer.Id, clip.Kind, frame!, transition, outgoing!, backdrop, progress, opacity);
            return true;
        }
        // A feed is a single layer over black. A treatment needs both pictures separately
        // but can use the same media shader and textures that draw the steady slides.
        if (hasOutgoing)
        {
            CompositeMedia(transition.Id, transition.Clip.Kind, outgoing!, backdrop, hasIncoming ? 0 : alternate,
                opacity, outgoingStage, sample: false, onBlack: feed);
        }
        if (hasIncoming) CompositeMedia(layer.Id, clip.Kind, frame!, backdrop, alternate, opacity, incomingStage, onBlack: feed);
        if (hasOutgoing && hasIncoming) MixTargets(0, alternate, backdrop, progress, transition.Style);
        else destination = alternate;
        return true;
    }

    private void TransferOutgoingTexture(Guid layer, Guid transition, VideoFrame outgoing)
    {
        if (_textures.ContainsKey(transition) || !_textures.TryGetValue(layer, out var texture) ||
            !ReferenceEquals(texture.Frame, outgoing)) return;
        _textures.Remove(layer);
        _textures.Add(transition, texture);
    }

    private bool TryFindMediaCompositeStage(LayerState layer, ClipDefinition clip, out EffectDefinition? stage)
    {
        stage = null;
        if (clip.Framing is not null || clip.Blend != BlendMode.Normal || clip.Kind is not (SourceKind.Video or SourceKind.Gif or SourceKind.Image) ||
            (engine.Project.Mode == SetMode.Vj && (clip.Playback.LoopFadeSeconds != 0 || clip.Automation is not null)) ||
            _effectCapture is not null || _trackMasterTemporalSources)
            return false;
        return (!clip.EffectsEnabled || FindPointEffect(clip.Effects, ref stage)) &&
            (!layer.EffectsEnabled || FindPointEffect(layer.Effects, ref stage));
    }

    private void CompositeMedia(Guid textureId, SourceKind kind, VideoFrame frame, int backdrop, int destination,
        double opacity, EffectDefinition? stage, bool sample = true, bool onBlack = false, VideoUploadScope? uploadScope = null)
    {
        var key = stage is null ? (onBlack ? "media:on-black" : "media:composite") :
            (onBlack ? MediaOnBlackKeys : MediaCompositeKeys)[stage.Kind];
        if (!_programs.TryGetValue(key, out var program))
            _programs[key] = program = Compile(EffectShaders.MediaComposite(_es, stage?.Kind, onBlack));
        BindTarget(destination);
        _gl!.Disable(EnableCap.Blend);
        Use(program, 0);
        var texture = BindMediaTexture(textureId, kind, frame, uploadScope: uploadScope);
        _gl.Uniform1(program.Uniform("uPackedRgb"), texture.Packed ? 1 : 0);
        if (!onBlack)
        {
            _gl.ActiveTexture(TextureUnit.Texture1);
            _gl.BindTexture(TextureTarget.Texture2D, Target(backdrop).Texture);
            _gl.Uniform1(program.Uniform("uBackdrop"), 1);
        }
        _gl.Uniform1(program.Uniform("uOpacity"), (float)opacity);
        if (stage is not null)
        {
            BindEffectParameters(program, stage);
            LastEffectPasses++;
        }
        Draw();
        if (sample && kind == SourceKind.Video) BenchmarkSamples?.SampleSource(textureId, frame, texture.Version);
    }

    private MediaTexture BindMediaTexture(Guid textureId, SourceKind kind, VideoFrame frame, bool packedWhenExact = true,
        VideoUploadScope? uploadScope = null, bool bindShared = true)
    {
        var video = kind == SourceKind.Video;
        var allowPacked = video && packedWhenExact && frame.Width == _width && frame.Height == _height;
        if (video && MediaSharing is { } sharing && sharing.TryUse(this, frame, allowPacked, BenchmarkSamples, out var shared, uploadScope))
        {
            if (bindShared) BindInput(shared.Texture);
            ReleaseSparePresentationTexture();
            if (_textures.Remove(textureId, out var obsolete)) ReleaseMediaTexture(obsolete);
            return new(shared.Texture, shared.Version, shared.Packed);
        }
        if (video) MediaSharing?.RecordFallbackRead();
        var version = Upload(textureId, frame, allowPacked, countLocalMedia: video);
        var local = _textures[textureId];
        return new(local.Texture, version, local.PackedRgb);
    }

    private GpuProgram PresentationMediaFadeProgram() =>
        CachedProgram(PresentationMediaFadeKey, EffectShaders.PresentationMediaFade);

    private void CompositePresentationFade(Guid layerId, SourceKind kind, VideoFrame incoming, ClipTransition transition,
        VideoFrame outgoing, int destination, double progress, double opacity)
    {
        var program = PresentationMediaFadeProgram();
        BindTarget(destination);
        _gl!.Disable(EnableCap.Blend);
        Use(program, 0);
        var first = BindMediaTexture(transition.Id, transition.Clip.Kind, outgoing);
        var second = BindMediaTexture(layerId, kind, incoming);
        BindInput(first.Name);
        _gl.ActiveTexture(TextureUnit.Texture1);
        _gl.BindTexture(TextureTarget.Texture2D, second.Name);
        _gl.Uniform1(program.Uniform("uSecond"), 1);
        _gl.Uniform1(program.Uniform("uFirstPacked"), first.Packed ? 1 : 0);
        _gl.Uniform1(program.Uniform("uSecondPacked"), second.Packed ? 1 : 0);
        SetTransition(program, transition.Style, progress);
        _gl.Uniform1(program.Uniform("uOpacity"), (float)opacity);
        Draw();
        if (kind == SourceKind.Video) BenchmarkSamples?.SampleSource(layerId, incoming, second.Version);
    }

    private bool FindPointEffect(List<EffectDefinition> chain, ref EffectDefinition? stage)
    {
        foreach (var original in chain)
        {
            if (!original.Enabled) continue;
            var effect = _performance.Resolve(original);
            if (!IsEffectActive(effect)) continue;
            if (effect.MixBlend != BlendMode.Normal || stage is not null || !EffectShaders.SupportsMediaComposite(effect.Kind)) return false;
            stage = effect;
        }
        return true;
    }
}
