using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyCsvMarkerImport(Dictionary<string,object> checks, string directory)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new IOException("CSV marker UI test: " + name);
            checks[name] = true;
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static async Task Wait(Func<bool> ready)
        {
            for (var attempt = 0; attempt < 300 && !ready(); attempt++) await Task.Delay(25);
            if (!ready()) throw new TimeoutException("The CSV marker editor did not reach the expected state.");
        }
        async Task<(Task Closed, ClipPlaybackWindow Dialog)> Open(Func<Task<string?>> choose)
        {
            var closed = CreateClipExcerpts(choose);
            var window = OwnedWindows.OfType<ClipPlaybackWindow>().Single();
            await Wait(() => window.ImportMarkerButton.IsEnabled);
            return (closed, window);
        }

        var source = Path.Combine(directory, "csv-marker-source.mkv");
        File.Copy(Path.Combine(directory, "clip-ranges.mkv"), source, overwrite: true);
        var csv = Path.Combine(directory, "markers.csv");
        var invalid = Path.Combine(directory, "invalid-markers.csv");
        await File.WriteAllTextAsync(csv, "name;in;out\n\"Red, intro\";0,2;0,8\nGreen;1;2\nBlue;2;3\n");
        await File.WriteAllTextAsync(invalid, "name,in,out\nFirst,0,1\nOutside,2,4\n");

        var fixture = new MixerEngine();
        var owner = fixture.Project.Layers[0];
        var originalRange = new ClipPlayback(1.05, 1.9);
        fixture.SetClip(owner.Id, 0, new ClipDefinition { Name = "Marker source", Kind = SourceKind.Video, Source = source, Playback = originalRange });
        fixture.SetClip(owner.Id, 1, new ClipDefinition { Name = "Neighbor", Kind = SourceKind.Generator, Source = "Prism" });
        _engine.Load(fixture.Project);
        var layer = _engine.Project.Layers[0];
        var neighbor = layer.Clips[1];
        Select(layer.Id, 0, true);
        await Wait(() => _media.FrameFor(layer.Id)?.Version > 0);
        _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        var anchor = layer.ActiveClip!;
        var frame = _media.FrameFor(layer.Id);
        var revision = layer.PlaybackRevision;
        _engine.ClearHistory();
        _dirty = false;

        var selectedFile = csv;
        var (closed, dialog) = await Open(() => Task.FromResult<string?>(selectedFile));
        Click(dialog.ImportMarkerButton);
        await Wait(() => dialog.QueuedExcerpts.Count == 3 && dialog.DisplayedSeconds == .2);
        var preview = dialog.PreviewPixels!;
        var center = (preview.Height / 2 * preview.Width + preview.Width / 2) * 4;
        Check(dialog.QueuedExcerpts[0].Name == "Red, intro" && preview.Rgba[center] > 240 &&
            (await _preview.ProbeAsync()).Green > 240 && ReferenceEquals(frame, _media.FrameFor(layer.Id)) && !_dirty && _engine.UndoCount == 0,
            "CSV ranges use source time and preview outside the original clip range without touching Program");

        dialog.ExcerptList.SelectedIndex = 1;
        dialog.InPoint.Text = "1.15";
        dialog.OutPoint.Text = "1.8";
        dialog.ExcerptName.Text = "Green edited";
        dialog.Mode.SelectedIndex = (int)ClipPlayMode.OnceHold;
        await Wait(() => dialog.AddExcerptButton.IsEnabled && !dialog.ApplyButton.IsEnabled);
        Check(!dialog.ImportMarkerButton.IsEnabled, "Pending marker edits must be updated or discarded before another import or insertion");
        Click(dialog.AddExcerptButton);
        var excluded = (ListBoxItem)dialog.ExcerptList.Items[2]!;
        ((Grid)excluded.Content!).Children.OfType<CheckBox>().Single().IsChecked = false;
        var editedRange = new ClipPlayback(1.15, 1.8, ClipPlayMode.OnceHold);
        Check(dialog.QueuedExcerpts[1] == new ClipExcerpt("Green edited", editedRange) && dialog.ApplyButton.IsEnabled && _engine.UndoCount == 0,
            "An imported range can be renamed, trimmed, assigned a playback mode and selected for insertion");

        dialog.ExcerptList.SelectedIndex = 1;
        dialog.Width = 940;
        dialog.Height = 620;
        await Wait(() => dialog.DisplayedSeconds == 1.15);
        Check(FitsIn(dialog.ImportMarkerButton, dialog) && FitsIn(dialog.ExcerptList, dialog) && FitsIn(dialog.ApplyButton, dialog),
            "Import, draft list and insert action fit in the compact excerpt editor");
        using (var image = new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width, (int)dialog.Bounds.Height), new Vector(96, 96)))
        {
            image.Render(dialog);
            image.Save(Path.Combine(directory, "clip-csv-markers.png"), PngBitmapEncoderOptions.Default);
        }
        selectedFile = invalid;
        var collected = dialog.QueuedExcerpts.ToArray();
        Click(dialog.ImportMarkerButton);
        await Wait(() => dialog.SceneStatus.Text?.Contains("CSV row 3") == true);
        Check(collected.SequenceEqual(dialog.QueuedExcerpts) && dialog.ExcerptList.SelectedIndex == 1 &&
            dialog.ApplyButton.IsEnabled && !_dirty && _engine.UndoCount == 0,
            "An invalid CSV row preserves all existing drafts and adds nothing");
        Click(dialog.ApplyButton);
        await closed;
        var first = layer.Clips[1]!;
        var second = layer.Clips[2]!;
        Check(_engine.UndoCount == 1 && first.Name == "Red, intro" && second.Name == "Green edited" && second.Playback == editedRange &&
            first.ResourceId == anchor.ResourceId && second.ResourceId == anchor.ResourceId && ReferenceEquals(neighbor, layer.Clips[3]),
            "Inserting selected CSV ranges uses one undo edit, shares the original resource and shifts the neighbor right");
        _engine.Execute(new(ControlAction.LayerOpacity, layer.Id), .63);
        Check(_engine.Undo() && _engine.UndoCount == 0 && ReferenceEquals(neighbor, layer.Clips[1]) && layer.Clips[2] is null &&
            ReferenceEquals(anchor, layer.ActiveClip) && anchor.Playback == originalRange && layer.Paused && layer.PlaybackRevision == revision &&
            ReferenceEquals(frame, _media.FrameFor(layer.Id)) && layer.Opacity == .63,
            "One Undo removes the entire marker batch and preserves the paused decoder, clip range and live fader");
        Check(_engine.Redo() && layer.Clips[1]?.Id == first.Id && layer.Clips[2]?.Id == second.Id && layer.Clips[2]?.Playback == editedRange,
            "Redo restores the same marker clip IDs and edited range");
        _engine.Undo();

        Select(layer.Id, 0, false);
        var lateSelection = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        (closed, dialog) = await Open(() => lateSelection.Task);
        Click(dialog.ImportMarkerButton);
        Check(!dialog.ImportMarkerButton.IsEnabled && !dialog.DetectScenesButton.IsEnabled && !dialog.ApplyButton.IsEnabled,
            "An open CSV picker keeps draft operations and a competing scan disabled");
        dialog.Close();
        await closed;
        lateSelection.SetResult(csv);
        Check(dialog.QueuedExcerpts.Count == 0 && _engine.UndoCount == 0, "Closing the editor discards a late CSV selection");

        (closed, dialog) = await Open(() => Task.FromResult<string?>(csv));
        Click(dialog.ImportMarkerButton);
        await Wait(() => dialog.ApplyButton.IsEnabled);
        var timestamp = File.GetLastWriteTimeUtc(source);
        try
        {
            File.SetLastWriteTimeUtc(source, timestamp.AddSeconds(3));
            Click(dialog.ApplyButton);
            Check(!dialog.ApplyButton.IsEnabled && dialog.SceneStatus.Text!.Contains("source file changed") && _engine.UndoCount == 0,
                "A changed source version blocks insertion of previously imported marker ranges");
        }
        finally
        {
            File.SetLastWriteTimeUtc(source, timestamp);
            dialog.Close();
            await closed;
        }

        var fill = _engine.InsertClips(layer.Id, 2, Enumerable.Range(2, 62)
            .Select(_ => new ClipDefinition { Kind = SourceKind.Generator, Source = "Prism" }).ToArray());
        if (!fill.Success) throw new IOException(fill.Error);
        _engine.ClearHistory();
        (closed, dialog) = await Open(() => Task.FromResult<string?>(csv));
        Click(dialog.ImportMarkerButton);
        await Wait(() => dialog.QueuedExcerpts.Count == 3);
        Check(!dialog.ApplyButton.IsEnabled && layer.Clips.OfType<ClipDefinition>().Count() == 64 && _engine.UndoCount == 0,
            "CSV ranges remain reviewable at capacity without inserting any clips or spilling to another layer");
        dialog.Close();
        await closed;
        checks["CSV marker editor screenshot"] = "clip-csv-markers.png";
    }
}
