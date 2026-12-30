using System.Diagnostics;
using System.Globalization;
using Fluxelier.Core;

namespace Fluxelier.Media;

public sealed class FfmpegFrameSource : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly object _processLock = new();
    private readonly ClipDefinition _clip;
    private readonly string _executable;
    private CancellationTokenSource? _runStop;
    private Process? _process;
    private bool _disposed;
    private volatile bool _paused, _ended, _holdLoopBoundary, _atLoopBoundary, _backwards;
    private long _passFrames, _completedLoopPasses, _preparedPasses;
    private long _publishedPass, _inheritedPasses;
    private double _initialOffset;
    private MediaTimeline? _mediaTimeline;
    private sealed record BeatRun(BeatLoopClock Clock, long FirstPass);
    // One FFmpeg run: a forward range, one chunk of a reverse range, or the whole file in FFmpeg's own loop.
    // The textures of a Hap movie are read here, so its passes have no process.
    private readonly record struct Segment(bool Backwards, double Start, double? Stop, bool NativeLoop);
    private sealed record Pass(Segment Segment, Process? Process, Task<string> Errors);
    // Starting FFmpeg and seeking to In takes a few hundred milliseconds under load.
    private const double PrepareNextPassSeconds = 1;
    private BeatRun? _beatRun;
    private long _beatPassIndex;
    private double _tempoBpm, _speed;
    private long _framesDiscarded;
    private double _mediaPosition;
    private double _sourceSeconds = double.NaN;
    private Task<double?>? _fileSeconds;
    private HapMovie? _movie;
    private bool _movieSearched;
    private volatile PlaybackDecoder _decoder;
    internal PlaybackDecoder Decoder => GivesTextures ? PlaybackDecoder.Hap : _decoder;
    private volatile bool _takesTextures;
    private double _frameRate;
    public double MediaPositionSeconds=>Volatile.Read(ref _mediaPosition);
    internal double SourceSeconds => Volatile.Read(ref _sourceSeconds);
    internal void SetEffectiveSpeed(double speed) => Volatile.Write(ref _speed,speed);
    public long FramesDiscarded=>Interlocked.Read(ref _framesDiscarded);
    public MediaTimeline? SharedMediaTime=>Volatile.Read(ref _mediaTimeline);
    public void SetMediaTime(MediaTimeline timeline)=>Volatile.Write(ref _mediaTimeline,timeline);
    public void ReleaseMediaTime(MediaTimeline expected)=>Interlocked.CompareExchange(ref _mediaTimeline,null,expected);
    public double PositionSeconds=>Math.Max(0,Interlocked.Read(ref _passFrames)-1)/Volatile.Read(ref _frameRate);
    /// <summary>The frames are textures of a Hap movie.</summary>
    internal bool GivesTextures => _takesTextures && Volatile.Read(ref _movie) is not null;
    public void HoldLoopBoundary(bool hold)=>_holdLoopBoundary=hold;
    public bool AtLoopBoundary=>_atLoopBoundary;
    internal long NextBeatPass => Volatile.Read(ref _beatRun) is { } run
        ? run.FirstPass + Interlocked.Read(ref _beatPassIndex) + 1 : 0;
    internal long CurrentBeatPass => Volatile.Read(ref _beatRun) is { } run
        ? (long)Math.Floor(run.Clock.Read().Passes) : 0;
    internal long LoopPass => Playback.LoopBeats is null ? Interlocked.Read(ref _completedLoopPasses) : CurrentBeatPass;
    // The overlap head starts a new decoder but belongs to the same running clip.
    internal void ContinuePassesFrom(FfmpegFrameSource previous) =>
        _inheritedPasses = previous._inheritedPasses + Volatile.Read(ref previous._publishedPass) + 1;
    internal long PreparedPasses => Interlocked.Read(ref _preparedPasses);
    internal BeatLoopClock? ActiveBeatClock => Volatile.Read(ref _beatRun)?.Clock;
    private readonly DecodeSettings _settings;
    private (int Width, int Height)? _nativeSize;
    public VideoFrame Frame { get; }
    public string? Error { get; private set; }
    public bool Ended => _ended;
    private long _firstFrameTicks=-1, _framesPublished, _pipeWaitTicks;
    public double? FirstFrameMilliseconds => Interlocked.Read(ref _firstFrameTicks) is var ticks && ticks>=0 ? ticks*1000d/Stopwatch.Frequency : null;
    public long FramesPublished => Interlocked.Read(ref _framesPublished);
    public double LastPipeWaitMilliseconds => Interlocked.Read(ref _pipeWaitTicks)*1000d/Stopwatch.Frequency;
    public ClipPlayback Playback { get; private set; }
    internal string InputPath => _clip.Source;
    public Task Completion { get; private set; } = Task.CompletedTask;

    public FfmpegFrameSource(ClipDefinition clip, string executable, DecodeSettings? settings = null, bool paused = false, Task? startAfter = null)
        : this(clip, executable, settings, paused, startAfter, false)
    { }

    internal FfmpegFrameSource(ClipDefinition clip, string executable, DecodeSettings? settings, bool paused, Task? startAfter,
        bool measureFileFrames, double tempoBpm = 120)
    {
        _paused = paused; _settings = settings ?? new(640, 360);
        _decoder = _settings.PreferHardwareDecoding && clip.Kind == SourceKind.Video
            ? PlaybackDecoder.Checking : PlaybackDecoder.Cpu;
        _takesTextures = _settings.TakesTextures && clip.Kind == SourceKind.Video && _settings is { NativeSize: false, ScaleWholeSource: false };
        _frameRate = _settings.FramesPerSecond;
        // An upright feed swaps both sides.
        var (shorter, longer) = _settings.Width < _settings.Height ? (_settings.Width, _settings.Height) : (_settings.Height, _settings.Width);
        if (shorter is < 16 or > DecodeSettings.MaximumHeight || longer > DecodeSettings.MaximumWidth ||
            _settings.FramesPerSecond is < 1 or > 60)
            throw new ArgumentOutOfRangeException(nameof(settings));
        if (clip.Playback is null || !clip.Playback.IsValid) throw new ArgumentException("Invalid clip playback range.");
        var samples = measureFileFrames ? new FileFrameDecodeSamples { Requested = Stopwatch.GetTimestamp() } : null;
        Frame = _settings.NativeSize ? new(1, 1) { DecodeSamples = samples }
            : new(_settings.Width, _settings.Height) { DecodeSamples = samples };
        _clip = clip with { }; _executable = executable; Playback = clip.Playback;
        _tempoBpm = tempoBpm;
        _speed = Playback.Speed;
        Completion=startAfter ?? Task.CompletedTask;
        StartRun();
    }
    /// <summary>
    /// Time until the running pass ends, at the present speed. Null before the first frame and as long as the length of a file
    /// without an Out point is still being read.
    /// </summary>
    internal ClipPassTime? ReadPassTime()
    {
        var playback = Playback;
        if (FramesPublished == 0) return null;
        if (playback.LoopBeats is not null)
        {
            if (Volatile.Read(ref _beatRun) is not { } run) return null;
            var (passes, rate) = run.Clock.Read();
            return new ClipPassTime((Math.Floor(passes) + 1 - passes) / rate, 1 / rate) { Index = (long)Math.Floor(passes) };
        }
        if ((playback.OutSeconds ?? FileSeconds()) is not { } end || end <= playback.InSeconds) return null;
        var index = _inheritedPasses + Volatile.Read(ref _publishedPass);
        var position = SourceSeconds;
        // FFmpeg repeats a whole file in one run, which only counts the total time.
        if (double.IsNaN(position))
        {
            var elapsed = MediaPositionSeconds + _initialOffset;
            position = elapsed % end;
            index = (long)Math.Floor(elapsed / end);
        }
        var speed = Volatile.Read(ref _speed);
        return new ClipPassTime(Math.Max(0, _backwards ? position - playback.InSeconds : end - position) / speed,
            (end - playback.InSeconds) / speed, _backwards) { Index = index };
    }

    private double? FileSeconds()
    {
        if (GivesTextures) return _movie!.Seconds;
        if (_fileSeconds is null)
        {
            var stop = _stop.Token;
            _fileSeconds = Task.Run(async () =>
            {
                try { return (await MediaProbe.ReadAsync(_clip.Kind, _clip.Source, FfmpegLocator.FindProbe(), stop)).DurationSeconds; }
                catch (Exception) { return null; } // Playback does not depend on the length.
            });
        }
        return _fileSeconds.IsCompletedSuccessfully ? _fileSeconds.Result : null;
    }

    public void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        Volatile.Read(ref _beatRun)?.Clock.SetPaused(paused);
        _paused = paused;
    }
    internal void SetTempo(double bpm)
    {
        if (_tempoBpm == bpm) return;
        _tempoBpm = bpm;
        Volatile.Read(ref _beatRun)?.Clock.SetTempo(bpm);
    }
    internal void ContinueBeatLoopFrom(FfmpegFrameSource previous, long pass)
    {
        var run = Volatile.Read(ref previous._beatRun) ?? throw new InvalidOperationException("The beat loop is no longer active.");
        _tempoBpm = previous._tempoBpm;
        Volatile.Write(ref _beatRun, new(run.Clock, pass));
    }
    public void SetPlayback(ClipPlayback playback)
    {
        if (!playback.IsValid) throw new ArgumentException("Invalid clip playback range.");
        lock (_processLock)
        {
            if (_disposed || Playback == playback) return;
            var seek = !Playback.HasSameDecodeRange(playback);
            Playback = playback;
            Volatile.Write(ref _speed, playback.Speed);
            Volatile.Write(ref _mediaTimeline, null);
            if (!seek)
            {
                if (playback.LoopBeats is { } beats) Volatile.Read(ref _beatRun)?.Clock.SetLoopBeats(beats);
                return;
            }
            _runStop?.Cancel(); TryKill(_process); StartRun();
        }
    }
    /// <summary>An analysis of the picture needs ordinary pixels. The clip goes on from where it is.</summary>
    internal void GivePixels()
    {
        if (!_takesTextures) return;
        lock (_processLock)
        {
            if (_disposed || !_takesTextures) return;
            var restart = GivesTextures;
            _takesTextures = false;
            if (!restart) return;
            _runStop?.Cancel();
            StartRun(SharedMediaTime is null && double.IsFinite(SourceSeconds) ? SourceSeconds : null);
        }
    }

    internal bool JumpTo(double seconds)
    {
        lock (_processLock)
        {
            if (_disposed || SharedMediaTime is not null || !ClipCuePoints.Valid(Playback, seconds)) return false;
            _runStop?.Cancel(); TryKill(_process);
            StartRun(seconds);
            return true;
        }
    }

    internal bool ChangeRangeAt(ClipPlayback playback, double seconds)
    {
        lock (_processLock)
        {
            if (_disposed || SharedMediaTime is not null || !playback.IsValid || !ClipCuePoints.Valid(playback, seconds)) return false;
            _runStop?.Cancel(); TryKill(_process);
            Playback = playback;
            Volatile.Write(ref _speed,playback.Speed);
            StartRun(seconds);
            return true;
        }
    }

    private void StartRun(double? cueSeconds = null)
    {
        var previous = Completion;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var requested=Stopwatch.GetTimestamp();
        _runStop = cancellation; var playback = Playback;
        _ended = false; _atLoopBoundary=false; Error = null;
        var initialOffset = Math.Max(0, (cueSeconds ?? playback.InSeconds) - playback.InSeconds);
        _initialOffset = initialOffset;
        _inheritedPasses = 0;
        Volatile.Write(ref _publishedPass, 0);
        Volatile.Write(ref _beatRun, playback.LoopBeats is { } beats
            ? new(new(_tempoBpm, beats, _paused, initialPass: initialOffset/(playback.OutSeconds!.Value-playback.InSeconds)), 0) : null);
        Interlocked.Exchange(ref _beatPassIndex, 0);
        Interlocked.Exchange(ref _completedLoopPasses, 0);
        Interlocked.Exchange(ref _passFrames,0);
        Interlocked.Exchange(ref _framesDiscarded,0); Volatile.Write(ref _mediaPosition,0);
        Volatile.Write(ref _sourceSeconds,double.NaN);
        // Native process replacement is serialized. This decoder and VideoFrame
        // retain their identity across range edits and Undo.
        Completion = Task.Run(async () => {
            // A failed cleanup of the previous decoder must not keep this one from starting.
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            try { if (!cancellation.IsCancellationRequested) {
                Interlocked.Exchange(ref _firstFrameTicks,-1); Interlocked.Exchange(ref _framesPublished,0); Interlocked.Exchange(ref _pipeWaitTicks,0);
                if (_settings.UseDedicatedFrameReader)
                {
                    // Windows redirects FFmpeg stdout to a synchronous pipe. A dedicated worker
                    // handles its reads and pacing without occupying a thread of the pool.
                    await Task.Factory.StartNew(() => Decode(playback, cancellation.Token, requested, initialOffset).GetAwaiter().GetResult(),
                        CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                }
                else await Decode(playback, cancellation.Token, requested, initialOffset);
            } }
            finally { lock (_processLock) { if (ReferenceEquals(_runStop,cancellation)) _runStop = null; cancellation.Dispose(); } }
        });
    }

    private async Task Decode(ClipPlayback playback, CancellationToken cancellation,long requested,double initialOffset)
    {
        var dedicatedReader = _settings.UseDedicatedFrameReader;
        // An incomplete await would continue on the pool. The dedicated worker waits instead and keeps its thread.
        async ValueTask Settle(Task task)
        {
            if (dedicatedReader) task.GetAwaiter().GetResult();
            else await task;
        }
        MediaMetadata? metadata = null;
        if (_settings.NativeSize && _nativeSize is null)
        {
            try
            {
                var probe = MediaProbe.ReadAsync(_clip.Kind, _clip.Source, FfmpegLocator.FindProbe(), cancellation, inspectImageOrientation: true);
                await Settle(probe);
                var info = metadata = await probe;
                var width = (info.SwapsDisplayAxes ? info.Height : info.Width) ?? 0;
                var height = (info.SwapsDisplayAxes ? info.Width : info.Height) ?? 0;
                if (width is < 1 or > DecodeSettings.NativeEdgeLimit || height is < 1 or > DecodeSettings.NativeEdgeLimit ||
                    (long)width * height > DecodeSettings.NativePixelLimit)
                    throw new InvalidDataException($"Original size {width} × {height} exceeds the 16,384 px edge or 35.4 MP frame limit.");
                cancellation.ThrowIfCancellationRequested();
                if (_clip.Kind != SourceKind.Image) Frame.InitializeNativeSize(width, height);
                _nativeSize = (width, height);
            }
            catch (Exception error)
            {
                lock (_processLock) { if (!cancellation.IsCancellationRequested) Error = error.Message; }
                return;
            }
        }
        var movie = _takesTextures ? OpenMovie() : null;
        if (movie is null && _decoder == PlaybackDecoder.Checking)
        {
            // Resolve the actual decoder input (including a playback copy) on this worker only.
            try
            {
                if (metadata is null)
                {
                    var probe = MediaProbe.ReadAsync(_clip.Kind, _clip.Source, FfmpegLocator.FindProbe(), cancellation);
                    await Settle(probe);
                    metadata = await probe;
                }
                if (cancellation.IsCancellationRequested) return;
                _decoder = PlaybackDecoder.Choose(metadata, OperatingSystem.IsWindows());
                if (metadata.DurationSeconds.HasValue) _fileSeconds = Task.FromResult(metadata.DurationSeconds);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (cancellation.IsCancellationRequested) return;
                // Inspection is optional. Do not lose ordinary playback when ffprobe is unavailable.
                _decoder = new("CPU", "Could not check the video format for D3D11.");
            }
        }
        var route = _decoder;
        var (frameWidth, frameHeight) = movie is null ? _nativeSize ?? (_settings.Width, _settings.Height) : (movie.Width, movie.Height);
        var samples = Frame.DecodeSamples;
        if (samples is not null) Volatile.Write(ref samples.WorkerStarted, Stopwatch.GetTimestamp());
        var temporal = ClipPlayback.Supports(_clip.Kind);
        // FFmpeg can stall when -stream_loop rewinds an APNG. Use the same bounded pass handoff as trimmed loops.
        var wholeSourceLoop = movie is null && temporal && !_clip.Kind.IsAnimatedPng(_clip.Source) &&
            playback is { Mode: ClipPlayMode.Loop, InSeconds: 0, OutSeconds: null, Direction: ClipDirection.Forward };
        var beatSynchronized = playback.LoopBeats is not null;
        var beatRange = playback.OutSeconds.GetValueOrDefault() - playback.InSeconds;
        // Video is scaled in its own pixel format and converted once at the final size, after the temporal filters.
        // Converting full source frames first costs about four times the CPU time. GIF palettes and still images
        // need the conversion before scaling.
        var resize = $"scale={frameWidth}:{frameHeight}";
        var layout = "";
        if (!_settings.NativeSize && !_settings.ScaleWholeSource)
        {
            resize += ":force_original_aspect_ratio=decrease";
            layout = $",pad={frameWidth}:{frameHeight}:(ow-iw)/2:(oh-ih)/2:color=black@0,format=rgba";
        }
        var picture = _clip.Kind == SourceKind.Video ? $"{resize},format=rgba{layout}" : $"format=rgba,{resize},format=rgba{layout}";
        var firstPass = true;
        var offset = initialOffset;
        Task<Pass>? next = null;
        (double Start, long Frames) measured = (double.NaN, 0);
        var pacing = Stopwatch.StartNew(); var nextFrame = 0.0; long published = 0, decoded=0, passFrames = 0, beatPass = 0;
        var speed = Volatile.Read(ref _speed);
        var frameRate = movie?.FrameRate ?? _settings.FramesPerSecond;
        var frameInterval = 1.0 / frameRate;
        Volatile.Write(ref _frameRate, frameRate);
        // Reverse buffers only a small run of scaled frames. Long sources are decoded in serial chunks.
        // A movie of single pictures runs backwards as easily as forwards.
        var frameBytes = movie?.TextureBytes ?? checked(frameWidth * frameHeight * 4);
        var framesPerReverseChunk = Math.Clamp(48*1024*1024/frameBytes,1,90);
        var reverseChunk = movie is null ? framesPerReverseChunk*frameInterval : double.PositiveInfinity;
        var backwards = playback.Direction == ClipDirection.Reverse;
        var reverseCursor = playback.OutSeconds.GetValueOrDefault();
        var buffer = GC.AllocateUninitializedArray<byte>(frameBytes);
        var readAhead = false;
        var stopped = dedicatedReader ? cancellation.WaitHandle : null;
        byte[] Publish(byte[] completeFrame)
        {
            var spare = _clip.Kind == SourceKind.Video
                ? Frame.PublishFileFrame(completeFrame, frameWidth, frameHeight, movie?.Format ?? FrameFormat.Rgba, cancellation)
                : Frame.Publish(completeFrame, frameWidth, frameHeight);
            // The first exchange after a change of the format returns a buffer of another size.
            return spare.Length == frameBytes ? spare : GC.AllocateUninitializedArray<byte>(frameBytes);
        }
        async ValueTask Delay(TimeSpan duration)
        {
            if (stopped is null) await Task.Delay(duration, cancellation);
            else if (stopped.WaitOne(duration)) cancellation.ThrowIfCancellationRequested();
        }
        Pass Launch(Segment segment, bool first)
        {
            if (movie is not null) return new(segment, null, Task.FromResult(""));
            var seek = FfmpegSeek.For(temporal
                ? playback with { InSeconds = segment.Start, OutSeconds = segment.Stop, Direction = ClipDirection.Forward,
                    LoopFadeSeconds = 0, LoopBeats = null }
                : new());
            var start = new ProcessStartInfo(_executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            void Add(params string[] values) { foreach (var value in values) start.ArgumentList.Add(value); }
            Add("-hide_banner", "-loglevel", "error", "-nostdin", "-threads", "2");
            if (_settings.NativeSize || _settings.ScaleWholeSource) Add("-max_pixels", DecodeSettings.NativePixelLimit.ToString(CultureInfo.InvariantCulture));
            route.ConfigureInput(start);
            if (segment.NativeLoop) Add("-stream_loop", "-1");
            if (_clip.Kind == SourceKind.Gif) Add("-ignore_loop", "1");
            if (seek.Start>0) Add("-ss",seek.Start.ToString("R",CultureInfo.InvariantCulture));
            if (seek.Duration is { } inputDuration) Add("-t",inputDuration.ToString("R",CultureInfo.InvariantCulture));
            var motion = segment.Backwards ? $",trim=end_frame={framesPerReverseChunk+1},reverse" : "";
            Add("-protocol_whitelist", "file,pipe", "-i", _clip.Source, "-map", "0:v:0", "-an", "-sn", "-dn", "-filter_threads", "1",
                "-vf", route.TransferFilter+seek.Filter+$"fps={_settings.FramesPerSecond},{picture}{motion}");
            if (temporal && segment.Stop is { } end) Add("-t", (end-segment.Start).ToString("R",CultureInfo.InvariantCulture));
            if (_clip.Kind == SourceKind.Image) Add("-frames:v", "1");
            Add("-f", "rawvideo", "-pix_fmt", "rgba", "-threads", "1", "pipe:1");
            if (first && samples is not null) Volatile.Write(ref samples.LaunchStarted, Stopwatch.GetTimestamp());
            var process = Process.Start(start) ?? throw new IOException("FFmpeg did not start.");
            if (first && samples is not null) Volatile.Write(ref samples.ProcessStarted, Stopwatch.GetTimestamp());
            return new(segment, process, ReadErrors(process.StandardError, dedicatedReader));
        }
        Segment CurrentSegment()
        {
            var reverseStart = reverseCursor-playback.InSeconds <= reverseChunk+frameInterval*.5
                ? playback.InSeconds : reverseCursor-reverseChunk;
            return new(backwards, backwards ? reverseStart : playback.InSeconds+offset, backwards ? reverseCursor : playback.OutSeconds,
                wholeSourceLoop && (!firstPass || initialOffset == 0));
        }
        // Moves the range state behind the given segment. False means that this segment was the last one.
        bool Advance(Segment done, out bool completedLoop)
        {
            completedLoop = false;
            if (done.Backwards && done.Start > playback.InSeconds)
            {
                reverseCursor = done.Start;
                return true;
            }
            if (!temporal || playback.Mode != ClipPlayMode.Loop) return false;
            completedLoop = true;
            firstPass = false;
            offset = 0;
            if (playback.Direction == ClipDirection.PingPong)
            {
                backwards = !backwards;
                var end = playback.OutSeconds!.Value;
                var skipEdge = Math.Min(frameInterval,(end-playback.InSeconds)/2);
                if (backwards) reverseCursor = end-skipEdge;
                else offset = skipEdge;
            }
            else if (backwards) reverseCursor = playback.OutSeconds!.Value;
            return true;
        }
        Segment? Following(Segment current)
        {
            var state = (backwards, offset, reverseCursor, firstPass);
            var result = Advance(current, out _) ? CurrentSegment() : (Segment?)null;
            (backwards, offset, reverseCursor, firstPass) = state;
            return result;
        }
        // Without an Out point the length is only known after one complete pass.
        double RemainingSeconds(Segment current)
        {
            var frames = !current.Backwards && measured.Start == current.Start ? measured.Frames
                : current.Stop is { } stop ? Math.Round((stop-current.Start)/frameInterval) : double.PositiveInfinity;
            return (frames-passFrames)*frameInterval/speed;
        }
        async ValueTask Close(Pass pass)
        {
            if (pass.Process is not { } process) return;
            TryKill(process);
            // FFmpeg from a package manager can sit behind a launcher. Its own process ends with the closed pipe.
            using (process)
            {
                process.StandardOutput.Dispose();
                try { await Settle(pass.Errors); } catch (IOException) { }
                // EOF on stderr can precede release of the input file. Finish retirement before a retry
                // or an awaited shutdown hands the file back to its owner.
                await Settle(process.WaitForExitAsync());
            }
        }
        double PassForFrame(BeatRun run, long frame) => run.FirstPass + beatPass + (offset+frame*frameInterval)/beatRange;
        async ValueTask Ready(bool beforeReading = false)
        {
            while (_paused && published > 0) { await Delay(TimeSpan.FromMilliseconds(20)); nextFrame = pacing.Elapsed.TotalSeconds; }
            if (beatSynchronized && Volatile.Read(ref _beatRun) is not null)
            {
                // Fill the existing spare before the beat deadline. A prepared head holds its first frame at In.
                if (beforeReading || _paused && published == 0) return;
                while (Volatile.Read(ref _beatRun) is { } run)
                {
                    if (_paused && published > 0) { await Delay(TimeSpan.FromMilliseconds(10)); continue; }
                    var (passes, passesPerSecond) = run.Clock.Read();
                    var ahead = PassForFrame(run, passFrames) - passes;
                    if (ahead <= 0) return;
                    await Delay(TimeSpan.FromSeconds(Math.Clamp(ahead / passesPerSecond, .001, .02)));
                }
            }
            if(temporal && Volatile.Read(ref _mediaTimeline) is not null) {
                // Fill the existing raw buffer before the deadline. Waiting before reading also
                // delays detecting EOF and starting the next trimmed loop until its first frame is due.
                if (beforeReading) return;
                while(Volatile.Read(ref _mediaTimeline) is { } timeline) {
                    if(_paused && published>0) { await Delay(TimeSpan.FromMilliseconds(10)); continue; }
                    var ahead=decoded * frameInterval / Volatile.Read(ref _speed) - timeline.Seconds;
                    if(ahead<=0)return;
                    await Delay(TimeSpan.FromSeconds(Math.Clamp(ahead,.001,.02)));
                }
                // Disconnect/detach continues from the current frame at ordinary local speed.
                nextFrame=pacing.Elapsed.TotalSeconds;
            }
            // Read into the existing spare before the deadline. The second pacing
            // check still owns publication and observes pauses or shared media time.
            if (beforeReading && readAhead) return;
            var now = pacing.Elapsed.TotalSeconds;
            var rate = Volatile.Read(ref _speed);
            if (rate != speed)
            {
                nextFrame = now + Math.Max(0, nextFrame - now) * speed / rate;
                speed = rate;
            }
            var wait = nextFrame - now;
            if (wait > 0) await Delay(TimeSpan.FromSeconds(wait));
        }
        try
        {
            if (!File.Exists(_clip.Source)) throw new FileNotFoundException("Media file is missing.", _clip.Source);
            do
            {
                var segment = CurrentSegment();
                var nativeLoop = segment.NativeLoop;
                var startSeconds = segment.Start;
                var stopSeconds = segment.Stop;
                readAhead = movie is not null || nativeLoop && _settings.ReadAheadOneFrame;
                Pass? pass = null;
                passFrames = 0;
                var timedOut = false;
                try
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (next is not null)
                    {
                        var prepared = next;
                        next = null;
                        await Settle(prepared);
                        pass = await prepared;
                        if (pass.Segment != segment)
                        {
                            await Close(pass);
                            pass = null;
                        }
                        else Interlocked.Increment(ref _preparedPasses);
                    }
                    pass ??= Launch(segment, first: true);
                    var process = pass.Process;
                    lock (_processLock)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        _process = process;
                    }
                    var discardedLast=false;
                    var output = process?.StandardOutput.BaseStream;
                    var firstPicture = movie?.FrameAt(startSeconds) ?? 0;
                    var pictures = movie is null ? 0 : (stopSeconds is { } last ? movie.FrameAt(last) : movie.Frames) - firstPicture;
                    while (!cancellation.IsCancellationRequested)
                    {
                        var pacingStarted = samples is null ? 0 : Stopwatch.GetTimestamp();
                        await Ready(beforeReading: true);
                        cancellation.ThrowIfCancellationRequested();
                        // Cover only the first actual pipe read. A prepared or paused pass can legitimately wait
                        // for a long time before this point. The timer owns only this pass's process.
                        using var deadline = passFrames == 0 && route.TransferFormat is not null
                            ? new CancellationTokenSource(TimeSpan.FromSeconds(5)) : null;
                        using var onTimeout = deadline?.Token.Register(static state => TryKill((Process?)state), process) ?? default;
                        var readStarted=Stopwatch.GetTimestamp();
                        var read = 0;
                        var readCalls = 0;
                        if (movie is not null && passFrames < pictures)
                        {
                            movie.Read(firstPicture + (int)(backwards ? pictures - 1 - passFrames : passFrames), buffer);
                            read = buffer.Length;
                        }
                        while (output is not null && read < buffer.Length)
                        {
                            var count = dedicatedReader ? output.Read(buffer, read, buffer.Length - read)
                                : await output.ReadAsync(buffer.AsMemory(read), cancellation);
                            if (samples is not null) readCalls++;
                            if (count == 0) break;
                            read += count;
                        }
                        if (deadline is not null)
                        {
                            onTimeout.Dispose();
                            timedOut = deadline.IsCancellationRequested;
                            if (timedOut) throw new IOException("D3D11 did not produce its first frame in time.");
                            if (read != buffer.Length) throw new IOException("D3D11 returned no complete frame.");
                            if (ReferenceEquals(_decoder, route)) _decoder = route.Confirmed();
                        }
                        if (read != buffer.Length) {
                            // A one-shot still holds its actual final frame when late frames were skipped.
                            if(read==0 && discardedLast && playback.Mode!=ClipPlayMode.Loop) {
                                buffer=Publish(buffer); published++;
                                Volatile.Write(ref _mediaPosition,(decoded-1)*frameInterval);
                                Interlocked.Exchange(ref _passFrames,passFrames); Interlocked.Exchange(ref _framesPublished,published);
                            }
                            break;
                        }
                        var readCompleted = Stopwatch.GetTimestamp();
                        Interlocked.Exchange(ref _pipeWaitTicks,readCompleted-readStarted);
                        await Ready(); cancellation.ThrowIfCancellationRequested();
                        var position=decoded*frameInterval; decoded++; passFrames++;
                        var lateForBeat = published > 0 && beatSynchronized && Volatile.Read(ref _beatRun) is { } beat &&
                            beat.Clock.Read().Passes > PassForFrame(beat, passFrames - 1) + 1.5 * frameInterval / beatRange;
                        var lateForSharedTime = temporal && Volatile.Read(ref _mediaTimeline) is { } timeline &&
                            timeline.Seconds * Volatile.Read(ref _speed) - position > 1.5 * frameInterval;
                        if(lateForBeat || lateForSharedTime) {
                            Interlocked.Increment(ref _framesDiscarded);
                            discardedLast=true;
                            nextFrame=pacing.Elapsed.TotalSeconds;
                            if(decoded%8==0)await Delay(TimeSpan.FromMilliseconds(1)); // Bound catch-up work; retain one raw buffer.
                            continue;
                        }
                        var publishStarted = samples is null ? 0 : Stopwatch.GetTimestamp();
                        discardedLast=false; buffer = Publish(buffer); published++;
                        samples?.Record(new(Frame.Version, pacingStarted, readStarted, readCompleted, publishStarted,
                            Stopwatch.GetTimestamp(), readCalls));
                        Volatile.Write(ref _mediaPosition,position);
                        var seconds = backwards ? Math.Max(startSeconds,stopSeconds!.Value-passFrames*frameInterval) :
                            startSeconds+(passFrames-1)*frameInterval;
                        Volatile.Write(ref _sourceSeconds,nativeLoop ? double.NaN : seconds);
                        if (passFrames == 1) Volatile.Write(ref _publishedPass, Interlocked.Read(ref _completedLoopPasses));
                        _backwards = backwards;
                        Interlocked.Exchange(ref _passFrames,passFrames);
                        Interlocked.Exchange(ref _framesPublished,published);
                        if(published==1) Interlocked.Exchange(ref _firstFrameTicks,Stopwatch.GetTimestamp()-requested);
                        if (!temporal) break;
                        var publishedAt = pacing.Elapsed.TotalSeconds;
                        var interval = frameInterval / speed;
                        var earliest = publishedAt;
                        if (readAhead && Volatile.Read(ref _mediaTimeline) is null)
                            earliest += published == 1 ? interval : interval / 2;
                        // A slow disk costs pictures but not the tempo of the clip. Beats and shared time skip late pictures themselves.
                        if (movie is not null && passFrames > 1 && !beatSynchronized && Volatile.Read(ref _mediaTimeline) is null &&
                            Math.Min((long)((publishedAt - nextFrame) / interval) - 1, pictures - passFrames - 1) is > 0 and var skipped)
                        {
                            passFrames += skipped;
                            decoded += skipped;
                            nextFrame += skipped * interval;
                            Interlocked.Add(ref _framesDiscarded, skipped);
                        }
                        nextFrame = Math.Max(nextFrame + interval, earliest);
                        // A prepared loop head or beat pass replaces this source at the boundary and needs no second process.
                        if (next is null && movie is null && !nativeLoop && !_holdLoopBoundary && RemainingSeconds(segment) <= PrepareNextPassSeconds &&
                            Following(segment) is { } following)
                        {
                            next = Task.Run(() => Launch(following, first: false));
                            // The end of this pass and the first image of the next one are read before they are due.
                            readAhead = true;
                        }
                    }
                    if (process is not null) await Settle(process.WaitForExitAsync(cancellation));
                    await Settle(pass.Errors);
                    var detail = await pass.Errors;
                    if (process is { ExitCode: not 0 } || passFrames == 0)
                        throw new IOException(string.IsNullOrWhiteSpace(detail) ? "No frames in the selected range. Check In/Out against the media duration." : detail);
                }
                catch (IOException) when (!cancellation.IsCancellationRequested && route.TransferFormat is not null && passFrames == 0)
                {
                    // Nothing from this segment has reached the mixer. Retire this process in finally before
                    // opening the same range once in software. Never restart a partially played segment.
                    route = _decoder = PlaybackDecoder.Fallback(timedOut);
                    continue;
                }
                finally
                {
                    lock (_processLock) _process = null;
                    if (pass is not null) await Close(pass);
                }
                cancellation.ThrowIfCancellationRequested();
                if (!backwards) measured = (startSeconds, passFrames);
                if (!Advance(segment, out var completedLoop))
                { lock (_processLock) { cancellation.ThrowIfCancellationRequested(); _ended = temporal; } return; }
                if (!completedLoop) continue;
                // A prepared next pass replaces this source at the overlap endpoint.
                // No seek/restart takes place at a successful crossfade boundary.
                Interlocked.Increment(ref _completedLoopPasses);
                _atLoopBoundary=true;
                while(_holdLoopBoundary)await Delay(TimeSpan.FromMilliseconds(10));
                _atLoopBoundary=false;
                if (beatSynchronized && Volatile.Read(ref _beatRun) is { } run)
                {
                    // A late decoder joins the current period without replaying missed loops.
                    beatPass = Math.Max(beatPass + 1, (long)Math.Floor(run.Clock.Read().Passes) - run.FirstPass);
                    Interlocked.Exchange(ref _beatPassIndex, beatPass);
                }
                // The next pass normally waits with its first images already. If it is late, the last frame stays visible.
            } while (!cancellation.IsCancellationRequested);
        }
        catch (OperationCanceledException) { }
        // FFmpeg knows more kinds of Hap and passes over a damaged picture.
        catch (InvalidDataException) when (movie is not null && !cancellation.IsCancellationRequested) { GivePixels(); }
        catch (Exception error) { lock (_processLock) { if (!cancellation.IsCancellationRequested) Error = error.Message; } }
        finally
        {
            if (next is not null)
                try
                {
                    await Settle(next);
                    await Close(await next);
                }
                catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
        }
    }

    /// <summary>The movie stays open while its clip plays, so a jump does not read the index of the file again.</summary>
    private HapMovie? OpenMovie()
    {
        if (_movieSearched) return _movie;
        _movieSearched = true;
        // FFmpeg reports what is wrong with a file that cannot be opened.
        try { Volatile.Write(ref _movie, HapMovie.Open(_clip.Source)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return _movie;
    }

    private static Task<string> ReadErrors(StreamReader reader, bool dedicated)
    {
        // This pipe is synchronous on Windows as well. Keep its long-lived read
        // off the pool used by retirement and preparation continuations.
        return dedicated ? Task.Factory.StartNew(Drain, CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap() : Drain();

        async Task<string> Drain()
        {
            var tail = "";
            while ((dedicated ? reader.ReadLine() : await reader.ReadLineAsync().ConfigureAwait(false)) is { } line)
            {
                tail += line + Environment.NewLine;
                if (tail.Length > 3000) tail = tail[^3000..];
            }
            return tail.Trim();
        }
    }
    public void Dispose()
    {
        lock (_processLock)
        {
            if (_disposed) return;
            var samples = Frame.DecodeSamples;
            if (samples is not null) Volatile.Write(ref samples.StopStarted, Stopwatch.GetTimestamp());
            _disposed = true; _stop.Cancel(); TryKill(_process);
            if (samples is not null) Volatile.Write(ref samples.StopReturned, Stopwatch.GetTimestamp());
            _ = Completion.ContinueWith(_ => { _stop.Dispose(); _movie?.Dispose(); },TaskScheduler.Default);
        }
    }
    // The control owner calls this on every clip change. Killing the process tree would first walk
    // all processes on the computer, and FFmpeg starts none of its own.
    private static void TryKill(Process? process)
    {
        try { if (process is { HasExited: false }) process.Kill(); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
