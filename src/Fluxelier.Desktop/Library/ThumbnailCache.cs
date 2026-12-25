using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

/// <summary>UI-owned, source-deduplicated LRU. Visible bank and library page share the same posters.</summary>
internal sealed class ThumbnailCache(MixerSurface renderer, string? ffmpeg) : IDisposable
{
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
        public string? Error;
        public bool Complete;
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

    private void Refresh()
    {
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
            if (TitleGraphic.Supports(clip))
            {
                var title = TitleGraphic.For(clip);
                key += $":{title.Seconds}:{title.Color}:{title.Alignment}:{title.Text.Length}:{title.Text}{title.Subtitle}";
            }
            _visible[clip.Id] = key;
            if (!_entries.TryGetValue(key, out var entry))
            {
                _entries[key] = entry = new(clip, _stop.Token);
                _ = Load(key, entry);
            }
            entry.Access = ++_access;
        }
        var pinned = _visible.Values.ToHashSet();
        foreach (var (key, entry) in _entries.Where(e => !e.Value.Complete && !pinned.Contains(e.Key)).ToArray())
        { entry.Cancel.Cancel(); _entries.Remove(key); }
        // At most 128 posters (~7 MiB RGBA), including 64 matrix tiles and 16 library rows.
        var extra = _entries.Count - 128;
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

    public Bitmap? Get(Guid clipId) => _visible.TryGetValue(clipId, out var key) && _entries.TryGetValue(key, out var entry) ? entry.Image : null;
    public string? ErrorFor(Guid clipId) => _visible.TryGetValue(clipId, out var key) && _entries.TryGetValue(key, out var entry) ? entry.Error : null;

    private const string MissingFile = "missing";
    private static string FileState(string path)
    {
        try { var file = new FileInfo(path); return file.Exists ? file.Length + ":" + file.LastWriteTimeUtc.Ticks : MissingFile; }
        catch (UnauthorizedAccessException) { return "denied"; }
        catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException) { return "unavailable"; }
    }

    private async Task Load(string key, Entry entry)
    {
        var acquired = false;
        ThumbnailPixels? pixels = null; string? error = null;
        try
        {
            await _workers.WaitAsync(entry.Cancel.Token); acquired = true;
            pixels = entry.Clip.Kind is SourceKind.Generator or SourceKind.Shader
                ? await renderer.CaptureThumbnailAsync(entry.Clip, entry.Cancel.Token)
                : await ThumbnailExtractor.ExtractAsync(entry.Clip, ffmpeg ?? throw new IOException("FFmpeg is missing."), entry.Cancel.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception failure) { error = failure.Message; }
        finally { if (acquired) _workers.Release(); }
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!_disposed && _entries.TryGetValue(key, out var current) && ReferenceEquals(current, entry) && !entry.Cancel.IsCancellationRequested)
            {
                entry.Error = error; entry.Complete = true;
                if (pixels is not null)
                    try { entry.Image = ToBitmap(pixels); } catch (Exception failure) { entry.Error = failure.Message; }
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

    private static unsafe Bitmap ToBitmap(ThumbnailPixels pixels)
    {
        fixed (byte* data = pixels.Rgba)
            return new Bitmap(PixelFormat.Rgba8888, pixels.Premultiplied ? AlphaFormat.Premul : AlphaFormat.Unpremul,
                (IntPtr)data, new PixelSize(pixels.Width, pixels.Height), new Vector(96,96), pixels.Width*4);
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
