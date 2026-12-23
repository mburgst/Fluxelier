using Avalonia.Controls;
using Avalonia.Platform.Storage;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task CreateLibraryProxies(MediaLibraryWindow window, IReadOnlyList<Guid> ids)
    {
        if (_closing || _fileDialogOpen || _importing || !CanEdit() || !ReferenceEquals(window, _libraryWindow)) return;
        var selected = ids.ToHashSet();
        var videos = _engine.Project.Resources.Where(resource => resource.Kind == SourceKind.Video && selected.Contains(resource.Id)).ToArray();
        if (videos.Length == 0) return;
        if (_media.FfmpegPath is not { } ffmpeg || FfmpegLocator.FindProbe() is not { } ffprobe)
        {
            LibraryStatus("Video proxies require local FFmpeg and ffprobe. Use the existing FFmpeg setup.");
            return;
        }

        var root = Program.SmokeReport is { } report
            ? Path.Combine(Path.GetDirectoryName(report)!, "proxy-cache") : VideoProxyBatch.DefaultDirectory;
        try
        {
            await using var batch = new VideoProxyBatch(ffmpeg, ffprobe, root);
            await PrepareMediaJob("Creating video proxies", async token =>
            {
                var job = _importCancellation!;
                void CancelOnClose(object? sender, EventArgs args) => job.Cancel();
                window.Closed += CancelOnClose;
                try
                {
                    window.SetProxyProgress(0);
                    var progress = new Progress<VideoProxyProgress>(p =>
                    {
                        if (_closing || token.IsCancellationRequested || !ReferenceEquals(job, _importCancellation)) return;
                        window.SetProxyProgress((p.Index + p.Fraction) / p.Total);
                        LibraryStatus($"{p.Stage} {p.Index + 1}/{p.Total} · {p.Fraction:P0} · {p.Name}");
                    });
                    return await Task.Run(() => batch.PrepareAsync(videos, progress, token), token);
                }
                finally { window.Closed -= CancelOnClose; }
            }, links =>
            {
                if (links.Count == 0) { LibraryStatus("All selected videos already have current proxies."); return; }
                if (links.Any(link => !VideoProxyInspector.IsCurrent(link.Original, link.Proxy!)) || !_engine.SetVideoProxies(links))
                    throw new InvalidOperationException("An original, proxy file or library source changed during creation. Try again.");
                batch.KeepFiles();
                LibraryStatus($"Created {links.Count} of {videos.Length} video proxies · linked proxies apply on the next launch · Undo available");
            });
        }
        catch (Exception error)
        {
            AppLog.Write(error.ToString());
            if (!_closing) LibraryStatus("Could not clean up the video proxy batch · " + error.Message);
        }
    }

    private MediaResource? SelectedVideoResource() => SelectedClip is { Kind: SourceKind.Video, ResourceId: { } id }
        ? _engine.Project.Resources.FirstOrDefault(resource => resource.Id == id) : null;

    private async Task ChooseVideoProxy()
    {
        if (_fileDialogOpen || _importing || !CanEdit() || SelectedVideoResource() is not { } resource) return;
        var project = _engine.Project;
        var revision = _engine.PerformanceLockRevision;
        _fileDialogOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a proxy video for " + resource.Name,
                FileTypeFilter = [new FilePickerFileType("Video") { Patterns = ["*.mp4","*.mov","*.mkv","*.webm","*.avi","*.m4v"] }]
            });
            if (files.Count == 0 || _closing || !ReferenceEquals(project,_engine.Project) || !CanEdit(revision)) return;
            if (files[0].TryGetLocalPath() is not { } path) { SetStatus("Choose a local proxy video."); return; }
            await PrepareMediaJob("Inspecting video proxy",
                token => VideoProxyInspector.InspectAsync(resource,path,FfmpegLocator.FindProbe(),token), proxy =>
                {
                    if (!VideoProxyInspector.IsCurrent(resource,proxy) || !_engine.SetVideoProxy(resource,proxy))
                        throw new InvalidOperationException("The selected video or proxy changed. Choose the file again.");
                    SetStatus("Proxy set for future starts · "+Path.GetFileName(proxy.Path));
                });
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private void RemoveVideoProxy()
    {
        if (SelectedVideoResource() is { Proxy: not null } resource && _engine.SetVideoProxy(resource,null))
            SetStatus("Proxy link removed · future starts use the original");
    }
}
