using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyVideoProxies(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name, object? detail = null)
        {
            if (!success) throw new IOException($"Video proxy test failed: {name} · {_status.Text} {detail}");
            checks[name] = true;
        }
        async Task WaitFor(Func<bool> ready)
        {
            for (var attempt = 0; attempt < 400 && !ready(); attempt++) await Task.Delay(25);
            if (!ready()) throw new TimeoutException($"Video proxy test timed out · {_status.Text}");
        }

        var ffmpeg = _media.FfmpegPath ?? throw new IOException("Video proxy smoke test requires FFmpeg.");
        var ffprobe = FfmpegLocator.FindProbe() ?? throw new IOException("Video proxy smoke test requires ffprobe.");
        var landscape = Path.Combine(directory, "proxy-landscape.mp4");
        var portrait = Path.Combine(directory, "proxy-portrait.mkv");
        var invalid = Path.Combine(directory, "proxy-invalid.mkv");
        await ExternalProcess.RunAsync(ffmpeg, ["-loglevel", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=1440x810:r=30000/1001",
            "-frames:v", "24", "-c:v", "mpeg4", "-video_track_timescale", "90000", "-threads", "2", landscape], null, TimeSpan.FromSeconds(30));
        await ExternalProcess.RunAsync(ffmpeg, ["-loglevel", "error", "-y", "-f", "lavfi", "-i", "color=red@0.4:s=80x140:r=24,format=bgra",
            "-frames:v", "16", "-c:v", "ffv1", "-threads", "2", portrait], null, TimeSpan.FromSeconds(30));
        await File.WriteAllTextAsync(invalid, "not video");

        var project = new MixerEngine();
        project.SetClip(project.Project.Layers[0].Id, 0, new() { Name = "Proxy landscape", Kind = SourceKind.Video, Source = landscape });
        project.AddResources([
            new() { Name = "Proxy portrait", Kind = SourceKind.Video, Source = portrait },
            new() { Name = "Proxy invalid", Kind = SourceKind.Video, Source = invalid },
            new() { Name = "Proxy generator", Kind = SourceKind.Generator, Source = "Aurora" }
        ]);
        _engine.Load(project.Project);
        var (first, second, corrupt, generator) = (_engine.Project.Resources[0], _engine.Project.Resources[1],
            _engine.Project.Resources[2], _engine.Project.Resources[3]);
        var layer = _engine.Project.Layers[0];
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        await WaitFor(() => _media.FrameFor(layer.Id)?.Version > 0);
        _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        var frame = _media.FrameFor(layer.Id);
        _engine.ClearHistory();

        OpenSetSources();
        var output = CopyFolder;
        var previousBatches = Directory.Exists(output) ? Directory.EnumerateDirectories(output).ToHashSet() : [];
        bool NoUnlinkedBatch() => !Directory.Exists(output) || Directory.EnumerateDirectories(output).All(previousBatches.Contains);
        _browser.Select([generator.Id]);
        Check(SourceCommands(_browser.Selection).OfType<MenuItem>().All(item => !Equals(item.Header, "Playback copy")), "Only videos offer copies");
        _browser.Select([first.Id, second.Id, generator.Id, corrupt.Id]);
        void Make(string label) => SmokeClick(SmokeCommand(SourceCommands(_browser.Selection), label));
        Make("Make a small copy");
        await WaitFor(() => !_importing && NoUnlinkedBatch());
        Check(_status.Text!.Contains("Proxy invalid") && _engine.UndoCount == 0 && _engine.Project.Resources.All(resource => resource.Proxy is null),
            "One unreadable video stops the whole job and leaves no files");

        _browser.Select([first.Id, second.Id, generator.Id]);
        async Task<PlaybackCopyPlanWindow> Review()
        {
            Make("Make a small copy");
            await WaitFor(() => OwnedWindows.OfType<PlaybackCopyPlanWindow>().Any());
            return OwnedWindows.OfType<PlaybackCopyPlanWindow>().Single();
        }
        var draft = await Review();
        Check(_importing && draft.Files.ItemCount == 2 && draft.Space.Text == "Variable" && NoUnlinkedBatch(),
            "Planning small copies writes no files and excludes generators");
        SmokeClick(draft.Cancel);
        await WaitFor(() => !_importing);
        Check(NoUnlinkedBatch() && _engine.UndoCount == 0 && ReferenceEquals(frame, _media.FrameFor(layer.Id)),
            "Cancel before encoding keeps files, Undo and playback intact");

        var cancelledDuringWork = false;
        void CancelDuringWork(object? sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.Property != TextBlock.TextProperty || cancelledDuringWork || _status.Text?.StartsWith("Encoding", StringComparison.Ordinal) != true) return;
            cancelledDuringWork = _cancelImport.IsVisible;
            _cancelImport.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        _status.PropertyChanged += CancelDuringWork;
        SmokeClick((await Review()).Start);
        await WaitFor(() => !_importing && NoUnlinkedBatch());
        _status.PropertyChanged -= CancelDuringWork;
        Check(cancelledDuringWork && !_cancelImport.IsVisible && _status.Text!.Contains("cancelled") && _engine.UndoCount == 0 &&
            _engine.Project.Resources.All(resource => resource.Proxy is null), "Cancel operation leaves the set and its history untouched");

        SmokeClick((await Review()).Start);
        await WaitFor(() => !_importing);
        var links = _engine.Project.Resources.Take(2).Select(resource => resource.Proxy).ToArray();
        Check(links.All(link => link is not null) && _engine.Project.Resources.Skip(2).All(resource => resource.Proxy is null) &&
            _engine.UndoCount == 1, "Copies are linked to all chosen videos in one edit");
        var landscapeMetadata = await MediaProbe.ReadAsync(SourceKind.Video, links[0]!.Path, ffprobe);
        var portraitMetadata = await MediaProbe.ReadAsync(SourceKind.Video, links[1]!.Path, ffprobe);
        Check(landscapeMetadata is { Codec: "mpeg4", Width: 1280, Height: 720 } && Math.Abs(landscapeMetadata.FrameRate!.Value - 30000d / 1001) < .01 &&
            portraitMetadata is { Codec: "ffv1", Width: 80, Height: 140, PixelFormat: "bgra" }, "Small copies keep the frame rate, the upright shape and transparent parts");
        Check(layer.Paused && ReferenceEquals(frame, _media.FrameFor(layer.Id)) && !_media.UsesProxy(layer.Id), "A running clip keeps its picture");
        Check(_engine.Undo() && _engine.Project.Resources.Take(2).All(resource => resource.Proxy is null) &&
            links.All(link => File.Exists(link!.Path)) && _engine.Redo(), "Undo and Redo only change the links");
        Make("Make a small copy");
        await WaitFor(() => !_importing);
        Check(_engine.UndoCount == 1 && _status.Text!.Contains("there already"), "Nothing is converted twice");
        async Task Relaunch()
        {
            _engine.StopAll();
            _engine.Execute(new(ControlAction.LaunchClip, layer.Id));
            await WaitFor(() => _media.FrameFor(layer.Id)?.Version > 0);
        }
        await Relaunch();
        Check(_media.UsesProxy(layer.Id), "The next start plays the copy");

        _browser.Select([first.Id]);
        Make("Make a Hap copy");
        await WaitFor(() => !_importing);
        var hap = _engine.Project.Resources[0].Proxy!;
        Check(hap.FullSize && _status.Text!.Contains("1 Hap copy") && _browser.Sources.Badge(_browser.Selection.Single()) is ("Hap copy", false), "A Hap copy takes the place of the small one", hap);
        await Relaunch();
        Check(_media.UsesProxy(layer.Id) && _media.FrameFor(layer.Id) is { Format: FrameFormat.Dxt1, Width: 1440, Height: 808 }, "It plays on the graphics card in full size", _media.FrameFor(layer.Id)!.Format);
        await _preview.ProbeAsync();
        Check(_preview.RenderError is null && await _preview.ProbeBrightnessAsync() > 5, "Its picture is there");
        await SmokeCapture(this, Path.Combine(directory, "playback-copies.png"));

        var question = DeleteCopies();
        await WaitFor(() => OwnedWindows.OfType<QuestionWindow>().Any());
        var window = OwnedWindows.OfType<QuestionWindow>().Single();
        await SmokeCapture(window, Path.Combine(directory, "question.png"));
        SmokeClick(SmokeButton(window, "Cancel"));
        await question;
        Check(File.Exists(hap.Path) && _engine.Project.Resources[0].Proxy is not null, "Cancel keeps all copies");
        _engine.StopAll();
        await Task.Delay(300);
        question = DeleteCopies();
        await WaitFor(() => OwnedWindows.OfType<QuestionWindow>().Any());
        SmokeClick(SmokeButton(OwnedWindows.OfType<QuestionWindow>().Single(), "Delete"));
        await question;
        Check(_engine.Project.Resources.All(resource => resource.Proxy is null) && VideoProxyBatch.Measure(output).Files == 0, "All copies can be deleted at once", _status.Text);
        await Relaunch();
        Check(!_media.UsesProxy(layer.Id), "The clip plays its original again");
        _engine.StopAll();
    }
}
