using System.Globalization;
using VideoMixer.Core;

namespace VideoMixer.Media;

public readonly record struct SceneRange(double InSeconds, double OutSeconds);

/// <summary>One bounded local video pass. Reports source-relative ranges outside detected transitions.</summary>
public static class SceneDetector
{
    public const int MaximumScenes = 256;
    public const double MaximumDurationSeconds = ClipPlayback.MaximumSeconds;
    public const double MinimumAllowedSceneSeconds = .1, MaximumAllowedSceneSeconds = 120;
    private const string CutPrefix = "lavfi.scd.time=";
    private const string ProgressPrefix = "out_time_us=";

    public static async Task<IReadOnlyList<SceneRange>> DetectAsync(string sourcePath, string? executable,
        double durationSeconds, double sensitivity = .5, double minimumSeconds = 1,
        IProgress<double>? progress = null, CancellationToken cancellation = default, bool includeDissolves = true)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!double.IsFinite(durationSeconds) || durationSeconds is <= 0 or > MaximumDurationSeconds)
            throw new ArgumentOutOfRangeException(nameof(durationSeconds));
        if (!double.IsFinite(sensitivity) || sensitivity is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(sensitivity));
        if (!double.IsFinite(minimumSeconds) || minimumSeconds is < MinimumAllowedSceneSeconds or > MaximumAllowedSceneSeconds)
            throw new ArgumentOutOfRangeException(nameof(minimumSeconds));
        if (executable is null)
            throw new FileNotFoundException("FFmpeg is missing. Install the local FFmpeg tools to detect scenes.");

        var file = new FileInfo(sourcePath);
        if (!file.Exists)
            throw new FileNotFoundException("Scene source is missing. Use Relink or Find missing.", file.FullName);
        var fileVersion = (file.Length, file.LastWriteTimeUtc);
        var threshold = (20 - 16 * sensitivity).ToString("R", CultureInfo.InvariantCulture);
        var cutFilter = "scale=w='min(iw,320)':h='min(ih,180)':force_original_aspect_ratio=decrease,format=gray,scdet=t=" + threshold;
        var duration = durationSeconds.ToString("R", CultureInfo.InvariantCulture);
        string[] input =
        [
            "-hide_banner", "-loglevel", "error", "-nostdin", "-xerror", "-threads", "1",
            "-protocol_whitelist", "file,pipe", "-i", file.FullName,
            "-abort_on", "empty_output", "-stats_period", "0.25", "-nostats"
        ];

        var ranges = new List<SceneRange>();
        double rangeStart = 0, decodedDuration = 0, reportedProgress = 0;
        progress?.Report(0);
        var timeLimit = TimeSpan.FromMinutes(10);
        DissolveDetector? dissolves = null;
        if (includeDissolves)
        {
            dissolves = new(sensitivity);
            // The raw output carries no timestamps. Shift its mux clock back two samples so
            // the rounded sampling grid cannot advance reported EOF past the hard-cut stream.
            var graph = "[0:v:0]setpts=PTS-STARTPTS,split[hard][soft];[hard]" + cutFilter +
                ",metadata=mode=print:key=lavfi.scd.time:file='pipe\\:2':direct=1[cuts];[soft]" +
                $"fps={DissolveDetector.SampleRate}:round=up,trim=duration={duration}," +
                $"scale={DissolveDetector.Width}:{DissolveDetector.Height}:flags=area,format=rgb24,setpts=PTS-2[samples]";
            string[] arguments = [.. input, "-filter_complex_threads", "1", "-filter_complex", graph, "-progress", "pipe:2",
                "-map", "[cuts]", "-t", duration, "-fps_mode", "passthrough", "-f", "null", "-",
                "-map", "[samples]", "-fps_mode", "passthrough", "-avoid_negative_ts", "disabled",
                "-c:v", "rawvideo", "-threads", "1", "-f", "rawvideo", "pipe:1"];
            await Task.Run(() => ExternalProcess.ReadFramesAsync(executable, arguments, DissolveDetector.FrameBytes,
                timeLimit, cancellation, dissolves.AddFrame, ReadLine), cancellation).ConfigureAwait(false);
        }
        else
        {
            var filter = "setpts=PTS-STARTPTS," + cutFilter + ",metadata=mode=print:key=lavfi.scd.time:file=-:direct=1";
            string[] arguments = [.. input, "-map", "0:v:0", "-an", "-sn", "-dn", "-filter_threads", "1", "-vf", filter,
                "-t", duration, "-fps_mode", "passthrough", "-progress", "pipe:1", "-f", "null", "-"];
            await Task.Run(() => ExternalProcess.RunAsync(executable, arguments, null,
                timeLimit, cancellation, ReadLine), cancellation).ConfigureAwait(false);
        }
        cancellation.ThrowIfCancellationRequested();
        file.Refresh();
        if (!file.Exists || fileVersion != (file.Length, file.LastWriteTimeUtc))
            throw new IOException("The source file changed during scene detection. Open the editor again.");

        // Container duration sometimes includes a nonzero start timestamp or trailing audio.
        // Keep the last proposal within the video that was actually scanned.
        var rangeEnd = decodedDuration > 0 ? Math.Min(durationSeconds, decodedDuration) : durationSeconds;
        while (ranges.Count > 0 && rangeEnd - rangeStart < minimumSeconds)
        {
            rangeStart = ranges[^1].InSeconds;
            ranges.RemoveAt(ranges.Count - 1);
        }
        ranges.Add(new(rangeStart, rangeEnd));
        if (dissolves is not null)
        {
            var transitions = dissolves.Finish();
            if (ranges.Count > 1 || transitions.Count > 0)
                ranges = ExcludeTransitions(ranges, transitions, minimumSeconds, dissolves);
        }
        progress?.Report(1);
        return ranges.AsReadOnly();

        void ReadLine(string line)
        {
            if (TryReadNumber(line, CutPrefix, out var cut))
            {
                if (cut - rangeStart < minimumSeconds || durationSeconds - cut < minimumSeconds)
                    return;
                if (ranges.Count == MaximumScenes - 1)
                    throw new InvalidDataException($"More than {MaximumScenes} scenes found. Reduce sensitivity or increase minimum scene length.");
                ranges.Add(new(rangeStart, cut));
                rangeStart = cut;
            }
            else if (TryReadNumber(line, ProgressPrefix, out var microseconds))
            {
                decodedDuration = Math.Max(decodedDuration, microseconds / 1_000_000);
                var fraction = Math.Clamp(decodedDuration / durationSeconds, 0, .99);
                if (fraction <= reportedProgress)
                    return;
                reportedProgress = fraction;
                progress?.Report(fraction);
            }
        }
    }

    private static List<SceneRange> ExcludeTransitions(List<SceneRange> hardRanges, IReadOnlyList<SceneRange> transitions,
        double minimumSeconds, DissolveDetector detector)
    {
        var stableStart = detector.StableEdge(opening: true) ?? 0;
        var end = hardRanges[^1].OutSeconds;
        var stableEnd = detector.StableEdge(opening: false) ?? end;
        if (transitions.Count == 0 && stableStart == 0 && stableEnd == end) return hardRanges;

        var ranges = new List<SceneRange>();
        foreach (var hardRange in hardRanges)
        {
            var start = Math.Max(hardRange.InSeconds, stableStart);
            var finish = Math.Min(hardRange.OutSeconds, stableEnd);
            // A fast dissolve can also raise a hard-cut mark on a blended frame.
            // Exclude the whole dissolve even when a hard boundary falls inside it.
            foreach (var transition in transitions)
            {
                if (transition.OutSeconds <= start || transition.InSeconds >= finish) continue;
                Add(start, transition.InSeconds);
                start = transition.OutSeconds;
            }
            // Do not propose a completely black tail after a detected fade/transition.
            if (hardRange.OutSeconds < end || start == hardRange.InSeconds || detector.LastVisibleSeconds >= start)
                Add(start, finish);
        }
        return ranges;

        void Add(double start, double finish)
        {
            if (finish - start < minimumSeconds) return;
            if (ranges.Count == MaximumScenes)
                throw new InvalidDataException($"More than {MaximumScenes} scenes found. Reduce sensitivity or increase minimum scene length.");
            ranges.Add(new(start, finish));
        }
    }

    private static bool TryReadNumber(string line, string prefix, out double number)
    {
        number = 0;
        return line.StartsWith(prefix, StringComparison.Ordinal) &&
            double.TryParse(line.AsSpan(prefix.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out number) &&
            double.IsFinite(number);
    }
}
