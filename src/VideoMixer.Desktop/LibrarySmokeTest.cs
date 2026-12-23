using Avalonia;
using Avalonia.Automation;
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
    private async Task VerifyLibrary(Dictionary<string,object> checks, string directory)
    {
        void Check(bool ok, string name) { if (!ok) throw new IOException("Library test failed: "+name); checks[name] = true; }
        var fixture = new MixerEngine(); fixture.SeedDemo(); _engine.Load(fixture.Project);
        OpenLibrary(); var library = _libraryWindow!;
        var demoClips = DemoLibrary.Load(DemoLibrary.FindDirectory()!);
        var before = _engine.Project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().Select(c => c.Id).ToArray();
        await ImportLibraryPaths(demoClips.Select(c => c.Source).ToArray());
        Check(_engine.Project.Resources.Count == 8+demoClips.Count && before.SequenceEqual(_engine.Project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().Select(c => c.Id)),
            "Library import adds sources without placing or launching clips");
        async Task WaitPosters()
        {
            for (var i = 0; i < 250; i++) { if (library.VisiblePosters.All(c => _thumbnails.Get(c.Id) is not null)) return; await Task.Delay(40); }
            throw new IOException("Library thumbnails timed out.");
        }
        await WaitPosters();
        var original = _engine.Project.Layers[0].Clips[0]!;
        Check(ReferenceEquals(_thumbnails.Get(original.Id),_thumbnails.Get(original.ResourceId!.Value)),"Library and matrix share the same cached poster");
        library.Width = library.MinWidth; library.Height = library.MinHeight;
        await Task.Delay(120);
        var selector = library.GetVisualDescendants().OfType<CheckBox>().First(box => AutomationProperties.GetName(box)?.StartsWith("Select ") == true);
        var results = selector.GetVisualAncestors().OfType<ScrollViewer>().First();
        var next = library.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "›");
        var insert = library.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Insert selected");
        Check(selector.Bounds.Width >= 44 && selector.Bounds.Height >= 44 && next.Bounds.Width >= 44 && next.Bounds.Height >= 44,
            "Compact library gives source selection and paging 44 DIP targets");
        Check(insert.TranslatePoint(new Point(insert.Bounds.Width,insert.Bounds.Height),library) is { } inset &&
            inset.X <= library.Bounds.Width && inset.Y <= library.Bounds.Height && results.Viewport.Height >= 64,
            "Compact library keeps results and Insert selected visible");
        results.Offset = new Vector(0,120);
        next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await WaitPosters();
        Check(results.Offset.Y == 0,"Changing library pages starts at the first result");
        Check(library.VisiblePosters.Count() == 16 && library.VisiblePosters.Count(c => c.Kind == SourceKind.Shader) == 8,"Second library page previews images and eight unplaced shaders");
        library.Width = 760; library.Height = 730;
        library.SetSearch("tunnel"); await WaitPosters();
        Check(library.VisiblePosters.Count() == 2,"Library search filters source names");

        var selected = _engine.Project.Resources.Where(r => r.Kind is SourceKind.Video or SourceKind.Gif).Select(r => r.Id).ToArray();
        library.SelectResources(selected);
        Check(library.SelectedIds.SequenceEqual(selected),"Library selection spans filtered and hidden rows");
        var targetLayer = _engine.Project.Layers[0];
        var target = _rowViews[targetLayer.Id].Container.GetVisualDescendants().OfType<ClipTile>().First(t => t.Slot == 0);
        using (var transfer = new DataTransfer())
        {
            transfer.Add(DataTransferItem.Create(ResourceTransfer.Format,new ResourceDrag(_engine.Project,selected,_engine.PerformanceLockRevision)));
            var over = new DragEventArgs(DragDrop.DragOverEvent,transfer,target,new Point(10,10),KeyModifiers.None); target.RaiseEvent(over);
            Check(over.DragEffects == DragDropEffects.Copy,"Library drag advertises independent clip copies");
            var drop = new DragEventArgs(DragDrop.DropEvent,transfer,target,new Point(10,10),KeyModifiers.None); target.RaiseEvent(drop);
            Check(drop.DragEffects == DragDropEffects.Copy && targetLayer.Clips.Take(selected.Length).Select(c => c!.ResourceId!.Value).SequenceEqual(selected),
                "Library Drop inserts selection in one layer and keeps order");
        }
        Check(ReferenceEquals(original,targetLayer.ActiveClip) && targetLayer.ActiveSlot == selected.Length,"Library insertion preserves existing active clip");
        RestoreEdit(false); Check(ReferenceEquals(original,targetLayer.Clips[0]) && _engine.Project.Resources.Count == 8+demoClips.Count,"Undo placement retains imported library sources");

        var resourceCount = _engine.Project.Resources.Count;
        var cancellation = ImportLibraryPaths(Enumerable.Repeat(demoClips[0].Source,1000).ToArray()); _importCancellation!.Cancel(); await cancellation;
        Check(_engine.Project.Resources.Count == resourceCount && !_importing && _status.Text!.StartsWith("Import cancelled"),"Cancelled UI import leaves library unchanged");
        using (var transfer = new DataTransfer())
        {
            var file = await StorageProvider.TryGetFileFromPathAsync(new Uri(demoClips[5].Source));
            transfer.Add(DataTransferItem.CreateFile(file));
            var drop = new DragEventArgs(DragDrop.DropEvent,transfer,library,new Point(30,30),KeyModifiers.None); library.RaiseEvent(drop);
            for (var i = 0; _importing && i < 100; i++) await Task.Delay(30);
            Check(!_importing && drop.DragEffects == DragDropEffects.Copy && _engine.Project.Resources.Count == resourceCount,
                "File Drop into library deduplicates existing source");
        }
        library.SetSearch(""); await WaitPosters();
        Check(_thumbnails.CachedCount <= 128 && _preview.RenderError is null && await _preview.ProbeBrightnessAsync() > 1,"Library poster work leaves live GPU output healthy");
        var session = Path.Combine(directory,"library.mix.json"); await ProjectStorage.SaveAsync(session,_engine.Project);
        _engine.Load(await ProjectStorage.LoadAsync(session,_engine.Limits));
        Check(_engine.Project.Resources.Count == 8+demoClips.Count && library.SelectedIds.Count == 0,"Session roundtrip preserves library and clears stale selection");
        await WaitPosters(); await Task.Delay(150);
        using var screenshot = new RenderTargetBitmap(new PixelSize((int)library.Bounds.Width,(int)library.Bounds.Height),new Vector(96,96));
        screenshot.Render(library); screenshot.Save(Path.Combine(directory,"media-library.png"),PngBitmapEncoderOptions.Default);
        checks["Media library screenshot"] = "media-library.png";
        await VerifyRelinking(checks,directory,library);
        library.Close();
    }
}
