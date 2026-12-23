namespace VideoMixer.Media;

public static class FfmpegLocator
{
    public static string? FindProbe()
    {
        var configured = Environment.GetEnvironmentVariable("VIDEOMIXER_FFPROBE");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return Path.GetFullPath(configured);
        var name = OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe";
        if (Find() is { } ffmpeg && Path.GetDirectoryName(ffmpeg) is { } folder && File.Exists(Path.Combine(folder,name))) return Path.Combine(folder,name);
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            if (!string.IsNullOrWhiteSpace(directory) && File.Exists(Path.Combine(directory,name))) return Path.GetFullPath(Path.Combine(directory,name));
        return null;
    }
    public static string? Find()
    {
        var configured = Environment.GetEnvironmentVariable("VIDEOMIXER_FFMPEG");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return Path.GetFullPath(configured);
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                var candidate = Path.Combine(directory.FullName, "tools", "ffmpeg", "bin", "ffmpeg.exe");
                if (File.Exists(candidate)) return candidate;
            }
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(directory)) continue;
            var candidate = Path.Combine(directory, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
