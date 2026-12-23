namespace Fluxelier.Core;

/// <summary>
/// Per-user storage. The folder keeps the project's original name so that existing sets,
/// libraries, recovery files and imported media stay where they are.
/// </summary>
public static class AppDataPaths
{
    public static string Root { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoMixer");

    public static string For(params string[] parts) => Path.Combine([Root, .. parts]);
}
