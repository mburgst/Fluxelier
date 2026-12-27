namespace Fluxelier.Core;

/// <summary>Restarts an unattended program that has ended with an error. Closing it by hand ends the supervision.</summary>
public sealed class CrashRestart
{
    private static readonly TimeSpan First = TimeSpan.FromSeconds(3), Longest = TimeSpan.FromMinutes(5), Healthy = TimeSpan.FromMinutes(10);
    private TimeSpan _delay = First;

    /// <summary>The pause before the next start. It grows while the program does not get far, so a broken driver does not keep the computer busy.</summary>
    public TimeSpan? Next(int exitCode, TimeSpan ran)
    {
        if (exitCode == 0) return null;
        if (ran >= Healthy) _delay = First;
        var delay = _delay;
        _delay = _delay * 2 < Longest ? _delay * 2 : Longest;
        return delay;
    }
}
