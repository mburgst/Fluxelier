namespace VideoMixer.Media;

internal static class MediaCacheFiles
{
    // Windows scanners can briefly hold newly written files without delete sharing.
    // Retry only an atomic rename or owned staging cleanup, never a download.
    internal static async Task RetryAsync(Action operation,CancellationToken cancellation)
    {
        for (var attempt = 0; ; attempt++)
        {
            cancellation.ThrowIfCancellationRequested();
            try { operation(); return; }
            catch (Exception error) when (OperatingSystem.IsWindows() && attempt < 5 &&
                error is IOException or UnauthorizedAccessException && (error.HResult & 0xffff) is 5 or 32 or 33)
            { await Task.Delay(100*(attempt+1),cancellation); }
        }
    }
}
