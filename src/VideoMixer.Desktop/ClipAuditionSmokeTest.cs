using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyClipAudition(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if(!ok) throw new IOException("Clip audition: "+name); checks[name]=true; }
        async Task Wait(Func<bool> ready) { for(var i=0;i<250&&!ready();i++) await Task.Delay(20); if(!ready()) throw new IOException("Clip audition timed out."); }
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var fixture=new MixerEngine(); var layer=fixture.Project.Layers[0];
        fixture.SetClip(layer.Id,0,new() { Name="Live green",Kind=SourceKind.Video,Source=Path.Combine(directory,"clip-ranges.mkv"),Playback=new(1,2) });
        fixture.SetClip(layer.Id,1,new() { Name="Preview red",Kind=SourceKind.Video,Source=Path.Combine(directory,"clip-ranges.mkv"),Playback=new(.1,.7),Effects=[EffectCatalog.Create(EffectKind.Invert)] });
        _engine.Load(fixture.Project); Select(layer.Id,0,true);
        await Wait(() => (_media.FrameFor(layer.Id)?.Version ?? 0)>0); _engine.Execute(new(ControlAction.PauseLayer,layer.Id)); await Task.Delay(80);
        var live=layer.ActiveClip; var frame=_media.FrameFor(layer.Id)!; var version=frame.Version; var revision=layer.PlaybackRevision;
        Select(layer.Id,1,false); _engine.ClearHistory(); _dirty=false;
        Click(_previewClip); await Wait(() => _auditionWindow is { IsVisible:true }); var dialog=_auditionWindow!;
        var previewLayer=dialog.Engine.Project.Layers[0]; await Wait(() => (dialog.Media.FrameFor(previewLayer.Id)?.Version ?? 0)>0);
        var p=await dialog.Surface.ProbeAsync(); Check(p.Red<5 && p.Green>245 && p.Blue>245,"Audition renders saved clip effects on its own decoder");
        dialog.EffectsButton.IsChecked=false; p=await dialog.Surface.ProbeAsync(); Check(p.Red>245 && p.Green<5,"Audition effect bypass shows the source range");
        Check(!ReferenceEquals(frame,dialog.Media.FrameFor(previewLayer.Id)),"Audition does not share the live frame object");
        Click(dialog.PlayButton); await Task.Delay(100); var previewFrame=dialog.Media.FrameFor(previewLayer.Id)!; var held=previewFrame.Version;
        await Task.Delay(80); Check(previewLayer.Paused && previewFrame.Version==held,"Audition pause holds only the private decoder");
        Click(dialog.RestartButton); await Wait(() => !previewLayer.Paused && !ReferenceEquals(previewFrame,dialog.Media.FrameFor(previewLayer.Id)));
        Check(frame.Version==version && ReferenceEquals(frame,_media.FrameFor(layer.Id)) && ReferenceEquals(live,layer.ActiveClip) && layer.PlaybackRevision==revision && layer.Paused,
            "Preview play pause restart preserve live decoder and paused frame");
        Check(!_dirty && _engine.UndoCount==0 && (await _preview.ProbeAsync()).Green>245 && (await _outputSurface!.ProbeAsync()).Green>245,"Audition leaves both program surfaces and session history unchanged");
        await Task.Delay(60);
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width,(int)dialog.Bounds.Height),new Vector(96,96))) {
            bitmap.Render(dialog); bitmap.Save(Path.Combine(directory,"clip-audition.png"),PngBitmapEncoderOptions.Default);
        }
        dialog.Width=540; dialog.Height=640; await Task.Delay(80);
        var bottom=dialog.LaunchButton.TranslatePoint(new Point(0,dialog.LaunchButton.Bounds.Height),dialog)!.Value;
        Check(bottom.Y<=dialog.Bounds.Height-18 && dialog.LaunchButton.Bounds.Height>=40,"Compact audition keeps Go live visible and touch sized");
        Check(Math.Abs(dialog.PlayButton.TranslatePoint(default,dialog)!.Value.Y-dialog.RestartButton.TranslatePoint(default,dialog)!.Value.Y)<1,"Preview playback buttons align");
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width,(int)dialog.Bounds.Height),new Vector(96,96))) {
            bitmap.Render(dialog); bitmap.Save(Path.Combine(directory,"clip-audition-compact.png"),PngBitmapEncoderOptions.Default);
        }
        _engine.SetLaunchQuantization(LaunchQuantization.Bar); _engine.SynchronizeBeat(); Click(dialog.LaunchButton);
        Check(_engine.QueuedLaunches.Single().ClipId==layer.Clips[1]!.Id && ReferenceEquals(live,layer.ActiveClip),"Go live uses original clip ID and queued launch grid"); _engine.CancelQueuedLaunches();
        var originalSource=layer.Clips[1]!.Source; layer.Clips[1]!.Source="changed"; await Wait(() => !dialog.LaunchButton.IsEnabled);
        Click(dialog.LaunchButton); Check(_engine.QueuedLaunches.Count==0,"Stale audition rejects an injected Go live command"); layer.Clips[1]!.Source=originalSource;
        dialog.Close(); await dialog.Cleanup; Check(dialog.Media.FrameFor(previewLayer.Id) is null,"Closing audition drains and releases private media");
        // Reopening replaces the previous preview only after its cancellation has drained.
        layer.Clips[1]!.Playback=new(.1,.2,ClipPlayMode.OnceClear); await PreviewSelectedClip(); dialog=_auditionWindow!; previewLayer=dialog.Engine.Project.Layers[0];
        await Wait(() => previewLayer.ActiveClip is not null);
        await Wait(() => previewLayer.ActiveClip is null);
        Check(ReferenceEquals(live,layer.ActiveClip) && layer.Paused,"Audition one-shot completion cannot stop live playback");
        dialog.Close(); await dialog.Cleanup;
        foreach(var (kind,source) in new[] { (SourceKind.Generator,"Prism"),(SourceKind.Shader,Path.Combine(directory,"beat-gradient.frag")),
            (SourceKind.Image,Path.Combine(directory,"demo-image.png")),(SourceKind.Gif,Path.Combine(directory,"demo-animation.gif")) }) {
            _engine.SetClip(layer.Id,1,new() { Name="Preview "+kind,Kind=kind,Source=source }); Select(layer.Id,1,false);
            await PreviewSelectedClip(); dialog=_auditionWindow!; previewLayer=dialog.Engine.Project.Layers[0];
            if(kind is SourceKind.Image or SourceKind.Gif) await Wait(() => (dialog.Media.FrameFor(previewLayer.Id)?.Version ?? 0)>0);
            p=await dialog.Surface.ProbeAsync(); Check(dialog.Surface.RenderError is null && p.Brightness>5,"Audition supports "+kind);
            dialog.Close(); await dialog.Cleanup;
        }
        Check(ReferenceEquals(frame,_media.FrameFor(layer.Id)) && frame.Version==version,"Repeated preview replacement leaves live media intact");
        var fx=_engine.AddEffect(new(EffectScope.Clip,layer.Id,layer.Clips[1]!.Id),EffectKind.BeatPulse)!;
        _inspector.SelectedIndex=1; _effectRack.SelectScope(EffectScope.Clip); await Task.Delay(60);
        _effectRack.GetVisualDescendants().OfType<Expander>().Single(x => (x.Header as string)?.StartsWith("Parameters") == true).IsExpanded=true;
        await Task.Delay(30);
        var cycle=_effectRack.GetVisualDescendants().OfType<ComboBox>().Single(x => AutomationProperties.GetName(x)=="Beat pulse / Cycle");
        _engine.ClearHistory(); cycle.SelectedIndex=4; Check(fx.Parameter("rate")==.8 && _engine.UndoCount==1,"Beat cycle UI writes a named undoable choice");
        _engine.Undo(); Check(fx.Parameter("rate")==.4,"Beat cycle UI undo restores authored value");
        cycle.BringIntoView(); await Task.Delay(60);
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96))) {
            bitmap.Render(this); bitmap.Save(Path.Combine(directory,"beat-effects.png"),PngBitmapEncoderOptions.Default);
        }
        checks["Clip audition screenshot"]="clip-audition.png"; checks["Compact clip audition screenshot"]="clip-audition-compact.png";
        checks["Beat effects screenshot"]="beat-effects.png";
    }
}
