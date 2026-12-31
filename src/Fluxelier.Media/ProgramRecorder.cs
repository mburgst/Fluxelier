using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Fluxelier.Media;

/// <summary>
/// Encodes the Program image and an optional sound input into one video file. The GL callback only hands over finished
/// frames; a dedicated thread owns the FFmpeg pipe, keeps the constant frame rate and closes the file.
/// </summary>
internal sealed class ProgramRecorder : IProgramReader
{
    internal const int FrameBuffers = 5;
    private static readonly TimeSpan IdleRepeat = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan FinishTimeout = TimeSpan.FromSeconds(20);
    // Sound blocks reach the application later than the image of the same moment.
    private const int SoundDelay = RecordingSound.SampleRate / 2, SoundBlock = RecordingSound.SampleRate / 50;
    private readonly ConcurrentQueue<byte[]> _free = [];
    private readonly BlockingCollection<(byte[] Pixels, long Timestamp)> _filled = [];
    private readonly RecordingEncoder _encoder;
    private readonly RecordingSound? _sound;
    private readonly Process _process;
    private readonly Task<string> _errors;
    private readonly long _origin = Stopwatch.GetTimestamp();
    private long _lastSlot = -1, _written, _missed, _skipped;
    private string? _error;

    internal ProgramRecorder(string executable, RecordingEncoder encoder, string path, int height, int framesPerSecond,
        RecordingSound? sound = null)
    {
        if (height is not (720 or 1080)) throw new ArgumentOutOfRangeException(nameof(height));
        if (framesPerSecond is not (30 or 60)) throw new ArgumentOutOfRangeException(nameof(framesPerSecond));
        if (encoder.IsProRes && sound is not null)
            throw new ArgumentException("ProRes MOV recordings are video only. Use MP4 to include sound.", nameof(sound));
        FilePath = path;
        Height = height;
        Width = height * 16 / 9;
        FramesPerSecond = framesPerSecond;
        _encoder = encoder;
        _sound = sound;
        for (var i = 0; i < FrameBuffers; i++) _free.Enqueue(GC.AllocateUninitializedArray<byte>(Width * Height * 4));
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var argument in Arguments()) start.ArgumentList.Add(argument);
        _process = Process.Start(start) ?? throw new IOException("The video encoder did not start.");
        _errors = ReadErrors();
        Completion = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    internal string FilePath { get; }
    public int Width { get; }
    public int Height { get; }
    internal int FramesPerSecond { get; }
    internal string EncoderName => _encoder.Label;
    internal bool HasSound => _sound is not null;
    internal bool PreserveAlpha => _encoder.PreserveAlpha;

    // Finish any valid frames on the existing writer thread. Never substitute an opaque image.
    internal void RejectFrame(string reason)
    {
        Interlocked.CompareExchange(ref _error, reason, null);
        _filled.CompleteAdding();
    }
    internal Task Completion { get; }
    internal string? Error => Volatile.Read(ref _error);
    internal TimeSpan Duration => TimeSpan.FromSeconds(Interlocked.Read(ref _written) / (double)FramesPerSecond);
    /// <summary>Frames that the readback or the encoder could not take in time. The previous image fills their place.</summary>
    internal long MissedFrames => Interlocked.Read(ref _missed);
    /// <summary>Time left out of the file because the encoder was too far behind.</summary>
    internal TimeSpan SkippedTime => TimeSpan.FromSeconds(Interlocked.Read(ref _skipped) / (double)FramesPerSecond);
    internal bool IsRunning => !Completion.IsCompleted && !_filled.IsAddingCompleted;

    public bool IsDue(long now)
    {
        if (!IsRunning) return false;
        var slot = Slot(now, _origin);
        if (slot <= _lastSlot) return false;
        _lastSlot = slot;
        return true;
    }

