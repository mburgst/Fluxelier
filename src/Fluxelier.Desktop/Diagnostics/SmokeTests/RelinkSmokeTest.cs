using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyRelinking(Dictionary<string,object> checks, string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("Relink test failed: "+name); checks[name] = true; }
        static void Click(Window window,string label) => window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static async Task Capture(Window window,string path)
        {
            await Task.Delay(120);
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96));
            bitmap.Render(window); bitmap.Save(path,PngBitmapEncoderOptions.Default);
        }
        var image = _engine.Project.Resources.First(r => r.Kind == SourceKind.Image);
        _browser.Select([image.Id]);
        SmokeClick(SmokeCommand(SourceCommands(_browser.Selection), "Details…"));
        MediaInspectionWindow? details = null;
        for (var i = 0; i < 120 && details is null; i++) { await Task.Delay(30); details = OwnedWindows.OfType<MediaInspectionWindow>().FirstOrDefault(); }
        Check(details is not null && _probes.GetCached(image.Kind,image.Source)?.Width > 0,"Details opens the actual metadata of a source");
        var detailsWindow = details ?? throw new IOException("Missing details window.");
        Check(detailsWindow.GetVisualDescendants().OfType<TextBox>().Single().Text!.Contains("Pixel format:"),"Metadata dialog includes codec dimensions and pixel format");
        await Capture(detailsWindow,Path.Combine(directory,"media-details.png")); Click(detailsWindow,"Close"); await Task.Delay(40);
        Check(!_fileDialogOpen && !_importing,"Inspection releases operation and dialog guards");

        var movedFolder = Path.Combine(directory,"relink-fixture"); Directory.CreateDirectory(movedFolder);
        var replacement = Path.Combine(movedFolder,Path.GetFileName(image.Source)); File.Copy(image.Source,replacement,true);
        var oldPath = Path.Combine(directory,"offline-sources",Path.GetFileName(image.Source));
        _engine.StopAll(); var first = _engine.Project.Layers[0]; var second = _engine.Project.Layers[1]; var other = _engine.Project.Layers[2];
        _engine.PlaceResources([image.Id],first.Id,0); _engine.PlaceResources([image.Id],second.Id,0);
        _engine.PlaceResources([_engine.Project.Resources.First(r => r.Kind == SourceKind.Video).Id],other.Id,0);
        _engine.Execute(new(ControlAction.LaunchClip,first.Id)); _engine.Execute(new(ControlAction.PauseLayer,first.Id));
        _engine.Execute(new(ControlAction.LaunchClip,other.Id));
        var unchanged = _media.FrameFor(other.Id); var active = first.ActiveClip; var time = first.TimeSeconds;
        _engine.RelinkResources(new Dictionary<Guid,string> { [image.Id] = oldPath }); _engine.ClearHistory();
        var missing = _engine.Project.Resources.Single(r => r.Id == image.Id);
        for (var i = 0; i < 100 && _browser.MissingNotice is null; i++) await Task.Delay(30);
        Check(_browser.MissingNotice == "1 file is missing." && _browser.Sources.Tiles[0].Resource == image.Id && _browser.Sources.Badge(_browser.Sources.Tiles[0]) is { Bad: true },
            "A missing file comes first and says so");
        _browser.Filter = MediaPanel.SourceFilter.Missing;
        _browser.SearchBox.Text = "offline-sources";
        await Task.Delay(350);
        Check(_browser.Sources.Tiles is [var match] && match.Resource == image.Id, "The missing filter combines with an original folder name");
        _browser.SearchBox.Text = "";
        // A NAS file can reappear at its original path, without any change to the set.
        Directory.CreateDirectory(Path.GetDirectoryName(oldPath)!);
        File.Copy(replacement, oldPath);
        try
        {
            await FindMissingResources([image.Id]);
            Check(_browser.MissingNotice is null && _browser.Sources.Tiles.Count == 0 && _engine.UndoCount == 0,
                "Checking a restored file clears its missing badge without a relink");
        }
        finally { File.Delete(oldPath); }
        SmokeKey(_browser.SearchBox, Avalonia.Input.Key.F5);
        SmokeKey(_browser.SearchBox, Avalonia.Input.Key.F5);
        for (var i = 0; i < 100 && _browser.MissingNotice is null; i++) await Task.Delay(30);
        Check(_browser.MissingNotice == "1 file is missing." && _browser.Sources.Tiles.Count == 1,
            "Repeated refresh detects a missing file at an unchanged path");
        var plan = await Task.Run(() => RelinkPlanner.Search(movedFolder,[missing],_engine.Project.Resources.ToArray()));
        var review = new RelinkReviewWindow(plan);
        var reviewResult = review.ShowDialog<IReadOnlyList<RelinkCandidate>?>(this); await Task.Delay(60);
        Check(review.Selected.Count == 1 && missing.Source == oldPath,"Relink review proposes one match without changing the project");
        review.Width = review.MinWidth; review.Height = review.MinHeight;
        await Task.Delay(100);
        var actions = review.GetVisualDescendants().OfType<Button>().Where(button => button.Content is "Apply selected" or "Cancel").ToArray();
        var proposed = review.GetVisualDescendants().OfType<CheckBox>().Single();
        Check(actions.Length == 2 && actions.All(button => button.Bounds.Height >= 44 &&
            button.TranslatePoint(new Point(button.Bounds.Width,button.Bounds.Height),review) is { } corner &&
            corner.X <= review.Bounds.Width && corner.Y <= review.Bounds.Height && !button.GetVisualAncestors().OfType<ScrollViewer>().Any()) &&
            proposed.Bounds.Height >= 44 && proposed.Bounds.Width > 400,
            "Compact relink review keeps large selection and fixed Apply and Cancel targets");
        await Capture(review,Path.Combine(directory,"relink-review.png")); Click(review,"Apply selected");
        var chosen = await reviewResult;
        await ApplyRelinkCandidates(_engine.Project,chosen!);
        Check(_engine.Project.Resources.Single(r => r.Id == image.Id).Source == replacement && first.Clips[0]!.Source == replacement && second.Clips[0]!.Source == replacement,
            "Validated relink updates library and all placements atomically");
        Check(ReferenceEquals(active,first.ActiveClip) && first.Paused && first.TimeSeconds == time && ReferenceEquals(unchanged,_media.FrameFor(other.Id)) && second.ActiveClip is null,
            "Relink preserves pause clip identity and unrelated decoder without launching stopped placement");
        for (var i = 0; i < 100 && _browser.MissingNotice is not null; i++) await Task.Delay(30);
        Check(_browser.MissingNotice is null && _browser.Sources.Tiles.Count == 0,"The notice goes away with the last missing file");
        // The repaired source left the Missing filter. Only visible tiles request a poster.
        _browser.Select([image.Id]);
        for (var i = 0; i < 150 && (_media.FrameFor(first.Id)?.Version is not > 0 || _thumbnails.Get(image.Id) is null); i++) await Task.Delay(30);
        Check(_media.ErrorFor(first.Id) is null && _media.FrameFor(first.Id)?.Version > 0 && _thumbnails.Get(image.Id) is not null,"Relink recovers missing playback and its library poster");
        await FindMissingResources([image.Id]);
        Check(_status.Text == "No files are missing from the selection." && !_importing && !_fileDialogOpen,
            "Checking intact sources returns without opening the folder picker");
        RestoreEdit(false); Check(first.Clips[0]!.Source == oldPath,"UI undo restores old source path");
        RestoreEdit(true); Check(first.Clips[0]!.Source == replacement,"UI redo restores relinked source path");

        var corrupted = Path.Combine(directory,"corrupt-relink.png"); await File.WriteAllTextAsync(corrupted,"not an image");
        var current = _engine.Project.Resources.Single(r => r.Id == image.Id); var history = _engine.UndoCount;
        await ApplyRelinkCandidates(_engine.Project,[new(current,[corrupted],corrupted,"")]);
        Check(first.Clips[0]!.Source == replacement && _engine.UndoCount == history && !_importing,"Invalid replacement leaves source and history unchanged");
        var oldResource = current with { Source = oldPath };
        await ApplyRelinkCandidates(_engine.Project,[new(oldResource,[replacement],replacement,"")]);
        Check(_engine.UndoCount == history && _status.Text!.Contains("selection changed"),"Stale relink proposal is rejected before commit");
        var committed = false;
        var cancelled = PrepareMediaJob("Cancellation fixture",async token => { await Task.Delay(2000,token); return 1; },_ => committed = true);
        _importCancellation!.Cancel(); await cancelled;
        Check(!committed && !_importing && !_fileDialogOpen,"Media job cancellation prevents commit and clears busy state");
        Check(_preview.RenderError is null && await _preview.ProbeBrightnessAsync() > 1 && await _outputSurface!.ProbeBrightnessAsync() > 1,"Live outputs remain healthy after relink validation failures");
        checks["Media details screenshot"] = "media-details.png"; checks["Relink review screenshot"] = "relink-review.png";
    }
}
