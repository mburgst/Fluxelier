using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

/// <summary>Copies of videos that play more easily than their originals.</summary>
public sealed partial class MainWindow
{
    private static string CopyFolder => Program.SmokeReport is { } report ? Path.Combine(Path.GetDirectoryName(report)!, "proxy-cache") : VideoProxyBatch.DefaultDirectory;

    private MediaResource? SelectedVideoResource() => SelectedClip is { Kind: SourceKind.Video, ResourceId: { } id }
        ? _engine.Project.Resources.FirstOrDefault(resource => resource.Id == id) : null;

    /// <summary>The commands for the copies of some videos, as a submenu.</summary>
    private MenuItem CopyMenu(string label, Func<IReadOnlyList<MediaResource>> videos)
    {
        var menu = new MenuItem { Header = label };
        MenuItem Add(string text, string tip, Action click)
        {
            var item = Ui.MenuAction(text, click);
            ToolTip.SetTip(item, tip);
            menu.Items.Add(item);
            return item;
        }
        void Make(VideoCopyKind kind) => _ = MakeCopies([.. videos().Select(video => video.Id)], kind);
        var make = new[]
        {
            Add("Make a Hap copy", "Hap goes to the graphics card as it is: many layers, 60 pictures per second, instant jumps and backwards play. The files are large.", () => Make(VideoCopyKind.Hap)),
            Add("Make a Hap Q copy", "Like Hap, with clean gradients and fine colors. Twice as large.", () => Make(VideoCopyKind.HapQ)),
            Add("Make a small copy", "Up to 1280 × 720, for weak computers and slow drives. Sets in 4K keep playing the original.", () => Make(VideoCopyKind.Small))
        };
        menu.Items.Add(new Separator());
        var choose = Add("Choose a file…", "Play a video that you converted yourself. It needs the same length, frame rate and shape.", () => { if (videos() is [var video]) _ = ChooseCopy(video.Id); });
        var original = Add("Play the original again", "Takes effect at the next start of the clip. The copy stays on the disk.", () => DropCopies(videos()));
        var delete = Add("Delete all copies on this computer…", "Every set goes back to its originals.", () => _ = DeleteCopies());
        void Refresh()
        {
            var chosen = videos();
            foreach (var item in make) item.IsEnabled = chosen.Count > 0 && !_engine.PerformanceLocked && !_importing;
            choose.IsVisible = chosen.Count == 1;
            choose.IsEnabled = make[0].IsEnabled;
            original.IsEnabled = !_engine.PerformanceLocked && chosen.Any(video => video.Proxy is not null);
            delete.IsEnabled = !_engine.PerformanceLocked && !_importing;
        }
        menu.SubmenuOpened += (_, _) => Refresh();
        Refresh();
        return menu;
    }

    private async Task MakeCopies(IReadOnlyList<Guid> ids, VideoCopyKind kind)
    {
        if (_closing || _fileDialogOpen || _importing || !CanEdit()) return;
        var selected = ids.ToHashSet();
        var videos = _engine.Project.Resources.Where(resource => resource.Kind == SourceKind.Video && selected.Contains(resource.Id)).ToArray();
        if (videos.Length == 0) return;
        if (_media.FfmpegPath is not { } ffmpeg || FfmpegLocator.FindProbe() is not { } ffprobe) { SetStatus("Copies need FFmpeg and ffprobe on this computer."); return; }
        var name = kind switch { VideoCopyKind.Hap => "Hap", VideoCopyKind.HapQ => "Hap Q", _ => "small" };
        try
        {
            await using var batch = new VideoProxyBatch(ffmpeg, ffprobe, CopyFolder);
            await PrepareMediaJob("Making copies", token =>
            {
                var job = _importCancellation;
                var progress = new Progress<VideoProxyProgress>(p =>
                {
                    if (_closing || token.IsCancellationRequested || !ReferenceEquals(job, _importCancellation)) return;
                    SetStatus($"{p.Stage}{(p.Total > 1 ? $" {p.Index + 1}/{p.Total}" : "")} · {p.Fraction:P0} · {p.Name}");
                });
                return Task.Run(() => batch.PrepareAsync(videos, kind, progress, token), token);
            }, links =>
            {
                if (links.Count == 0)
                {
                    SetStatus(batch.AlreadyHap == videos.Length ? "Already Hap · it plays on the graphics card without a copy." : $"The {name} copies are there already.");
                    return;
                }
                if (links.Any(link => !VideoProxyInspector.IsCurrent(link.Original, link.Proxy!)) || !_engine.SetVideoProxies(links))
                    throw new InvalidOperationException("A video changed in the meantime. Try again.");
                batch.KeepFiles();
                SetStatus($"Made {links.Count} {name} {(links.Count == 1 ? "copy" : "copies")} · {SizeText(links.Sum(link => link.Proxy!.ProxyBytes))} · used from the next start of the clip · Undo available");
            });
        }
        catch (Exception error)
        {
            AppLog.Write(error.ToString());
            if (!_closing) SetStatus("Unfinished copies could not be removed · " + error.Message);
        }
    }