    public bool TryRent(out byte[] pixels)
    {
        if (IsRunning && _free.TryDequeue(out pixels!)) return true;
        pixels = [];
        CountMissed();
        return false;
    }

    public void CountMissed() => Interlocked.Increment(ref _missed);
    public void Return(byte[] pixels) => _free.Enqueue(pixels);

    public void Submit(byte[] pixels, long timestamp)
    {
        try { _filled.Add((pixels, timestamp)); }
        catch (InvalidOperationException) { _free.Enqueue(pixels); }
    }

    internal Task StopAsync()
    {
        _filled.CompleteAdding();
        return Completion;
    }

    private long Slot(long timestamp, long origin) =>
        (long)Math.Round((timestamp - origin) * (double)FramesPerSecond / Stopwatch.Frequency);

    private void Run()
    {
        byte[]? image = null;
        long origin = 0, written = 0, soundWritten = 0;
        var soundBlock = new byte[SoundDelay * 2 * RawAvi.SoundFrameBytes];
        try
        {
            using (var pipe = _process.StandardInput.BaseStream)
            {
                pipe.Write(RawAvi.Header(Width, Height, FramesPerSecond, _sound is not null));
                while (!_filled.IsCompleted)
                {
                    if (_filled.TryTake(out var frame, IdleRepeat))
                    {
                        if (image is null) origin = frame.Timestamp;
                        else
                        {
                            Repeat(Slot(frame.Timestamp, origin));
                            _free.Enqueue(image);
                        }
                        image = frame.Pixels;
                        // Two captures can share one output frame. The later image then waits for the next one.
                        if (Slot(frame.Timestamp, origin) >= written) Write(image);
                    }
                    else if (image is not null)
                    {
                        // Program can stand still or be minimized. Real time continues in the file.
                        Repeat(Slot(Stopwatch.GetTimestamp(), origin) - FramesPerSecond / 4);
                    }
                    // An encoder that is slower than real time must not collect an ever longer backlog of repeats.
                    var behind = Slot(Stopwatch.GetTimestamp(), origin) - written;
                    if (image is null || behind <= 2 * FramesPerSecond) continue;
                    Interlocked.Add(ref _skipped, behind);
                    origin += (long)(behind * (double)Stopwatch.Frequency / FramesPerSecond);
                }
                if (image is not null)
                {
                    Repeat(Slot(Stopwatch.GetTimestamp(), origin));
                    WriteSound(delay: 0);
                }

                void Repeat(long until)
                {
                    until = Math.Min(until, written + 2 * FramesPerSecond);
                    while (written < until) Write(image!);
                }
                void Write(byte[] pixels)
                {
                    pipe.Write(RawAvi.ImageChunk(pixels.Length));
                    pipe.Write(pixels);
                    Interlocked.Exchange(ref _written, ++written);
                    WriteSound(SoundDelay);
                }
                // Sound never runs ahead of the image, so both end together and skipped time disappears from both.
                void WriteSound(int delay)
                {
                    if (_sound is null) return;
                    var start = _sound.Position(origin);
                    var until = Math.Min(written * RecordingSound.SampleRate / FramesPerSecond,
                        _sound.Position(Stopwatch.GetTimestamp()) - start - delay);
                    if (delay == 0) until = written * RecordingSound.SampleRate / FramesPerSecond;
                    while (until - soundWritten >= (delay == 0 ? 1 : SoundBlock))
                    {
                        var bytes = soundBlock.AsSpan(0, (int)Math.Min(soundBlock.Length, (until - soundWritten) * RawAvi.SoundFrameBytes));
                        _sound.Read(start + soundWritten, MemoryMarshal.Cast<byte, short>(bytes));
                        pipe.Write(RawAvi.SoundChunk(bytes.Length));
                        pipe.Write(bytes);
                        soundWritten += bytes.Length / RawAvi.SoundFrameBytes;
                    }
                }
            }
            if (!_process.WaitForExit(FinishTimeout)) throw new IOException("The video encoder did not finish the file.");
            if (_process.ExitCode != 0) throw new IOException("The video encoder stopped.");
            if (written == 0) throw new IOException("No Program image was rendered.");
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception or ObjectDisposedException)
        {
            Kill();
            var detail = _errors.Wait(TimeSpan.FromSeconds(2)) ? _errors.Result : "";
            Interlocked.CompareExchange(ref _error, detail.Length > 0 ? detail : error.Message, null);
        }
        finally
        {
            _filled.CompleteAdding();
            Kill();
            _process.Dispose();
        }
    }

