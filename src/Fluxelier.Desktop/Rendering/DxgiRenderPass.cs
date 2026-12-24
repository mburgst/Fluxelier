using System.Diagnostics;
using System.Reflection;
using Avalonia;

namespace Fluxelier.Desktop.Rendering;

// Optional hook, checked against Avalonia 12.2.2. The regular producer remains available if any private member changes.
internal static class DxgiRenderPass
{
    private const BindingFlags HiddenInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int _installed, _reportedNotificationFailure, _clock, _rendering;

    internal static bool IsInstalled => Volatile.Read(ref _installed) != 0;
    internal static bool IsRendering => Volatile.Read(ref _rendering) != 0;
    internal static string? ClockMode => Volatile.Read(ref _clock) switch { 1 => "native", 2 => "pulse", _ => null };
    internal static event Action? Completed;

    internal static void TryInstall(bool trace, bool preferPulse)
    {
        if (IsInstalled || !OperatingSystem.IsWindows()) return;
        try
        {
            var locatorType = typeof(AvaloniaLocator);
            var renderLoopType = locatorType.Assembly.GetType("Avalonia.Rendering.IRenderLoop");
            var locator = locatorType.GetProperty("CurrentMutable")?.GetValue(null);
            if (renderLoopType is null || locator is null) return;
            var renderLoop = locatorType.GetMethod("GetService", [typeof(Type)])?.Invoke(locator, [renderLoopType]);
            if (renderLoop is null || renderLoop.GetType().FullName != "Avalonia.Rendering.DefaultRenderLoop") return;

            var loopType = renderLoop.GetType();
            var timer = loopType.GetProperty("Timer", HiddenInstance)?.GetValue(renderLoop);
            if (timer is null || timer.GetType().FullName != "Avalonia.Win32.DirectX.DxgiConnection") return;
            Volatile.Write(ref _clock, 1);
            var callbackSlot = loopType.GetField("_tick", HiddenInstance);
            var activeSlot = timer.GetType().GetProperty("Tick");
            var timerLock = loopType.GetField("_timerLock", HiddenInstance)?.GetValue(renderLoop);
            if (callbackSlot is not { IsInitOnly: false } || activeSlot is not { CanRead: true, CanWrite: true } || timerLock is null ||
                callbackSlot.FieldType != typeof(Action<TimeSpan>) || activeSlot.PropertyType != typeof(Action<TimeSpan>)) return;

            var pulse = preferPulse ? PulseAttachment.TryCreate(timer) : null;
            lock (timerLock)
            {
                if (IsInstalled || callbackSlot.GetValue(renderLoop) is not Action<TimeSpan> original ||
                    !ReferenceEquals(original.Target, renderLoop) || original.Method.Name != "TimerTick") return;
                var active = activeSlot.GetValue(timer);
                if (active is not null && !ReferenceEquals(active, original)) return;

                Action<TimeSpan> callback = tick =>
                {
                    // This runs on the original DXGI worker while its output is in use.
                    var start = trace ? Stopwatch.GetTimestamp() : 0;
                    try
                    {
                        pulse?.EnsureAttached();
                        Volatile.Write(ref _rendering, 1);
                        original(tick);
                    }
                    finally
                    {
                        Volatile.Write(ref _rendering, 0);
                        if (trace) BenchmarkAvaloniaTiming.ObserveClock(start, Stopwatch.GetTimestamp(), BenchmarkAvaloniaClockPhase.DxgiCallback);
                        NotifyCompleted();
                    }
                };

                // Preserve a paused timer and use the same callback for all future wakes.
                callbackSlot.SetValue(renderLoop, callback);
                try
                {
                    if (active is not null) activeSlot.SetValue(timer, callback);
                    Volatile.Write(ref _installed, 1);
                }
                catch
                {
                    callbackSlot.SetValue(renderLoop, original);
                    if (ReferenceEquals(activeSlot.GetValue(timer), callback)) activeSlot.SetValue(timer, active);
                    throw;
                }
            }
            if (trace) AppLog.Write("Benchmark DXGI timer callback timing installed.");
        }
        catch (Exception error) when (error is ReflectionTypeLoadException or TypeLoadException or MemberAccessException or
            AmbiguousMatchException or TargetInvocationException or NotSupportedException or ArgumentException or
            InvalidOperationException or TargetException)
        {
            AppLog.Write($"DXGI render pass callback unavailable ({error.GetType().Name}).");
        }
    }

    private static void SetPulseActive(bool enabled)
    {
        var value = enabled ? 2 : 1;
        if (Volatile.Read(ref _clock) != value) Volatile.Write(ref _clock, value);
    }

    private sealed class PulseAttachment(object connection, FieldInfo output, MethodInfo wait, double period)
    {
        private int _callbacksUntilAttempt;
        private bool _failed;

        internal static PulseAttachment? TryCreate(object timer)
        {
            var output = timer.GetType().GetField("_output", HiddenInstance);
            if (output is not { IsInitOnly: false } || output.FieldType.FullName != "Avalonia.Win32.DirectX.IDXGIOutput") return null;
            var wait = output.FieldType.GetMethod("WaitForVBlank", Type.EmptyTypes);
            return wait?.ReturnType == typeof(void) && DxgiDisplayTiming.TryGetPeriod(out var period)
                ? new(timer, output, wait, period) : null;
        }

        // Avalonia selects another DXGI output when windows move between displays, open or close.
        // It releases the wrapped output on this same worker, so the next callback can attach again.
        private void OnOutputReleased() => _callbacksUntilAttempt = 0;

        internal void EnsureAttached()
        {
            if (_failed || --_callbacksUntilAttempt > 0) return;
            _callbacksUntilAttempt = 120;
            try { DxgiPulseClock.TryWrap(output, wait, connection, period, SetPulseActive, OnOutputReleased); }
            catch (Exception error) when (error is TypeLoadException or MemberAccessException or NotSupportedException or
                ArgumentException or InvalidOperationException or TargetInvocationException)
            {
                _failed = true;
                ThreadPool.QueueUserWorkItem(static name => AppLog.Write($"DXGI pulse unavailable ({name})."),
                    error.GetType().Name, preferLocal: false);
            }
        }
    }

    private static void NotifyCompleted()
    {
        try { Volatile.Read(ref Completed)?.Invoke(); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            if (Interlocked.Exchange(ref _reportedNotificationFailure, 1) == 0)
                ThreadPool.QueueUserWorkItem(static name => AppLog.Write($"DXGI render pass notification failed ({name})."),
                    error.GetType().Name, preferLocal: false);
        }
    }
}
