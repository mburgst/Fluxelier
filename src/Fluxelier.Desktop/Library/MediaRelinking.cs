using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal static class MissingFiles
{
    // A disconnected share can block inside File.Exists. Check cancellation between paths.
    internal static Task<HashSet<string>> FindAsync(string[] paths, CancellationToken token) => Task.Run(() =>
    {
        var missing = new HashSet<string>();
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(path)) missing.Add(path);
        }
        token.ThrowIfCancellationRequested();
        return missing;
    }, token);
}

public sealed partial class MainWindow
{
    private IProgress<RelinkProgress> MediaProgress(string label)
    {
        var job = _importCancellation;
        return new Progress<RelinkProgress>(p => {
            if (!_closing && ReferenceEquals(job,_importCancellation))
                SetStatus($"{label} · {p.Processed}"+(p.Total > 0 ? $"/{p.Total}" : " files")+" · "+p.Name);
        });
    }
    private async Task<bool> PrepareMediaJob<T>(string label, Func<CancellationToken,Task<T>> prepare, Action<T> commit, bool editsSet = true)
    {
        if (editsSet && !CanEdit()) return false;
        if (_importing) { SetStatus("A media operation is already running."); return false; }
        var project = _engine.Project;
        var editRevision = _engine.PerformanceLockRevision;
        using var cancellation = new CancellationTokenSource(); _importCancellation = cancellation;
        _importing = true; _editingMediaJob = editsSet; _cancelImport.IsVisible = true;
        try
        {
            SetStatus(label+"…");
            var result = await prepare(cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (_closing || !ReferenceEquals(project,_engine.Project)) { SetStatus("Session changed; operation cancelled."); return false; }
            if (editsSet && !CanEdit(editRevision)) return false;
            commit(result); return true;
        }
        catch (OperationCanceledException) { SetStatus("Media operation cancelled · session unchanged."); return false; }
        catch (Exception error) { AppLog.Write(error.ToString()); SetStatus(error.Message+" · session unchanged."); return false; }
        finally { _importCancellation = null; _importing = _editingMediaJob = false; _cancelImport.IsVisible = false; }
    }

    private async Task InspectResource(Guid id, Window? owner = null)
    {
        if (_importing || _fileDialogOpen || _engine.Project.Resources.FirstOrDefault(r => r.Id == id) is not { } resource ||
            resource.Kind.IsLiveInput()) return;
        _fileDialogOpen = true;
        try
        {
            MediaMetadata? metadata = null; string? failure = null;
            var accepted = await PrepareMediaJob("Inspecting "+resource.Name, async token => {
                try { return (Metadata:(MediaMetadata?)await Task.Run(() => _probes.ReadAsync(resource.Kind,resource.Source,token), token),Error:(string?)null); }
                catch (Exception error) when (error is not OperationCanceledException) { return (Metadata:(MediaMetadata?)null,Error:(string?)error.Message); }
            }, result => { metadata = result.Metadata; failure = result.Error; }, editsSet: false);
            if (!accepted || !_engine.Project.Resources.Any(current => ReferenceEquals(current, resource))) return;
            SetStatus(metadata is null ? failure! : resource.Name+" · "+metadata.Summary);
            await new MediaInspectionWindow(resource,metadata,failure).ShowToolDialog(owner ?? this);
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private async Task RelinkResource(Guid id, Window? owner = null)
    {
        if (_importing || _fileDialogOpen || !CanEdit() || _engine.Project.Resources.FirstOrDefault(r => r.Id == id) is not { } resource || !resource.Kind.IsFileBacked()) return;
        var editRevision = _engine.PerformanceLockRevision;
        var project = _engine.Project; _fileDialogOpen = true;
        try
        {
            var files = await (owner?.StorageProvider ?? StorageProvider).OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = "Replacement for "+resource.Name+" · same media type", AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Visual media") { Patterns = MediaImport.Extensions.Select(e => "*"+e).ToArray() }] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path && CanEdit(editRevision))
                await ApplyRelinkCandidates(project,[new(resource,[path],path,"Selected replacement")]);
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private async Task FindMissingResources(IReadOnlyList<Guid> selected)
    {
        if (_importing || _fileDialogOpen || !CanEdit()) return;
        var editRevision = _engine.PerformanceLockRevision;
        var project = _engine.Project; var all = project.Resources.ToArray(); var ids = selected.ToHashSet();
        var candidates = all.Where(r => r.Kind.IsFileBacked() && (ids.Count == 0 || ids.Contains(r.Id))).ToArray();
        _fileDialogOpen = true;
        try
        {
            HashSet<string> missingPaths = [];
            var paths = candidates.Select(r => r.Source).Distinct().ToArray();
            if (!await PrepareMediaJob("Checking source files", token => MissingFiles.FindAsync(paths, token),
                result => missingPaths = result)) return;
            if (!all.SequenceEqual(project.Resources)) { SetStatus("Sources changed. Check missing files again."); return; }
            _browser.UpdateMissing(project, paths, missingPaths);
            var missing = candidates.Where(r => missingPaths.Contains(r.Source)).ToArray();
            if (missing.Length == 0)
            {
                SetStatus(ids.Count == 0 ? "All source files were found." : "No files are missing from the selection.");
                return;
            }
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions {
                Title = $"Find {missing.Length} missing source(s) in a folder", AllowMultiple = false });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } folder || !ReferenceEquals(project,_engine.Project) || !CanEdit(editRevision)) return;
            RelinkPlan? plan = null;
            var prepared = await PrepareMediaJob("Searching folder",token => {
                var progress = MediaProgress("Searching");
                return Task.Run(() => RelinkPlanner.Search(folder,missing,all,token,progress),token);
            }, result => plan = result);
            if (!prepared || plan is null) return;
            SetStatus($"Search complete · {plan.FilesScanned:N0} files · review proposed paths.");
            var chosen = await new RelinkReviewWindow(plan).ShowToolDialog<IReadOnlyList<RelinkCandidate>?>(this);
            if (chosen is { Count: > 0 } && CanEdit(editRevision)) await ApplyRelinkCandidates(project,chosen);
            else SetStatus("Relinking cancelled · no source paths changed.");
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private async Task ApplyRelinkCandidates(MixerProject project, IReadOnlyList<RelinkCandidate> candidates)
    {
        if (!ReferenceEquals(project,_engine.Project)) { SetStatus("Session changed; no sources relinked."); return; }
        await PrepareMediaJob("Checking replacements",token => {
            var progress = MediaProgress("Checking");
            return Task.Run(() => RelinkValidation.PrepareAsync(candidates,_probes,token,progress), token);
        }, paths => {
            // Recheck source identity after dialogs/async work, then commit on the single UI owner.
            if (candidates.Any(c => project.Resources.FirstOrDefault(r => r.Id == c.Resource.Id) is not { } current ||
                current.Kind != c.Resource.Kind || current.Source != c.Resource.Source))
                throw new InvalidOperationException("The source selection changed. Retry relinking.");
            var result = _engine.RelinkResources(paths);
            if (!result.Success) throw new InvalidDataException(result.Error);
            RefreshVisibleThumbnails();
            SetStatus(result.Resources == 0 ? "Source paths are unchanged. Click an active clip again to restart its decoder." :
                $"Relinked {result.Resources} {(result.Resources == 1 ? "source" : "sources")} · {ClipPresentation.ResourceUsage(result.Clips, result.Patches)}" +
                (result.Patches > 0 ? " · Launch the affected patches again to play the new media." : "") + " · Undo available");
        });
    }
}
