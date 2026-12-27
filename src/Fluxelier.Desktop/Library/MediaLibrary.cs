using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private MediaLibraryWindow? _libraryWindow;
    private CancellationTokenSource? _importCancellation;
    private Button _cancelImport = null!;
    private readonly MediaProbeCache _probes = new(FfmpegLocator.FindProbe());

    private void OpenLibrary()
    {
        if (_libraryWindow is not null) { _libraryWindow.Activate(); return; }
        var window = new MediaLibraryWindow(_engine,_thumbnails,_probes);
        _libraryWindow = window;
        window.VisibleResourcesChanged += RefreshVisibleThumbnails;
        window.ImportRequested += () => _ = ImportLibraryFiles();
        window.YoutubeRequested += () => _ = OpenYoutubeImport(library:true);
        window.ShadertoyRequested += () => _ = OpenShadertoyImport(library:true);
        window.CancelImportRequested += () => _importCancellation?.Cancel();
        window.CreateProxiesRequested += ids => _ = CreateLibraryProxies(window, ids);
        window.InspectRequested += id => _ = InspectResource(id);
        window.PreviewRequested += id => _ = PreviewResource(id);
        window.RelinkRequested += id => _ = RelinkResource(id);
        window.FindMissingRequested += ids => _ = FindMissingResources(ids);
        window.InsertRequested += ids => InsertLibraryResources(new(_engine.Project,ids.ToArray(),_engine.PerformanceLockRevision),_selectedLayer,_selectedSlot);
        window.RemoveRequested += ids => {
            var result = _engine.RemoveResources(ids);
            LibraryStatus(result.Success ? "Removed unused library references · source files kept · Undo available" : result.Error!);
        };
        window.DraggingChanged += active => _dragInProgress = active;
        WireLibraryDrop(window);
        window.Closed += (_,_) => { _libraryWindow = null; RefreshVisibleThumbnails(); };
        window.ShowTool(this); RefreshLibraryDestination(); RefreshVisibleThumbnails(); window.SetBusy(_importing);
    }
    private void RefreshLibraryDestination() => _libraryWindow?.SetDestination(_engine.Find(_selectedLayer)?.Name ?? "Layer",_selectedSlot);
    private void LibraryStatus(string text) { SetStatus(text); _libraryWindow?.SetStatus(text); }

    private void InsertLibraryResources(ResourceDrag drag, Guid layerId, int slot)
    {
        if (!CanEdit(drag.EditRevision)) return;
        if (_importing || !ReferenceEquals(drag.Project,_engine.Project)) { LibraryStatus("Import busy or session changed; nothing inserted."); return; }
        _learnTarget = null;
        var result = _engine.PlaceResources(drag.ResourceIds,layerId,slot);
        if (!result.Success) { LibraryStatus(result.Error!); return; }
        SelectPlaced(layerId,slot,result.ClipIds);
        LibraryStatus($"Inserted {result.ClipIds.Count} new clip instance(s) into {_engine.Find(layerId)!.Name} · no automatic launch");
    }
    private async Task ImportLibraryFiles()
    {
        if (_fileDialogOpen || _importing || !CanEdit()) return;
        var editRevision = _engine.PerformanceLockRevision;
        _fileDialogOpen = true;
        try
        {
            var provider = _libraryWindow?.StorageProvider ?? StorageProvider;
            var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Add sources to media library", AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Visual media") { Patterns = MediaImport.Extensions.Select(e => "*"+e).ToArray() }] });
            if (files.Count > 0 && CanEdit(editRevision)) await ImportLibraryPaths(files.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray());
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }
    private Task ImportLibraryPaths(string[] paths) => PrepareImport(paths,ResourceCatalog.Maximum,batch =>
    {
        // An ISF shader belongs to its clip and has no file that the library could keep.
        var files = batch.Clips.Where(clip => clip.Kind != SourceKind.Generator).ToArray();
        if (files.Length == 0) { LibraryStatus("Drop ISF shaders into the matrix. They become clips of their own."); return; }
        var result = _engine.AddResources(files);
        if (!result.Success) { LibraryStatus(result.Error!); return; }
        _libraryWindow?.SelectResources(result.ResourceIds);
        LibraryStatus($"Library: {result.Added} new sources, {result.ResourceIds.Count-result.Added} already present."+ImportWarnings(batch));
    });
    private static string ImportWarnings(MediaImport.Batch batch) => batch.Errors.Count == 0 ? "" :
        $" Skipped {batch.Errors.Count}: "+string.Join(" · ",batch.Errors.Take(3));

    private async Task PrepareImport(string[] paths, int maximum, Action<MediaImport.Batch> commit)
    {
        if (!CanEdit()) return;
        if (_importing) { LibraryStatus("An import is already running."); return; }
        if (paths.Length > maximum) { LibraryStatus($"Import at most {maximum} files in this operation. Nothing changed."); return; }
        var project = _engine.Project;
        using var cancellation = new CancellationTokenSource(); _importCancellation = cancellation;
        _importing = _editingMediaJob = true; _cancelImport.IsVisible = true; _libraryWindow?.SetBusy(true);
        try
        {
            LibraryStatus($"Checking {paths.Length} file(s)…");
            var progress = new Progress<MediaImport.Progress>(p => {
                if (!_closing && ReferenceEquals(_importCancellation,cancellation)) LibraryStatus($"Checking {p.Processed}/{p.Total} · {p.FileName}");
            });
            var batch = await Task.Run(() => MediaImport.PrepareBatch(paths,cancellation.Token,progress),cancellation.Token);
            batch = await CheckShaders(batch,cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (_closing || !ReferenceEquals(project,_engine.Project)) { LibraryStatus("Session changed; import cancelled."); return; }
            if (batch.Clips.Count == 0) { LibraryStatus("No supported files."+ImportWarnings(batch)); return; }
            commit(batch); // Single-owner commit only after the complete preparation succeeded.
        }
        catch (OperationCanceledException) { LibraryStatus("Import cancelled · no clips or library sources were added."); }
        catch (Exception error) { ShowError(error); _libraryWindow?.SetStatus(error.Message); }
        finally { _importCancellation = null; _importing = _editingMediaJob = false; _cancelImport.IsVisible = false; _libraryWindow?.SetBusy(false); }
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

    private void WireLibraryDrop(Control target)
    {
        DragDrop.SetAllowDrop(target,true);
        target.AddHandler(DragDrop.DragOverEvent,(_,e) => {
            e.Handled = true; e.DragEffects = DragDropEffects.None;
            if (_importing || _engine.PerformanceLocked) return;
            if (e.DataTransfer.Contains(DataFormat.File) || e.DataTransfer.TryGetValue(ClipDragFormat) is { } clips && ReferenceEquals(clips.Project,_engine.Project) && clips.EditRevision == _engine.PerformanceLockRevision)
                e.DragEffects = DragDropEffects.Copy;
            else if (IsYoutubeLink(e.DataTransfer.TryGetText()) || IsShadertoyLink(e.DataTransfer.TryGetText())) e.DragEffects = DragDropEffects.Copy;
        });
        target.AddHandler(DragDrop.DropEvent,async (_,e) => {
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
                    if (!result.Success) { LibraryStatus(result.Error!); return; }
                    e.DragEffects = DragDropEffects.Copy; _libraryWindow?.SelectResources(result.ResourceIds);
                    LibraryStatus("Clip sources selected in library · matrix clips kept; effect chains belong to the placements.");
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
