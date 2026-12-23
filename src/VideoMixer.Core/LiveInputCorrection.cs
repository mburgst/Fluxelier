namespace VideoMixer.Core;

/// <summary>Input correction. Temperature, tint and black point are percent values.</summary>
public readonly record struct LiveInputCorrection(double Temperature, double Tint, double ExposureEv, double BlackPoint)
{
    public bool IsValid => Temperature is >= -100 and <= 100 && Tint is >= -100 and <= 100 &&
        ExposureEv is >= -3 and <= 3 && BlackPoint is >= -20 and <= 20;
}

public readonly record struct LiveInputCorrectionEdit(string DeviceId, LiveInputCorrection Expected, LiveInputCorrection Value);

public sealed partial class MixerEngine
{
    public bool ApplyLiveInputCorrection(MixerProject expectedProject, string deviceId,
        LiveInputCorrection expected, LiveInputCorrection value) =>
        ApplyLiveInputCorrections(expectedProject, [new(deviceId, expected, value)]);

    public bool ApplyLiveInputCorrections(MixerProject expectedProject, IReadOnlyList<LiveInputCorrectionEdit> edits)
    {
        if (PerformanceLocked || !ReferenceEquals(Project, expectedProject) ||
            edits.Count is < 1 or > ResourceCatalog.Maximum) return false;
        var corrections = Project.LiveInputCorrections;
        var devices = new HashSet<string>(StringComparer.Ordinal);
        var changes = new List<LiveInputCorrectionEdit>(edits.Count);
        var count = corrections.Count;
        foreach (var edit in edits)
        {
            if (!LiveCaptureDeviceId.IsValid(edit.DeviceId) || !devices.Add(edit.DeviceId) || !edit.Value.IsValid ||
                edit.Expected != corrections.GetValueOrDefault(edit.DeviceId)) return false;
            if (edit.Expected == edit.Value) continue;
            changes.Add(edit);
            if (edit.Value == default) count--;
            else if (!corrections.ContainsKey(edit.DeviceId)) count++;
        }
        if (count > ResourceCatalog.Maximum) return false;
        if (changes.Count == 0) return true;

        void Apply(bool undo)
        {
            var updated = expectedProject.LiveInputCorrections.ToBuilder();
            foreach (var edit in changes)
            {
                var correction = undo ? edit.Expected : edit.Value;
                if (correction == default) updated.Remove(edit.DeviceId);
                else updated[edit.DeviceId] = correction;
            }
            expectedProject.LiveInputCorrections = updated.ToImmutable();
            Changed?.Invoke(ChangeKind.Parameter);
        }

        Apply(false);
        RecordEdit(edits.Count == 1 ? "Camera matching" : "Automatic camera matching", () => Apply(true), () => Apply(false));
        return true;
    }
}