    private static string SizeText(long bytes) => bytes < 1_000_000_000 ? $"{Math.Max(1, bytes / 1_000_000):N0} MB" : $"{bytes / 1e9:N1} GB";

    private async Task ChooseCopy(Guid id)
    {
        if (_fileDialogOpen || _importing || !CanEdit() || _engine.Project.Resources.FirstOrDefault(video => video.Id == id) is not { Kind: SourceKind.Video } resource) return;
        var project = _engine.Project;
        var revision = _engine.PerformanceLockRevision;
        _fileDialogOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Copy of " + resource.Name,
                FileTypeFilter = [new FilePickerFileType("Video") { Patterns = ["*.mov", "*.mp4", "*.mkv", "*.webm", "*.avi", "*.m4v"] }]
            });
            if (files.Count == 0 || _closing || !ReferenceEquals(project, _engine.Project) || !CanEdit(revision)) return;
            if (files[0].TryGetLocalPath() is not { } path) { SetStatus("Choose a file on this computer or its network."); return; }
            await PrepareMediaJob("Comparing both videos", token => VideoProxyInspector.InspectAsync(resource, path, FfmpegLocator.FindProbe(), token), copy =>
            {
                if (!VideoProxyInspector.IsCurrent(resource, copy) || !_engine.SetVideoProxy(resource, copy)) throw new InvalidOperationException("A video changed in the meantime. Try again.");
                SetStatus($"{Path.GetFileName(copy.Path)} plays instead of {resource.Name} from the next start of the clip · Undo available");
            });
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private void DropCopies(IReadOnlyList<MediaResource> videos)
    {
        var linked = videos.Where(video => video.Proxy is not null).ToArray();
        if (linked.Length > 0 && _engine.SetVideoProxies([.. linked.Select(video => (video, (VideoProxy?)null))]))
            SetStatus((linked.Length == 1 ? linked[0].Name + " plays" : $"{linked.Length} videos play") + " from the original again, starting with the next launch · Undo available");
    }

    private async Task DeleteCopies()
    {
        if (_fileDialogOpen || _importing || !CanEdit()) return;
        _fileDialogOpen = true;
        try
        {
            var (files, bytes) = await Task.Run(() => VideoProxyBatch.Measure(CopyFolder));
            if (files == 0) { SetStatus("There are no copies on this computer."); return; }
            if (!await new QuestionWindow($"Delete {(files == 1 ? "the only copy" : $"all {files} copies")} · {SizeText(bytes)}?", "Your original videos stay where they are, and every set plays them again. You can make new copies at any time.", "Delete")
                .ShowToolDialog<bool>(this)) return;
            DropCopies([.. _engine.Project.Resources.Where(resource => resource.Proxy?.Path.StartsWith(CopyFolder, StringComparison.OrdinalIgnoreCase) == true)]);
            var kept = await Task.Run(() => VideoProxyBatch.DeleteAll(CopyFolder));
            SetStatus(kept == 0 ? $"Deleted all copies · {SizeText(bytes)} free again" : $"Deleted the copies except {kept} that {(kept == 1 ? "is" : "are")} playing right now");
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }
}
