using System.Diagnostics;
using Fluxelier.Core;

namespace Fluxelier.Media;

/// <summary>The latest analyzed camera image and its optional hand landmarks.</summary>
public sealed class HandCutoutFrame
{
    internal HandCutoutFrame(int width, int height) => Image = new(width, height);
    public VideoFrame Image { get; }
    public HandLandmarkResult? Hand { get; private set; }
    public long CapturedAt { get; private set; }
    public long SourceVersion { get; private set; }

    // Read the metadata and upload Image under the same lock. A positive SourceVersion
    // with no landmarks is an analyzed frame in which no hand was detected.
    internal byte[] Publish(byte[] rgba, HandLandmarkResult? hand, long capturedAt, long sourceVersion)
    {
        lock (Image.SyncRoot)
        {
            Hand = hand;
            CapturedAt = capturedAt;
            SourceVersion = sourceVersion;
            return Image.Publish(rgba);
        }
    }

    internal void Clear()
    {
        lock (Image.SyncRoot)
        {
            Hand = null;
            CapturedAt = 0;
            SourceVersion = 0;
        }
    }
}

public sealed partial class MediaPool
{
    private HandCutoutWorker? _handWorker;
    private Task _handRetirement = Task.CompletedTask;

    public HandCutoutFrame? HandFrameFor(VideoFrame cameraFrame) =>
        _handWorker is { } worker && ReferenceEquals(worker.Source, cameraFrame) ? worker.Result : null;

    public string? HandCutoutStatus(Guid layerId)
    {
        if (_liveLayers.GetValueOrDefault(layerId) is not { } layer || FindHandAnalysis(layer.Clip, layer.Layer) is not { } effect) return null;
        var name = effect.Kind == EffectKind.HandCutout ? "Hand cutout" : "Motion cutout + hands";
        if (layer.Frame is not { } frame) return $"{name} · waiting for camera";
        if (_handWorker is not { } worker) return $"{name} · starting";
        return ReferenceEquals(worker.Source, frame) ? worker.StatusFor(name) : $"{name} · another camera has priority";
    }

    private static EffectDefinition? FindHandAnalysis(ClipDefinition clip, LayerState layer) =>
        HandCutoutEffect.Find(clip, layer) ?? HandCutoutEffect.FindAssisted(clip, layer);

    private void AdvanceHandCutout(MixerProject project)
    {
        if (!project.Blackout)
        {
            foreach (var layer in project.Layers)
            {
                if (project.Hides(layer) || _liveLayers.GetValueOrDefault(layer.Id) is not { } input ||
                    FindHandAnalysis(input.Clip, layer) is not { } effect || input.Frame is not { } frame) continue;
                if (_handWorker is { } current && current.Matches(input, frame, effect.Id)) return;

                // Only one native session pair or retirement is allowed per MediaPool. The next tick can start a replacement.
                StopHandCutout();
                if (_handRetirement.IsCompleted) _handWorker = new(input, frame, effect.Id);
                return;
            }
        }
        StopHandCutout();
    }

    private void StopHandCutout()
    {
        if (_handWorker is not { } worker) return;
        _handWorker = null;
        _handRetirement = worker.StopAsync();
    }

    private sealed class HandCutoutWorker
    {
        private readonly LiveLayer _owner;
        private readonly Guid _effectId;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _completion;
        private string _status = "loading local models";
        private string? _problem;
        public VideoFrame Source { get; }
        public HandCutoutFrame Result { get; }

        public string StatusFor(string name) => Volatile.Read(ref _problem) is { } problem
            ? $"{name} unavailable · {problem}"
            : $"{name} · {Volatile.Read(ref _status)}";

        public HandCutoutWorker(LiveLayer owner, VideoFrame source, Guid effectId)
        {
            _owner = owner;
            _effectId = effectId;
            Source = source;
            Result = new(source.Width, source.Height);
            _completion = Task.Run(RunAsync);
        }

        public bool Matches(LiveLayer owner, VideoFrame source, Guid effectId) =>
            ReferenceEquals(_owner, owner) && ReferenceEquals(Source, source) && _effectId == effectId;

        public async Task StopAsync()
        {
            _stop.Cancel();
            await _completion.ConfigureAwait(false);
            _stop.Dispose();
        }

        private async Task RunAsync()
        {
            var token = _stop.Token;
            try
            {
                using var detector = new HandLandmarkDetector();
                using var cadence = new PeriodicTimer(TimeSpan.FromMilliseconds(40));
                var rgba = new byte[Source.Width * Source.Height * 4];
                var acceptedVersion = 0L;
                do
                {
                    long capturedAt = 0;
                    lock (Source.SyncRoot)
                    {
                        if (Source.Version > acceptedVersion)
                        {
                            acceptedVersion = Source.Version;
                            Source.Pixels.CopyTo(rgba, 0);
                            capturedAt = Stopwatch.GetTimestamp();
                        }
                    }
                    if (capturedAt == 0) continue;
                    var hand = detector.Detect(rgba, Source.Width, Source.Height, token);
                    token.ThrowIfCancellationRequested();
                    rgba = Result.Publish(rgba, hand, capturedAt, acceptedVersion);
                    Volatile.Write(ref _status, hand is null ? "no hand detected" : "hand detected");
                } while (await cadence.WaitForNextTickAsync(token).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                Volatile.Write(ref _problem, error.GetBaseException().Message);
            }
            finally { Result.Clear(); }
        }
    }
}
