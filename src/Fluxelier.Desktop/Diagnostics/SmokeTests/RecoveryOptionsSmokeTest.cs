using Avalonia.Input;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyRecoveryOptions(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Recovery options · " + name);
            checks["Recovery options · " + name] = true;
        }

        if (Program.SmokeReport is null || _recovery is not null || !_recoveryWrite.IsCompleted)
            throw new InvalidOperationException("Recovery tests require isolated storage and in-memory settings.");
        var root = Path.Combine(directory, "recovery-options-" + Guid.NewGuid().ToString("N"));
        using var store = new RecoveryStorage(root);
        var original = Path.Combine(root, "original.mix.json");
        await File.WriteAllTextAsync(original, "untouched");
        var before = (_revision, _engine.Project, _engine.UndoCount);
        var saved = (_settings.RecoveryIntervalSeconds, _dirty, _projectPath);
        try
        {
            _dirty = false;
            _projectPath = original;
            _recovery = store;
            ResetRecovery();
            OpenCommandSearch();
            _commandSearch.Query.Text = "Save recovery snapshot now";
            Check(_commandSearch.Shown.FirstOrDefault()?.Name == "Save recovery snapshot now", "Find manual snapshots");
            _commandSearch.Query.Text = "Recovery options";
            Check(_commandSearch.Shown.FirstOrDefault()?.Name == "Recovery options…", "Find automatic recovery preferences");
            SmokeKey(_commandSearch.Query, Key.Enter);
            await AwaitGroupLayout(() => _recoveryOptions?.IsVisible == true, "recovery options");
            var window = _recoveryOptions!;
            OpenRecoveryOptions();
            Check(ReferenceEquals(window, _recoveryOptions) && window.State.Text == "No unsaved changes",
                "One window tracks the current set");
            window.Interval.Text = "300";
            await AwaitGroupLayout(() => window.Apply.IsEnabled, "a valid recovery interval");
            window.Interval.Text = "301";
            await AwaitGroupLayout(() => !window.Apply.IsEnabled, "the upper recovery limit");
            window.Interval.Text = "4";
            SmokeKey(window.Interval, Key.Enter);
            Check(_settings.RecoveryIntervalSeconds == saved.RecoveryIntervalSeconds, "An invalid interval cannot be applied");
            window.Interval.Text = "300";
            await AwaitGroupLayout(() => window.Apply.IsEnabled, "the maximum interval");
            SmokeClick(window.Apply);
            Check(_settings.RecoveryIntervalSeconds == 300, "The interval is applied on this computer");

            SmokeClick(window.SaveNow);
            await _recoveryWrite;
            await AwaitGroupLayout(() => window.State.Text == "Snapshot up to date" && window.SaveNow.IsEnabled,
                "a completed recovery snapshot");
            var stamp = _recoverySavedAt;
            Check(stamp.HasValue && window.Last.Text!.Contains(stamp.Value.ToLocalTime().ToString("T")) &&
                !_dirty && _projectPath == original && await File.ReadAllTextAsync(original) == "untouched" &&
                before == (_revision, _engine.Project, _engine.UndoCount), "Manual snapshot leaves the set, its file and Undo untouched");

            SmokeClick(SmokeButton(window, "Default"));
            await AwaitGroupLayout(() => window.Apply.IsEnabled, "the default interval");
            SmokeClick(window.Apply);
            Check(_settings.RecoveryIntervalSeconds == 20, "Default restores the original cadence");
            await SmokeCapture(window, Path.Combine(directory, "recovery-options.png"));
            checks["recovery-options.png"] = "recovery-options.png";

            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await AwaitGroupLayout(() => window.ClientSize.Width <= window.MinWidth + 1, "compact recovery options");
            Check(window.SaveNow.Bounds.Width > 200 && window.Interval.Bounds.Width > 44 && window.Apply.Bounds.Height > 0 &&
                SmokeButton(window, "Close").Bounds.Height > 0, "Compact controls retain a usable size");
            using (var blocked = new FileStream(Path.Combine(root, "catalog.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                SaveRecoveryNow();
                await _recoveryWrite;
                await AwaitGroupLayout(() => window.State.Text == "Snapshot failed", "a failed snapshot");
                Check(_recoverySavedAt == stamp && window.SaveNow.IsEnabled, "A failed write preserves the last success and permits retry");
            }

            // Age the last attempt without sleeping or editing the live project.
            _dirty = true;
            _recoveryRevision = -1;
            _recoveryAttempt = _clock.Elapsed - TimeSpan.FromSeconds(8);
            var prior = _recoveryWrite;
            RecoveryHeartbeat();
            Check(ReferenceEquals(prior, _recoveryWrite) && RecoveryDelay > 0, "The automatic writer observes the minimum interval");
            window.Interval.Text = "5";
            SmokeKey(window.Interval, Key.Enter);
            RecoveryHeartbeat();
            await _recoveryWrite;
            Check(!ReferenceEquals(prior, _recoveryWrite) && _recoveryRevision == _revision && _recoveryError is null,
                "Shortening the interval takes effect without a restart");
            prior = _recoveryWrite;
            _recoveryAttempt = null;
            RecoveryHeartbeat();
            Check(ReferenceEquals(prior, _recoveryWrite), "An unchanged revision is skipped");
            _dirty = false;
            _recoveryProject = new MixerEngine().Project;
            Check(ReadRecovery().SavedAt is null, "Another set cannot inherit a success timestamp");
            SaveRecoveryNow();
            await ClearRecovery();
            Check(_recoverySavedAt is null && !Directory.EnumerateFiles(root, "*.recovery.json").Any(),
                "Clearing recovery drains in-flight writes and clears their status");
            SmokeKey(window, Key.Escape);
            Check(_recoveryOptions is null, "Escape closes the options window");
        }
        finally
        {
            _recoveryOptions?.Close();
            _dirty = false;
            await _recoveryWrite;
            _recovery = null;
            ResetRecovery();
            (_settings.RecoveryIntervalSeconds, _dirty, _projectPath) = saved;
            store.Dispose();
            File.Delete(original);
            File.Delete(Path.Combine(root, "catalog.lock"));
            if (!Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root);
        }
    }
}
