using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyShowPreparation(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if(!ok)throw new IOException("Show preparation: "+name); checks[name]=true; }
        async Task Wait(Func<bool> ready) { for(var i=0;i<400&&!ready();i++)await Task.Delay(20); if(!ready())throw new IOException("Show preparation timed out."); }
        void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(Window w,string name) { await Task.Delay(80); using var bitmap=new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width,(int)w.Bounds.Height),new Vector(96,96)); bitmap.Render(w); bitmap.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default); checks[name]=name; }
        var fixture=new MixerEngine(); var layer=fixture.Project.Layers[0];
        fixture.SetClip(layer.Id,0,new() { Name="Live green",Kind=SourceKind.Video,Source=Path.Combine(directory,"clip-ranges.mkv"),Playback=new(1,2) });
        fixture.SetClip(layer.Id,1,new() { Name="Choose blue poster",Kind=SourceKind.Video,Source=Path.Combine(directory,"clip-ranges.mkv"),Playback=new(0,3) });
        _engine.Load(fixture.Project); Select(layer.Id,0,true); await Wait(()=> (_media.FrameFor(layer.Id)?.Version ?? 0)>0);
        _engine.Execute(new(ControlAction.PauseLayer,layer.Id)); await Task.Delay(80);
        var frame=_media.FrameFor(layer.Id)!; var version=frame.Version; var revision=layer.PlaybackRevision; var live=layer.ActiveClip!;
        Select(layer.Id,1,false); var clip=SelectedClip!; _engine.ClearHistory(); _dirty=false;
        var edit=EditClipPoster(); var poster=OwnedWindows.OfType<ClipPlaybackWindow>().Single();
        await Wait(()=>poster.ApplyButton.IsEnabled); poster.Seek(2.4); Check(!poster.ApplyButton.IsEnabled,"Poster Apply waits for the requested frame");
        await Wait(()=>poster.ApplyButton.IsEnabled && poster.DisplayedSeconds==2.4);
        await Capture(poster,"clip-poster.png"); Click(poster.ApplyButton); await edit; await poster.Cleanup;
        Check(clip.PosterSeconds==2.4 && live.PosterSeconds is null && _engine.UndoCount==1,"Poster applies only to the selected placement in one undo step");
        var pixels=await ThumbnailExtractor.ExtractAsync(clip,_media.FfmpegPath!); var center=(pixels.Height/2*pixels.Width+pixels.Width/2)*4;
        Check(pixels.Rgba[center+2]>240 && pixels.Rgba[center]<10,"Tile extractor renders the chosen blue poster frame");
        _engine.Undo(); Check(clip.PosterSeconds is null,"Poster undo restores automatic thumbnail selection"); _engine.Redo();
        edit=EditClipPoster(); poster=OwnedWindows.OfType<ClipPlaybackWindow>().Single(); await Wait(()=>poster.ApplyButton.IsEnabled);
        Click(poster.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Use automatic poster")); await edit;
        Check(clip.PosterSeconds is null,"Automatic poster action clears the placement override");
        edit=EditClipPoster(); poster=OwnedWindows.OfType<ClipPlaybackWindow>().Single(); await Wait(()=>poster.ApplyButton.IsEnabled);
        _engine.SetClipPoster(layer.Id,clip.Id,2.2); Click(poster.ApplyButton); await edit;
        Check(clip.PosterSeconds==2.2,"Stale poster dialog cannot overwrite a newer poster choice");
        edit=EditClipPoster(); poster=OwnedWindows.OfType<ClipPlaybackWindow>().Single(); await Wait(()=>poster.ApplyButton.IsEnabled);
        poster.Seek(.4); await Wait(()=>poster.ApplyButton.IsEnabled && poster.DisplayedSeconds==.4); poster.Close(); await edit;
        Check(clip.PosterSeconds==2.2 && poster.PreviewPixels is null,"Cancel discards the poster draft and releases its bitmap");
        edit=EditClipPoster(); poster=OwnedWindows.OfType<ClipPlaybackWindow>().Single(); await Wait(()=>poster.ApplyButton.IsEnabled);
        var stamp=File.GetLastWriteTimeUtc(clip.Source);
        try { File.SetLastWriteTimeUtc(clip.Source,stamp.AddSeconds(2)); Click(poster.ApplyButton); await edit; }
        finally { File.SetLastWriteTimeUtc(clip.Source,stamp); }
        Check(_status.Text!.StartsWith("Clip, source, range or poster changed"),"Poster commit rejects changed source file metadata");
        Check(ReferenceEquals(frame,_media.FrameFor(layer.Id)) && frame.Version==version && layer.PlaybackRevision==revision && layer.Paused,"Poster editing leaves the paused live decoder untouched");
        _engine.ClearHistory(); _dirty=false; OpenSetSources(); _browser.Select([clip.ResourceId!.Value]);
        _=PreviewSource(_browser.Selection.Single()); await Wait(()=>_auditionWindow is { IsVisible:true }); var audition=_auditionWindow!; var previewLayer=audition.Engine.Project.Layers[0];
        // Hold the first source frame before GL startup can outlast the fixture's one-second red section.
        await Wait(()=>previewLayer.ActiveClip is not null); if(!previewLayer.Paused)Click(audition.PlayButton);
        await Wait(()=> (audition.Media.FrameFor(previewLayer.Id)?.Version ?? 0)>0);
        var probe=await audition.Surface.ProbeAsync();
        Check(!audition.LaunchButton.IsVisible && probe.Red>240 && probe.Green<10,"Library preview starts the full source privately without Go live");
        Check(!_dirty && _engine.UndoCount==0 && ReferenceEquals(live,layer.ActiveClip) && frame.Version==version,"Library preview does not place media, dirty the set or touch live playback");
        await Capture(audition,"library-preview.png"); audition.Close(); await audition.Cleanup;
        ColumnProtection.IsChecked=true; Check(layer.IgnoreColumnLaunch,"Inspector checkbox enables column protection");
        _engine.LaunchColumn(1); Check(ReferenceEquals(live,layer.ActiveClip) && layer.PlaybackRevision==revision,"Protected column launch keeps the live source and decoder");
        ColumnProtection.IsChecked=false;
        Select(layer.Id, 1, false);
        _clipColumnProtection.IsChecked = true;
        await Wait(() => clip.IgnoreColumnLaunch && !_columnButtons[1].IsEnabled);
        _engine.LaunchColumn(1);
        Check(_columnButtons[0].IsEnabled && !live.IgnoreColumnLaunch && layer.PlaybackRevision == revision &&
            ReferenceEquals(_media.FrameFor(layer.Id), frame), "Clip protection skips only its own column tile and keeps the paused decoder");
        SelectModified(layer.Id, 0, KeyModifiers.None);
        SelectModified(layer.Id, 1, KeyModifiers.Control);
        var choices = new MenuFlyout();
        AddStartOptions(choices, layer, clip);
        var protect = choices.Items.OfType<MenuItem>().Single(item => item.Header as string == "Skip selected clips in columns · 1/2");
        var before = _engine.UndoCount;
        protect.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(live.IgnoreColumnLaunch && clip.IgnoreColumnLaunch && _engine.UndoCount == before + 1,
            "The tile menu protects a mixed selection in one edit");
        _engine.Undo();
        Check(!live.IgnoreColumnLaunch && clip.IgnoreColumnLaunch, "Undo restores each tile's previous column setting");
        Select(layer.Id, 1, false);
        _clipColumnProtection.IsChecked = false;
        await Wait(() => !clip.IgnoreColumnLaunch && _columnButtons[1].IsEnabled);
        OpenShowCheck(); var diagnostics=_showCheck!; await diagnostics.Work; Check(diagnostics.Report is { Errors:0 },"Show check inspects valid local media without errors");
        Check(_media.Diagnostics().Single().FirstFrameMilliseconds is >=0 && _preview.CpuTimings.Read().Count>0,"Real decoder first-frame and render callback timings are available");
        await Capture(diagnostics,"show-diagnostics.png"); diagnostics.Width=620; diagnostics.Height=500; await Task.Delay(80);
        var bottom=diagnostics.CheckButton.TranslatePoint(new Point(0,diagnostics.CheckButton.Bounds.Height),diagnostics)!.Value.Y;
        Check(bottom<=diagnostics.Bounds.Height-18,"Compact diagnostics retains the check button inside the window");
        await VerifyNextCueReadiness(checks, directory, diagnostics, layer);
        await VerifyShowCheckActions(checks, directory, diagnostics, layer);
        diagnostics.Close(); await diagnostics.Work;
        var bad=ProjectStorage.CreateSnapshot(_engine.Project); bad.Layers[0].Clips[1]!.Playback=new(4,5);
        var report=await ShowPreflight.CheckAsync(bad,_media.FfmpegPath,FfmpegLocator.FindProbe());
        Check(report.Items.Any(i=>i.Severity==CheckSeverity.Error && i.Detail.StartsWith("In point")),"Preflight identifies an excerpt outside the actual source duration");
        var recoveryRoot=Path.Combine(directory,"recovery-"+Guid.NewGuid().ToString("N"));
        using(var crashed=new RecoveryStorage(recoveryRoot)) await crashed.WriteAsync(_engine.Project);
        _recovery=new RecoveryStorage(recoveryRoot); _dirty=false;
        try {
            var recover=OpenRecovery();
            await Wait(() => OwnedWindows.OfType<RecoveryWindow>().Any(w => w.IsVisible));
            var dialog=OwnedWindows.OfType<RecoveryWindow>().Single();
            dialog.Entries.SelectedItem=dialog.Entries.Items.Cast<object>().Single();
            Click(dialog.DeleteButton);
            var confirmation = dialog.OwnedWindows.Single(window => window.Title == "Delete recovery snapshot?");
            var cancel = confirmation.GetVisualDescendants().OfType<Button>().Single(button => button.IsCancel);
            Check(cancel.IsFocused, "Recovery deletion opens a confirmation with initial focus on Cancel");
            Click(cancel);
            await Task.Delay(40);
            Check(_recovery.List().Count == 1 && dialog.RestoreButton.IsEnabled,
                "Cancelling recovery deletion leaves the snapshot selected and restorable");
            await Capture(dialog,"recovery.png"); Click(dialog.RestoreButton); await recover;
            Check(_dirty && _projectPath is null && _engine.Project.Layers.All(l=>l.ActiveClip is null),"Recovery opens an unsaved stopped session with Save as semantics");
            Check(CurrentRecovery && _recoverySavedAt is not null && _recoveryRevision == _revision,
                "Adoption retains the saved timestamp for the recovered set");
            Check(_recovery.List().Count==0 && Directory.GetFiles(recoveryRoot,"*.recovery.json").Length==1,"Recovery adopts the durable snapshot without deleting it or releasing its lease");
            await ClearRecovery(); Check(Directory.GetFiles(recoveryRoot,"*.recovery.json").Length==0,"Clearing recovery removes only this instance snapshot");
        } finally { _recovery.Dispose(); _recovery=null; }
    }
}
