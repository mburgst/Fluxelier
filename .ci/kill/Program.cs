using System.Diagnostics;
Console.WriteLine($"Prozesse: {Process.GetProcesses().Length}");
foreach (var tree in new[] { true, false, true, false })
{
    List<double> kill = [], exit = [];
    for (var i = 0; i < 20; i++)
    {
        var s = new ProcessStartInfo(args[0]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var a in "-hide_banner -loglevel error -nostdin -f lavfi -i testsrc2=size=1920x1080:rate=30 -f rawvideo -pix_fmt rgba pipe:1".Split(' ')) s.ArgumentList.Add(a);
        using var p = Process.Start(s)!; var b = new byte[1 << 20];
        for (var n = 0; n < 40; n++) p.StandardOutput.BaseStream.ReadExactly(b);
        var t = Stopwatch.GetTimestamp(); p.Kill(tree); kill.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
        p.WaitForExit(); exit.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
    }
    kill.Sort(); exit.Sort();
    Console.WriteLine($"@@ tree={tree}: Kill Median {kill[10]:F2} ms, max {kill[^1]:F2} ms; bis Prozessende Median {exit[10]:F2} ms, max {exit[^1]:F2} ms");
}
