using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private ClipAuditionWindow? _auditionWindow;
    private bool _openingAudition;
    private async Task PreviewSelectedClip()
    {
        if (_openingAudition || SelectedClip is not { } clip) return;
        if (clip.Kind == SourceKind.LiveCapture)
        {
            await PreviewLiveInput(this, clip.Source, clip.Name);
            return;
        }
        var snapshot=ClipAudition.Capture(_engine,_selectedLayer,clip.Id);
        await OpenAudition(snapshot);
    }
    private Task PreviewResource(Guid id) =>
        _engine.Project.Resources.FirstOrDefault(resource => resource.Id == id) is { Kind: SourceKind.LiveCapture } live
            ? PreviewLiveInput(_libraryWindow ?? (Avalonia.Controls.Window)this, live.Source, live.Name)
            : OpenAudition(ClipAudition.CaptureResource(_engine,id));
    private async Task OpenAudition(ClipAudition? snapshot)
    {
        if(_openingAudition) return;
        if(snapshot is null) return;
        _openingAudition=true;
        try
        {
            if(_auditionWindow is { } previous) { previous.Close(); await previous.Cleanup; }
            if(_closing || !snapshot.IsCurrent) return;
            var window=new ClipAuditionWindow(snapshot); _auditionWindow=window;
            // Keep the closed instance until its decoders have drained before creating the next one.
            window.ShowTool(this);
        }
        catch(Exception error) { SetStatus("Preview: "+error.Message); }
        finally { _openingAudition=false; }
    }
}
