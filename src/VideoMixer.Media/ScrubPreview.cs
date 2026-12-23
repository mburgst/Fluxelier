using VideoMixer.Core;

namespace VideoMixer.Media;

/// <summary>Latest request wins. Decoders run serially, including cancellation cleanup; frames are read-only to callers.</summary>
public sealed class ScrubPreview(Func<double,CancellationToken,Task<ThumbnailPixels>> read) : IAsyncDisposable
{
    public const int Width=512, Height=288, CacheCapacity=8;
    private readonly object _sync=new();
    private readonly Dictionary<long,ThumbnailPixels> _cache=[];
    private readonly LinkedList<long> _recent=[];
    private CancellationTokenSource? _request;
    private Task _tail=Task.CompletedTask;
    private Task? _dispose;
    private bool _disposed;

    public Task<ThumbnailPixels> ReadAsync(double seconds,CancellationToken cancellation=default)
    {
        if (!double.IsFinite(seconds) || seconds is < 0 or > ClipPlayback.MaximumSeconds) throw new ArgumentOutOfRangeException(nameof(seconds));
        cancellation.ThrowIfCancellationRequested();
        lock(_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed,this);
            _request?.Cancel();
            var stop=CancellationTokenSource.CreateLinkedTokenSource(cancellation); _request=stop;
            var task=ReadAfter(_tail,(long)Math.Round(seconds*1000),stop); _tail=task;
            return task;
        }
    }
    /// <summary>Retire the current decoder before running another job in the editor.</summary>
    public Task CancelPendingAsync()
    {
        lock (_sync)
        {
            _request?.Cancel();
            return Observe(_tail);
        }
    }
    private async Task<ThumbnailPixels> ReadAfter(Task preceding,long time,CancellationTokenSource stop)
    {
        try
        {
            await Observe(preceding).ConfigureAwait(false);
            stop.Token.ThrowIfCancellationRequested();
            if (_cache.TryGetValue(time,out var cached))
            { _recent.Remove(time); _recent.AddFirst(time); return cached; }
            var pixels=await read(time/1000d,stop.Token).ConfigureAwait(false);
            stop.Token.ThrowIfCancellationRequested();
            if (pixels.Width is <1 or >Width || pixels.Height is <1 or >Height || pixels.Rgba.Length!=pixels.Width*pixels.Height*4)
                throw new InvalidDataException("Timeline preview exceeded its frame limits.");
            _cache.Add(time,pixels); _recent.AddFirst(time);
            if (_recent.Count>CacheCapacity) { _cache.Remove(_recent.Last!.Value); _recent.RemoveLast(); }
            return pixels;
        }
        finally
        {
            lock(_sync) { if(ReferenceEquals(_request,stop)) _request=null; stop.Dispose(); }
        }
    }
    public ValueTask DisposeAsync()
    {
        lock(_sync)
        {
            if(_dispose is not null) return new(_dispose);
            _disposed=true; _request?.Cancel(); _dispose=Drain(_tail); return new(_dispose);
        }
    }
    private async Task Drain(Task tail)
    {
        await Observe(tail).ConfigureAwait(false);
        _cache.Clear(); _recent.Clear();
    }
    private static async Task Observe(Task pending)
    {
        try { await pending.ConfigureAwait(false); } catch { /* The request owner observes its result. */ }
    }
}

public static class PreviewSeek
{
    public static double Step(double? frameRate) => frameRate is >=1 and <=1000 ? 1/frameRate.Value : 1d/30;
    public static double Sample(double position,double duration,double? frameRate)
    {
        if (!double.IsFinite(position) || !double.IsFinite(duration) || duration is <=0 or >ClipPlayback.MaximumSeconds)
            throw new ArgumentOutOfRangeException(nameof(duration));
        var sample=position>=duration ? Math.Max(0,duration-Step(frameRate)) : Math.Max(0,position);
        // Never round an EOF sample forward past the final frame's presentation timestamp.
        return Math.Floor(sample*1000+1e-7)/1000;
    }
}
