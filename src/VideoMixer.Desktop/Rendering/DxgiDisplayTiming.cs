using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VideoMixer.Desktop.Rendering;

internal static class DxgiDisplayTiming
{
    private const uint OnlyActivePaths = 0x02;
    private const uint VirtualModeAware = 0x10;
    private const uint VirtualRefreshRateAware = 0x40;
    private const uint ActivePath = 0x01;
    private const uint SupportsVirtualMode = 0x08;
    private const uint BoostRefreshRate = 0x10;
    private const uint TargetMode = 2;
    private const int InsufficientBuffer = 122;
    private const int MaxPaths = 64;
    private const int MaxModes = 192;
    private const double MaxNominalRateDifference = 0.1;

    // This is a desktop-wide guard. Every active path must have a known 60 Hz
    // nominal rate (including 59.94 Hz) and be free of Dynamic Refresh Rate.
    // The period comes from the slowest validated path in QPC / Stopwatch ticks.
    internal static unsafe bool TryGetPeriod(out double period)
    {
        period = 0;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return false;

        const uint flags = OnlyActivePaths | VirtualModeAware | VirtualRefreshRateAware;
        DisplayPath* paths = stackalloc DisplayPath[MaxPaths];
        DisplayMode* modes = stackalloc DisplayMode[MaxModes];

        // A monitor can be connected between the sizing and query calls.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (GetDisplayConfigBufferSizes(flags, out var pathCount, out var modeCount) != 0 ||
                pathCount is 0 or > MaxPaths || modeCount is 0 or > MaxModes) return false;
            var status = QueryDisplayConfig(flags, ref pathCount, paths, ref modeCount, modes, 0);
            if (status == InsufficientBuffer) continue;
            if (status != 0 || pathCount is 0 or > MaxPaths || modeCount is 0 or > MaxModes) return false;

            var lowestRate = double.PositiveInfinity;
            var highestRate = 0d;
            for (var index = 0; index < pathCount; index++)
            {
                var path = paths[index];
                if ((path.Flags & ActivePath) == 0 || (path.Flags & BoostRefreshRate) != 0 ||
                    path.TargetAvailable == 0 || path.ScanlineOrdering > 1) return false;
                var targetIndex = (path.Flags & SupportsVirtualMode) != 0 ? path.ModeIndex >> 16 : path.ModeIndex;
                if (targetIndex >= modeCount) return false;
                var target = modes[targetIndex];
                if (target.InfoType != TargetMode || target.ScanlineOrdering > 1 ||
                    !target.VerticalRefresh.TryGetRate(out var rate)) return false;

                // A zero path ratio delegates to the target mode's vertical scan
                // frequency. A conflicting, nonzero ratio is unsafe to follow.
                if (path.Refresh is { Numerator: not 0, Denominator: not 0 } &&
                    (!path.Refresh.TryGetRate(out var pathRate) ||
                     Math.Abs(pathRate - rate) > MaxNominalRateDifference)) return false;
                lowestRate = Math.Min(lowestRate, rate);
                highestRate = Math.Max(highestRate, rate);
            }
            if (highestRate - lowestRate > MaxNominalRateDifference) return false;
            period = Stopwatch.Frequency / lowestRate;
            return true;
        }
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Rational
    {
        public readonly uint Numerator;
        public readonly uint Denominator;

        public bool TryGetRate(out double rate)
        {
            rate = Denominator == 0 ? 0 : (double)Numerator / Denominator;
            return rate is >= 59.85 and <= 60.15;
        }
    }

    // These are the fields read from DISPLAYCONFIG_PATH_INFO and
    // DISPLAYCONFIG_MODE_INFO. The full native sizes preserve array stride.
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct DisplayPath
    {
        [FieldOffset(32)] public uint ModeIndex;
        [FieldOffset(48)] public Rational Refresh;
        [FieldOffset(56)] public uint ScanlineOrdering;
        [FieldOffset(60)] public int TargetAvailable;
        [FieldOffset(68)] public uint Flags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct DisplayMode
    {
        [FieldOffset(0)] public uint InfoType;
        [FieldOffset(32)] public Rational VerticalRefresh;
        [FieldOffset(60)] public uint ScanlineOrdering;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern unsafe int QueryDisplayConfig(uint flags, ref uint pathCount, DisplayPath* paths,
        ref uint modeCount, DisplayMode* modes, nint topologyId);
}
