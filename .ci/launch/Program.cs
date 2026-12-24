using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;
var folder = args[0]; var label = args[1];
string File(int i) => Path.Combine(folder, $"v{i}.mp4");
static string Stats(List<double> v) { v.Sort(); return $"Median {v[v.Count / 2]:F2} ms, max {v[^1]:F2} ms"; }
{
    List<double> stat = []; var t0 = Stopwatch.GetTimestamp();
    for (var i = 0; i < 400; i++) { var t = Stopwatch.GetTimestamp(); var f = new FileInfo(File(i % 8)); _ = f.Exists ? f.Length + f.LastWriteTimeUtc.Ticks : 0; stat.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); }
    Console.WriteLine($"@@ {label} Dateiabfrage: {Stats(stat)}");
}
var engine = new MixerEngine(); engine.SetResolution(MediaResolution.HD720);
while (engine.Project.Layers.Count < 8) engine.AddLayer();
var layers = engine.Project.Layers.Take(8).ToArray();
for (var i = 0; i < 8; i++) { engine.SetClip(layers[i].Id, 0, MediaImport.FromFile(File(i))); engine.SetClip(layers[i].Id, 1, MediaImport.FromFile(File((i + 1) % 8)));
    engine.SetClip(layers[i].Id, 2, new ClipDefinition { Kind = SourceKind.Video, Name = "Loop", Source = File(i), Playback = new(0, 2, ClipPlayMode.Loop, LoopFadeSeconds: .3) }); }
await using (var media = new MediaPool())
{
    engine.Changed += kind => { if (kind is ChangeKind.Playback or ChangeKind.PlaybackCompleted) media.Synchronize(engine.Project); };
    List<double> block = [], first = [], tick = [];
    for (var round = 0; round < 14; round++)
    {
        var t = Stopwatch.GetTimestamp(); engine.LaunchColumn(round & 1); var b = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        while (!layers.All(l => media.FrameFor(l.Id) is { Version: > 0 }) && Stopwatch.GetElapsedTime(t).TotalSeconds < 20) { media.CompletePlayback(engine); await Task.Delay(1); }
        if (round > 1) { block.Add(b); first.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); }
        await Task.Delay(300);
    }
    Console.WriteLine($"@@ {label} Spaltenwechsel 8 Videos: Bedien-Thread blockiert {Stats(block)}; alle ersten Bilder {Stats(first)}");
    engine.LaunchColumn(2);
    for (var i = 0; i < 240; i++) { var t = Stopwatch.GetTimestamp(); engine.AdvanceTransport(); media.CompletePlayback(engine); if (i > 60) tick.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); await Task.Delay(16); }
    Console.WriteLine($"@@ {label} Takt mit 8 Loops: {Stats(tick)}, Summe {tick.Sum() / (tick.Count * 16.0):P2} eines Threads; {string.Join("; ", layers.Take(2).Select(l => media.LoopStatus(l.Id)))}");
}
