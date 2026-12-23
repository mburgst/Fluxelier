using System.Diagnostics;
using System.Runtime.CompilerServices;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private const string PlaylistMixKey = "presentation:mix";
    private static readonly ConditionalWeakTable<MediaPool, PreparationPace> PreparationPaces = new();
    private readonly Guid _preparedPresentationTextureId = Guid.NewGuid();
    private PreparationPace? _presentationPace;
    private PreparedPresentation? _preparedPresentation;
    private bool _presentationWarmupFailed;

    private sealed record PreparedPresentation(MixerProject Project, Guid Feed, VideoFrame Frame);
    internal VideoFrame? WarmedPresentationFrame => _preparedPresentation?.Frame;

    private sealed class PreparationPace
    {
        private long _next;
        public bool TryTake()
        {
            var now = Stopwatch.GetTimestamp();
            var next = Volatile.Read(ref _next);
            return now >= next && Interlocked.CompareExchange(ref _next, now + Stopwatch.Frequency / 60, next) == next;
        }
    }

    private void PreparePresentationGraphics()
    {
        if (_presentationWarmupFailed || _preparedPresentation is not null || media is null ||
            ActivePlaylistFeed is not { } id || engine.Find(id) is not { ActiveClip: { } current, Transition: null, Muted: false } layer ||
            engine.Project.Blackout || media.PreparedPresentationFrame(id) is not { } prepared ||
            prepared.Clip.Framing is not null && Math.Max(prepared.Frame.Width, prepared.Frame.Height) > _maxTextureSize ||
            !(_presentationPace ??= PreparationPaces.GetValue(media, _ => new())).TryTake()) return;

        // One compile or texture upload per turn of the shared budget. A launch never needs this cache to be ready.
        try
        {
            var direct = TryFindMediaCompositeStage(layer, prepared.Clip, out var stage);
            var simpleFade = direct && stage is null &&
                TryFindMediaCompositeStage(layer, current, out var outgoingStage) && outgoingStage is null;
            var style = prepared.Clip.Slide?.Transition ?? layer.Playlist.Transition;
            var seconds = prepared.Clip.Slide?.TransitionSeconds ?? layer.Playlist.TransitionSeconds;
            var fadeProgramKey = simpleFade ? PresentationMediaFadeKey : PlaylistMixKey;
            if (style != PlaylistTransition.Cut && seconds > 0 && !_programs.ContainsKey(fadeProgramKey))
            {
                if (simpleFade) PresentationMediaFadeProgram();
                else PlaylistMixProgram();
                return;
            }
            var video = prepared.Clip.Kind == SourceKind.Video;
            var packed = direct && video && prepared.Frame.Width == _width && prepared.Frame.Height == _height;
            if (!direct || !video || MediaSharing is null || !MediaSharing.TryUse(this, prepared.Frame, packed, BenchmarkSamples, out _))
                Upload(_preparedPresentationTextureId, prepared.Frame, packed, countLocalMedia: video);
            else ReleaseSparePresentationTexture();
            _preparedPresentation = new(engine.Project, id, prepared.Frame);
        }
        catch (Exception error)
        {
            _presentationWarmupFailed = true;
            DropPreparedPresentationTexture();
            AppLog.Write("Presentation graphics preparation: " + error.Message);
        }
    }

    private void ReconcilePresentationTexture(bool recyclePresentation)
    {
        if (_preparedPresentation is not { } prepared) return;
        if (media is not null && ReferenceEquals(prepared.Project, engine.Project) && ActivePlaylistFeed == prepared.Feed)
        {
            if (ReferenceEquals(media.FrameFor(prepared.Feed), prepared.Frame))
            {
                if (_textures.Remove(_preparedPresentationTextureId, out var warmed))
                {
                    if (engine.Find(prepared.Feed)?.Transition is { } transition && media.OutgoingFrameFor(prepared.Feed) is { } outgoing)
                        TransferOutgoingTexture(prepared.Feed, transition.Id, outgoing);
                    if (_textures.Remove(prepared.Feed, out var replaced)) ReleaseMediaTexture(replaced, recyclePresentation);
                    _textures.Add(prepared.Feed, warmed);
                }
                _preparedPresentation = null;
                return;
            }
            if (ReferenceEquals(media.PreparedFrame(prepared.Feed), prepared.Frame)) return;
        }
        DropPreparedPresentationTexture();
    }

    private void DropPreparedPresentationTexture()
    {
        if (_textures.Remove(_preparedPresentationTextureId, out var texture)) ReleaseMediaTexture(texture);
        _preparedPresentation = null;
    }

    private GpuProgram PlaylistMixProgram()
    {
        if (!_programs.TryGetValue(PlaylistMixKey, out var program))
            _programs[PlaylistMixKey] = program = Compile(ShaderLibrary.Header(_es) + $$"""
                in vec2 vUv;
                out vec4 outputColor;
                uniform sampler2D uTexture;
                uniform sampler2D uSecond;
                uniform float uAmount;
                uniform int uStyle;
                void main() {
                    if (uStyle == {{(int)PlaylistTransition.Push}}) {
                        float x = vUv.x + uAmount;
                        outputColor = x < 1.0 ? texture(uTexture, vec2(x, vUv.y))
                            : texture(uSecond, vec2(x - 1.0, vUv.y));
                        return;
                    }
                    float incoming = uAmount;
                    if (uStyle == {{(int)PlaylistTransition.Wipe}}) {
                        const float feather = 0.035;
                        float edge = mix(-feather, 1.0 + feather, uAmount);
                        incoming = 1.0 - smoothstep(edge - feather, edge + feather, vUv.x);
                    }
                    outputColor = mix(texture(uTexture, vUv), texture(uSecond, vUv), incoming);
                }
                """);
        return program;
    }
}
