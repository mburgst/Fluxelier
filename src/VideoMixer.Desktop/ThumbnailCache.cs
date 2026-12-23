using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

/// <summary>UI-owned, source-deduplicated LRU. Visible bank and library page share the same posters.</summary>
internal sealed class ThumbnailCache(MixerSurface renderer, string? ffmpeg) : IDisposable
{
    private readonly Dictionary<string, Entry> _entries = [];
    private readonly Dictionary<Guid, string> _visible = [];
    private readonly SemaphoreSlim _workers = new(2);
    private readonly CancellationTokenSource _stop = new();
    private IDisposable? _posterNotification;
    private bool _disposed;
    private long _access;
    public event Action? Changed;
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
        _visible.Clear();
        // All visible excerpts of the same file use one revision per refresh.
        var sourceKeys = new Dictionary<(SourceKind Kind, string Path), string>();
        foreach (var clip in clips)
        {
            if (clip.Kind.IsLiveInput() || clip.Kind == SourceKind.Patch) continue;
            var source = (clip.Kind, clip.Source);
            if (!sourceKeys.TryGetValue(source, out var sourceKey)) sourceKeys[source] = sourceKey = Key(clip);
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
    }

    public Bitmap? Get(Guid clipId) => _visible.TryGetValue(clipId, out var key) && _entries.TryGetValue(key, out var entry) ? entry.Image : null;
    public string? ErrorFor(Guid clipId) => _visible.TryGetValue(clipId, out var key) && _entries.TryGetValue(key, out var entry) ? entry.Error : null;

    private static string Key(ClipDefinition clip)
    {
        if (clip.Kind == SourceKind.Generator) return "generator:"+clip.Source;
        try { var file = new FileInfo(clip.Source); return clip.Kind+":"+clip.Source+":"+(file.Exists ? file.Length+":"+file.LastWriteTimeUtc.Ticks : "missing"); }
        catch (IOException) { return clip.Kind+":"+clip.Source+":unavailable"; }
        catch (UnauthorizedAccessException) { return clip.Kind+":"+clip.Source+":denied"; }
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
        _entries.Clear(); _visible.Clear();
        // Per-entry tokens/worker waits complete asynchronously after cancellation.
    }
}