    private void Kill()
    {
        try { if (!_process.HasExited) _process.Kill(); }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception) { }
    }

    private async Task<string> ReadErrors()
    {
        var tail = new StringBuilder();
        try
        {
            while (await _process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (tail.Length > 0) tail.Append(" · ");
                tail.Append(line.Trim());
                if (tail.Length > 600) tail.Remove(0, tail.Length - 600);
            }
        }
        catch (Exception error) when (error is IOException or InvalidOperationException) { }
        return tail.ToString();
    }

    private IEnumerable<string> Arguments() =>
    [
        "-hide_banner", "-loglevel", "error", "-nostdin", "-f", "avi", "-i", "pipe:0",
        .. _sound is null ? Array.Empty<string>() : ["-c:a", "aac", "-b:a", "192k"], "-vf", $"vflip,scale=out_color_matrix=bt709:out_range=tv,format={_encoder.PixelFormat}," +
            "setparams=range=tv:colorspace=bt709:color_primaries=bt709:color_trc=bt709",
        .. _encoder.Arguments(Height, FramesPerSecond),
        // Every ProRes frame is a keyframe. Group them into one-second fragments.
        .. _encoder.IsProRes ? new[] { "-frag_duration", "1000000" } : Array.Empty<string>(),
        "-movflags", _encoder.ContainerFlags, "-f", _encoder.IsProRes ? "mov" : "mp4", "-n", FilePath
    ];
}

/// <summary>The format of the next recording, also the key for the working encoder.</summary>
internal readonly record struct RecordingFormat(int Height, int Rate, bool ProRes, bool Alpha = false)
{
    internal string Extension => ProRes ? ".mov" : ".mp4";
    internal string Summary => $"{(ProRes ? Alpha ? "ProRes 4444 MOV + alpha" : "ProRes 422 MOV" : "MP4")} · {Height}p · {Rate} fps";
    internal static int Mp4Megabits(int height, int rate) => (height == 1080 ? 18 : 10) * (rate == 60 ? 3 : 2) / 2;

    // Scale the nominal 1080p30 color data rate by pixels per second. Alpha is content-dependent.
    internal double GigabytesPerHour => (ProRes ? (Alpha ? 330d : 147d) * Height * Height / (1080 * 1080) * Rate / 30
        : Mp4Megabits(Height, Rate)) * 3600 / 8000;
}

/// <summary>An encoder that has produced frames on this computer.</summary>
internal sealed record RecordingEncoder(string Name, string Label, string ContainerFlags, bool PreserveAlpha = false)
{
    private static readonly (string Name, string Label)[] Candidates =
    [
        ("h264_nvenc", "H.264 · NVIDIA"), ("h264_amf", "H.264 · AMD"), ("h264_qsv", "H.264 · Intel"),
        ("h264_mf", "H.264 · Windows"), ("libopenh264", "H.264 · software"), ("mpeg4", "MPEG-4 · software")
    ];

    internal bool IsProRes => Name == "prores_ks";
    internal string PixelFormat => IsProRes ? PreserveAlpha ? "yuva444p10le" : "yuv422p10le" : Name is "libopenh264" or "mpeg4" ? "yuv420p" : "nv12";

