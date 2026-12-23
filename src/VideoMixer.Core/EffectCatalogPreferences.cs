using System.Text.Json;

namespace VideoMixer.Core;

public static class EffectCatalogPreferences
{
    private const int MaximumBytes = 4096;

    public static async Task<EffectKind[]> ReadFavoritesAsync(string path)
    {
        try
        {
            var bytes = await AtomicFile.ReadBoundedAsync(path, MaximumBytes, "The effect favorites file is too large.", default);
            return (JsonSerializer.Deserialize<EffectKind[]>(bytes) ?? []).Where(Enum.IsDefined).Distinct().ToArray();
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
    }

    public static Task SaveFavoritesAsync(string path, IEnumerable<EffectKind> kinds)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(kinds.Distinct().Order().ToArray());
        return AtomicFile.ReplaceAsync(path, bytes, default);
    }
}
