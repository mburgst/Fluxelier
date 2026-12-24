using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal static class AppLog
{
    private const long MaximumBytes = 4 * 1024 * 1024;
    private static readonly Lock Gate = new();
    private static bool _checkedSize;
    public static string FilePath { get; } = AppDataPaths.For("session.log");
    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (!_checkedSize) RotateLargeLog();
                File.AppendAllText(FilePath, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
            }
        }
        catch { /* Logging must not terminate a performance. */ }
    }

    // Once per start, so a running show never renames its own log.
    private static void RotateLargeLog()
    {
        _checkedSize = true;
        var log = new FileInfo(FilePath);
        if (log is { Exists: true, Length: > MaximumBytes })
            File.Move(FilePath, Path.ChangeExtension(FilePath, ".previous.log"), overwrite: true);
    }
}
