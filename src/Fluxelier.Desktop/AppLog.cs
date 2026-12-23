using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal static class AppLog
{
    private static readonly object Gate = new();
    public static string FilePath { get; } = AppDataPaths.For("session.log");
    public static void Write(string message)
    {
        try { lock (Gate) { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!); File.AppendAllText(FilePath, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}"); } }
        catch { /* Logging must not terminate a performance. */ }
    }
}
