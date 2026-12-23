namespace VideoMixer.Core;

public sealed partial class MixerEngine
{
    public const string PerformanceLockMessage = "Performance lock is active. Unlock to edit the set.";
    public bool PerformanceLocked { get; private set; }
    public long PerformanceLockRevision { get; private set; }
    public event Action? PerformanceLockChanged;

    /// <summary>Protects authored set changes on the control owner while leaving live controls available.</summary>
    public void SetPerformanceLocked(bool locked)
    {
        if (PerformanceLocked == locked) return;
        PerformanceLocked = locked;
        PerformanceLockRevision++;
        EndEditGroup();
        // An unfinished recording could otherwise commit a saved gesture on a later transport tick.
        if (locked) _gestureRecording = null;
        PerformanceLockChanged?.Invoke();
    }
}
