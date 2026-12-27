namespace Fluxelier.Core;

public enum UnattendedPlayback { None, Autopilot, FirstColumn, FirstCue, Feeds }

public readonly record struct ScreenPlace(string? Name, int X, int Y, int Width, int Height);

/// <summary>An output window and the screen it belongs to.</summary>
public sealed record OutputPlacement
{
    public Guid? Profile { get; init; }
    public Guid? Feed { get; init; }
    public ScreenPlace Screen { get; init; }
    /// <summary>Number of the screen in the list of Windows.</summary>
    public int Index { get; init; }
    public bool FullScreen { get; init; }

    /// <summary>
    /// Windows can number and move screens differently after a restart. The same model with the same size counts first,
    /// then the same place on the desktop, then the number. Null if the screen is not connected.
    /// </summary>
    public int? FindScreen(IReadOnlyList<ScreenPlace> screens)
    {
        int? Match(Func<ScreenPlace, bool> condition)
        {
            var hits = Enumerable.Range(0, screens.Count).Where(index => condition(screens[index])).ToArray();
            return hits.Length == 0 ? null : hits.Contains(Index) ? Index : hits[0];
        }
        return Match(screen => screen == Screen) ??
            Match(screen => !string.IsNullOrEmpty(Screen.Name) && screen.Name == Screen.Name && screen.Width == Screen.Width && screen.Height == Screen.Height) ??
            Match(screen => screen.X == Screen.X && screen.Y == Screen.Y) ??
            (Index >= 0 && Index < screens.Count && screens[Index].Width == Screen.Width && screens[Index].Height == Screen.Height ? Index : null);
    }
}

/// <summary>What Fluxelier does on this computer when it starts without an operator.</summary>
public sealed class UnattendedSettings
{
    public const int MaximumOutputs = 4, MinimumDelay = 3, MaximumDelay = 120;
    public bool Enabled { get; set; }
    public string? SetPath { get; set; }
    public UnattendedPlayback Playback { get; set; }
    /// <summary>Time to cancel the start.</summary>
    public int DelaySeconds { get; set; } = 10;
    public bool LockEdits { get; set; } = true;
    public bool Remote { get; set; }
    public List<OutputPlacement> Outputs { get; set; } = [];

    internal UnattendedSettings Checked()
    {
        if (string.IsNullOrWhiteSpace(SetPath)) (SetPath, Enabled) = (null, false);
        if (!Enum.IsDefined(Playback)) Playback = UnattendedPlayback.None;
        DelaySeconds = Math.Clamp(DelaySeconds, MinimumDelay, MaximumDelay);
        Outputs = (Outputs ?? []).Where(output => output is not null).Take(MaximumOutputs).ToList();
        return this;
    }
}

/// <summary>The remote control page of this computer.</summary>
public sealed class RemoteSettings
{
    public int Port { get; set; } = 8765;
    /// <summary>The network that was chosen last. Another one is used if it is gone.</summary>
    public string? Address { get; set; }
    /// <summary>Only set if the user wants phones to connect again after a restart without a new code.</summary>
    public string? Key { get; set; }

    internal RemoteSettings Checked()
    {
        if (Port is < 1024 or > 65535) Port = 8765;
        if (!System.Net.IPAddress.TryParse(Address, out _)) Address = null;
        if (Key is not { Length: 32 } || !Key.All(char.IsAsciiHexDigit)) Key = null;
        return this;
    }
}
