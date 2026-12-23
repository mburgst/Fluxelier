namespace VideoMixer.Media;

internal sealed class SpoutInput
{
    private readonly CancellationTokenSource _stop = new();
    private VideoFrame? _frame;
    private string? _error;

    internal SpoutInput(string name, Task predecessor)
    {
        Name = name;
        Completion = Task.Run(() => RunAsync(predecessor));
    }

    internal string Name { get; }
    internal Task Completion { get; }
    internal string? Error => Volatile.Read(ref _error);
    internal bool IsTerminal => Completion.IsCompleted || Error is not null;
    internal VideoFrame? Frame => Error is null ? Volatile.Read(ref _frame) : null;
    internal string Status => Error ?? (Frame is { } frame ? $"Spout · {frame.Width} × {frame.Height}" : "Waiting for the Spout sender…");
    internal void Stop() => _stop.Cancel();

    private async Task RunAsync(Task predecessor)
    {
        try
        {
            await predecessor.WaitAsync(_stop.Token).ConfigureAwait(false);
            using var receiver = SpoutNative.Open(Name, send: false);
            using var clock = new PeriodicTimer(TimeSpan.FromMilliseconds(1000d / 30));
            const int initialPolls = 24;
            var missing = 0;
            VideoFrame? frame = null;
            byte[]? pixels = null;
            do
            {
                var result = SpoutNative.Receive(receiver, pixels, (nuint)(pixels?.Length ?? 0), out var width, out var height);
                if (result == -2 && frame is null && ++missing < initialPolls) continue;
                if (result < 0)
                    throw new InvalidOperationException(result switch
                    {
                        -2 => "Spout sender missing · launch the clip again to retry.",
                        -3 => "Unsupported Spout frame · use 8-bit RGBA/BGRA within 1920 × 1080 pixels.",
                        _ => "Spout texture unavailable · check the adapter and launch the clip again."
                    });
                if (result is not (1 or 2)) continue;
                missing = 0;
                if (width <= 0 || height <= 0 || width > 1920 || height > 1920 || (long)width * height > 1920 * 1080)
                    throw new InvalidOperationException("The Spout sender reported an invalid frame size.");
                if (result == 2)
                {
                    pixels = new byte[width * height * 4];
                    Volatile.Write(ref _frame, null);
                    continue;
                }
                if (frame is null || frame.Width != width || frame.Height != height || pixels!.Length != frame.Pixels.Length)
                    frame = new VideoFrame(width, height);
                // A sender can shrink its texture. Publish exact-size buffers to the renderer.
                if (pixels!.Length != frame.Pixels.Length) Array.Resize(ref pixels, frame.Pixels.Length);
                pixels = frame.Publish(pixels!);
                Volatile.Write(ref _frame, frame);
            } while (await clock.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or DllNotFoundException or
            BadImageFormatException or EntryPointNotFoundException)
        {
            Volatile.Write(ref _error, error.Message);
        }
        finally { Volatile.Write(ref _frame, null); }
    }
}
