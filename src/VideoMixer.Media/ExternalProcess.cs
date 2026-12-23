using System.Diagnostics;
using System.Text;

namespace VideoMixer.Media;

/// <summary>Owned, cancellable tool processes. Arguments never pass through a shell.</summary>
public static class ExternalProcess
{
    public static async Task<string> RunAsync(string executable, IEnumerable<string> arguments, string? directory,
        TimeSpan timeout, CancellationToken cancellation = default, Action<string>? line = null)
    {
        cancellation.ThrowIfCancellationRequested();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation); stop.CancelAfter(timeout);
        using var process = Start(executable, arguments, directory);
        // Closing the owned process also releases redirected pipe reads on platforms where read cancellation is delayed.
        using var killOnCancel = stop.Token.Register(() => KillOwnedTree(process));
        async Task<string> Read(StreamReader reader,int maximum,Action<string>? report)
        {
            var text = new StringBuilder(); var pending = new StringBuilder(); var buffer = new char[4096];
            try
            {
                while (true)
                {
                    var count = await reader.ReadAsync(buffer.AsMemory(),stop.Token); if (count == 0) break;
                    if (text.Length+count > maximum) throw new InvalidDataException("Tool output exceeded its size limit.");
                    text.Append(buffer,0,count);
                    if (report is not null)
                        for (var i = 0; i < count; i++)
                            if (buffer[i] == '\n') { report(pending.ToString().TrimEnd('\r')); pending.Clear(); } else pending.Append(buffer[i]);
                }
                if (report is not null && pending.Length > 0) report(pending.ToString());
                return text.ToString();
            }
            catch { stop.Cancel(); throw; }
        }
        var output = Read(process.StandardOutput,8*1024*1024,line); var errors = Read(process.StandardError,256*1024,null);
        try
        {
            await Task.WhenAll(output,errors,process.WaitForExitAsync(stop.Token));
            stop.Token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                var detail = (await errors).Trim(); if (detail.Length > 3000) detail = detail[^3000..];
                throw new IOException($"{Path.GetFileName(executable)} failed ({process.ExitCode}): {detail}");
            }
            return await output;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new TimeoutException("Media tool exceeded its time limit. Retry or choose a shorter video."); }
        finally
        {
            KillOwnedTree(process);
            await process.WaitForExitAsync();
            try { await Task.WhenAll(output,errors); } catch { /* Observe cancelled reads before disposing the process. */ }
        }
    }

    /// <summary>Streams complete raw frames and stderr lines. Consume each reused frame buffer before the callback returns.</summary>
    public static async Task ReadFramesAsync(string executable, IEnumerable<string> arguments, int frameBytes,
        TimeSpan timeout, CancellationToken cancellation, Action<byte[]> frame, Action<string> line)
    {
        if (frameBytes is <= 0 or > 4 * 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(frameBytes));
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(line);
        cancellation.ThrowIfCancellationRequested();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        stop.CancelAfter(timeout);
        using var process = Start(executable, arguments, null);
        using var killOnCancel = stop.Token.Register(() => KillOwnedTree(process));
        var frames = ReadFrames();
        var diagnostics = ReadDiagnostics();
        try
        {
            await Task.WhenAll(frames, diagnostics, process.WaitForExitAsync(stop.Token)).ConfigureAwait(false);
            stop.Token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new IOException($"{Path.GetFileName(executable)} failed ({process.ExitCode}): {(await diagnostics.ConfigureAwait(false)).Trim()}");
            if (await frames.ConfigureAwait(false)) throw new InvalidDataException("Media tool returned an incomplete video frame.");
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException("Media tool exceeded its time limit. Retry or choose a shorter video.");
        }
        finally
        {
            KillOwnedTree(process);
            await process.WaitForExitAsync().ConfigureAwait(false);
            try { await Task.WhenAll(frames, diagnostics).ConfigureAwait(false); } catch { /* Observe cancelled reads before disposing the process. */ }
        }

        async Task<bool> ReadFrames()
        {
            var buffer = new byte[frameBytes];
            var stream = process.StandardOutput.BaseStream;
            try
            {
                int filled = 0;
                while (true)
                {
                    var count = await stream.ReadAsync(buffer.AsMemory(filled), stop.Token).ConfigureAwait(false);
                    stop.Token.ThrowIfCancellationRequested();
                    if (count == 0) return filled != 0;
                    filled += count;
                    if (filled != frameBytes) continue;
                    frame(buffer);
                    filled = 0;
                }
            }
            catch { stop.Cancel(); throw; }
        }

        async Task<string> ReadDiagnostics()
        {
            const int maxLine = 4096;
            const int maxTail = 3000;
            var reader = process.StandardError;
            var buffer = new char[maxLine];
            var pending = new StringBuilder();
            var tail = new StringBuilder();
            try
            {
                while (true)
                {
                    var count = await reader.ReadAsync(buffer.AsMemory(), stop.Token).ConfigureAwait(false);
                    if (count == 0) break;
                    tail.Append(buffer, 0, count);
                    if (tail.Length > maxTail) tail.Remove(0, tail.Length - maxTail);
                    foreach (var character in buffer.AsSpan(0, count))
                    {
                        if (character == '\n') ReportLine();
                        else if (pending.Length < maxLine) pending.Append(character);
                    }
                }
                if (pending.Length > 0) ReportLine();
                return tail.ToString();
            }
            catch { stop.Cancel(); throw; }

            void ReportLine()
            {
                line(pending.ToString().TrimEnd('\r'));
                pending.Clear();
            }
        }
    }

    private static Process Start(string executable, IEnumerable<string> arguments, string? directory)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        if (directory is not null) start.WorkingDirectory = directory;
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new IOException("Tool process did not start.");
    }

    private static void KillOwnedTree(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree:true); }
        catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
    }
}
