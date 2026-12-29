using Avalonia.Media.Imaging;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

/// <summary>Moments of the videos that the pointer rested on. It reads one video at a time, and only the latest wish counts.</summary>
internal sealed class FilmStrips(string? ffmpeg) : IDisposable
{
    private const int Maximum = 24;
    // Null stands for a video that could not be read, so nobody asks for it again and again.
    private readonly Dictionary<string, Bitmap?> _strips = [];
    private readonly Queue<string> _order = [];
    private CancellationTokenSource? _reading;
    private bool _disposed;

    internal event Action? Changed;

    internal Bitmap? Get(string path) => _strips.GetValueOrDefault(path);

    internal async Task Read(string path, double seconds)
    {
        if (_disposed || ffmpeg is null || _strips.ContainsKey(path)) return;
        _reading?.Cancel();
        using var reading = new CancellationTokenSource();
        _reading = reading;
        Bitmap? strip = null;
        try { strip = Ui.BitmapFromPixels(await Task.Run(() => ThumbnailExtractor.ExtractMomentsAsync(path, seconds, ffmpeg, reading.Token), reading.Token)); }
        catch (OperationCanceledException) { return; }
        catch (Exception error) when (error is IOException or TimeoutException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { AppLog.Write("Moments of a video: " + error.Message); }
        finally { if (_reading == reading) _reading = null; }
        if (_disposed) { strip?.Dispose(); return; }
        _strips[path] = strip;
        _order.Enqueue(path);
        while (_order.Count > Maximum && _strips.Remove(_order.Dequeue(), out var old)) old?.Dispose();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _disposed = true;
        _reading?.Cancel();
        foreach (var strip in _strips.Values) strip?.Dispose();
        _strips.Clear();
    }
}
