using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyClipTimeline(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if(!ok) throw new IOException("Timeline test: "+name); checks[name]=true; }
        async Task Wait(Func<bool> ready)
        { for(var i=0;i<250&&!ready();i++) await Task.Delay(20); if(!ready()) throw new IOException("Timeline preview timed out."); }
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button FindButton(ClipPlaybackWindow window,string label) => window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string==label);
        async Task Image(ClipPlaybackWindow window,double time,int channel,string name)
        {
            await Wait(() => window.DisplayedSeconds is { } shown && Math.Abs(shown-time)<.002);
            var p=window.PreviewPixels!; var i=(p.Height/2*p.Width+p.Width/2)*4;
            Check(p.Width==512 && p.Height==288 && p.Rgba[i+channel]>240 && p.Rgba[i+(channel+1)%3]<10,name);
        }
        async Task Capture(Window window,string file)
        {
            await Task.Delay(80);
            using var image=new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96));
            image.Render(window); image.Save(Path.Combine(directory,file),PngBitmapEncoderOptions.Default);
        }
        var fixture=new MixerEngine(); fixture.StopAll(); var owner=fixture.Project.Layers[0];
        fixture.SetClip(owner.Id,0,new() { Name="Timeline · green live excerpt",Kind=SourceKind.Video,Source=Path.Combine(directory,"clip-ranges.mkv"),Playback=new(1,2) });
        fixture.SetClip(owner.Id,1,MixerEngine.CopyClip(owner.Clips[0]!)); _engine.Load(fixture.Project);
        var layer=_engine.Project.Layers[0]; Select(layer.Id,0,true); await Wait(() => (_media.FrameFor(layer.Id)?.Version ?? 0)>0);
        _engine.Execute(new(ControlAction.PauseLayer,layer.Id)); await Task.Delay(80);
        var frame=_media.FrameFor(layer.Id)!; var version=frame.Version; var revision=layer.PlaybackRevision;
        var clip=layer.ActiveClip!; _engine.ClearHistory(); _dirty=false;
        var edit=EditClipPlayback(); var dialog=OwnedWindows.OfType<ClipPlaybackWindow>().Single();
        await Image(dialog,1,1,"Timeline initially previews the placement In point");
        await EditClipPlayback(); Check(OwnedWindows.OfType<ClipPlaybackWindow>().Count()==1,"Only one trim editor can own a draft");
        dialog.Playhead.Value=.95; await Image(dialog,.95,0,"Actual scrub slider previews before existing clip In");
        dialog.Playhead.Value=1.2; dialog.Playhead.Value=.2; dialog.Playhead.Value=2.2;
        await Image(dialog,2.2,2,"Rapid scrub displays only the final requested frame");
        Check(frame.Version==version && ReferenceEquals(frame,_media.FrameFor(layer.Id)) && layer.PlaybackRevision==revision && layer.Paused,
            "Scrubbing never restarts or advances the paused live decoder");
        Check(!_dirty && _engine.UndoCount==0 && clip.Playback==new ClipPlayback(1,2),"Previewing does not edit the session or history");
        Check((await _preview.ProbeAsync()).Green>240 && (await _outputSurface!.ProbeAsync()).Green>240,"Live surfaces stay green while source preview is blue");

        dialog.PositionText.Text="00:00:01.100"; Click(FindButton(dialog,"Go")); await Image(dialog,1.1,1,"Timecode jump drives source preview");
        Click(dialog.SetInButton); dialog.Seek(1.7); await Image(dialog,1.7,1,"Timeline previews chosen Out position"); Click(dialog.SetOutButton);
        Check(dialog.InPoint.Text=="00:00:01.100" && dialog.OutPoint.Text=="00:00:01.700" && dialog.ToEnd.IsChecked==false && !_dirty,
            "In and Out buttons update only the draft");
        Click(FindButton(dialog,"Before Out")); await Wait(() => dialog.DisplayedSeconds is >1.6 and <1.7);
        dialog.PositionText.Text="9"; Click(FindButton(dialog,"Go")); Check(dialog.PreviewStatus.Text!.Contains("source duration"),"Invalid jump is rejected without clamping silently");
        dialog.OutPoint.Text=".5"; await Wait(() => !dialog.ApplyButton.IsEnabled); Check(!dialog.ApplyButton.IsEnabled,"Invalid draft disables Apply");
        dialog.ToEnd.IsChecked=true; dialog.Playhead.Value=3; await Image(dialog,2.966,2,"EOF marker previews preceding frame without blank output");
        Click(dialog.SetInButton); await Wait(() => !dialog.ApplyButton.IsEnabled); Check(!dialog.ApplyButton.IsEnabled,"Setting In at EOF cannot create an empty clip");
        dialog.InPoint.Text="1.1"; dialog.OutPoint.Text="1.7"; dialog.ToEnd.IsChecked=false; dialog.Mode.SelectedIndex=1;
        dialog.Seek(1.1); await Image(dialog,1.1,1,"Cached source frame can be revisited");
        await Capture(dialog,"clip-timeline.png");
        Check(dialog.Mode.TranslatePoint(new Point(0,dialog.Mode.Bounds.Height),dialog)!.Value.Y<dialog.ApplyButton.TranslatePoint(new Point(0,0),dialog)!.Value.Y-12,
            "Standard timeline keeps the playback-mode control above the footer");

        dialog.Width=1100; dialog.Height=720;
        dialog.Mode.SelectedIndex=(int)ClipPlayMode.Loop; dialog.LoopFade.Value=.2m;
        await Task.Delay(80);
        var editor=dialog.GetVisualDescendants().OfType<ScrollViewer>().Single(scroll => scroll.Classes.Contains("inspectorScroll"));
        var viewport=InspectorViewport(editor);
        var previewControls=new Control[] { dialog.PreviewImage, dialog.Playhead, dialog.PositionText, FindButton(dialog,"Go"),
            FindButton(dialog,"−1 s"), FindButton(dialog,"−0.1 s"), FindButton(dialog,"+0.1 s"), FindButton(dialog,"+1 s"), dialog.SetInButton, dialog.SetOutButton };
        var rangeControls=new Control[] { dialog.InPoint, dialog.OutPoint, FindButton(dialog,"Go to In"), FindButton(dialog,"Before Out"),
            dialog.ToEnd, FindButton(dialog,"Use whole video"), dialog.Mode, dialog.LoopFade };
        Check(dialog.Bounds is { Width:1100,Height:720 } && editor.Offset.Y==0 &&
            previewControls.Concat(rangeControls).All(control => control.Bounds.Height>=36 && FitsIn(control,viewport)) &&
            dialog.InPoint.TranslatePoint(default,dialog)!.Value.X>=dialog.Playhead.TranslatePoint(new Point(dialog.Playhead.Bounds.Width,0),dialog)!.Value.X &&
            dialog.LoopFade.IsEnabled && FitsIn(dialog.ApplyButton,dialog) && FitsIn(FindButton(dialog,"Cancel"),dialog),
            "At 1100 by 720 the timeline shows scrubbing and all trim and playback settings alongside a fixed footer");
        await Capture(dialog,"clip-timeline-1100.png");
        dialog.Width=560; dialog.Height=620; await Task.Delay(80);
        var footer=dialog.ApplyButton.TranslatePoint(new Point(0,dialog.ApplyButton.Bounds.Height),dialog)!.Value;
        Check(footer.Y<=dialog.Bounds.Height-20 && dialog.ApplyButton.Bounds.Height>=44,"Compact timeline keeps touch-sized Apply visible");
        var a=dialog.SetInButton.TranslatePoint(new Point(0,0),dialog)!.Value; var b=dialog.SetOutButton.TranslatePoint(new Point(0,0),dialog)!.Value;
        Check(Math.Abs(a.Y-b.Y)<1 && Math.Abs(dialog.SetInButton.Bounds.Height-dialog.SetOutButton.Bounds.Height)<1,"Timeline In/Out actions align on one row");
        Check(!editor.AllowAutoHide,"Timeline reserves scrollbar space");
        var fadeText=dialog.LoopFade.GetVisualDescendants().OfType<TextBox>().Single();
        Check(fadeText.Focus(NavigationMethod.Tab),"Loop fade accepts keyboard focus at the timeline minimum size");
        await Task.Delay(80);
        Check(editor.Offset.Y>0 && FitsIn(dialog.LoopFade,viewport) &&
            dialog.ApplyButton.TranslatePoint(new Point(0,dialog.ApplyButton.Bounds.Height),dialog)==footer,
            "At 560 by 620 keyboard focus reveals loop fade and leaves Apply fixed");
        await Capture(dialog,"clip-timeline-compact.png");
        dialog.OutPoint.Text=".5";
        await Task.Delay(80);
        var errorTop = dialog.Message.TranslatePoint(default,dialog)!.Value.Y;
        var actionTop = dialog.ApplyButton.TranslatePoint(default,dialog)!.Value.Y;
        Check(!dialog.ApplyButton.IsEnabled && dialog.Message.IsVisible && errorTop > 0 &&
            errorTop + dialog.Message.Bounds.Height < actionTop,"Compact timeline shows invalid ranges beside the fixed footer");
        dialog.Seek(.2); dialog.Close(); await edit; await dialog.Cleanup;
        Check(dialog.PreviewPixels is null && dialog.PreviewImage.Source is null && clip.Playback==new ClipPlayback(1,2) && _engine.UndoCount==0,
            "Closing timeline cancels pending work, releases images and discards draft");

        edit=EditClipPlayback(); dialog=OwnedWindows.OfType<ClipPlaybackWindow>().Single(); await Wait(() => dialog.ApplyButton.IsEnabled);
        dialog.InPoint.Text="1.1"; dialog.OutPoint.Text="1.7"; dialog.Mode.SelectedIndex=1;
        Click(dialog.ApplyButton); await edit; await dialog.Cleanup;
        Check(_engine.UndoCount==1 && _dirty && clip.Playback==new ClipPlayback(1.1,1.7,ClipPlayMode.OnceHold) && layer.Clips[1]!.Playback==new ClipPlayback(1,2),
            "Timeline Apply is one undoable placement-specific edit");
        await Wait(() => frame.Version>version); Check(layer.Paused && ReferenceEquals(frame,_media.FrameFor(layer.Id)),"Applying from timeline preserves decoder owner and pause");
        _engine.Undo(); Check(clip.Playback==new ClipPlayback(1,2) && layer.Paused,"Timeline undo restores original range without unpausing");
        edit=EditClipPlayback(); dialog=OwnedWindows.OfType<ClipPlaybackWindow>().Single(); await Wait(() => dialog.ApplyButton.IsEnabled);
        dialog.InPoint.Text=".1"; _engine.SetClipPlayback(layer.Id,clip.Id,new(1.2,1.8)); var history=_engine.UndoCount;
        Click(dialog.ApplyButton); await edit; await dialog.Cleanup;
        Check(clip.Playback==new ClipPlayback(1.2,1.8) && _engine.UndoCount==history,"Stale range draft cannot overwrite a newer edit");
        edit=EditClipPlayback(); dialog=OwnedWindows.OfType<ClipPlaybackWindow>().Single(); await Wait(() => dialog.ApplyButton.IsEnabled);
        dialog.InPoint.Text=".2"; var replacement=ProjectStorage.CreateSnapshot(_engine.Project); _engine.Load(replacement);
        Click(dialog.ApplyButton); await edit; await dialog.Cleanup;
        Check(_engine.Project.Layers[0].Clips[0]!.Playback==new ClipPlayback(1.2,1.8) && _engine.UndoCount==0,"Stale editor cannot edit another loaded project with matching IDs");

        var fallback=new ClipPlaybackWindow(clip,_ => Task.FromException<MediaMetadata>(new TimeoutException("Fixture duration timeout")));
        var shown=fallback.ShowDialog<ClipPlayback?>(this); await Wait(() => fallback.ApplyButton.IsEnabled);
        Check(!fallback.Playhead.IsEnabled && !fallback.SetInButton.IsEnabled && fallback.PreviewStatus.Text!.Contains("timeout"),"Probe timeout leaves manual editing available without timeline");
        fallback.Close(); await shown; await fallback.Cleanup;
        var stopped=false; var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow=new ClipPlaybackWindow(clip,_ => Task.FromResult(new MediaMetadata("fixture",96,54,30,3,"rgba",1)),async (_,token) => {
            started.SetResult(); try { await Task.Delay(Timeout.Infinite,token); return new(1,1,[0,0,0,255],false); }
            finally { stopped=true; }
        });
        shown=slow.ShowDialog<ClipPlayback?>(this); await started.Task.WaitAsync(TimeSpan.FromSeconds(3)); slow.Close(); await shown; await slow.Cleanup;
        Check(stopped && slow.PreviewPixels is null,"Closing during an active decode drains cancellation before cleanup completes");
        var failure=new ClipPlaybackWindow(clip,_ => Task.FromResult(new MediaMetadata("fixture",96,54,30,3,"rgba",1)),
            (_,_) => Task.FromException<ThumbnailPixels>(new IOException("Fixture decoder failed")));
        shown=failure.ShowDialog<ClipPlayback?>(this); await Wait(() => failure.PreviewStatus.Text!.StartsWith("Preview unavailable"));
        Check(failure.ApplyButton.IsEnabled && failure.PreviewPixels is null,"Preview decoder error does not block valid manual range editing");
        failure.Close(); await shown; await failure.Cleanup;
        checks["Visual clip timeline screenshot"]="clip-timeline.png"; checks["Compact clip timeline screenshot"]="clip-timeline-compact.png";
        checks["Clip timeline at 1100 by 720 screenshot"]="clip-timeline-1100.png";
    }
}
