using System.Runtime.InteropServices;
using System.Text.Json;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

// Deliberately excludes session data, environment dumps, API keys and node invitations.
internal sealed record SystemInfoReport(string Product, string Version, string Runtime, string RuntimeDirectory, string Architecture, string OperatingSystem,
    string ApplicationDirectory, string? Ffmpeg, string? Ffprobe, string? DemoDirectory, string LogFile)
{
    internal static SystemInfoReport Capture() => new(Program.ProductName, Program.Version, RuntimeInformation.FrameworkDescription, RuntimeEnvironment.GetRuntimeDirectory(),
        RuntimeInformation.ProcessArchitecture.ToString(), RuntimeInformation.OSDescription, AppContext.BaseDirectory,
        FfmpegLocator.Find(), FfmpegLocator.FindProbe(), DemoLibrary.FindDirectory(), AppLog.FilePath);
    internal string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
}
