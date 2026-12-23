using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifySceneDetection(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new IOException("Scene detection UI test: " + name);
            checks[name] = true;
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static async Task Wait(Func<bool> ready)
        {
            for (var attempt = 0; attempt < 300 && !ready(); attempt++) await Task.Delay(25);
            if (!ready()) throw new TimeoutException("Scene detection UI did not reach the expected state.");
        }

        _engine.Load(new MixerEngine().Project);
        var layer = _engine.Project.Layers[0];
        var provider = new YoutubeFixture(Path.Combine(directory, "clip-ranges.mkv"), 3)
        { Chapters = [new(0, 1, "Opening"), new(1, 3, "Main section")] };
        var importer = new YoutubeImporter(provider, _media.FfmpegPath!, FfmpegLocator.FindProbe()!,
            Path.Combine(directory, "scene-youtube-cache-" + Guid.NewGuid().ToString("N")));
        var link = YoutubeLink.Parse("https://youtu.be/scenedetect").Url;
        await ImportYoutube(_engine.Project, layer.Id, 0, new YoutubeImportRequest(link, 720), importer);
        Check(layer.Clips[0] is { } imported && imported.OriginUrl == link && provider.Downloads == 1,
            "A converted offline YouTube import is available as the scene source");
        var anchor = layer.Clips[0]!;
        _engine.SetClipPlayback(layer.Id, anchor.Id, new(1.1, 1.9));
        Select(layer.Id, 0, true);
        await Wait(() => _media.FrameFor(layer.Id)?.Version > 0);
        _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        _engine.ClearHistory();
        _dirty = false;
        var frame = _media.FrameFor(layer.Id);
        var revision = layer.PlaybackRevision;

        var edit = CreateClipExcerpts();
        var dialog = OwnedWindows.OfType<ClipPlaybackWindow>().Single();
        await Wait(() => dialog.DetectScenesButton.IsEnabled);
        Click(dialog.DetectScenesButton);
        Check(dialog.IsScanningScenes && !dialog.ApplyButton.IsEnabled && !dialog.ExcerptList.IsEnabled,
            "Scene scan disables draft editing and insertion while running");
        Click(dialog.DetectScenesButton);
        await Wait(() => !dialog.IsScanningScenes);
        Check(dialog.QueuedExcerpts.Count == 0 && dialog.SceneStatus.Text!.Contains("cancelled") &&
            _engine.UndoCount == 0 && !_dirty, "Cancelling scene detection leaves the draft and project untouched");

        Click(dialog.DetectScenesButton);
        await Wait(() => !dialog.IsScanningScenes);
        Check(dialog.QueuedExcerpts.Count == 3 && dialog.QueuedExcerpts.All(entry => entry.Playback.IsValid) &&
            Math.Abs(dialog.QueuedExcerpts[1].Playback.InSeconds - 1) < .04 &&
            Math.Abs(dialog.QueuedExcerpts[2].Playback.InSeconds - 2) < .04,
            "Scene scan finds both hard cuts in the whole YouTube source outside the placement range");
        Check(dialog.QueuedExcerpts.Select((entry, index) => entry.Name.StartsWith($"Scene {index + 1:00} · ", StringComparison.Ordinal)).All(matches => matches),
            "Detected scene numbers stay visible when long source titles are truncated");
        dialog.ExcerptList.SelectedIndex = 1;
        await Wait(() => dialog.DisplayedSeconds is >= .98 and <= 1.04 && dialog.PreviewPixels is not null);
        var preview = dialog.PreviewPixels!;
        var center = (preview.Height / 2 * preview.Width + preview.Width / 2) * 4;
        Check(preview.Rgba[center + 1] > 220 && preview.Rgba[center] < 20 &&
            ReferenceEquals(frame, _media.FrameFor(layer.Id)) && layer.Paused && layer.PlaybackRevision == revision &&
            _engine.UndoCount == 0 && !_dirty, "Selecting a detected scene previews the correct source image without touching live playback");

        dialog.InPoint.Text = "1.1";
        dialog.OutPoint.Text = "1.8";
        await Wait(() => !dialog.ApplyButton.IsEnabled && dialog.AddExcerptButton.IsEnabled);
        Click(dialog.AddExcerptButton);
        Check(dialog.QueuedExcerpts[1].Playback == new ClipPlayback(1.1, 1.8),
            "Detected scene In and Out can be edited before insertion");
        dialog.ExcerptList.SelectedIndex = 1;
        var excluded = (ListBoxItem)dialog.ExcerptList.Items[2]!;
        ((Grid)excluded.Content!).Children.OfType<CheckBox>().Single().IsChecked = false;
        await Wait(() => dialog.ApplyButton.IsEnabled);
        dialog.Width = 940;
        dialog.Height = 620;
        await Wait(() => dialog.DisplayedSeconds is >= 1.099 and <= 1.101);
        await Task.Delay(40);
        var fieldsBottom = dialog.OutPoint.TranslatePoint(new Point(0, dialog.OutPoint.Bounds.Height), dialog)!.Value.Y;
        var footerTop = dialog.ApplyButton.TranslatePoint(default, dialog)!.Value.Y;
        Check(fieldsBottom < footerTop - 16, "Scene preview and editable time fields stay visible in the compact editor");
        using (var screenshot = new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width, (int)dialog.Bounds.Height), new Vector(96, 96)))
        {
            screenshot.Render(dialog);
            screenshot.Save(Path.Combine(directory, "clip-detect-scenes.png"), PngBitmapEncoderOptions.Default);
        }
        Click(dialog.ApplyButton);
        await edit;
        Check(_engine.UndoCount == 1 && layer.Clips[1]!.ResourceId == anchor.ResourceId &&
            layer.Clips[2]!.ResourceId == anchor.ResourceId && layer.Clips[2]!.Playback == new ClipPlayback(1.1, 1.8) &&
            layer.Clips[3] is null && ReferenceEquals(layer.ActiveClip, anchor) && layer.PlaybackRevision == revision,
            "Inserting the checked scenes is one undoable operation sharing the source and preserving live playback");
        _engine.Undo();
        Check(layer.Clips[1] is null && ReferenceEquals(layer.ActiveClip, anchor), "Undo removes the detected placements and keeps the running source");

        Select(layer.Id, 0, false);
        edit = CreateClipExcerpts();
        dialog = OwnedWindows.OfType<ClipPlaybackWindow>().Single();
        await Wait(() => dialog.DetectScenesButton.IsEnabled);
        Click(dialog.DetectScenesButton);
        await Wait(() => !dialog.IsScanningScenes && dialog.ApplyButton.IsEnabled);
        Click(dialog.MergeExcerptButton);
        Check(dialog.QueuedExcerpts.Count == 2 && Math.Abs(dialog.QueuedExcerpts[0].Playback.OutSeconds!.Value - 2) < .04,
            "Contiguous detected ranges can be merged in the excerpt draft");
        var originalStamp = File.GetLastWriteTimeUtc(anchor.Source);
        try
        {
            File.SetLastWriteTimeUtc(anchor.Source, originalStamp.AddSeconds(3));
            Click(dialog.ApplyButton);
            Check(dialog.IsVisible && !dialog.ApplyButton.IsEnabled && layer.Clips[1] is null && _engine.UndoCount == 0,
                "An externally revised source invalidates detected drafts before insertion");
        }
        finally
        {
            File.SetLastWriteTimeUtc(anchor.Source, originalStamp);
            dialog.Close();
            await edit;
        }
        edit = CreateClipExcerpts();
        dialog = OwnedWindows.OfType<ClipPlaybackWindow>().Single();
        await Wait(() => dialog.YoutubeChaptersButton?.IsEnabled == true);
        Click(dialog.YoutubeChaptersButton!);
        await Wait(() => !dialog.IsScanningScenes);
        Check(dialog.QueuedExcerpts is [{ Name: "Scene 01 · Opening" }, { Name: "Scene 02 · Main section" } chapter] &&
            chapter.Playback == new ClipPlayback(1, 3) && dialog.ApplyButton.IsEnabled && _engine.UndoCount == 0 && provider.Downloads == 1,
            "YouTube chapters from verified cached media become editable scene proposals offline");
        Click(dialog.ApplyButton);
        await edit;
        Check(layer.Clips[2]!.Playback == new ClipPlayback(1, 3) && layer.Clips[2]!.ResourceId == anchor.ResourceId && _engine.UndoCount == 1,
            "Inserting chapter proposals shares the original video and records one edit");
        checks["Scene detection editor screenshot"] = "clip-detect-scenes.png";
    }
}
