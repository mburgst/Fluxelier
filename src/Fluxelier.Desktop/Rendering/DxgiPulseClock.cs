using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Fluxelier.Desktop.Rendering;

// Replaces only the wait on Avalonia's existing DXGI render thread. The connection
// still owns the render callback, the park/wake state, and the original DXGI output.
internal static class DxgiPulseClock
{
    private const uint HighResolution = 0x2;
    private const uint SynchronizeAndModify = 0x00100002;
    private const uint WaitSignaled = 0;
    private const uint MaximumWaitMilliseconds = 35;
    private static readonly long DisplayCheckInterval = Stopwatch.Frequency * 2;

    internal static bool TryWrap(FieldInfo outputSlot, MethodInfo waitMethod, object connection, double period, Action<bool> setActive,
        Action released)
    {
        if (outputSlot.GetValue(connection) is not { } native || native is WaitProxy) return false;

        var proxy = (WaitProxy)DispatchProxy.Create(outputSlot.FieldType, typeof(WaitProxy));
        var timer = CreateWaitableTimerEx(0, null, HighResolution, SynchronizeAndModify);
        if (timer.IsInvalid)
        {
            timer.Dispose();
            return false;
        }

        try
        {
            proxy.Initialize(native, waitMethod, timer, period, setActive, released);
            outputSlot.SetValue(connection, proxy);
            return true;
        }
        catch
        {
            timer.Dispose();
            throw;
        }
    }

    public class WaitProxy : DispatchProxy
    {
        private object _native = null!;
        private MethodInfo _wait = null!;
        private SafeWaitHandle _timer = null!;
        private Action<bool> _setActive = null!;
        private Action _released = null!;
        private FramePulseSchedule _schedule;
        private long _nextDisplayCheck;
        private double _displayPeriod;
        private int _displayCheckQueued;
        private bool _pulseAvailable, _disposed;

        internal void Initialize(object native, MethodInfo wait, SafeWaitHandle timer, double period, Action<bool> setActive,
            Action released)
        {
            _native = native;
            _wait = wait;
            _timer = timer;
            _setActive = setActive;
            _released = released;
            _displayPeriod = period;
            var now = Stopwatch.GetTimestamp();
            _schedule.Reset(now, period);
            _nextDisplayCheck = now + DisplayCheckInterval;
            _pulseAvailable = true;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            if (targetMethod == _wait)
            {
                if (!_disposed && WaitForPulse())
                {
                    _setActive(true);
                    return null;
                }
                _setActive(false);
            }
            else if (targetMethod.Name == nameof(IDisposable.Dispose) && targetMethod.GetParameters().Length == 0)
            {
                _disposed = true;
                _timer.Dispose();
                _setActive(false);
                _released();
            }

            try { return targetMethod.Invoke(_native, args); }
            catch (TargetInvocationException error) when (error.InnerException is { } original)
            {
                // Avalonia owns DXGI device/output error handling and reselection.
                ExceptionDispatchInfo.Throw(original);
                throw;
            }
        }

        private bool WaitForPulse()
        {
            var now = Stopwatch.GetTimestamp();
            if (now >= _nextDisplayCheck)
            {
                _nextDisplayCheck = now + DisplayCheckInterval;
                if (Interlocked.CompareExchange(ref _displayCheckQueued, 1, 0) == 0)
                    ThreadPool.UnsafeQueueUserWorkItem(static clock => clock.CheckDisplayPeriod(), this, preferLocal: false);
            }
            var validatedPeriod = Volatile.Read(ref _displayPeriod);
            if (validatedPeriod <= 0) _pulseAvailable = false;
            else if (!_pulseAvailable || Math.Abs(validatedPeriod - _schedule.Period) > _schedule.Period * 0.0005)
            {
                _pulseAvailable = true;
                _schedule.Reset(now, validatedPeriod);
            }
            if (!_pulseAvailable) return false;

            var remaining = _schedule.Deadline - now;
            if (remaining > 0)
            {
                // Windows expects a negative relative deadline, in 100 ns units.
                var due = -Math.Max(1L, (long)Math.Ceiling(remaining * (10_000_000d / Stopwatch.Frequency)));
                if (!SetWaitableTimer(_timer, in due, 0, 0, 0, false) ||
                    WaitForSingleObject(_timer, MaximumWaitMilliseconds) != WaitSignaled)
                {
                    _pulseAvailable = false;
                    Volatile.Write(ref _displayPeriod, 0);
                    return false;
                }
                now = Stopwatch.GetTimestamp();
            }
            _schedule.Advance(now);
            return true;
        }

        private void CheckDisplayPeriod()
        {
            try { Volatile.Write(ref _displayPeriod, DxgiDisplayTiming.TryGetPeriod(out var period) ? period : 0); }
            finally { Volatile.Write(ref _displayCheckQueued, 0); }
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeWaitHandle CreateWaitableTimerEx(nint attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer, in long dueTime, int period, nint completion, nint argument,
        [MarshalAs(UnmanagedType.Bool)] bool resume);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);
}

// Retain the fractional monitor period without accumulating rounding error. A late
// pass advances at most once and rebases before a second callback can bunch up.
internal struct FramePulseSchedule
{
    private double _deadline;
    internal double Period { get; private set; }
    internal readonly long Deadline => (long)Math.Ceiling(_deadline);

    internal void Reset(long timestamp, double period)
    {
        Period = period;
        _deadline = timestamp + period;
    }

    internal void Advance(long timestamp)
    {
        if (timestamp - _deadline > Period * 0.25) _deadline = timestamp;
        _deadline += Period;
    }
}
