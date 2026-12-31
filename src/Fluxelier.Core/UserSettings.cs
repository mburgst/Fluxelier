using System.Text.Json;

namespace Fluxelier.Core;

/// <summary>Stable page identifiers in the settings of this computer.</summary>
public enum WorkspaceTab { Clip, Effects, Macros, Media, Audio, Midi, Set }

public sealed record WorkspaceLayout(WorkspaceTab Tab, int InspectorWidth, bool InspectorHidden = false, bool CompactTiles = false)
{
    public const int MinimumWidth = 336, MaximumWidth = 820;
    public static WorkspaceLayout Prepare { get; } = new(WorkspaceTab.Media, 520);
    public static WorkspaceLayout Live { get; } = new(WorkspaceTab.Clip, MinimumWidth, InspectorHidden: true, CompactTiles: true);

    internal bool IsValid => Enum.IsDefined(Tab) && InspectorWidth is >= MinimumWidth and <= MaximumWidth;
}

/// <summary>Choices that belong to this computer and not to a set. A missing or damaged file starts with the defaults.</summary>
public sealed class UserSettings
{
    public const int MaximumRecentSets = 8;
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };
    private string? _path;
    private readonly Lock _saveGate = new();
    private long _requested, _published;

    public List<string> RecentSets { get; set; } = [];
    /// <summary>New video decoders can use D3D11 on this machine. Existing players keep their current path.</summary>
    public bool PreferHardwareDecoding { get; set; }
    public bool RecordProRes { get; set; }
    public bool RecordProResAlpha { get; set; }
    public const int MinimumRecoveryInterval = 5, DefaultRecoveryInterval = 20, MaximumRecoveryInterval = 300;
    public int RecoveryIntervalSeconds { get; set; } = DefaultRecoveryInterval;
    public int RecordingHeight { get; set; } = 1080;
    public int RecordingFramesPerSecond { get; set; } = 30;
    public string? RecordingFolder { get; set; }
    /// <summary>The folder that the media browser showed last, and those that stay in its list.</summary>
    public string? MediaFolder { get; set; }
    public List<string> MediaFolders { get; set; } = [];
    public List<string> FavoriteGenerators { get; set; } = [];
    /// <summary>Width of the column beside the matrix, or null for the narrowest one.</summary>
    public double? InspectorWidth { get; set; }
    public WorkspaceLayout PrepareWorkspace { get; set; } = WorkspaceLayout.Prepare;
    public WorkspaceLayout LiveWorkspace { get; set; } = WorkspaceLayout.Live;
    public string? MidiClockDevice { get; set; }
    public AudioSettings Audio { get; set; } = new();
    public RemoteSettings Remote { get; set; } = new();
    public UnattendedSettings Unattended { get; set; } = new();
    public LedSettings Leds { get; set; } = new();

    /// <summary>Without a path the settings stay in memory.</summary>
    public static UserSettings Load(string? path)
    {
        UserSettings? settings = null;
        try
        {
            if (path is not null && new FileInfo(path) is { Exists: true, Length: < 256 * 1024 })
                settings = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(path), Format);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        settings ??= new();
        settings._path = path;
        settings.RecentSets = (settings.RecentSets ?? []).Where(set => !string.IsNullOrWhiteSpace(set))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaximumRecentSets).ToList();
        settings.FavoriteGenerators = [.. (settings.FavoriteGenerators ?? []).Where(GeneratorCatalog.Names.Contains).Distinct()];
        settings.MediaFolders = (settings.MediaFolders ?? []).Where(folder => !string.IsNullOrWhiteSpace(folder)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (settings.InspectorWidth is not (>= 0 and < 4000)) settings.InspectorWidth = null;
        if (settings.PrepareWorkspace is not { IsValid: true }) settings.PrepareWorkspace = WorkspaceLayout.Prepare;
        if (settings.LiveWorkspace is not { IsValid: true }) settings.LiveWorkspace = WorkspaceLayout.Live;
        settings.Audio = (settings.Audio ?? new()).Checked();
        settings.Remote = (settings.Remote ?? new()).Checked();
        settings.Unattended = (settings.Unattended ?? new()).Checked();
        settings.Leds = (settings.Leds ?? new()).Checked();
        if (settings.RecoveryIntervalSeconds is < MinimumRecoveryInterval or > MaximumRecoveryInterval)
            settings.RecoveryIntervalSeconds = DefaultRecoveryInterval;
        if (settings.RecordingHeight is not (720 or 1080)) settings.RecordingHeight = 1080;
        if (settings.RecordingFramesPerSecond is not (30 or 60)) settings.RecordingFramesPerSecond = 30;
        return settings;
    }

    public void AddRecentSet(string path)
    {
        path = Path.GetFullPath(path);
        RemoveRecentSet(path);
        RecentSets.Insert(0, path);
        if (RecentSets.Count > MaximumRecentSets) RecentSets.RemoveRange(MaximumRecentSets, RecentSets.Count - MaximumRecentSets);
    }

    public void RemoveRecentSet(string path) =>
        RecentSets.RemoveAll(set => string.Equals(set, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>These conveniences may never interrupt the mixer. False means that the file could not be written.</summary>
    public bool Save() => _path is null || Publish(_path, ++_requested, JsonSerializer.Serialize(this, Format));

    /// <summary>Freeze settings on their owner before handing the disk write to a worker.</summary>
    public Task<bool> SaveAsync()
    {
        if (_path is not { } path) return Task.FromResult(true);
        var request = ++_requested;
        var json = JsonSerializer.Serialize(this, Format);
        return Task.Run(() => Publish(path, request, json));
    }

    private bool Publish(string path, long request, string json)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var published = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, json);
            lock (_saveGate)
            {
                // A newer save on the owner can reach the file before a scheduled write.
                if (request < _published) return true;
                File.Move(temporary, path, overwrite: true);
                _published = request;
                published = true;
                return true;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            if (!published)
            {
                try { File.Delete(temporary); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
