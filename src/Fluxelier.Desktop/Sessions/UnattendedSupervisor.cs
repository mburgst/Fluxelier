using System.Diagnostics;
using Fluxelier.Core;
using Microsoft.Win32;

namespace Fluxelier.Desktop;

/// <summary>The first process of an unattended start. It has no window and only waits for the second one, which is the application.</summary>
internal static class UnattendedSupervisor
{
    private const string Watched = "FLUXELIER_WATCHED";

    /// <summary>Only a start without arguments. Nodes, tests and measurements have their own rules.</summary>
    public static bool ShouldWatch(string[] args) => args.Length == 0 && OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable(Watched) is null &&
        string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), Program.ProductName, StringComparison.OrdinalIgnoreCase) &&
        UserSettings.Load(AppDataPaths.For("settings.json")).Unattended.Enabled;

    public static int Run()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        start.Environment[Watched] = "1";
        return Run(start, Thread.Sleep);
    }

    internal static int Run(ProcessStartInfo start, Action<TimeSpan> wait)
    {
        var restart = new CrashRestart();
        while (true)
        {
            var clock = Stopwatch.StartNew();
            int code;
            using (var process = Process.Start(start))
            {
                if (process is null) return 1;
                process.WaitForExit();
                code = process.ExitCode;
            }
            if (restart.Next(code, clock.Elapsed) is not { } pause) return 0;
            AppLog.Write($"The application ended with code 0x{code:X8} after {clock.Elapsed:hh\\:mm\\:ss}. It starts again in {pause.TotalSeconds:0} s.");
            wait(pause);
        }
    }
}

/// <summary>The entry that makes Windows start the application when this user signs in. Nothing else is changed in the system.</summary>
internal sealed class StartupEntry(string key = @"Software\Microsoft\Windows\CurrentVersion\Run")
{
    private static string Command => $"\"{Environment.ProcessPath}\"";

    /// <summary>False as well if the entry belongs to another copy of the application.</summary>
    public bool Enabled
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            using var entries = Registry.CurrentUser.OpenSubKey(key);
            return string.Equals(entries?.GetValue(Program.ProductName) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void Set(bool enabled)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var entries = Registry.CurrentUser.CreateSubKey(key);
        if (enabled) entries.SetValue(Program.ProductName, Command);
        else entries.DeleteValue(Program.ProductName, throwOnMissingValue: false);
    }
}
