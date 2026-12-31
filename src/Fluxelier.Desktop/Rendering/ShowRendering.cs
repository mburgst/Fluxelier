using Silk.NET.OpenGL;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

internal sealed record StillCueLayer(VideoFrame? Frame, double Seconds);
internal sealed record StillCueScene(PerformanceFrame Performance, double Beat, IReadOnlyDictionary<Guid, StillCueLayer> Layers);

public sealed partial class MixerSurface
{
    // 4 = outgoing layer over the unchanged backdrop; 5/6 = complete A/B buses.
    private readonly (uint Fbo,uint Texture)[] _showTargets=new (uint,uint)[3];
    private int _showWidth,_showHeight;
    private bool _showTargetsUsed;
    private bool _suppressCapture;
    internal int ShowTargetAllocationCount { get; private set; }
    internal int ResidentShowTargets=>_showTargets.Count(t=>t.Texture!=0);
    private (uint Fbo,uint Texture) Target(int index)=>index<4 ? _targets[index] :
        index<PatchTargetOffset ? _showTargets[index-4] :
        index<GroupTargetOffset ? _patchTargets[index-PatchTargetOffset] : _groupTargets[index-GroupTargetOffset];
    private int RenderShow()
    {
        var show = engine.Project.Show;
        // Program with alpha keeps the same RGB over black, but starts coverage at zero.
        // Optimized media paths below bake an opaque backdrop into their result.
        var needsBlackBackdrop = !_recordingAlpha;
        if (_recordingAlpha && !show.CrossfadeEnabled) BindTarget(2, true, 0);
        if (engine.Project.Mode == SetMode.Presentation)
        {
            var feed = ActivePlaylistFeed is { } id ? engine.Find(id) : null;
            var result = feed is null ? 2 : RenderShowLayer(feed, 2, ref needsBlackBackdrop);
            if (needsBlackBackdrop) BindTarget(result, true, 1);
            return result;
        }
        if (!_recordingAlpha && !show.CrossfadeEnabled && engine.Project.LayerGroups.Count == 0 && TryRenderBatchedVideoLayers(out var batched))
        {
            return batched;
        }
        var composition = 2;
        if (show.CrossfadeEnabled)
        {
            EnsureShowTargets();
            needsBlackBackdrop = false;
            RenderMixGroup(show.A, 5, _groupASources);
            RenderMixGroup(show.B, 6, _groupBSources);
            var position = _performance.Read(new(ControlAction.Crossfade), show.Crossfade);
            MixTargets(5, 6, 2, show.Mix.Shape(position), show.Mix.Style, added: show.Mix.Curve == CrossfadeCurve.Full);
        }
        composition = RenderLayerBranch(null, null, composition, ref needsBlackBackdrop);
        if (needsBlackBackdrop) BindTarget(composition, true, 1);
        return composition;
    }

    private void RenderMixGroup(MixGroup group, int destination, CompositeSources sources)
    {
        BindTarget(2, true, 0);
        var composition = 2;
        var needsBlackBackdrop = false;
        var applyEffects = group.Effects.Count > 0 && (group.EffectsEnabled || _effectCapture is not null);
        if (applyEffects)
        {
            sources.BeginFrame();
            _activeGroupSources = sources;
        }
        else sources.Clear();
        try
        {
            composition = RenderLayerBranch(group.Id, null, composition, ref needsBlackBackdrop);
        }
        finally { _activeGroupSources = null; }
        if (applyEffects)
        {
            var input = sources.Finish(group.Id);
            if (!input.EmptyComposite)
                composition = ApplyChain(composition, group.Effects, clock.Elapsed.TotalSeconds, group.EffectsEnabled, input);
        }
        MixTargets(composition, composition, destination, 0);
    }

