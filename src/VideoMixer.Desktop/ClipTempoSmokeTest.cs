using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyClipTempo(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new IOException("Clip tempo: " + name);
            checks[name] = true;
        }
        async Task Wait(Func<bool> ready, string name)
        {
            for (var attempt = 0; attempt < 300 && !ready(); attempt++) await Task.Delay(20);
            Check(ready(), name);
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        var executable = _media.FfmpegPath ?? throw new IOException("The clip tempo test needs FFmpeg.");
        var source = Path.Combine(directory, "clip-tempo.mkv");
        await CreateClipRangeFixture(executable, source);
        var fixture = new MixerEngine();
        var layer = fixture.Project.Layers[0];
        fixture.SetClip(layer.Id, 0, new() { Name = "Tempo loop", Kind = SourceKind.Video, Source = source });
        fixture.SetClip(layer.Id, 1, MixerEngine.CopyClip(layer.Clips[0]!));
        var clip = layer.Clips[0]!;
        var previousProject = _engine.Project;
        try
        {
            _engine.Load(fixture.Project);
            if (_outputSurface is null) OpenOutput();
            Select(layer.Id, 0, true);
            await Wait(() => _media.FrameFor(layer.Id)?.Version > 0, "Program received the original video");
            _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            await Task.Delay(80);
            var before = _media.FrameFor(layer.Id)!;
            var revision = layer.PlaybackRevision;
            var version = before.Version;
            var edit = EditClipPlayback();
            var dialog = OwnedWindows.OfType<ClipPlaybackWindow>().Single();
            await Wait(() => dialog.ApplyButton.IsEnabled, "Clip editor opened with a valid range");
            dialog.Speed.Value = 2;
            Click(dialog.ApplyButton);
            await edit;
            Check(clip.Playback.Speed == 2 && layer.Clips[1]!.Playback.Speed == 1 && layer.Paused &&
                layer.PlaybackRevision == revision && ReferenceEquals(before, _media.FrameFor(layer.Id)) &&
                version == before.Version, "Speed applies to one placement without seeking or resuming");
            _engine.Undo();
            Check(clip.Playback.Speed == 1 && ReferenceEquals(before, _media.FrameFor(layer.Id)) && before.Version == version,
                "Undo restores speed without restarting the decoder");

            edit = EditClipPlayback();
            dialog = OwnedWindows.OfType<ClipPlaybackWindow>().Single();
            await Wait(() => dialog.ApplyButton.IsEnabled, "The editor measured the full source");
            dialog.Width = 1100;
            dialog.Height = 720;
            dialog.Timing.SelectedIndex = 1;
            dialog.LoopBeats.Value = 4;
            await Wait(() => dialog.PreviewPixels is not null, "The editor still shows the source frame in Set tempo");
            await Task.Delay(100);
            var scroll = dialog.GetVisualDescendants().OfType<ScrollViewer>().Single(view => view.Classes.Contains("inspectorScroll"));
            var viewport = InspectorViewport(scroll);
            Check(dialog.Bounds is { Width: 1100, Height: 720 } && dialog.ApplyButton.IsEnabled &&
                FitsIn(dialog.Timing, viewport) && FitsIn(dialog.LoopBeats, viewport) && !dialog.LoopFade.IsEnabled &&
                FitsIn(dialog.ApplyButton, dialog), "At 1100 by 720, timing, beat length and Apply are visible");
            using (var snapshot = new RenderTargetBitmap(new PixelSize(1100, 720), new Vector(96, 96)))
            {
                snapshot.Render(dialog);
                snapshot.Save(Path.Combine(directory, "clip-tempo-1100.png"), PngBitmapEncoderOptions.Default);
            }
            checks["Clip tempo screenshot at 1100 by 720"] = "clip-tempo-1100.png";
            Click(dialog.ApplyButton);
            await edit;
            Check(clip.Playback is { LoopBeats: 4, OutSeconds: 3 } && layer.Paused && layer.PlaybackRevision == revision,
                "Set tempo resolves full-source Out and stores four beats");

            _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            await Wait(() => _media.LoopCount(layer.Id) == 1, "The four-beat loop handed off the first prepared head");
            var timer = Stopwatch.StartNew();
            _tempo.Value = 240;
            var active = _media.FrameFor(layer.Id);
            await Wait(() => _media.LoopCount(layer.Id) == 2, "The loop followed the changed set tempo");
            Check(timer.Elapsed.TotalSeconds is > .7 and < 1.5 && layer.PlaybackRevision == revision &&
                !ReferenceEquals(active, _media.FrameFor(layer.Id)), "The next four-beat period lasts about one second at 240 BPM");
            _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
            var program = await _preview.ProbeAsync();
            var output = await _outputSurface!.ProbeAsync();
            Check(program.Red > 240 && program.Green < 10 && output.Red > 240 && output.Green < 10,
                "Program and the output both show the new loop head");

            edit = EditClipPlayback();
            dialog = OwnedWindows.OfType<ClipPlaybackWindow>().Single();
            await Wait(() => dialog.ApplyButton.IsEnabled, "The editor reopened on the synchronized clip");
            Check(dialog.Timing.SelectedIndex == 1 && dialog.LoopBeats.Value == 4, "The editor restores the saved timing");
            dialog.LoopBeats.Value = 8;
            Click(dialog.ApplyButton);
            await edit;
            Check(clip.Playback.LoopBeats == 8 && layer.Paused, "Eight beats replace four as one edit");
            _engine.Undo();
            Check(clip.Playback.LoopBeats == 4 && layer.Paused && layer.PlaybackRevision == revision, "Undo restores four beats and pause");
        }
        finally
        {
            _engine.Load(previousProject);
        }
    }
}
