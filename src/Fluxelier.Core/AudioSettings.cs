namespace Fluxelier.Core;

/// <summary>The sound input of this computer and what it controls.</summary>
public sealed class AudioSettings
{
    public const int Bands = 3;

    /// <summary>Name of the chosen source, or null while no input is used.</summary>
    public string? SourceName { get; set; }
    /// <summary>Windows endpoint ID. A chosen source without an ID is the current default output.</summary>
    public string? SourceId { get; set; }
    /// <summary>The source is an output whose sound is recorded.</summary>
    public bool SourceIsOutput { get; set; }
    public bool Tempo { get; set; }
    public bool Record { get; set; }
    /// <summary>Number of the macro that bass, mids and highs drive, from 1 to 8, or 0.</summary>
    public int[] Macros { get; set; } = new int[Bands];
    public double AttackMilliseconds { get; set; } = 20;
    public double ReleaseMilliseconds { get; set; } = 300;
    public double Sensitivity { get; set; } = 1;

    internal AudioSettings Checked()
    {
        if (string.IsNullOrWhiteSpace(SourceName)) (SourceName, SourceId, SourceIsOutput) = (null, null, false);
        Macros = Enumerable.Range(0, Bands).Select(band => Macros?.ElementAtOrDefault(band) ?? 0)
            .Select(macro => macro is >= 1 and <= PerformanceState.MacroCount ? macro : 0).ToArray();
        AttackMilliseconds = Limit(AttackMilliseconds, 5, 1000, 20);
        ReleaseMilliseconds = Limit(ReleaseMilliseconds, 20, 3000, 300);
        Sensitivity = Limit(Sensitivity, .25, 4, 1);
        return this;
    }

    private static double Limit(double value, double minimum, double maximum, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}
