using System.Diagnostics;
using System.Runtime.InteropServices;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal static partial class ShadertoyChrome
{
    public static bool IsSupported => OperatingSystem.IsWindows();

    public static uint ClipboardSequenceNumber() => IsSupported ? GetClipboardSequenceNumber() : 0;

    public static void Open(ShadertoyLink link)
    {
        if (!IsSupported) throw new PlatformNotSupportedException("Guided Chrome import is available on Windows.");

        var url = ShadertoyLink.Parse(link.Url).Url;
        var executable = FindExecutable() ?? throw new FileNotFoundException(
            "Google Chrome was not found. Use Open in browser to copy and paste the shader passes manually.");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        start.ArgumentList.Add(url);
        using var process = Process.Start(start);
        if (process is null) throw new InvalidOperationException("Could not open Google Chrome.");
    }

    private static string? FindExecutable()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var root = Environment.GetFolderPath(folder);
            if (string.IsNullOrEmpty(root)) continue;
            var executable = Path.Combine(root, "Google", "Chrome", "Application", "chrome.exe");
            if (File.Exists(executable)) return executable;
        }
        return null;
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetClipboardSequenceNumber();
}
