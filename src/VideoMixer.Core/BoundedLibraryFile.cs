using System.Security.Cryptography;

namespace VideoMixer.Core;

/// <summary>Atomic storage for a small personal library with several possible app instances.</summary>
internal sealed class BoundedLibraryFile(string path, int maximumBytes, string name, string sizeLimit)
{
    public string FilePath { get; } = Path.GetFullPath(path);
    private string SizeError => $"{name} exceeds {sizeLimit}.";

    public async Task<byte[]?> ReadAsync(CancellationToken cancellation)
    {
        try
        {
            return await AtomicFile.ReadBoundedAsync(FilePath, maximumBytes, SizeError, cancellation);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public async Task WriteAsync(byte[] bytes, string? expectedFingerprint, CancellationToken cancellation)
    {
        if (bytes.Length > maximumBytes) throw new InvalidDataException(SizeError);
        cancellation.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        using var lease = new FileStream(FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (Fingerprint(await ReadAsync(cancellation)) != expectedFingerprint)
            throw new IOException($"{name} changed in another instance. Reload before saving.");

        await AtomicFile.ReplaceAsync(FilePath, bytes, cancellation);
    }

    public static string? Fingerprint(byte[]? bytes) => bytes is null ? null : Convert.ToHexString(SHA256.HashData(bytes));
}
