using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Fluxelier.Desktop;

/// <summary>
/// A fault behind one button or in one drawing must not end a running show. It goes to the log and the status line instead. Only when
/// faults keep coming does the program close as before, so that the unattended mode can start it again.
/// </summary>
internal static class FaultGuard
{
    internal const int MostFaults = 30;
    private static readonly TimeSpan Period = TimeSpan.FromSeconds(10);
    private static readonly Queue<long> Recent = [];

    /// <summary>Tests want to see every fault.</summary>
    internal static bool Enabled { get; set; } = Program.SmokeReport is null;
    internal static event Action<Exception>? Kept;

    internal static void Watch(Dispatcher dispatcher)
    {
        dispatcher.UnhandledException += (_, fault) =>
        {
            if (!Enabled || fault.Exception is OutOfMemoryException || IsFlood()) return;
            fault.Handled = true;
            Report(fault.Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, fault) => AppLog.Write("Unobserved: " + fault.Exception);
    }

    private static bool IsFlood()
    {
        var now = Stopwatch.GetTimestamp();
        while (Recent.TryPeek(out var first) && Stopwatch.GetElapsedTime(first, now) > Period) Recent.Dequeue();
        Recent.Enqueue(now);
        return Recent.Count > MostFaults;
    }

    internal static void Report(Exception error)
    {
        AppLog.Write("Kept running after: " + error);
        Kept?.Invoke(error);
    }
}

/// <summary>A control that draws itself. One that fails stays empty and leaves the rest of the window alone.</summary>
internal abstract class DrawnControl : Control
{
    private bool _failed;

    public sealed override void Render(DrawingContext context)
    {
        try { Draw(context); }
        catch (Exception error) when (FaultGuard.Enabled)
        {
            if (_failed) return;
            _failed = true;
            FaultGuard.Report(error);
        }
    }

    protected abstract void Draw(DrawingContext context);
}
