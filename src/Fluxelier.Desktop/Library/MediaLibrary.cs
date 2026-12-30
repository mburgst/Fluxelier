using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed record ResourceDrag(MixerProject Project, Guid[] ResourceIds, long EditRevision);
internal static class ResourceTransfer
{
    internal static readonly DataFormat<ResourceDrag> Format = DataFormat.CreateInProcessFormat<ResourceDrag>("videomixer-resources");
}

public sealed partial class MainWindow
{
    private CancellationTokenSource? _importCancellation;
    private Button _cancelImport = null!;
    private readonly MediaProbeCache _probes = new(FfmpegLocator.FindProbe());

    private void OpenSetSources() => OpenBrowser(MediaPanel.Place.Set);

    private Action FindPlacementsFor(IReadOnlyList<MediaTile> selection)
    {
        var project = _engine.Project;
        var ids = selection.Select(tile => tile.Resource).OfType<Guid>().ToHashSet();
        return () =>
        {
            if (!ReferenceEquals(project, _engine.Project) || ids.Count == 0 ||
                project.Resources.Count(resource => ids.Contains(resource.Id)) != ids.Count)
            {
                SetStatus("The set or selected sources changed. Select the sources again.");
                return;
            }
            _ = FindMatrixClip(ids);
        };
    }

    /// <summary>What can be done with some sources of the set, beside putting them into the matrix.</summary>
    private IEnumerable<Control> SourceCommands(IReadOnlyList<MediaTile> tiles)
    {
        var chosen = tiles.Select(tile => tile.Resource).ToHashSet();
        var sources = _engine.Project.Resources.Where(resource => chosen.Contains(resource.Id)).ToArray();
        if (sources.Length == 0) yield break;
        yield return Ui.MenuAction("Find placements…", FindPlacementsFor(tiles));
        if (sources is [{ } single] && !single.Kind.IsLiveInput())
        {
            yield return Ui.MenuAction("Details…", () => _ = InspectResource(single.Id));
            if (single.Kind.IsFileBacked()) yield return EditOnlyNow(Ui.MenuAction("Relink…", () => _ = RelinkResource(single.Id)));
        }
        if (sources.Any(source => source.Kind == SourceKind.Video)) yield return CopyMenu("Playback copy", () => VideosAmong(chosen));
        var used = ResourceCatalog.EnumerateUses(_engine.Project).Any(use => chosen.Contains(use.ResourceId));
        var remove = EditOnlyNow(Ui.MenuAction(used ? "Remove from this set · in use" : "Remove from this set", () => RemoveSources([.. sources.Select(source => source.Id)])));
        remove.IsEnabled &= !used;
        yield return remove;
    }

    private MediaResource[] VideosAmong(HashSet<Guid?>? ids = null) =>
        [.. _engine.Project.Resources.Where(resource => resource.Kind == SourceKind.Video && (ids is null || ids.Contains(resource.Id)))];

    private Guid[] UnusedSources()
    {
        var used = ResourceCatalog.EnumerateUses(_engine.Project).Select(use => use.ResourceId).ToHashSet();
        return [.. _engine.Project.Resources.Where(resource => !used.Contains(resource.Id)).Select(resource => resource.Id)];
    }

    private void RemoveSources(IReadOnlyList<Guid> ids)
    {
        if (ids.Count == 0) { SetStatus("Every source of this set is in use."); return; }
        var result = _engine.RemoveResources(ids);
        SetStatus(result.Success ? $"Removed {(ids.Count == 1 ? "1 source" : $"{ids.Count} sources")} from the set · the files stay where they are · Undo available" : result.Error!);
    }

