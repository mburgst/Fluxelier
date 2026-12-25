using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;

var folder = args[0];
var label = args[1];
var resolution = Enum.Parse<MediaResolution>(args[2]);
string Video(int i) => Path.Combine(folder, $"v{i}.mp4");
static string Stats(List<double> v)
{
    if (v.Count == 0) return "none";
    v.Sort();
    return $"median {v[v.Count / 2]:F1}, p95 {v[(int)(v.Count * .95)]:F1}, max {v[^1]:F1} ms (n={v.Count})";
}

// Latency of the shared pool, measured from outside of it.
List<double> pool = [];
var stop = false;
var probe = new Thread(() =>
{
    while (!Volatile.Read(ref stop))
    {
        var t = Stopwatch.GetTimestamp();
        using var done = new ManualResetEventSlim();
        ThreadPool.QueueUserWorkItem(_ => done.Set());
        done.Wait();
        lock (pool) pool.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
        Thread.Sleep(10);
    }
}) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
probe.Start();
string Pool() { lock (pool) { var text = Stats([.. pool]); pool.Clear(); return $"pool latency {text}, threads {ThreadPool.ThreadCount}"; } }

foreach (var scenario in new[] { "whole", "trimmed", "beat" })
{
    var engine = new MixerEngine();
    engine.SetResolution(resolution);
    engine.SetTempo(120);
    while (engine.Project.Layers.Count < 8) engine.AddLayer();
    var layers = engine.Project.Layers.Take(8).ToArray();
    var playback = scenario switch
    {
        "trimmed" => new ClipPlayback(.5, 2.5),
        "beat" => new ClipPlayback(.5, 2.5, LoopBeats: 4),
        _ => ClipPlayback.Default
    };
    for (var i = 0; i < 8; i++)
        for (var slot = 0; slot < 2; slot++)
            engine.SetClip(layers[i].Id, slot, MediaImport.FromFile(Video((i + slot) % 8)) with { Playback = playback });
    var media = new MediaPool();
    engine.Changed += kind => { if (kind is ChangeKind.Playback or ChangeKind.PlaybackCompleted) media.Synchronize(engine.Project); };
    List<double> first = [], gaps = [], late = [];
    Pool();
    var versions = new long[8]; var seen = new double[8]; var laps = new long[8];
    for (var round = 0; round < 8; round++)
    {
        var start = Stopwatch.GetTimestamp();
        engine.LaunchColumn(round & 1);
        var ready = new bool[8];
        Array.Clear(seen); Array.Clear(versions); Array.Clear(laps);
        var baseLaps = layers.Select(l => media.LoopCount(l.Id)).ToArray();
        var length = round < 5 ? 1.2 : 9.0;
        for (double now = 0; now < length; now = Stopwatch.GetElapsedTime(start).TotalSeconds)
        {
            engine.AdvanceTransport();
            media.CompletePlayback(engine);
            now = Stopwatch.GetElapsedTime(start).TotalSeconds;
            for (var i = 0; i < 8; i++)
            {
                var version = media.FrameFor(layers[i].Id)?.Version ?? 0;
                if (version > 0 && !ready[i]) { ready[i] = true; if (round > 0) first.Add(now * 1000); seen[i] = now; versions[i] = version; }
                else if (version != versions[i] && version > 0)
                {
                    if (round >= 5) gaps.Add((now - seen[i]) * 1000);
                    seen[i] = now; versions[i] = version;
                }
                var lap = media.LoopCount(layers[i].Id) - baseLaps[i];
                if (scenario == "beat" && round >= 5 && lap > laps[i]) { laps[i] = lap; late.Add((now - lap * 2) * 1000); }
            }
            Thread.Sleep(4);
        }
    }
    Console.WriteLine($"@@ {label} {resolution} {scenario}: first images {Stats(first)}; image gaps {Stats(gaps)}, over 100 ms: {gaps.Count(g => g > 100)}, over 300 ms: {gaps.Count(g => g > 300)}" +
        (scenario == "beat" ? $"; beat change late {Stats(late)}" : "") + $"; {Pool()}; errors {layers.Count(l => media.ErrorFor(l.Id) is not null)}");
    engine.StopAll();
    media.DisposeAsync().AsTask().Wait();
}
Volatile.Write(ref stop, true);
