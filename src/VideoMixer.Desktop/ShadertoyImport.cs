using Avalonia.Controls;
using Avalonia.Layout;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private Button LinkImportButton()
    {
        var flyout = new MenuFlyout { Items = {
            Ui.MenuAction("YouTube…", () => _ = OpenYoutubeImport()),
            Ui.MenuAction("Shadertoy…", () => _ = OpenShadertoyImport()) } };
        return new Button { Content = "Import link…", Flyout = flyout, VerticalAlignment = VerticalAlignment.Center };
    }
    private static bool IsShadertoyLink(string? text)
    { if (text is null) return false; try { ShadertoyLink.Parse(text); return true; } catch (FormatException) { return false; } }
    private ClipDefinition ShadertoyPlaceholder(string url) => new() { Name = "Shadertoy shader",Kind = SourceKind.Shader,OriginUrl = url,
        Source = _engine.Project.Resources.FirstOrDefault(r => r.OriginUrl == url && r.Kind == SourceKind.Shader)?.Source ?? Path.Combine(ShadertoyImporter.DefaultDirectory,"pending.frag") };
    private async Task OpenShadertoyImport(string? url = null,Guid? layerId = null,int slot = 0,bool library = false)
    {
        if (_fileDialogOpen || _importing || !CanEdit()) return;
        var editRevision = _engine.PerformanceLockRevision;
        if (!library && layerId is null) { layerId = _selectedLayer; slot = _selectedSlot; }
        var project = _engine.Project; ShadertoyImportOptions? request = null;
        var importer = new ShadertoyImporter(new ShadertoyApiSource(), ShadertoyImporter.DefaultDirectory);
        _fileDialogOpen = true;
        try
        {
            var target = library ? "Destination: Media library · no automatic placement" : $"Destination: {_engine.Find(layerId!.Value)?.Name} · slot {slot+1:00} · insert right";
            request = await new ShadertoyImportWindow(target, url, importer.HasLocalCopyAsync)
                .ShowToolDialog<ShadertoyImportOptions?>(library ? _libraryWindow ?? (Window)this : this);
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
        if (request is not null && CanEdit(editRevision)) await ImportShadertoy(project,library ? null : layerId,slot,request,importer);
    }
    private async Task ImportShadertoy(MixerProject project,Guid? layerId,int slot,ShadertoyImportOptions request,ShadertoyImporter? importer = null)
    {
        if (!CanEdit()) return;
        if (!ReferenceEquals(project,_engine.Project) || _closing) { LibraryStatus("Session changed; shader import cancelled."); return; }
        if (project.Resources.Count >= ResourceCatalog.Maximum && !project.Resources.Any(r => r.OriginUrl == request.Url && r.Kind == SourceKind.Shader))
        { LibraryStatus("Media library is full. Remove unused sources before importing another shader."); return; }
        if (layerId is { } target)
        {
            var plan = _engine.InsertClips(target,slot,[ShadertoyPlaceholder(request.Url)],preview:true);
            if (!plan.Success) { LibraryStatus(plan.Error!); return; }
        }
        await PrepareMediaJob("Preparing Shadertoy import",async token => {
            var job = _importCancellation;
            var progress = new Progress<string>(message => { if (!_closing && ReferenceEquals(job,_importCancellation)) LibraryStatus(message); });
            importer ??= new(new ShadertoyApiSource(),ShadertoyImporter.DefaultDirectory);
            return await importer.ImportAsync(request,_preview.ValidateShaderAsync,token,progress);
        },result => {
            _learnTarget = null;
            if (layerId is { } destination)
            {
                var placed = _engine.InsertClips(destination,slot,[result.Clip]);
                if (!placed.Success) throw new InvalidOperationException(placed.Error+" The local shader is kept for retry.");
                SelectPlaced(destination,slot,placed.ClipIds);
            }
            else
            {
                var added = _engine.AddResources([result.Clip]);
                if (!added.Success) throw new InvalidOperationException(added.Error+" The local shader is kept for retry.");
                _libraryWindow?.SelectResources(added.ResourceIds);
            }
            LibraryStatus((result.Reused ? "Reused local shader" : "Shadertoy shader imported")+" · "+result.Clip.Name+" · Undo available · no automatic launch");
        });
    }
}
