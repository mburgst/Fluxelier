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
    private async Task VerifyYoutube(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("YouTube UI test failed: "+name); checks[name] = true; }
        static void Click(Window window,string label) => window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        const string link = "https://youtu.be/aaaaaaaaaaa";
        var seeded = new MixerEngine(); seeded.SeedDemo(); _engine.Load(seeded.Project);
        OpenLibrary(); var library = _libraryWindow!;
        Click(library,"YouTube…"); await Task.Delay(40);
        var dialog = library.OwnedWindows.OfType<YoutubeImportWindow>().Single();
        var initialSize = dialog.Bounds.Size;
        dialog.Width = dialog.MinWidth; dialog.Height = dialog.MinHeight;
        dialog.Link.Text = "https://example.org/no"; Click(dialog,"Import video");
        Check(dialog.IsVisible && !_importing,"YouTube dialog rejects unsupported links before starting a job");
        await Task.Delay(80);
        var import = dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == "Import video");
        var status = dialog.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "ImportValidationMessage");
        var form = dialog.Link.GetVisualAncestors().OfType<ScrollViewer>().Single();
        Check(Math.Abs(dialog.Bounds.Height - dialog.MinHeight) < 2 && import.Bounds.Height >= 44 &&
            status.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(status.Text) && status.TranslatePoint(default,dialog) is { } statusTop &&
            form.TranslatePoint(new Point(0,form.Bounds.Height),dialog) is { } formBottom && statusTop.Y >= formBottom.Y &&
            import.TranslatePoint(new Point(import.Bounds.Width,import.Bounds.Height),dialog) is { } actionBottom &&
            actionBottom.X <= dialog.Bounds.Width && actionBottom.Y <= dialog.Bounds.Height,
            "Compact YouTube dialog keeps link validation and the touch-sized import action below the scrolling form");
        dialog.Width = initialSize.Width; dialog.Height = initialSize.Height;
        dialog.Link.Text = link; await Task.Delay(80);
        using (var image = new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width,(int)dialog.Bounds.Height),new Vector(96,96)))
        { image.Render(dialog); image.Save(Path.Combine(directory,"youtube-import.png"),PngBitmapEncoderOptions.Default); }
        Click(dialog,"Cancel"); await Task.Delay(40);
        Check(!_fileDialogOpen && _engine.Project.Resources.Count == 8,"Cancelling YouTube dialog leaves session unchanged");
        using (var transfer = new DataTransfer())
        {
            transfer.Add(DataTransferItem.CreateText(link));
            var over = new DragEventArgs(DragDrop.DragOverEvent,transfer,library,new Point(30,30),KeyModifiers.None); library.RaiseEvent(over);
            Check(over.DragEffects == DragDropEffects.Copy,"YouTube text link offers Copy into library");
            var drop = new DragEventArgs(DragDrop.DropEvent,transfer,library,new Point(30,30),KeyModifiers.None); library.RaiseEvent(drop);
            await Task.Delay(40); dialog = library.OwnedWindows.OfType<YoutubeImportWindow>().Single();
            Check(dialog.Link.Text == link,"YouTube link Drop prefills the import dialog"); Click(dialog,"Cancel"); await Task.Delay(40);
        }
        var demo = DemoLibrary.Load(DemoLibrary.FindDirectory()!).First(c => c.Kind == SourceKind.Video);
        var details = await _probes.ReadAsync(demo.Kind,demo.Source);
        var source = new YoutubeFixture(demo.Source,details.DurationSeconds!.Value);
        var importer = new YoutubeImporter(source,_media.FfmpegPath!,FfmpegLocator.FindProbe()!,Path.Combine(directory,"youtube-ui-cache-"+Guid.NewGuid().ToString("N")));
        var request = new YoutubeImportRequest(YoutubeLink.Parse(link).Url,720);
        var layer = _engine.Project.Layers[0]; var active = layer.ActiveClip;
        await ImportYoutube(_engine.Project,null,0,request,importer);
        if (!_engine.Project.Resources.Any(r => r.OriginUrl == request.Url))
            throw new IOException("YouTube library fixture import failed: "+_status.Text);
        var resource = _engine.Project.Resources.Single(r => r.OriginUrl == request.Url);
        Check(_engine.Project.Resources.Count == 9 && ReferenceEquals(active,layer.ActiveClip) && source.Downloads == 1,"YouTube library import adds source without placing or launching clips");
        await ImportYoutube(_engine.Project,layer.Id,0,request,importer);
        var clip = layer.Clips[0]!;
        Check(source.Downloads == 1 && clip.ResourceId == resource.Id && ClipPresentation.TypeLabel(clip) == "YOUTUBE" && layer.ActiveSlot == 1 && ReferenceEquals(active,layer.ActiveClip),
            "Cached YouTube matrix import shares resource and shifts clips right without retriggering");
        RestoreEdit(false); Check(ReferenceEquals(active,layer.Clips[0]) && File.Exists(resource.Source),"Undo YouTube placement keeps cached media for redo");
        RestoreEdit(true); _engine.StopAll(); _engine.Execute(new(ControlAction.LaunchClip,layer.Id));
        for (var i = 0; i < 150 && _media.FrameFor(layer.Id)?.Version == 0; i++) await Task.Delay(30);
        Check(_media.ErrorFor(layer.Id) is null && await _preview.ProbeBrightnessAsync() > 1 && await _outputSurface!.ProbeBrightnessAsync() > 1,"Converted YouTube fixture renders on both GPU surfaces");
        var full = _engine.Project.Layers[7];
        _engine.DeleteClips(full.Id,full.Clips.OfType<ClipDefinition>().Select(c => c.Id));
        _engine.InsertClips(full.Id,0,Enumerable.Range(0,64).Select(_ => resource.CreateClip()).ToArray());
        var before = _engine.UndoCount;
        await ImportYoutube(_engine.Project,full.Id,0,request with { Url = "https://youtu.be/bbbbbbbbbbb" },importer);
        Check(source.Downloads == 1 && _engine.UndoCount == before && full.Clips.Count == 64,"Full layer rejects YouTube import before download with no spill or history change");
        library.Close(); checks["YouTube import screenshot"] = "youtube-import.png";
    }
    private sealed class YoutubeFixture(string path,double duration) : IYoutubeSource
    {
        public int Downloads;
        public System.Collections.Immutable.ImmutableArray<YoutubeChapter> Chapters { get; init; } = [];
        public Task<YoutubeVideo> InspectAsync(YoutubeLink link,CancellationToken cancellation) => Task.FromResult(new YoutubeVideo(link.Id,"Offline YouTube fixture",duration,"VideoMixer","MIT") { Chapters = Chapters });
        public Task<string> DownloadAsync(YoutubeLink link,int height,string directory,IProgress<YoutubeProgress>? progress,CancellationToken cancellation)
        { Downloads++; cancellation.ThrowIfCancellationRequested(); var target = Path.Combine(directory,"source.mp4"); File.Copy(path,target); return Task.FromResult(target); }
    }
}
