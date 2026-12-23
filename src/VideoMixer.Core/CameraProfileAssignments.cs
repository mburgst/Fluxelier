using System.Collections.Immutable;

namespace VideoMixer.Core;

public sealed record CameraProfileRememberedAssignment(string SourceKey, string? SourceName, string DeviceId, string? TargetName);

public sealed partial class CameraProfileStore
{
    public ImmutableArray<CameraProfileRememberedAssignment> SavedAssignments => _rememberedAssignments.Values.ToImmutableArray();

    public Task UpdateRememberedAssignmentAsync(CameraProfileRememberedAssignment expected, string? sourceName, string deviceId,
        string? targetName, CancellationToken cancellation = default)
    {
        sourceName = string.IsNullOrWhiteSpace(sourceName) ? null : sourceName.Trim();
        if (!LiveCaptureDeviceId.IsValid(deviceId) || sourceName is not null && !IsLabel(sourceName))
            throw new InvalidDataException("Choose a local video input and use a source name of up to 128 characters on one line.");
        var updated = expected with { SourceName = sourceName, DeviceId = deviceId, TargetName = NormalizeCameraLabel(targetName) };
        return ChangeRememberedAssignmentAsync(expected, updated, cancellation);
    }

    public Task DeleteRememberedAssignmentAsync(CameraProfileRememberedAssignment expected, CancellationToken cancellation = default) =>
        ChangeRememberedAssignmentAsync(expected, null, cancellation);

    private async Task ChangeRememberedAssignmentAsync(CameraProfileRememberedAssignment expected,
        CameraProfileRememberedAssignment? updated, CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            if (!Loaded) throw new InvalidOperationException("Reload the camera assignments before saving.");
            if (_rememberedAssignments.GetValueOrDefault(expected.SourceKey) != expected)
                throw new InvalidOperationException("The saved camera assignment changed. Reload before editing.");
            if (updated == expected) return;
            var assignments = updated is null ? _rememberedAssignments.Remove(expected.SourceKey) :
                _rememberedAssignments.SetItem(expected.SourceKey, updated);
            await WriteLibraryAsync(Profiles, assignments, cancellation);
        }
        finally { _gate.Release(); }
    }
}
