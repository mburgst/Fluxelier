namespace VideoMixer.Core;

internal static class AtomicFile
{
    public static async Task<byte[]> ReadBoundedAsync(string path, int maximumBytes, string sizeError, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var length = file.Length;
        if (length > maximumBytes) throw new InvalidDataException(sizeError);
        var bytes = new byte[(int)length];
        await file.ReadExactlyAsync(bytes, cancellation);
        return bytes;
    }

    public static async Task ReplaceAsync(string fullPath, byte[] bytes, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var temporary = Path.Combine(Path.GetDirectoryName(fullPath)!, $".{Guid.NewGuid():N}.tmp");
        var ownsTemporary = false;
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, FileOptions.Asynchronous))
            {
                ownsTemporary = true;
                await file.WriteAsync(bytes, cancellation);
            }
            cancellation.ThrowIfCancellationRequested();
            File.Move(temporary, fullPath, overwrite: true);
            ownsTemporary = false;
        }
        finally
        {
            if (ownsTemporary) File.Delete(temporary);
        }
    }
}