    private int RenderShowLayer(LayerState layer, int backdrop, ref bool needsBlackBackdrop)
    {
        if(!IncludesLayer(layer))return backdrop;
        var opacity=_performance.ReadOpacity(layer);
        if(engine.Project.Hides(layer) || opacity<=0 || layer.ActiveClip is not { } clip)return backdrop;
        var transition = layer.Transition;
        var now = transition is null ? 0 : engine.Transport.ReadTime().Seconds;
        var progress=transition?.Progress(now) ?? 1;
        var fading=transition is not null && progress<1;
        var still = StillScene?.Layers.GetValueOrDefault(layer.Id);
        var frame = still?.Frame ?? media?.FrameFor(layer.Id);
        var presentation = engine.Project.Mode == SetMode.Presentation;
        var canComposite = !_recordingAlpha && (presentation || _groupDepth == 0 && !engine.Project.Show.CrossfadeEnabled);
        if (!fading && canComposite && TryCompositeMedia(layer, clip, frame, backdrop, opacity, ref needsBlackBackdrop, out var composited))
            return composited;
        if (needsBlackBackdrop)
        {
            BindTarget(backdrop, true, 1);
            needsBlackBackdrop = false;
        }
        // A moving picture leaves the layers below it in place. Only the layer itself is drawn at another position.
        var moving = fading && !presentation && TransitionCatalog.Moves(transition!.Style);
        var (oldPlace, newPlace) = moving ? TransitionCatalog.Place(transition!.Style, progress) : (PicturePlacement.Full, PicturePlacement.Full);
        var treating = fading && !presentation && TransitionCatalog.Treats(transition!.Style);
        if (fading && canComposite && !moving && !treating && TryCompositeMediaFade(layer, clip, frame, transition!, progress, backdrop, opacity, out var blended))
            return blended;
        var alternate = backdrop == 2 ? 3 : 2;
        var outgoingTarget = presentation ? alternate : 4;
        var oldRendered=false;
        if(fading) {
            if (!presentation) EnsureShowTargets();
            _suppressCapture=true;
            try {
                if(RenderSource(transition!.Clip,media?.OutgoingFrameFor(layer.Id),transition.Id,transition.Time(now),layer,below:backdrop) is { } old) {
                    BlendLayer(old,backdrop,outgoingTarget,transition.Clip.Blend,opacity,oldPlace,treating ? (transition.Style,progress,0) : null); oldRendered=true;
                }
            } finally { _suppressCapture=false; }
        }
        var source = clip.Kind == SourceKind.Patch ? RenderPatch(layer, clip) :
            RenderSource(clip,frame,layer.Id,still?.Seconds ?? layer.TimeSeconds,layer,below:backdrop);
        if(source is not { } incoming) {
            if (oldRendered && presentation) return outgoingTarget;
            if(oldRendered)MixTargets(4,4,backdrop,0);
            return backdrop;
        }
        // An independent feed can keep the outgoing image in the alternate composition target.
        // The incoming source and its FX use 0/1, so the unused one can hold the incoming blend.
        var destination = presentation && oldRendered ? (incoming == 0 ? 1 : 0) : alternate;
        BlendLayer(incoming,moving && oldRendered ? outgoingTarget : backdrop,destination,clip.Blend,opacity,newPlace,treating && oldRendered ? (transition!.Style,progress,1) : null);
        if(!oldRendered || moving)return destination;
        MixTargets(outgoingTarget,destination,backdrop,progress,transition!.Style,treated: treating); return backdrop;
    }
    private SourceView FramedView(ClipFraming? framing, VideoFrame? frame, double seconds)
    {
        if (framing is null || frame is null) return SourceView.Whole;
        var (width, height) = frame.OriginalSize ?? (frame.Width, frame.Height);
        var scaledWidth = width * framing.Scale;
        var scaledHeight = height * framing.Scale;
        var (canvasWidth, canvasHeight) = _outputConfig.FramingCanvasSize;
        if (framing.Travel is { } move)
        {
            var geometry = new CameraGeometry((double)width / height, (double)canvasWidth / canvasHeight);
            var crop = geometry.At(move, seconds);
            return new(new((float)crop.Width, (float)crop.Height, (float)(crop.X + crop.Width / 2), (float)(crop.Y + crop.Height / 2)));
        }
        var left = (canvasWidth - scaledWidth) / 2;
        var top = (canvasHeight - scaledHeight) / 2;
        if (framing.Scale == 1) { left = Math.Floor(left); top = Math.Floor(top); }
        return new(new((float)(canvasWidth / scaledWidth), (float)(canvasHeight / scaledHeight),
            (float)((canvasWidth * .5 - left - framing.X) / scaledWidth),
            (float)((canvasHeight * .5 - top - framing.Y) / scaledHeight)));
    }

