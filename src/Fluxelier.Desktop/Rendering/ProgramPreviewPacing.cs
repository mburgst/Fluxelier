using System.Diagnostics;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

// Each tracker has one writer (the direct visual or the GL surface). The UI
// reads only the expiry so it never waits on the render thread.
internal struct OutputFramePressure
{
    private static readonly long LongFrame = Stopwatch.Frequency * 25 / 1000;
    private static readonly long GapWindow = Stopwatch.Frequency / 2;
    private static readonly long RecoveryWindow = 3 * Stopwatch.Frequency;
    private long _previousFrame, _previousGap, _secondPreviousGap, _yieldUntil;

    internal bool IsActive(long now) => now < Volatile.Read(ref _yieldUntil);

    internal void Record(long now)
    {
        var previous = _previousFrame;
        _previousFrame = now;
        if (previous == 0 || now - previous <= LongFrame) return;
        if (_secondPreviousGap != 0 && now - _secondPreviousGap <= GapWindow)
            Volatile.Write(ref _yieldUntil, now + RecoveryWindow);
        _secondPreviousGap = _previousGap;
        _previousGap = now;
    }

    internal void Reset()
    {
        _previousFrame = _previousGap = _secondPreviousGap = 0;
        Volatile.Write(ref _yieldUntil, 0);
    }
}

public sealed partial class MixerSurface
{
    private OutputFramePressure _callbackPressure;
    private DispatcherTimer? _previewTimer;
    private FramePulseSchedule _previewSchedule;
    private bool _multiLayerPreview;
    internal bool OptimizeProgramPreview { get; init; }
    internal Func<long, bool>? OutputNeedsRenderTime { get; init; }
    internal bool IsPreviewPaced => _previewSchedule.Period != 0;
    internal bool HasOutputPressure(long now) => _readyOutput is { IsDirect: true } direct
        ? direct.HasDrawPressure(now) : _callbackPressure.IsActive(now);

    private bool IsMultiLayerPreview()
    {
        if (!OptimizeProgramPreview || engine.Project.Mode != SetMode.Vj) return false;
        var foundLayer = false;
        foreach (var layer in engine.Project.Layers)
        {
            if (layer.ActiveClip is null || engine.Project.Hides(layer) || !IncludesLayer(layer) ||
                _performance.ReadOpacity(layer) <= 0) continue;
            if (foundLayer) return true;
            foundLayer = true;
        }
        return false;
    }

    private bool DeferProgramPreview()
    {
        if (OutputNeedsRenderTime is null) return false;
        var now = Stopwatch.GetTimestamp();
        if (!_multiLayerPreview || ProgramSpoutOutput is { Completion.IsCompleted: false } ||
            ProgramVirtualCamera is { Completion.IsCompleted: false } || ProgramRecorder is { IsRunning: true } ||
            Volatile.Read(ref _stillRequest) is not null || !OutputNeedsRenderTime(now))
        {
            ResetPreviewPacing();
            return false;
        }

        if (!IsPreviewPaced) _previewSchedule.Reset(now, Stopwatch.Frequency / 30d);
        if (now >= _previewSchedule.Deadline)
        {
            _previewTimer?.Stop();
            _previewSchedule.Advance(now);
            return false;
        }
        if (_previewTimer is null)
        {
            _previewTimer = new DispatcherTimer(DispatcherPriority.Background);
            _previewTimer.Tick += RequestPacedPreview;
        }
        if (!_previewTimer.IsEnabled)
        {
            _previewTimer.Interval = Stopwatch.GetElapsedTime(now, _previewSchedule.Deadline);
            _previewTimer.Start();
        }
        return true;
    }

    private void RequestPacedPreview(object? sender, EventArgs args)
    {
        _previewTimer!.Stop();
        _previewSchedule.Advance(Stopwatch.GetTimestamp());
        if (_attached && _gl is not null && ContinuousRendering) RequestNextFrameRendering();
    }

    private void ResetPreviewPacing()
    {
        _previewTimer?.Stop();
        _previewSchedule = default;
    }
}
