using System.Diagnostics;
using Fluxelier.Core;

namespace Fluxelier.Media;

/// <summary>One sampled file frame and its optional model result. Read both under Image.SyncRoot.</summary>
public sealed class PersonMatteFrame
{
    internal PersonMatteFrame(int width, int height, Guid effectId)
    {
        Image = new(width, height);
        EffectId = effectId;
    }

    public VideoFrame Image { get; }
    public Guid EffectId { get; }
    public PersonMatte? Mask { get; private set; }
    public long SourceVersion { get; private set; }
    public long CapturedAt { get; private set; }

    internal byte[] Publish(byte[] rgba, PersonMatte? mask, long sourceVersion, long capturedAt)
    {
        lock (Image.SyncRoot)
        {
            Mask = mask;
            SourceVersion = sourceVersion;
            CapturedAt = capturedAt;
            return Image.Publish(rgba);
        }
    }

    internal void Clear()
    {
        lock (Image.SyncRoot)
        {
            Mask = null;
            SourceVersion = 0;
            CapturedAt = 0;
        }
    }
}

public sealed partial class MediaPool
{
    private PersonMatteWorker? _personWorker;
    private Task _personRetirement = Task.CompletedTask;

    public PersonMatteFrame? PersonFrameFor(VideoFrame frame) =>
        _personWorker is { } worker && ReferenceEquals(worker.Source, frame) && worker.HasCurrentGeneration
            ? worker.Result : null;

    /// <summary>Use raw frame coordinates only when the preset's stage starts the clip and layer chains.</summary>
    public static EffectDefinition? PersonMatteEffectFor(ClipDefinition clip, LayerState layer, PerformanceFrame? performance = null)
    {
        if (clip.Kind is not (SourceKind.Video or SourceKind.Gif)) return null;
        var stage = FirstSourceEffect(clip.EffectsEnabled, clip.Effects) ?? FirstSourceEffect(layer.EffectsEnabled, layer.Effects);
        return stage is not null && HandCutoutEffect.IsAssisted(stage) && stage.Parameter("reference") >= .5 ? stage : null;

        EffectDefinition? FirstSourceEffect(bool enabled, List<EffectDefinition> chain)
        {
            if (enabled)
                foreach (var authoredEffect in chain)
                {
                    var effect = performance?.Resolve(authoredEffect) ?? authoredEffect;
                    if (!effect.Enabled || effect.Mix <= 0 || effect.Kind == EffectKind.HandCutout) continue;
                    if (effect.Kind == EffectKind.Halation && effect.Parameter("radius") <= 0) continue;
                    if (effect.Kind == EffectKind.SlitScan && effect.Parameter("timeSpan") <= 0) continue;
                    if (effect.Kind == EffectKind.HslColorMixer && (effect.Amount <= 0 || !HslColorMixer.HasAdjustments(effect))) continue;
                    if (effect.Amount <= 0 && (TemporalEffects.Supports(effect.Kind) || BeatModulation.Supports(effect.Kind) ||
                        effect.Kind is EffectKind.Bloom or EffectKind.ContourLines or EffectKind.Halation
                            or EffectKind.GoldenHour or EffectKind.MatteEditorial or EffectKind.BleachBypass
                            or EffectKind.VintageGlass or EffectKind.AnamorphicStreaks or EffectKind.TiltShift
                            or EffectKind.PixelSorting or EffectKind.RetroPalette or EffectKind.LumaMesh)) continue;
                    return effect;
                }
            return null;
        }
    }

    private void AdvancePersonMatte(MixerProject project)
    {
        if (!project.Blackout)
            foreach (var layer in project.Layers)
            {
                if (project.Hides(layer) || !_sources.TryGetValue(layer.Id, out var entry) ||
                    !ReferenceEquals(layer.ActiveClip, entry.Clip) || entry.Source.Error is not null ||
                    entry.Clip.Framing is not null && entry.Source.Frame.Version == 0 ||
                    PersonMatteEffectFor(entry.Clip, layer) is not { } effect) continue;
                entry.Source.GivePixels();
                if (entry.Source.Frame.Format != FrameFormat.Rgba) continue;
                if (_personWorker is { } active && active.Matches(entry, effect.Id)) return;

                StopPersonMatte();
                // Replacements wait for the old model session and buffers to retire.
                if (_personRetirement.IsCompleted) _personWorker = new(entry, effect.Id);
                return;
            }
        StopPersonMatte();
    }

    private void UpdatePlaybackRange(PlaybackSource entry, ClipPlayback playback)
    {
        if (entry.Source.Playback.HasSameDecodeRange(playback))
        {
            entry.Source.SetPlayback(playback);
            return;
        }
        var frame = entry.Source.Frame;
        long version;
        lock (frame.SyncRoot) version = frame.Version;
        if (_personWorker is { } worker && ReferenceEquals(worker.Source, frame)) StopPersonMatte();
        entry.Source.SetPlayback(playback);
        entry.PersonMatteRangeBoundary = (entry.Source.Completion, version);
    }

    private void StopPersonMatte()
    {
        if (_personWorker is not { } worker) return;
        _personWorker = null;
        _personRetirement = worker.StopAsync();
    }

    private sealed class PersonMatteWorker
    {
        private readonly PlaybackSource _owner;
        private readonly Task _decodeGeneration;
        private readonly long _firstVersion;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _completion;

        public VideoFrame Source => _owner.Source.Frame;
        public PersonMatteFrame Result { get; }
        public bool HasCurrentGeneration => ReferenceEquals(_decodeGeneration, _owner.Source.Completion);

        public PersonMatteWorker(PlaybackSource owner, Guid effectId)
        {
            _owner = owner;
            _decodeGeneration = owner.Source.Completion;
            // A loop crossfade can replace the raw frame with an independent decoder.
            _firstVersion = owner.PersonMatteRangeBoundary is { } boundary && ReferenceEquals(boundary.Generation, _decodeGeneration)
                ? boundary.AfterVersion + 1 : 1;
            Result = new(Source.Width, Source.Height, effectId);
            _completion = Task.Run(RunAsync);
        }

        public bool Matches(PlaybackSource owner, Guid effectId) =>
            ReferenceEquals(_owner, owner) && Result.EffectId == effectId && HasCurrentGeneration;

        public async Task StopAsync()
        {
            try { await _stop.CancelAsync().ConfigureAwait(false); }
            finally
            {
                await _completion.ConfigureAwait(false);
                _stop.Dispose();
            }
        }

        private async Task RunAsync()
        {
            var token = _stop.Token;
            try
            {
                using var detector = new PersonMatteDetector();
                using var cadence = new PeriodicTimer(TimeSpan.FromMilliseconds(33));
                var source = Source;
                var rgba = new byte[source.Pixels.Length];
                var acceptedVersion = _firstVersion - 1;
                do
                {
                    long capturedAt = 0;
                    lock (source.SyncRoot)
                    {
                        if (source.Version > acceptedVersion)
                        {
                            acceptedVersion = source.Version;
                            source.Pixels.CopyTo(rgba, 0);
                            capturedAt = Stopwatch.GetTimestamp();
                        }
                    }
                    if (capturedAt == 0) continue;
                    var mask = detector.Detect(rgba, source.Width, source.Height, token);
                    token.ThrowIfCancellationRequested();
                    rgba = Result.Publish(rgba, mask, acceptedVersion, capturedAt);
                } while (await cadence.WaitForNextTickAsync(token).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                // Decoding and the fixed reference key continue when analysis cannot run.
                Trace.TraceWarning("Person matte unavailable: {0}", error.GetBaseException().Message);
            }
            finally { Result.Clear(); }
        }
    }
}
