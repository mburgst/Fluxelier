using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed partial class ClipPlaybackWindow
{
    private string? _excerptSource;
    private string? _youtubeSceneUrl;
    private (long Bytes, DateTime Modified)? _excerptSourceAtOpen;
    private CancellationTokenSource? _sceneStop;
    private Task _sceneTask = Task.CompletedTask;
    private bool _excerptSourceChanged;
    private bool _verifyExcerptSourceOnInsert;
    private ClipExcerpt? _noCutFallback;
    private Control? _rangeEditor;
    private Button _sceneOptions = null!;
    private readonly NumericUpDown _sceneSensitivity = new()
    {
        Minimum = 0, Maximum = 100, Increment = 5, Value = 50, FormatString = "0"
    };
    private readonly NumericUpDown _minimumSceneLength = new()
    {
        Minimum = (decimal)SceneDetector.MinimumAllowedSceneSeconds, Maximum = (decimal)SceneDetector.MaximumAllowedSceneSeconds,
        Increment = .5m, Value = 1, FormatString = "0.0"
    };
    private readonly CheckBox _includeDissolves = new() { Content = "Exclude dissolves from loops", IsChecked = true, MinHeight = 36 };
    private readonly ProgressBar _sceneProgress = new() { Minimum = 0, Maximum = 1, Height = 5, IsVisible = false };
    internal Button DetectScenesButton { get; private set; } = null!;
    internal Button? YoutubeChaptersButton { get; private set; }
    internal TextBlock SceneStatus { get; } = Ui.Help("");
    internal bool IsScanningScenes => _sceneStop is not null;

    private void InitializeExcerptSource(ClipDefinition clip)
    {
        _excerptSource = clip.Source;
        _excerptSourceAtOpen = ReadSourceVersion(clip.Source);
        if (clip.OriginUrl is not { } origin) return;
        try { _youtubeSceneUrl = YoutubeLink.Parse(origin).Url; }
        catch (FormatException) { }
    }

    internal static (long Bytes, DateTime Modified)? ReadSourceVersion(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? (file.Length, file.LastWriteTimeUtc) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private bool CheckExcerptSourceVersion()
    {
        if (_excerptSourceAtOpen is { } expected && _excerptSource is { } path && ReadSourceVersion(path) == expected)
            return true;
        _excerptSourceChanged = true;
        SceneStatus.IsVisible = true;
        SceneStatus.Text = "The source file changed. Close and reopen this editor.";
        return false;
    }

    private Control BuildSceneControls(Control rangeEditor)
    {
        _rangeEditor = rangeEditor;
        DetectScenesButton = Ui.Button("Detect scenes", StartOrCancelSceneScan);
        DetectScenesButton.MinHeight = 36;
        DetectScenesButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(DetectScenesButton, "Scan the whole local source for cuts and dissolves, then review the suggested ranges.");
        _sceneOptions = new Button { Content = "Scene options…" };
        var settings = Ui.Stack(
            Ui.Field("Scene sensitivity (%)", _sceneSensitivity),
            Ui.Field("Minimum scene length (seconds)", _minimumSceneLength), _includeDissolves,
            Ui.Help("Detected dissolves are left between clips so loops stay within a scene. Turn off to scan hard cuts only."));
        settings.Width = 254;
        _sceneOptions.Flyout = new Flyout { Content = settings };
        SceneStatus.IsVisible = false;
        ImportMarkerButton = Ui.Button("Import CSV…", StartMarkerImport);
        ImportMarkerButton.MinHeight = 40;
        ImportMarkerButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(ImportMarkerButton, "Collect ranges from CSV columns In, Out and optional Name. Times are seconds or hh:mm:ss.mmm.");
        AutomationProperties.SetLiveSetting(SceneStatus, AutomationLiveSetting.Polite);
        Control markerActions = ImportMarkerButton;
        if (_youtubeSceneUrl is not null)
        {
            YoutubeChaptersButton = Ui.Button("Use YouTube chapters", () => StartOrCancelSceneScan(useChapters: true));
            YoutubeChaptersButton.MinHeight = 36;
            YoutubeChaptersButton.HorizontalAlignment = HorizontalAlignment.Stretch;
            ToolTip.SetTip(YoutubeChaptersButton, "Use the source video's chapter titles and times. Older imports can look up chapter metadata without downloading the video again.");
            markerActions = Ui.Columns("*,Auto", ImportMarkerButton, YoutubeChaptersButton);
        }
        return Ui.Stack(Ui.Columns("*,Auto", DetectScenesButton, _sceneOptions), markerActions, _sceneProgress, SceneStatus);
    }

    private void StartOrCancelSceneScan() => StartOrCancelSceneScan(useChapters: false);

    private void StartOrCancelSceneScan(bool useChapters)
    {
        if (_sceneStop is { } active)
        {
            active.Cancel();
            SceneStatus.Text = "Cancelling scan…";
            RefreshExcerpts();
            return;
        }
        if (_importingMarkers || !DetectScenesButton.IsEnabled || _duration is not { } length || useChapters && YoutubeChaptersButton?.IsEnabled != true) return;
        if (!CheckExcerptSourceVersion())
        {
            SceneStatus.IsVisible = true;
            RefreshExcerpts();
            return;
        }
        _sceneTask = ScanScenes(length, useChapters ? _youtubeSceneUrl : null);
    }

    private async Task ScanScenes(double duration, string? chapterUrl)
    {
        var draft = _excerpts!;
        var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _sceneStop = stop;
        _sceneProgress.Value = 0;
        _sceneProgress.IsIndeterminate = chapterUrl is not null;
        var includeDissolves = _includeDissolves.IsChecked == true;
        SceneStatus.Text = chapterUrl is null
            ? includeDissolves ? "Scanning the source for cuts and dissolves…" : "Scanning the source for hard cuts…"
            : "Reading YouTube chapter marks…";
        SceneStatus.IsVisible = true;
        _previewStop?.Cancel();
        RefreshExcerpts();
        SceneSuggestion[]? suggestions = null;
        try
        {
            await Task.WhenAll(_previewTask, _preview.CancelPendingAsync());
            var progress = new Progress<double>(fraction =>
            {
                if (ReferenceEquals(_sceneStop, stop) && !stop.IsCancellationRequested)
                    _sceneProgress.Value = fraction;
            });
            var detected = chapterUrl is null
                ? (await SceneDetector.DetectAsync(_excerptSource!, FfmpegLocator.Find(), duration,
                    (double)(_sceneSensitivity.Value ?? 50) / 100, (double)(_minimumSceneLength.Value ?? 1), progress, stop.Token, includeDissolves))
                    .Select(scene => new SceneSuggestion(scene.InSeconds, scene.OutSeconds, null)).ToArray()
                : await ReadChapterSuggestions(chapterUrl, duration, stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            if (draft.IsCurrent && CheckExcerptSourceVersion()) suggestions = detected;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            if (!_closed) SceneStatus.Text = "Scene scan cancelled.";
        }
        catch (Exception error) when (Expected(error) || error is OperationCanceledException)
        {
            if (!_closed) SceneStatus.Text = (chapterUrl is null ? "Scene scan failed · " : "Chapter lookup failed · ") + error.Message;
        }
        finally
        {
            _sceneStop = null;
            stop.Dispose();
        }
        if (_closed) return;
        RefreshExcerpts();
        if (!draft.IsCurrent || _excerptSourceChanged) return;
        if (suggestions is not null && AddSceneDrafts(suggestions, chapterUrl is not null)) return;
        Seek(Playhead.Value);
    }

    private sealed record SceneSuggestion(double InSeconds, double OutSeconds, string? Title);

    private async Task<SceneSuggestion[]> ReadChapterSuggestions(string url, double duration, CancellationToken cancellation)
    {
        var cached = await YoutubeImporter.ReadCachedChaptersAsync(_excerptSource!, url, duration, cancellation);
        if (cached is null) throw new InvalidDataException("This clip is no longer linked to its verified YouTube copy. Detect scenes can still scan the local file.");
        var chapters = cached.Value;
        if (chapters.IsEmpty)
        {
            var video = await new YtdlpSource(YoutubeTools.Find()).InspectAsync(YoutubeLink.Parse(url), cancellation);
            chapters = video.ChaptersForDuration(duration);
        }
        return chapters.Select(chapter => new SceneSuggestion(chapter.InSeconds, chapter.OutSeconds, chapter.Title)).ToArray();
    }

    private bool AddSceneDrafts(IReadOnlyList<SceneSuggestion> scenes, bool fromChapters)
    {
        if (fromChapters && scenes.Count < 2)
        {
            SceneStatus.Text = "No matching YouTube chapter marks were found. Try Detect scenes or add ranges manually.";
            return false;
        }
        if (scenes.Count == 0)
        {
            SceneStatus.Text = "No settled ranges meet the minimum scene length. Lower the minimum or try a hard-cut scan.";
            return false;
        }
        var wholeSource = !fromChapters && scenes.Count == 1 && scenes[0].InSeconds == 0 &&
            Math.Abs(scenes[0].OutSeconds - (_duration ?? 0)) < .125;
        var replaceFallback = fromChapters && _queued.Count == 1 && ReferenceEquals(_queued[0].Excerpt, _noCutFallback);
        var known = _queued.Where(_ => !replaceFallback).Select(entry => (entry.Excerpt.Playback.InSeconds, entry.Excerpt.Playback.OutSeconds)).ToHashSet();
        var ranges = scenes.Select(scene => (Playback: new ClipPlayback(Math.Round(scene.InSeconds, 3), Math.Round(scene.OutSeconds, 3)), scene.Title))
            .Where(range => range.Playback.IsValid && known.Add((range.Playback.InSeconds, range.Playback.OutSeconds))).ToArray();
        if (ranges.Length == 0)
        {
            SceneStatus.Text = "All detected ranges are already in the list.";
            return false;
        }
        if ((replaceFallback ? 0 : _queued.Count) + ranges.Length > ClipExcerptDraft.MaximumEntries)
        {
            SceneStatus.Text = "Draft list is full. Remove entries or scan with a longer minimum scene length.";
            return false;
        }
        if (replaceFallback) { _queued.Clear(); _nextName--; }
        var sourceName = _excerpts!.SourceName;
        var proposals = ranges.Select((range, index) =>
        {
            var prefix = $"Scene {_nextName + index:00} · ";
            var title = range.Title ?? sourceName;
            var name = prefix + title[..Math.Min(title.Length, ExcerptName.MaxLength - prefix.Length)];
            return new ClipExcerpt(name, range.Playback);
        }).ToArray();
        if (wholeSource) _noCutFallback = proposals[0];
        var include = AppendExcerptProposals(proposals);
        SceneStatus.Text = fromChapters
            ? $"{ranges.Length} chapter ranges added. Select a row to preview and adjust it."
            : wholeSource
            ? "No scene changes found · one range added." + (_youtubeSceneUrl is null ? "" : " Use YouTube chapters for edited scene changes.")
            : $"{ranges.Length} scene proposals added. Select a row to preview and adjust its range.";
        if (!include) SceneStatus.Text += " Tick the scenes you want to insert.";
        return true;
    }

    private void RefreshSceneControls(bool current, bool pending)
    {
        if (DetectScenesButton is null) return;
        var busy = IsScanningScenes;
        if (busy && !current) _sceneStop!.Cancel();
        var sourceReady = current && _probeFinished && _duration is > 0 && _excerptSourceAtOpen is not null;
        var available = sourceReady && _duration <= SceneDetector.MaximumDurationSeconds;
        DetectScenesButton.Content = busy ? "Cancel scan" : "Detect scenes";
        DetectScenesButton.IsEnabled = busy ? !_sceneStop!.IsCancellationRequested : available && !_importingMarkers && !pending;
        _sceneOptions.IsEnabled = available && !IsExcerptBusy;
        if (YoutubeChaptersButton is { } chapters) chapters.IsEnabled = available && !IsExcerptBusy && !pending;
        ImportMarkerButton.IsEnabled = sourceReady && !IsExcerptBusy && !pending && _queued.Count < ClipExcerptDraft.MaximumEntries;
        _sceneProgress.IsVisible = busy;
        _rangeEditor!.IsEnabled = !IsExcerptBusy;
    }
}
