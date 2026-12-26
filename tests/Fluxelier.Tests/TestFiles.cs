namespace Fluxelier.Tests;

internal static class TestFiles
{
    /// <summary>Windows can keep the input of an FFmpeg process locked for a moment after the process has ended.</summary>
    public static void Delete(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { File.Delete(path); return; }
            catch (IOException) when (attempt < 100) { Thread.Sleep(50); }
        }
    }
}
