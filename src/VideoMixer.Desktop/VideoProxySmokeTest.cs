using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyVideoProxies(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException($"Video proxy test failed: {name} · {_status.Text}");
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

        OpenLibrary();
        var library = _libraryWindow!;
        library.Width = library.MinWidth;
        library.Height = library.MinHeight;
        Button FindButton(string caption) => library.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, caption));
        void Click(string caption) => FindButton(caption).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var output = Path.Combine(directory, "proxy-cache");
        var previousBatches = Directory.Exists(output) ? Directory.EnumerateDirectories(output).ToHashSet() : [];
        bool NoUnlinkedBatch() => !Directory.Exists(output) || Directory.EnumerateDirectories(output).All(previousBatches.Contains);
        await Task.Delay(100);
        var create = FindButton("Create video proxies");
        library.SelectResources([generator.Id]);
        Check(!create.IsEnabled, "Proxy action requires at least one video");
        library.SelectResources([first.Id, second.Id, generator.Id, corrupt.Id]);
        Click("Create video proxies");
        await WaitFor(() => !_importing && NoUnlinkedBatch());
        Check(_status.Text!.Contains("Proxy invalid") && _engine.UndoCount == 0 && _engine.Project.Resources.All(resource => resource.Proxy is null),
            "Failure after earlier encodes discards the complete batch and removes its staging files");

        library.SetSearch(first.Name);
        library.SelectResources([first.Id, second.Id, generator.Id]);
        Click("Create video proxies");
        var progress = library.GetVisualDescendants().OfType<ProgressBar>().Single();
        Check(progress.IsVisible && !create.IsEnabled && FindButton("Cancel operation").IsVisible,
            "Proxy job shows a progress bar and a cancellation button");
        var cancelledDuringWork = false;
        void CancelAfterProgress(object? sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.Property != ProgressBar.ValueProperty || progress.Value is <= 0 or >= 1 || cancelledDuringWork) return;
            cancelledDuringWork = true;
            Click("Cancel operation");
        }
        progress.PropertyChanged += CancelAfterProgress;
        await WaitFor(() => !_importing && NoUnlinkedBatch());
        progress.PropertyChanged -= CancelAfterProgress;
        Check(cancelledDuringWork && !progress.IsVisible && _status.Text!.Contains("cancelled") && _engine.UndoCount == 0 &&
            _engine.Project.Resources.All(resource => resource.Proxy is null), "Library Cancel leaves links and history untouched");

        Click("Create video proxies");
        await WaitFor(() => !_importing);
        var links = _engine.Project.Resources.Take(2).Select(resource => resource.Proxy).ToArray();
        Check(links.All(link => link is not null) && _engine.Project.Resources.Skip(2).All(resource => resource.Proxy is null) &&
            _engine.UndoCount == 1, "Proxy creation links selected videos across filters, including unplaced sources, in one edit");
        var landscapeMetadata = await MediaProbe.ReadAsync(SourceKind.Video, links[0]!.Path, ffprobe);
        var portraitMetadata = await MediaProbe.ReadAsync(SourceKind.Video, links[1]!.Path, ffprobe);
        Check(landscapeMetadata is { Codec: "mpeg4", Width: 1280, Height: 720 } && Math.Abs(landscapeMetadata.FrameRate!.Value - 30000d / 1001) < .01 &&
            portraitMetadata is { Codec: "ffv1", Width: 80, Height: 140, PixelFormat: "bgra" }, "Proxy profiles preserve frame rate, portrait geometry and alpha");
        Check(layer.Paused && ReferenceEquals(frame, _media.FrameFor(layer.Id)) && !_media.UsesProxy(layer.Id),
            "Proxy commit keeps the paused decoder and its frame");
        Check(_engine.Undo() && _engine.Project.Resources.Take(2).All(resource => resource.Proxy is null) &&
            links.All(link => File.Exists(link!.Path)) && _engine.Redo(), "Undo and Redo change links while retaining completed files");
        Click("Create video proxies");
        await WaitFor(() => !_importing);
        Check(_engine.UndoCount == 1 && _status.Text!.Contains("already have current proxies"), "Current proxies are reused without additional work or history");
        _engine.StopAll();
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        await WaitFor(() => _media.FrameFor(layer.Id)?.Version > 0);
        Check(_media.UsesProxy(layer.Id), "Next launch plays the generated proxy");
        var corner = create.TranslatePoint(new Point(create.Bounds.Width, create.Bounds.Height), library);
        Check(create.Bounds.Height >= 44 && corner is { } point && point.X <= library.Bounds.Width && point.Y <= library.Bounds.Height,
            "Compact library keeps the proxy action visible and touch-sized");
        library.Close();
    }
}