    private void BindSourceView(GpuProgram program, SourceView view)
    {
        _gl!.Uniform4(program.Uniform("uSourceView"), view.Area.X, view.Area.Y, view.Area.Z, view.Area.W);
        _gl.Uniform1(program.Uniform("uSourceYCoCg"), view.YCoCg ? 1 : 0);
        _gl.Uniform1(program.Uniform("uSourceFine"), view.Fine ? 1 : 0);
    }

    /// <param name="below">The composition that an adjustment clip takes as its picture.</param>
    private int? RenderSource(ClipDefinition clip,VideoFrame? frame,Guid textureId,double seconds,LayerState layer, bool patchInput = false, int? below = null)
    {
        var program=ProgramFor(clip); if(program is null)return null;
        if(clip.Kind is SourceKind.Image or SourceKind.Video or SourceKind.Gif or SourceKind.LiveCapture or SourceKind.Spout &&
            (frame is null || frame.Version==0))return null;
        long frameVersion;
        EffectDefinition? assisted = null;
        HandLandmarkResult? hand = null;
        PersonMatte? person = null;
        Guid? personEffect = null;
        var sampledFrame = frame;
        if (clip.Framing is not null && frame is not null && Math.Max(frame.Width, frame.Height) > _maxTextureSize)
        {
            Report(new InvalidOperationException($"{clip.Name}: original size exceeds this GPU's {_maxTextureSize} px texture limit."));
            return null;
        }
        var view = FramedView(clip.Framing, frame, seconds);
        SourceDetailInput? sourceDetail = null;
        var useSourceDetail = (clip.Framing is not null || engine.Project.Resolution == MediaResolution.UltraHD2160) &&
            clip.Kind is (SourceKind.Image or SourceKind.Video or SourceKind.Gif) && clip.EffectsEnabled &&
            clip.Effects.Any(effect => effect.Kind == EffectKind.Transform && effect.Enabled);
        var needsClear = clip.Kind is SourceKind.Shader or SourceKind.Generator || clip.Kind.IsLiveInput();
        BindTarget(0, needsClear); _gl!.Disable(EnableCap.Blend);
        if (!patchInput && HandCutoutEffect.Find(clip, layer) is { } handCutout)
        {
            frameVersion = RenderHandSource(textureId, frame!, _performance.Resolve(handCutout), layer.HoldsFrame);
        }
        else if (below is { } composition && GeneratorCatalog.IsAdjustment(clip))
        {
            MixTargets(composition, composition, 0, 0);
            frameVersion = 0;
        }
        else if (!patchInput && frame is { Format: not FrameFormat.Rgba })
        {
            // The upload settles what the texture holds. The decoder can go back to ordinary pixels at any time.
            frameVersion = Upload(textureId, frame);
            var texture = _textures[textureId];
            view = FittedView(texture);
            program = CachedProgram("media:native", static es => ShaderLibrary.Fragment(es, ShaderLibrary.NativeMedia));
            Use(program, seconds);
            BindSourceView(program, view);
            if (useSourceDetail) sourceDetail = new(texture.Texture, view);
            Draw();
        }
        else
        {
            Use(program,seconds); BindShaderChannels(clip,program);
            if (clip.Framing is not null) BindSourceView(program, view);
            BindGeneratorInputs(clip,program,textureId,_frameBeat,seconds);
            if(_outputConfig.Enabled && clip.Kind is SourceKind.Generator or SourceKind.Shader)
                _gl.Uniform3(program.Uniform("iResolution"),(float)_outputConfig.CanvasWidth,(float)_outputConfig.CanvasHeight,1f);
            if (!patchInput && HandCutoutEffect.FindAssisted(clip, layer) is { } stage)
            {
                assisted = _performance.Resolve(stage);
                if (assisted.Mix > 0 && assisted.Amount > 0 && !engine.Project.Blackout)
                {
                    var sample = UploadHandSample(textureId, frame!, layer.HoldsFrame, requireHand: false);
                    sampledFrame = sample.Frame ?? frame;
                    hand = sample.Hand;
                    frameVersion = sample.Frame is null ? Upload(textureId, frame!) : sample.Version;
                }
                else frameVersion = Upload(textureId, frame!);
            }
            else if (frame is not null && textureId == layer.Id && media?.LoopFor(layer.Id) is null &&
                !engine.Project.Blackout && media?.PersonFrameFor(frame) is { } personSample &&
                MediaPool.PersonMatteEffectFor(clip, layer, _performance)?.Id == personSample.EffectId)
            {
                var sample = UploadPersonSample(textureId, frame, personSample, layer.HoldsFrame);
                frameVersion = sample.Version;
                person = sample.Mask;
                personEffect = personSample.EffectId;
            }
            else if (!patchInput && frame is not null && clip.Kind == SourceKind.Video && engine.Project.Mode == SetMode.Vj && MediaSharing is not null)
            {
                var texture = BindMediaTexture(textureId, clip.Kind, frame, packedWhenExact: false);
                frameVersion = texture.Version;
                if (useSourceDetail) sourceDetail = new(texture.Name, view);
            }
            else if (frame is not null && clip.Kind is not (SourceKind.Generator or SourceKind.Shader))
            {
                // A decoder may publish during this callback. All uses of this patch source
                // sample the texture chosen on its first visit in this evaluation.
                if (patchInput && !_sampledPatchInputs.Add(textureId))
                {
                    var sampled = _textures[textureId];
                    BindInput(sampled.Texture);
                    frameVersion = sampled.Version;
                }
                else frameVersion = Upload(textureId, frame);
                if (useSourceDetail) sourceDetail = new(_textures[textureId].Texture, view);
            }
            else frameVersion = 0;
            Draw();
        }
        if (patchInput) return 0;
        if (clip.Kind == SourceKind.Video && textureId == layer.Id)
            BenchmarkSamples?.SampleSource(layer.Id, sampledFrame!, frameVersion);
        var source=0;
        if(textureId==layer.Id && media?.LoopFor(layer.Id) is { } loop) {
            // Blend the raw media before Clip/Layer FX. No extra full-size scratch target.
            if(!_programs.TryGetValue("show:loop",out var mix))_programs["show:loop"]=mix=Compile(ShaderLibrary.Header(_es)+ShaderLibrary.SourceView+"\n"+"""
                in vec2 vUv;
                out vec4 outputColor;
                uniform sampler2D uTexture;
                uniform sampler2D uHead;
                uniform float uAmount;
                void main() {
                    vec4 head=readSource(uHead,vUv);
                    head.rgb*=head.a;
                    outputColor=mix(texture(uTexture,vUv),head,uAmount);
                }
                """);
            uint head;
            var headView = view;
            if (loop.Frame.Format != FrameFormat.Rgba)
            {
                Upload(loop.TextureId, loop.Frame);
                head = _textures[loop.TextureId].Texture;
                headView = FittedView(_textures[loop.TextureId]);
            }
            else head = BindMediaTexture(loop.TextureId, clip.Kind, loop.Frame, packedWhenExact: false).Name;
            if (sourceDetail is { } detail)
                sourceDetail = headView == view ? detail with { LoopHead = head, LoopMix = (float)loop.Amount } : null;
            BindTarget(1); Use(mix,seconds); BindInput(_targets[0].Texture);
            BindSourceView(mix, headView);
            _gl.ActiveTexture(TextureUnit.Texture1); _gl.BindTexture(TextureTarget.Texture2D,head);
            _gl.Uniform1(mix.Uniform("uHead"),1); _gl.Uniform1(mix.Uniform("uAmount"),(float)loop.Amount); Draw(); source=1;
        }
        var revision = textureId == layer.Id ? layer.PlaybackRevision : layer.Transition?.Revision ?? layer.PlaybackRevision;
        var correction = clip.Kind == SourceKind.LiveCapture ? engine.Project.LiveInputCorrections.GetValueOrDefault(clip.Source) : default;
        var input = new TemporalInput(textureId, layer.Id, clip, clip.Source, clip.Playback, revision, sampledFrame, program,
            frameVersion, layer.HoldsFrame, assisted?.Id, hand, personEffect, person, correction,
            textureId == layer.Id ? layer.MediaSeekRevision(frameVersion) : 0, Framing: clip.Framing);
        if (_trackMasterTemporalSources) _masterSources.Add(input);
        AddGroupInput(input);
        if (assisted is { Mix: > 0 })
        {
            if (!_suppressCapture) CaptureEffectInput(source, assisted);
            source = ApplyTemporalEffect(source, assisted, seconds, input with { CameraCorrection = default });
        }
        if (correction != default) source = ApplyCameraColorCorrection(source, correction);
        var sourceSeconds = clip.Automation is null || engine.Project.Mode != SetMode.Vj ? null : ClipPlayback.Supports(clip.Kind)
            ? media?.SourceSeconds(layer.Id,textureId!=layer.Id) : seconds;
        var result=ApplyChain(source,clip.Effects,seconds,clip.EffectsEnabled,input,clip.Automation,sourceSeconds,sourceDetail);
        return ApplyChain(result,layer.Effects,seconds,layer.EffectsEnabled,input);
    }
    /// <param name="treatment">Style, progress and side of a transition that changes the picture of the layer, not what lies below it.</param>
    private void BlendLayer(int source,int backdrop,int destination,BlendMode mode,double opacity,PicturePlacement placement,
        (TransitionStyle Style, double Progress, int Side)? treatment = null)
    {
        opacity *= placement.Opacity;
        var moved = placement.IsMoved;
        var key=treatment is { } treat ? $"treated:{treat.Style}:"+BlendProgramKeys[mode] : moved ? "placed:"+BlendProgramKeys[mode] : BlendProgramKeys[mode];
        var coverage = _recordingAlpha && _groupDepth == 0;
        if (_groupDepth > 0) key = "isolated:" + key;
        else if (coverage) key = "coverage:" + key;
        if (!_programs.TryGetValue(key, out var blend)) _programs[key] = blend = Compile(BlendShaders.Fragment(_es, mode,
            preserveAlpha: _groupDepth > 0, placed: moved, treated: treatment?.Style, coverage: coverage));
        BindTarget(destination); _gl!.Disable(EnableCap.Blend); Use(blend,0); BindInput(Target(source).Texture);
        _gl.ActiveTexture(TextureUnit.Texture1); _gl.BindTexture(TextureTarget.Texture2D,Target(backdrop).Texture);
        _gl.Uniform1(blend.Uniform("uBackdrop"),1); _gl.Uniform1(blend.Uniform("uOpacity"),(float)opacity);
        if (treatment is { } run)
        {
            _gl.Uniform1(blend.Uniform("uAmount"), (float)run.Progress);
            _gl.Uniform1(blend.Uniform("uSide"), (float)run.Side);
        }
        else if (moved) SetPlacement(blend, "uPlace", placement);
        Draw();
    }
    /// <param name="added">In the middle of a dissolve both pictures have their full brightness.</param>
    /// <param name="treated">The style has already changed both pictures.</param>
    private void MixTargets(int a,int b,int destination,double amount,TransitionStyle style = TransitionStyle.Dissolve,bool added = false,bool treated = false)
    {
        var styled = engine.Project.Mode == SetMode.Presentation || style != TransitionStyle.Dissolve;
        var mix = TransitionCatalog.Treats(style) && !treated ? TreatedMixProgram(style) : styled ? PlaylistMixProgram() : ShowDissolveProgram();
        BindTarget(destination); _gl!.Disable(EnableCap.Blend); Use(mix,0); BindInput(Target(a).Texture);
        _gl.ActiveTexture(TextureUnit.Texture1); _gl.BindTexture(TextureTarget.Texture2D,Target(b).Texture);
        _gl.Uniform1(mix.Uniform("uSecond"),1);
        if (styled) SetTransition(mix, style, amount);
        else
        {
            var (first, second) = added ? (Math.Min(1, 2 - 2 * amount), Math.Min(1, 2 * amount)) : (1 - amount, amount);
            _gl.Uniform1(mix.Uniform("uFirst"), (float)first);
            _gl.Uniform1(mix.Uniform("uAmount"), (float)second);
        }
        Draw();
    }
    private static string TreatedMixKey(TransitionStyle style) => "show:treated:" + style;
    private GpuProgram TreatedMixProgram(TransitionStyle style)
    {
        var key = TreatedMixKey(style);
        if (!_programs.TryGetValue(key, out var mix)) _programs[key] = mix = Compile(TransitionShaders.TreatedMix(_es, style));
        return mix;
    }
    private void SetTransition(GpuProgram program, TransitionStyle style, double progress)
    {
        _gl!.Uniform1(program.Uniform("uStyle"), (int)style);
        _gl.Uniform1(program.Uniform("uAmount"), (float)(style == TransitionStyle.Push ? TransitionCatalog.Ease(progress) : progress));
        if (!TransitionCatalog.Moves(style)) return;
        var (old, incoming) = TransitionCatalog.Place(style, progress);
        SetPlacement(program, "uOldPlace", old);
        SetPlacement(program, "uNewPlace", incoming);
    }
    private void SetPlacement(GpuProgram program, string uniform, PicturePlacement place) =>
        _gl!.Uniform4(program.Uniform(uniform), (float)place.Scale, (float)place.X, (float)place.Y, (float)place.Opacity);
    private GpuProgram ShowDissolveProgram()
    {
        const string key = "show:dissolve";
        if (!_programs.TryGetValue(key, out var mix))
            _programs[key] = mix = Compile(ShaderLibrary.Header(_es) + """
                in vec2 vUv;
                out vec4 outputColor;
                uniform sampler2D uTexture;
                uniform sampler2D uSecond;
                uniform float uFirst;
                uniform float uAmount;
                void main() { outputColor=min(texture(uTexture,vUv)*uFirst+texture(uSecond,vUv)*uAmount,vec4(1.0)); }
                """);
        return mix;
    }
    private void EnsureShowTargets()
    {
        _showTargetsUsed=true;
        if(_showWidth==_width && _showHeight==_height)return;
        ReleaseShowTargets();
        try {
            for(var i=0;i<_showTargets.Length;i++) {
                _showTargets[i]=(_gl!.GenFramebuffer(),_gl.GenTexture());
                AttachColorStorage(_showTargets[i],_width,_height,"Show framebuffer is incomplete.");
            }
            _showWidth=_width; _showHeight=_height; ShowTargetAllocationCount++;
        } catch { ReleaseShowTargets(); throw; }
    }
    private void ReleaseShowTargets()
    {
        if(_gl is not null)foreach(var target in _showTargets)DeleteTarget(target);
        Array.Clear(_showTargets); _showWidth=_showHeight=0;
    }
}
