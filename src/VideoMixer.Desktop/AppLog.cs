namespace VideoMixer.Desktop;

internal static class AppLog
{
    private static readonly object Gate = new();
    public static string FilePath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoMixer", "session.log");
    public static void Write(string message)
    {
        try { lock (Gate) { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!); File.AppendAllText(FilePath, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}"); } }
        catch { /* Logging must not terminate a performance. */ }
    }
}
