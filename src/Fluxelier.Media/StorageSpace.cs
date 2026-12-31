using System.Runtime.InteropServices;

namespace Fluxelier.Media;

/// <summary>Call off the owner thread. A cache may not yet exist or may live on a share or mounted volume.</summary>
internal static class StorageSpace
{
    internal static long? Available(string directory)
    {
        try
        {
            var path = Path.GetFullPath(directory);
            while (!Directory.Exists(path))
            {
                if (Path.GetDirectoryName(path) is not { } parent || parent == path) return null;
                path = parent;
            }
            if (!Path.EndsInDirectorySeparator(path)) path += Path.DirectorySeparatorChar;
            if (OperatingSystem.IsWindows())
                return GetDiskFreeSpaceExW(path, out var available, out _, out _) ? (long)Math.Min(available, long.MaxValue) : null;

            return DriveInfo.GetDrives().Where(drive => path.StartsWith(drive.Name.TrimEnd('/') + "/", StringComparison.Ordinal))
                .MaxBy(drive => drive.Name.Length)?.AvailableFreeSpace;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or System.Security.SecurityException) { return null; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool GetDiskFreeSpaceExW(string directory, out ulong available, out ulong total, out ulong free);
}