    internal IEnumerable<string> Arguments(int height, int framesPerSecond)
    {
        yield return "-c:v"; yield return Name;
        if (IsProRes)
        {
            yield return "-profile:v"; yield return PreserveAlpha ? "4" : "standard";
            if (PreserveAlpha) { yield return "-alpha_bits"; yield return "16"; }
            yield return "-threads:v"; yield return "4";
            yield break;
        }
        var megabits = RecordingFormat.Mp4Megabits(height, framesPerSecond);
        yield return "-b:v"; yield return $"{megabits}M";
        yield return "-maxrate"; yield return $"{megabits * 3 / 2}M";
        yield return "-bufsize"; yield return $"{megabits * 2}M";
        yield return "-g"; yield return (framesPerSecond * 2).ToString(CultureInfo.InvariantCulture);
        if (Name == "mpeg4") yield break;
        // Some hardware encoders leave the color description out of the stream. Players then guess and show other colors.
        yield return "-bsf:v";
        yield return "h264_metadata=colour_primaries=1:transfer_characteristics=1:matrix_coefficients=1:video_full_range_flag=0";
    }

    /// <summary>Hardware encoders are preferred because they leave the processor to decoding. Each candidate encodes a short sample.</summary>
    internal static Task<RecordingEncoder> FindAsync(string executable, int height, int framesPerSecond, CancellationToken cancellation) =>
        FindAsync(executable, new RecordingFormat(height, framesPerSecond, false), cancellation);

    internal static async Task<RecordingEncoder> FindAsync(string executable, RecordingFormat format, CancellationToken cancellation)
    {
        var (height, framesPerSecond, proRes, alpha) = format;
        if (alpha && !proRes) throw new ArgumentException("Alpha recording requires ProRes 4444.", nameof(format));
        var profile = alpha ? "ProRes 4444 + alpha" : "ProRes 422";
        var muxer = await ExternalProcess.RunAsync(executable, ["-hide_banner", "-h", proRes ? "muxer=mov" : "muxer=mp4"], null,
            TimeSpan.FromSeconds(10), cancellation).ConfigureAwait(false);
        // Both layouts stay readable when the application or the computer stops during a recording.
        var container = muxer.Contains("hybrid_fragmented", StringComparison.Ordinal)
            ? "+hybrid_fragmented" : proRes ? "+empty_moov" : "+frag_keyframe+empty_moov+default_base_moof";
        var failure = "";
        (string Name, string Label)[] candidates = proRes ? [("prores_ks", profile + " · MOV · CPU")] : Candidates;
        foreach (var (name, label) in candidates)
        {
            var encoder = new RecordingEncoder(name, label, container, alpha);
            try
            {
                await ExternalProcess.RunAsync(executable,
                    ["-hide_banner", "-loglevel", "error", "-nostdin", "-f", "lavfi", "-i",
                        $"color=size={height * 16 / 9}x{height}:rate={framesPerSecond}", "-frames:v", "5",
                        "-vf", "format=" + encoder.PixelFormat, .. encoder.Arguments(height, framesPerSecond), "-f", "null", "-"],
                    null, TimeSpan.FromSeconds(10), cancellation).ConfigureAwait(false);
                return encoder;
            }
            catch (Exception error) when (error is IOException or TimeoutException) { failure = error.Message; }
        }
        if (proRes) throw new InvalidOperationException($"FFmpeg could not encode {profile} (prores_ks). Choose MP4 in Recording format. " + failure);
        throw new InvalidOperationException("This FFmpeg build has no usable video encoder. " + failure);
    }
}

public static class RecordingFiles
{
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Fluxelier");

    /// <summary>A file name that does not exist yet, based on the local start time.</summary>
    public static string Next(string folder, DateTime now, string extension)
    {
        var name = $"Fluxelier {now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture)}";
        var path = Path.Combine(folder, name + extension);
        for (var copy = 2; File.Exists(path); copy++) path = Path.Combine(folder, $"{name} ({copy}){extension}");
        return path;
    }
}