    private IEnumerable<Control> SetCommands()
    {
        yield return EditOnlyNow(Ui.MenuAction("Add files…", () => _ = ImportLibraryFiles()));
        yield return EditOnlyNow(Ui.MenuAction("Add from YouTube…", () => _ = OpenYoutubeImport(library: true)));
        yield return EditOnlyNow(Ui.MenuAction("Add from Shadertoy…", () => _ = OpenShadertoyImport(library: true)));
        yield return new Separator();
        yield return EditOnlyNow(Ui.MenuAction("Find missing files…", () => _ = FindMissingResources([])));
        var unused = UnusedSources();
        var show = Ui.MenuAction($"Select {unused.Length} unused", () => _browser.Select(unused));
        var remove = EditOnlyNow(Ui.MenuAction($"Remove {unused.Length} unused", () => RemoveSources(unused)));
        show.IsEnabled = unused.Length > 0;
        remove.IsEnabled &= unused.Length > 0;
        yield return show;
        yield return remove;
        yield return new Separator();
        yield return CopyMenu("Playback copies of all videos", () => VideosAmong());
    }

    private void InsertLibraryResources(ResourceDrag drag, Guid layerId, int slot)
    {
        if (!CanEdit(drag.EditRevision)) return;
        if (_importing || !ReferenceEquals(drag.Project,_engine.Project)) { SetStatus("Import busy or session changed; nothing inserted."); return; }
        _learnTarget = null;
        var result = _engine.PlaceResources(drag.ResourceIds,layerId,slot);
        if (!result.Success) { SetStatus(result.Error!); return; }
        SelectPlaced(layerId,slot,result.ClipIds);
        SetStatus($"Added {(result.ClipIds.Count == 1 ? "1 clip" : $"{result.ClipIds.Count} clips")} to {_engine.Find(layerId)!.Name}");
    }
    private async Task ImportLibraryFiles()
    {
        if (_fileDialogOpen || _importing || !CanEdit()) return;
        var editRevision = _engine.PerformanceLockRevision;
        _fileDialogOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Add sources to this set", AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Visual media") { Patterns = MediaImport.Extensions.Select(e => "*"+e).ToArray() }] });
            if (files.Count > 0 && CanEdit(editRevision)) await ImportLibraryPaths(files.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray());
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }
    private Task ImportLibraryPaths(string[] paths) => PrepareImport(paths,ResourceCatalog.Maximum,batch =>
    {
        // An embedded shader belongs to its clip and has no file that the library could keep.
        var files = batch.Clips.Where(clip => clip.Kind != SourceKind.Generator).ToArray();
        if (files.Length == 0) { SetStatus("Drop ISF and GLSL main() files into the matrix to create editable shader clips."); return; }
        var result = _engine.AddResources(files);
        if (!result.Success) { SetStatus(result.Error!); return; }
        _browser.Select(result.ResourceIds);
        SetStatus((result.Added == 1 ? "1 new source" : $"{result.Added} new sources") + (result.ResourceIds.Count > result.Added ? $", {result.ResourceIds.Count - result.Added} already there" : "") + " · drag them into the matrix to use them." + ImportWarnings(batch));
    });
    private static string ImportWarnings(MediaImport.Batch batch) => batch.Errors.Count == 0 ? "" :
        $" Skipped {batch.Errors.Count}: "+string.Join(" · ",batch.Errors.Take(3));

    private async Task PrepareImport(string[] paths, int maximum, Action<MediaImport.Batch> commit)
    {
        if (!CanEdit()) return;
        if (_importing) { SetStatus("An import is already running."); return; }
        if (paths.Length > maximum) { SetStatus($"Import at most {maximum} files in this operation. Nothing changed."); return; }
        var project = _engine.Project;
        using var cancellation = new CancellationTokenSource(); _importCancellation = cancellation;
        _importing = _editingMediaJob = true; _cancelImport.IsVisible = true;
        try
        {
            SetStatus($"Checking {paths.Length} file(s)…");
            var progress = new Progress<MediaImport.Progress>(p => {
                if (!_closing && ReferenceEquals(_importCancellation,cancellation)) SetStatus($"Checking {p.Processed}/{p.Total} · {p.FileName}");
            });
            var batch = await Task.Run(() => MediaImport.PrepareBatch(paths,cancellation.Token,progress),cancellation.Token);
            batch = await CheckShaders(batch,cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (_closing || !ReferenceEquals(project,_engine.Project)) { SetStatus("Session changed; import cancelled."); return; }
            if (batch.Clips.Count == 0) { SetStatus("No supported files."+ImportWarnings(batch)); return; }
            commit(batch); // Single-owner commit only after the complete preparation succeeded.
        }
        catch (OperationCanceledException) { SetStatus("Import cancelled · nothing was added."); }
        catch (Exception error) { ShowError(error); }
        finally { _importCancellation = null; _importing = _editingMediaJob = false; _cancelImport.IsVisible = false; }
    }

    /// <summary>Leaves out the ISF shaders that this graphics card cannot run, before they reach the matrix.</summary>
    private async Task<MediaImport.Batch> CheckShaders(MediaImport.Batch batch, CancellationToken cancellation)
    {
        if (batch.Clips.All(clip => clip.Effects.Count == 0)) return batch;
        var (clips, errors) = (new List<ClipDefinition>(), batch.Errors.ToList());
        foreach (var clip in batch.Clips)
        {
            try
            {
                if (clip.Effects.FirstOrDefault()?.Isf is { } shader) await _preview.ValidateIsfAsync(shader, cancellation);
                clips.Add(clip);
            }
            catch (Exception error) when (error is InvalidDataException or TimeoutException or InvalidOperationException) { errors.Add(clip.Name + ": " + error.Message); }
        }
        return new(clips, errors);
    }

    /// <summary>Files, clips and links that are dropped onto the sources of the set join them without a place in the matrix.</summary>
    private void WireSourceDrop(Control target)
    {
        DragDrop.SetAllowDrop(target,true);
        target.AddHandler(DragDrop.DragOverEvent,(_,e) => {
            if (_browser.Current != MediaPanel.Place.Set) return;
            e.Handled = true; e.DragEffects = DragDropEffects.None;
            if (_importing || _engine.PerformanceLocked) return;
            if (e.DataTransfer.Contains(DataFormat.File) || e.DataTransfer.TryGetValue(ClipDragFormat) is { } clips && ReferenceEquals(clips.Project,_engine.Project) && clips.EditRevision == _engine.PerformanceLockRevision)
                e.DragEffects = DragDropEffects.Copy;
            else if (IsYoutubeLink(e.DataTransfer.TryGetText()) || IsShadertoyLink(e.DataTransfer.TryGetText())) e.DragEffects = DragDropEffects.Copy;
        });
        target.AddHandler(DragDrop.DropEvent,async (_,e) => {
            if (_browser.Current != MediaPanel.Place.Set) return;
            e.Handled = true; e.DragEffects = DragDropEffects.None;
            if (_importing || _engine.PerformanceLocked) return;
            try
            {
                if (e.DataTransfer.TryGetFiles() is { } files)
                {
                    var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
                    e.DragEffects = DragDropEffects.Copy; await ImportLibraryPaths(paths);
                }
                else if (e.DataTransfer.TryGetValue(ClipDragFormat) is { } drag && ReferenceEquals(drag.Project,_engine.Project) && drag.EditRevision == _engine.PerformanceLockRevision)
                {
                    var sources = _engine.CopyClips(drag.LayerId,drag.Ids); var result = _engine.AddResources(sources);
                    if (!result.Success) { SetStatus(result.Error!); return; }
                    e.DragEffects = DragDropEffects.Copy; _browser.Select(result.ResourceIds);
                    SetStatus("These are the sources of the clips.");
                }
                else if (e.DataTransfer.TryGetText() is { } link && IsYoutubeLink(link))
                { e.DragEffects = DragDropEffects.Copy; await OpenYoutubeImport(link,library:true); }
                else if (e.DataTransfer.TryGetText() is { } shaderLink && IsShadertoyLink(shaderLink))
                { e.DragEffects = DragDropEffects.Copy; await OpenShadertoyImport(shaderLink,library:true); }
            }
            catch (Exception error) { ShowError(error); }
        });
    }
}
