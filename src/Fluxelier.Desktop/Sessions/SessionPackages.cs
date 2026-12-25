using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private static string PackageCacheDirectory => AppDataPaths.For("Packages");
    private Button SaveMenuButton()
    {
        var save = Ui.MenuAction("Save session", () => _ = SaveProject());
        save.InputGesture = new Avalonia.Input.KeyGesture(Avalonia.Input.Key.S, Avalonia.Input.KeyModifiers.Control);
        var export = Ui.MenuAction("Export portable package…", () => _ = ExportPackage());
        ToolTip.SetTip(export, "Includes the entire media library. Open the package on another computer with Open.");
        var shortcuts = Ui.MenuAction("Keyboard shortcuts…", OpenShortcuts);
        shortcuts.InputGesture = new Avalonia.Input.KeyGesture(Avalonia.Input.Key.F1);
        var flyout = new MenuFlyout { Items = {
            save, Ui.MenuAction("Save session as…", () => _ = SaveProject(saveAs: true)), export,
            new Separator(),
            shortcuts, Ui.MenuAction("System info…", () => _ = OpenSystemInfo()),
            Ui.MenuAction("Show check & diagnostics…", OpenShowCheck),
            Ui.MenuAction("Output profiles & mapping…", OpenOutputMapping),
            EditOnly(Ui.MenuAction("Recovery…", () => _ = OpenRecovery())) } };
        return new Button { Content = "Save ▾", Flyout = flyout, VerticalAlignment = VerticalAlignment.Center };
    }

    private IProgress<PackageProgress> PackageProgress(string label)
    {
        var job = _importCancellation;
        return new Progress<PackageProgress>(p => {
            if (!_closing && ReferenceEquals(job, _importCancellation))
                LibraryStatus($"{label} · {p.Files}/{p.TotalFiles} files · {p.Bytes / 1048576d:N1}/{p.TotalBytes / 1048576d:N1} MiB");
        });
    }

    private async Task ExportPackage()
    {
        if (_fileDialogOpen || _importing || _confirmingClose) return;
        _fileDialogOpen = true;
        try
        {
            var suggested = _projectPath is null ? "My set" : Path.GetFileName(_projectPath).Replace(".mix.json", "", StringComparison.OrdinalIgnoreCase);
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
                Title = "Export session and entire media library", SuggestedFileName = suggested + ".mixpack", DefaultExtension = "mixpack",
                FileTypeChoices = [new FilePickerFileType($"{Program.ProductName} portable package") { Patterns = ["*.mixpack"] }] });
            if (file?.TryGetLocalPath() is { } path) await ExportPackageTo(path);
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private Task<bool> ExportPackageTo(string path) => PrepareMediaJob("Exporting package", async token => {
        await SessionPackage.ExportAsync(path, _engine.Project, _engine.Limits, token, PackageProgress("Exporting"), overwrite: true);
        return true;
    }, _ => LibraryStatus("Exported " + Path.GetFileName(path) + " · session and media snapshot · live session unchanged"), editsSet: false);

    private async Task<bool> SaveSessionWithPackageMedia(string path)
    {
        var project = _engine.Project;
        var cache = PackageCacheDirectory;
        if (!SessionPackage.HasCachedMedia(project, cache))
        {
            await ProjectStorage.SaveAsync(path, project);
            return !_closing;
        }

        var saved = false;
        await PrepareMediaJob("Saving package media", async token =>
        {
            await SessionPackage.SaveSessionAsync(path, project, cache, token, PackageProgress("Copying package media"));
            saved = true;
            return saved;
        }, _ => { }, editsSet: false);
        // A cancellation after publication must not turn a completed save into a failure.
        return saved && !_closing && ReferenceEquals(project, _engine.Project);
    }

    private async Task<bool> OpenSessionPath(string path, string packageCache)
    {
        _fileDialogOpen = true;
        try { return await PrepareAndOpenSession(path, packageCache); }
        finally { _fileDialogOpen = false; _confirmingClose = false; }
    }

    private async Task<bool> PrepareAndOpenSession(string path, string packageCache)
    {
        if (!CanEdit()) return false;
        var editRevision = _engine.PerformanceLockRevision;
        MixerProject project;
        var packaged = Path.GetExtension(path).Equals(".mixpack", StringComparison.OrdinalIgnoreCase);
        var sessionPath = path;
        if (packaged)
        {
            PackageResult? candidate = null;
            if (!await PrepareMediaJob("Opening package", token => SessionPackage.ImportAsync(path, packageCache, _engine.Limits,
                token, PackageProgress("Checking and copying")), result => candidate = result) || candidate is null) return false;
            project = candidate.Project; sessionPath = candidate.SessionPath;
        }
        else project = await ProjectStorage.LoadAsync(path, _engine.Limits);
        // Keep extracted cache sessions immutable; the next Save asks for a normal destination.
        if (!await ReplaceSession(project, packaged ? null : sessionPath, editRevision)) return false;
        RememberSet(path);
        SetStatus("Opened " + Path.GetFileName(path) + (packaged ? " · local media ready · clips stopped" : ""));
        return true;
    }

    private async Task<bool> ReplaceSession(MixerProject project, string? sessionPath, long editRevision)
    {
        if (_closing || !CanEdit(editRevision)) return false;
        _fileDialogOpen = false;
        _confirmingClose = true;
        if (_dirty && !await ConfirmDiscard()) { SetStatus("Opening cancelled · current session retained"); return false; }
        await _recoveryWrite;
        if (_closing || !CanEdit(editRevision)) return false;
        _learnTarget = null; _cutClips = null;
        _engine.Load(project);
        _projectPath = sessionPath;
        _dirty = false; Refresh();
        await ClearRecovery();
        return true;
    }
}
