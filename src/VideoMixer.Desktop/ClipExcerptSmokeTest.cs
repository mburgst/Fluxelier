using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyClipExcerpts(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if(!ok) throw new IOException("Excerpt test: "+name); checks[name]=true; }
        async Task Wait(Func<bool> ready)
        { for(var i=0;i<250&&!ready();i++) await Task.Delay(20); if(!ready()) throw new IOException("Excerpt editor timed out."); }
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(Window window,string file)
        {
            await Task.Delay(80);
            using var image=new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96));
            image.Render(window); image.Save(Path.Combine(directory,file),PngBitmapEncoderOptions.Default);
        }
        async Task Add(ClipPlaybackWindow dialog,string name,string start,string end,int mode=0)
        {
            dialog.InPoint.Text=start; dialog.OutPoint.Text=end; dialog.ToEnd.IsChecked=false; dialog.Mode.SelectedIndex=mode; dialog.ExcerptName.Text=name;
            await Wait(() => dialog.AddExcerptButton.IsEnabled); Click(dialog.AddExcerptButton); await Task.Delay(20);
        }
        var fixture=new MixerEngine(); var owner=fixture.Project.Layers[0];
        fixture.SetClip(owner.Id,0,new() { Name="Long film",Kind=SourceKind.Video,Source=Path.Combine(directory,"clip-ranges.mkv"),Playback=new(1,2) });
        fixture.SetClip(owner.Id,1,MixerEngine.CopyClip(owner.Clips[0]!) with { Name="Existing neighbor" });
        _engine.Load(fixture.Project); var layer=_engine.Project.Layers[0]; Select(layer.Id,0,true);
        await Wait(() => (_media.FrameFor(layer.Id)?.Version ?? 0)>0); _engine.Execute(new(ControlAction.PauseLayer,layer.Id)); await Task.Delay(80);
        var clip=layer.ActiveClip!; var neighbor=layer.Clips[1]!; var frame=_media.FrameFor(layer.Id)!; var version=frame.Version; var revision=layer.PlaybackRevision;
        _engine.ClearHistory(); _dirty=false;
        var edit=CreateClipExcerpts(); var dialog=OwnedWindows.OfType<ClipPlaybackWindow>().Single();
        await Wait(() => dialog.AddExcerptButton.IsEnabled && dialog.PreviewPixels is not null);
        await CreateClipExcerpts(); await EditClipPlayback(); Check(OwnedWindows.OfType<ClipPlaybackWindow>().Count()==1,"Trim and excerpt editors share a single draft owner");
        Check(!dialog.ApplyButton.IsEnabled,"Empty excerpt list cannot be inserted");
        dialog.InPoint.Text="4"; await Task.Delay(30); Check(!dialog.AddExcerptButton.IsEnabled,"Excerpt range outside known duration is rejected");
        await Add(dialog,"Red loop",".1",".7"); await Add(dialog,"Green hold","1.1","1.7",1); await Add(dialog,"Blue clear","2.1","2.7",2);
        Check(dialog.QueuedExcerpts.Count==3 && dialog.ApplyButton.IsEnabled && !_dirty && _engine.UndoCount==0,"Collecting three excerpts edits only the local draft");
        dialog.ExcerptList.SelectedIndex=1; await Task.Delay(30);
        dialog.OutPoint.Text=".5"; await Task.Delay(30);
        Check(!dialog.AddExcerptButton.IsEnabled && !dialog.ApplyButton.IsEnabled,"Pending invalid excerpt edit blocks collection and insertion");
        dialog.ExcerptList.SelectedIndex=0; Check(dialog.ExcerptList.SelectedIndex==1,"Selecting another excerpt cannot silently discard pending changes");
        dialog.OutPoint.Text="1.8"; await Task.Delay(30); Click(dialog.AddExcerptButton); await Task.Delay(30);
        Check(dialog.QueuedExcerpts.Count==3 && dialog.QueuedExcerpts[1].Playback.OutSeconds==1.8,"Update changes one collected excerpt without duplicating it");
        dialog.ExcerptList.SelectedIndex=2; await Task.Delay(30); Click(dialog.UpExcerptButton);
        Check(dialog.QueuedExcerpts[1].Name=="Blue clear","Collected excerpts can be reordered before insertion");
        Click(dialog.DownExcerptButton); Check(dialog.QueuedExcerpts[2].Name=="Blue clear","Excerpt reorder preserves collection order explicitly");
        dialog.ExcerptName.Text="Discard this"; await Task.Delay(30); Click(dialog.NewExcerptButton);
        Check(dialog.ExcerptName.Text=="Blue clear" && dialog.ApplyButton.IsEnabled,"Discard edits restores the selected excerpt draft");
        Click(dialog.RemoveExcerptButton); Check(dialog.QueuedExcerpts.Count==2,"Removing an excerpt changes only the collection");
        await Add(dialog,"Blue clear","2.1","2.7",2);
        dialog.Seek(.2); await Wait(() => dialog.DisplayedSeconds==.2);
        var pixels=dialog.PreviewPixels!; var center=(pixels.Height/2*pixels.Width+pixels.Width/2)*4;
        Check(pixels.Rgba[center]>240 && (await _preview.ProbeAsync()).Green>240 && (await _outputSurface!.ProbeAsync()).Green>240,
            "Excerpt preview shows red source while both paused live surfaces remain green");
        Check(frame.Version==version && ReferenceEquals(frame,_media.FrameFor(layer.Id)) && layer.Paused && layer.PlaybackRevision==revision && !_dirty,
            "Collecting and editing excerpts preserves live decoder, playback revision and dirty state");
        await Capture(dialog,"clip-excerpts.png"); dialog.Width=940; dialog.Height=620; await Capture(dialog,"clip-excerpts-compact.png");
        var bottom=dialog.ApplyButton.TranslatePoint(new Point(0,dialog.ApplyButton.Bounds.Height),dialog)!.Value;
        Check(bottom.Y<=dialog.Bounds.Height-20 && dialog.ApplyButton.Bounds.Height>=40 && dialog.AddExcerptButton.Bounds.Height>=40,"Compact excerpt editor keeps touch-sized collection and insert actions visible");
        Check(Math.Abs(dialog.AddExcerptButton.TranslatePoint(default,dialog)!.Value.Y-dialog.NewExcerptButton.TranslatePoint(default,dialog)!.Value.Y)<1,
            "Excerpt draft actions align on one row");
        Check(!dialog.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Content is StackPanel).AllowAutoHide,"Excerpt timeline reserves its scrollbar space");
        _engine.Execute(new(ControlAction.LayerOpacity,layer.Id),.6); _engine.ClearHistory();
        Click(dialog.ApplyButton); await edit;
        Check(_engine.UndoCount==1 && layer.Clips.Skip(1).Take(3).Select(c => c!.Name).SequenceEqual(new[] {"Red loop","Green hold","Blue clear"}) && ReferenceEquals(neighbor,layer.Clips[4]),
            "Insert excerpts commits one ordered batch and shifts existing neighbors right");
        var inserted=layer.Clips.Skip(1).Take(3).Cast<ClipDefinition>().ToArray();
        Check(clip.Playback==new ClipPlayback(1,2) && inserted.All(c => c.ResourceId==clip.ResourceId) && ReferenceEquals(layer.ActiveClip,clip) && layer.PlaybackRevision==revision && frame.Version==version,
            "Excerpt insertion preserves original clip range, resource and active decoder");
        Check(dialog.PreviewPixels is null,"Closing excerpt editor drains preview work and releases its bitmap");
        _engine.Undo(); Check(ReferenceEquals(layer.Clips[1],neighbor) && layer.Opacity==.6 && layer.Paused && ReferenceEquals(frame,_media.FrameFor(layer.Id)),"Excerpt undo restores layout without rolling back live fader or decoder");
        _engine.Redo(); Check(inserted.Select(c => c.Id).SequenceEqual(layer.Clips.Skip(1).Take(3).Select(c => c!.Id)),"Excerpt redo restores the same generated clip IDs");

        Select(layer.Id,0,false); _engine.ClearHistory(); _dirty=false;
        edit=CreateClipExcerpts(); dialog=OwnedWindows.OfType<ClipPlaybackWindow>().Single(); await Wait(() => dialog.AddExcerptButton.IsEnabled);
        await Add(dialog,"Cancelled",".1",".7"); dialog.Seek(2.2); dialog.Close(); await edit;
        Check(_engine.UndoCount==0 && !_dirty && layer.Clips.OfType<ClipDefinition>().Count()==5 && dialog.PreviewPixels is null,"Cancel discards all collected excerpts and cancels source preview");
        edit=CreateClipExcerpts(); dialog=OwnedWindows.OfType<ClipPlaybackWindow>().Single(); await Wait(() => dialog.AddExcerptButton.IsEnabled);
        await Add(dialog,"Cannot fit",".1",".7");
        var fill=_engine.InsertClips(layer.Id,5,Enumerable.Range(5,59).Select(_ => new ClipDefinition { Kind=SourceKind.Generator,Source="Prism" }).ToArray());
        if(!fill.Success) throw new IOException(fill.Error);
        _engine.ClearHistory(); Check(!dialog.ApplyButton.IsEnabled,"Capacity changes while collecting disable batch insertion");
        Click(dialog.ApplyButton); Check(dialog.IsVisible && _engine.UndoCount==0 && layer.Clips.OfType<ClipDefinition>().Count()==64,"Injected over-capacity insert leaves every layer unchanged");
        _engine.Load(ProjectStorage.CreateSnapshot(_engine.Project));
        Check(!dialog.ApplyButton.IsEnabled,"Newly loaded session with matching IDs invalidates excerpt draft");
        Click(dialog.ApplyButton); Check(_engine.UndoCount==0 && dialog.IsVisible,"Stale excerpt draft cannot write to replacement session");
        dialog.Close(); await edit;
        checks["Excerpt editor screenshot"]="clip-excerpts.png"; checks["Compact excerpt editor screenshot"]="clip-excerpts-compact.png";
    }
}
