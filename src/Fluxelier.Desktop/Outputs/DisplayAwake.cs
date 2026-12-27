using System.Runtime.InteropServices;

namespace Fluxelier.Desktop;

/// <summary>Windows must not turn off a screen or go to sleep in the middle of a show. Ends with the process.</summary>
internal static partial class DisplayAwake
{
    private const uint Continuous = 0x80000000, SystemRequired = 1, DisplayRequired = 2;
    public static bool Active { get; private set; }

    public static void Set(bool active)
    {
        if (Active == active || !OperatingSystem.IsWindows()) return;
        if (SetThreadExecutionState(active ? Continuous | SystemRequired | DisplayRequired : Continuous) != 0) Active = active;
    }

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint SetThreadExecutionState(uint flags);
}
