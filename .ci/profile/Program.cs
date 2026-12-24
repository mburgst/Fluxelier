using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;
var top = int.Parse(args[1]);
using var log = new TraceLog(TraceLog.CreateFromEventPipeDataFile(args[0]));
var seconds = log.SessionDuration.TotalSeconds;
Dictionary<string, double> types = [], owners = [], paths = [], self = [], inclusive = [];
double bytes = 0, samples = 0; int gcs = 0;
foreach (var e in log.Events)
{
    if (e is GCStartTraceData) { gcs++; continue; }
    if (e is GCAllocationTickTraceData a)
    {
        bytes += a.AllocationAmount64; Add(types, a.TypeName, a.AllocationAmount64);
        var frames = Frames(a.CallStack());
        var app = frames.Where(IsApp).Take(3).ToArray();
        Add(owners, app.FirstOrDefault() ?? "(ohne App) " + string.Join(" < ", frames.Where(f => !f.StartsWith("?")).Take(4)), a.AllocationAmount64);
        Add(paths, a.TypeName + " <- " + string.Join(" < ", app.Length > 0 ? app : frames.Take(5)), a.AllocationAmount64);
    }
    else if (e.ProviderName == "Microsoft-DotNETCore-SampleProfiler")
    {
        var frames = Frames(e.CallStack());
        if (frames.Count == 0) continue;
        samples++;
        var app = frames.Where(IsApp).Distinct().ToArray();
        if (app.Length == 0) continue;
        Add(self, app[0] + "  [" + frames[0] + "]", 1);
        foreach (var f in app) Add(inclusive, f, 1);
    }
}
Console.WriteLine($"Dauer {seconds:F1} s, {bytes / 1e6 / seconds:F2} MB/s, GCs {gcs}, Samples {samples}");
Print("Typen", types, bytes); Print("App-Methode (Allokation)", owners, bytes); Print("Pfad", paths, bytes);
Print("CPU/Wartezeit, oberste App-Methode [Blatt]", self, samples); Print("CPU/Wartezeit inklusive", inclusive, samples);
static bool IsApp(string f) => f.Contains("Fluxelier");
static List<string> Frames(TraceCallStack? s) { var l = new List<string>(); for (; s is not null; s = s.Caller) { var m = s.CodeAddress.FullMethodName; l.Add(string.IsNullOrEmpty(m) ? "?" + s.CodeAddress.ModuleName : Short(m)); } return l; }
static string Short(string m) { var i = m.IndexOf('('); return (i < 0 ? m : m[..i]).Replace("Fluxelier.Desktop.", "Fluxelier.D."); }
static void Add(Dictionary<string, double> d, string k, double v) => d[k] = d.GetValueOrDefault(k) + v;
void Print(string title, Dictionary<string, double> d, double total) { if (d.Count == 0) return; Console.WriteLine($"-- {title}"); foreach (var p in d.OrderByDescending(p => p.Value).Take(top)) Console.WriteLine($"{p.Value / total,6:P1} {(total == bytes ? $"{p.Value / 1024 / seconds,9:F1} KB/s" : "")} {p.Key}"); }
