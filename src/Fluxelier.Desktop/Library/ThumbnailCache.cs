using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

/// <summary>UI-owned, source-deduplicated LRU. Visible bank and library page share the same posters.</summary>
internal sealed class ThumbnailCache(Func<long> renderedFrames,
    Func<ClipDefinition, CancellationToken, Task<ThumbnailPixels>> capture, string? ffmpeg) : IDisposable
{
    internal ThumbnailCache(MixerSurface renderer, string? ffmpeg)
        : this(() => renderer.TotalFrames, renderer.CaptureThumbnailAsync, ffmpeg) { }

    private readonly Dictionary<string, Entry> _entries = [];
    private readonly Dictionary<Guid, string> _visible = [];
    // Last known file states by path. They are read in the background, because a lost network share can block each query for seconds.
    private readonly Dictionary<string, string> _files = [];
    private ClipDefinition[] _requested = [];
    private bool _readingFiles;
    private readonly SemaphoreSlim _workers = new(2);
    private readonly CancellationTokenSource _stop = new();
    private IDisposable? _posterNotification;
    private bool _disposed;
    private long _access;
    public event Action? Changed;
    public event Action? FilesChanged;
    public int CachedCount => _entries.Count;

    private sealed class Entry(ClipDefinition clip, CancellationToken parent)
    {
        public ClipDefinition Clip { get; } = clip with { }; // A queued poster belongs to the path used for its cache key.
        public CancellationTokenSource Cancel { get; } = CancellationTokenSource.CreateLinkedTokenSource(parent);
        public Bitmap? Image;
        public double? Seconds;
        public string? Details;
        public bool IsHap;
        public string? Error;
        public bool Complete;
        public bool IsRetry;
        public long? TimeoutFrame;
        public long Access;
    }

    public void SetVisible(IEnumerable<ClipDefinition> clips)
    {
        if (_disposed) return;
        _requested = clips.Where(clip => !clip.Kind.IsLiveInput() && clip.Kind != SourceKind.Patch).ToArray();
        Refresh();
    }

    /// <summary>Asks for the current state of all visible files without waiting for it.</summary>
    public void CheckFiles() => _ = ReadFiles(_requested.Where(clip => clip.Kind != SourceKind.Generator));

    /// <summary>False until the first background check has finished.</summary>
    public bool IsMissing(string path) => _files.GetValueOrDefault(path) == MissingFile;

    // Settings of text and color clips change with every letter and every move of the pointer.
    private readonly Dictionary<Guid, (string Key, long Since)> _unsettled = [];
    private const int SettlingMilliseconds = 350;
    private bool _settling;

    /// <summary>The new key once it stayed the same for a moment, and the old one until then.</summary>
    private string Settled(Guid clip, string key, string? shown)
    {
        if (shown is null || shown == key) { _unsettled.Remove(clip); return key; }
        var now = Environment.TickCount64;
        if (!_unsettled.TryGetValue(clip, out var waiting) || waiting.Key != key) _unsettled[clip] = waiting = (key, now);
        if (now - waiting.Since >= SettlingMilliseconds) { _unsettled.Remove(clip); return key; }
        if (!_settling)
        {
            _settling = true;
            DispatcherTimer.RunOnce(() => { _settling = false; if (!_disposed) Refresh(); }, TimeSpan.FromMilliseconds(SettlingMilliseconds + 20));
        }
        return shown;
    }

    private void Refresh()
    {
        var shown = _visible.ToDictionary();
        _visible.Clear();
        // All visible excerpts of the same file use one revision per refresh.
        var sourceKeys = new Dictionary<(SourceKind Kind, string Path), string>();
        List<ClipDefinition>? unread = null;
        foreach (var clip in _requested)
        {
            var source = (clip.Kind, clip.Source);
            if (!sourceKeys.TryGetValue(source, out var sourceKey))
            {
                if (clip.Kind == SourceKind.Generator) sourceKey = "generator:" + clip.Source;
                else if (_files.TryGetValue(clip.Source, out var state)) sourceKey = clip.Kind + ":" + clip.Source + ":" + state;
                else { (unread ??= []).Add(clip); continue; }
                sourceKeys[source] = sourceKey;
            }
            var key = ClipPlayback.Supports(clip.Kind)
                ? sourceKey + FormattableString.Invariant($":{clip.Playback.InSeconds:R}:{clip.Playback.OutSeconds:R}:{clip.PosterSeconds:R}")
                : sourceKey;
            if (TitleGraphic.Supports(clip)) key += ":" + TitleGraphic.For(clip);
            else if (GeneratorCatalog.DrawnBy(clip)?.Isf is { } drawing) key += $":isf:{drawing.Name}:{drawing.Code.GetHashCode()}";
            else if (ColorFill.Supports(clip)) key += ":" + ColorFill.For(clip);
            if (clip.Kind == SourceKind.Generator && GeneratorCatalog.HasSettings(clip.Source)) key = Settled(clip.Id, key, shown.GetValueOrDefault(clip.Id));
            _visible[clip.Id] = key;
            _entries.TryGetValue(key, out var entry);
            // A cold GL context can miss the first deadline. Only retry a requested
            // key once, after the renderer has actually completed another frame.
            if (entry is null || entry.TimeoutFrame is long frame && renderedFrames() > frame)
            {
                entry = new(clip, _stop.Token) { IsRetry = entry is not null };
                _entries[key] = entry;
                _ = Load(key, entry);
            }
            entry.Access = ++_access;
        }
        var pinned = _visible.Values.ToHashSet();
        foreach (var (key, entry) in _entries.Where(e => !e.Value.Complete && !pinned.Contains(e.Key)).ToArray())
        { entry.Cancel.Cancel(); _entries.Remove(key); }
        // About 11 MiB. That is enough to scroll back in the media browser without reading the files again.
        var extra = _entries.Count - 192;
        if (extra > 0)
        {
            foreach (var (key, entry) in _entries.Where(e => !pinned.Contains(e.Key)).OrderBy(e => e.Value.Access).Take(extra).ToArray())
            { _entries.Remove(key); entry.Image?.Dispose(); }
        }
        PublishChanges();
        if (unread is not null) _ = ReadFiles(unread);
    }

    private async Task ReadFiles(IEnumerable<ClipDefinition> clips)
    {
        if (_readingFiles || _disposed) return;
        var paths = clips.Select(clip => clip.Source).Distinct().ToArray();
        if (paths.Length == 0) return;
        _readingFiles = true;
        var states = await Task.Run(() => Array.ConvertAll(paths, FileState));
        _readingFiles = false;
        if (_disposed) return;
        if (_files.Count > 512) _files.Clear();
        var changed = false;
        for (var index = 0; index < paths.Length; index++)
        {
            changed |= _files.GetValueOrDefault(paths[index]) != states[index];
            _files[paths[index]] = states[index];
        }
        // Clips that became visible meanwhile still need their first state.
        if (changed || _requested.Any(clip => clip.Kind != SourceKind.Generator && !_files.ContainsKey(clip.Source))) Refresh();
        if (changed) FilesChanged?.Invoke();
    }

    public Bitmap? Get(Guid clipId) => Find(clipId)?.Image;
    /// <summary>The length of the file, once its poster is there.</summary>
    public double? LengthOf(Guid clipId) => Find(clipId)?.Seconds;
    public string? DetailsOf(Guid clipId) => Find(clipId)?.Details;
    public bool IsHap(Guid clipId) => Find(clipId)?.IsHap == true;
    public string? ErrorFor(Guid clipId) => Find(clipId)?.Error;
    private Entry? Find(Guid clipId) => _visible.TryGetValue(clipId, out var key) ? _entries.GetValueOrDefault(key) : null;

    private const string MissingFile = "missing";
    private static string FileState(string path)
    {
        try { var file = new FileInfo(path); return file.Exists ? file.Length + ":" + file.LastWriteTimeUtc.Ticks : MissingFile; }
        catch (UnauthorizedAccessException) { return "denied"; }
        catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException) { return "unavailable"; }
    }

    // Show transparency on the tile without putting a checkerboard into the mix or recordings.
    private static ThumbnailPixels BlankPoster()
    {
        const int width = ThumbnailExtractor.Width, height = ThumbnailExtractor.Height;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var index = (y * width + x) * 4;
            var shade = (byte)(((x / 15 + y / 15) & 1) == 0 ? 56 : 92);
            pixels[index] = pixels[index + 1] = pixels[index + 2] = shade;
            pixels[index + 3] = 255;
        }
        return new(width, height, pixels, true);
    }

    private async Task Load(string key, Entry entry)
    {
        var acquired = false;
        ThumbnailPixels? pixels = null; string? error = null;
        var timedOut = false;
        try
        {
            await _workers.WaitAsync(entry.Cancel.Token); acquired = true;
            pixels = GeneratorCatalog.IsBlank(entry.Clip) ? BlankPoster()
                : entry.Clip.Kind is SourceKind.Generator or SourceKind.Shader
                ? await capture(entry.Clip, entry.Cancel.Token)
                : await ThumbnailExtractor.ExtractAsync(entry.Clip, ffmpeg ?? throw new IOException("FFmpeg is missing."), entry.Cancel.Token);
        }
        catch (OperationCanceledException) { }
        catch (TimeoutException failure) when (entry.Clip.Kind is SourceKind.Generator or SourceKind.Shader)
        {
            error = failure.Message;
            timedOut = true;
        }
        catch (Exception failure) { error = failure.Message; }
        finally { if (acquired) _workers.Release(); }
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!_disposed && _entries.TryGetValue(key, out var current) && ReferenceEquals(current, entry) && !entry.Cancel.IsCancellationRequested)
            {
                entry.Error = error; entry.Complete = true;
                if (timedOut && !entry.IsRetry) entry.TimeoutFrame = renderedFrames();
                if (pixels is not null)
                    try { (entry.Image, entry.Seconds, entry.Details, entry.IsHap) = (Ui.BitmapFromPixels(pixels), pixels.Seconds, pixels.Details, pixels.IsHap); } catch (Exception failure) { entry.Error = failure.Message; }
                // Each notification refreshes the matrix, library and cue browser.
                _posterNotification ??= DispatcherTimer.RunOnce(PublishChanges, TimeSpan.FromMilliseconds(50));
            }
            entry.Cancel.Dispose();
        });
    }

    private void PublishChanges()
    {
        _posterNotification?.Dispose();
        _posterNotification = null;
        if (!_disposed) Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _posterNotification?.Dispose(); _posterNotification = null;
        _stop.Cancel();
        _stop.Dispose();
        foreach (var entry in _entries.Values) entry.Image?.Dispose();
        _entries.Clear(); _visible.Clear(); _files.Clear(); _requested = [];
        // Per-entry tokens/worker waits complete asynchronously after cancellation.
    }
}
