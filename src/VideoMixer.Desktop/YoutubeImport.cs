using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private static bool IsYoutubeLink(string? text)
    { if (text is null) return false; try { YoutubeLink.Parse(text); return true; } catch (FormatException) { return false; } }
    private ClipDefinition YoutubePlaceholder(string url) => new() { Name = "YouTube video", Kind = SourceKind.Video, OriginUrl = url,
        Source = _engine.Project.Resources.FirstOrDefault(r => r.OriginUrl == url)?.Source ?? Path.Combine(YoutubeImporter.DefaultDirectory,"pending.mp4") };
    private async Task OpenYoutubeImport(string? url = null, Guid? layerId = null, int slot = 0, bool library = false)
    {
        if (_fileDialogOpen || _importing || !CanEdit()) return;
        var editRevision = _engine.PerformanceLockRevision;
        if (!library && layerId is null) { layerId = _selectedLayer; slot = _selectedSlot; }
        var project = _engine.Project; YoutubeImportRequest? request = null; _fileDialogOpen = true;
        try
        {
            var target = library ? "Destination: Media library · no automatic placement" : $"Destination: {_engine.Find(layerId!.Value)?.Name} · slot {slot+1:00} · insert right";
            request = await new YoutubeImportWindow(target,url).ShowToolDialog<YoutubeImportRequest?>(library ? _libraryWindow ?? (Window)this : this);
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
        if (request is not null && CanEdit(editRevision)) await ImportYoutube(project,library ? null : layerId,slot,request);
    }
    private async Task ImportYoutube(MixerProject project,Guid? layerId,int slot,YoutubeImportRequest request,YoutubeImporter? importer = null)
    {
        if (!CanEdit()) return;
        if (!ReferenceEquals(project,_engine.Project) || _closing) { LibraryStatus("Session changed; YouTube import cancelled."); return; }
        if (project.Resources.Count >= ResourceCatalog.Maximum && !project.Resources.Any(r => r.OriginUrl == request.Url))
        { LibraryStatus("Media library is full. Remove unused sources before downloading another video."); return; }
        if (layerId is { } target)
        {
            var plan = _engine.InsertClips(target,slot,[YoutubePlaceholder(request.Url)],preview:true);
            if (!plan.Success) { LibraryStatus(plan.Error!); return; }
        }
        await PrepareMediaJob("Preparing YouTube import",async token => {
            var job = _importCancellation;
            var progress = new Progress<YoutubeProgress>(p => {
                if (!_closing && ReferenceEquals(job,_importCancellation))
                    LibraryStatus(p.Stage+(p.Fraction is { } fraction ? $" · {fraction:P0}" : "")+" · "+p.Detail);
            });
            if (importer is null)
            {
                var tools = YoutubeTools.Find();
                importer = new(new YtdlpSource(tools),tools.Ffmpeg,tools.Ffprobe,YoutubeImporter.DefaultDirectory);
            }
            return await importer.ImportAsync(request.Url,request.Height,token,progress);
        }, result => {
            _learnTarget = null;
            if (layerId is { } destination)
            {
                var placed = _engine.InsertClips(destination,slot,[result.Clip]);
                if (!placed.Success) throw new InvalidOperationException(placed.Error+" The completed local video is kept for a retry.");
                SelectPlaced(destination,slot,placed.ClipIds);
            }
            else
            {
                var added = _engine.AddResources([result.Clip]);
                if (!added.Success) throw new InvalidOperationException(added.Error+" The completed local video is kept for a retry.");
                _libraryWindow?.SelectResources(added.ResourceIds);
            }
            LibraryStatus((result.Reused ? "Reused local YouTube copy" : "YouTube video imported")+" · "+result.Clip.Name+" · Undo available · no automatic launch");
        });
    }
}
