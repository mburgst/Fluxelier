using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;

namespace VideoMixer.Desktop;

internal sealed class BenchmarkCompositorTargets
{
    private readonly TargetMark[] _marks = new TargetMark[16384];
    private int _written;
    internal bool SampleLimitReached => Volatile.Read(ref _written) > _marks.Length;
    internal struct TargetMark
    {
        internal int Output, Thread;
        internal long At;
    }

    internal Control Mark(Control content, int output)
    {
        var host = new Border { Child = content };
        CompositionCustomVisual? marker = null;
        host.AttachedToVisualTree += (_, _) =>
        {
            if (ElementComposition.GetElementVisual(host) is not { } visual) return;
            marker = visual.Compositor.CreateCustomVisual(new Marker(this, output));
            marker.Size = new(host.Bounds.Width, host.Bounds.Height);
            ElementComposition.SetElementChildVisual(host, marker);
        };
        host.SizeChanged += (_, change) =>
        {
            if (marker is not null) marker.Size = new(change.NewSize.Width, change.NewSize.Height);
        };
        host.DetachedFromVisualTree += (_, _) =>
        {
            ElementComposition.SetElementChildVisual(host, null);
            marker = null;
        };
        return host;
    }

    internal TargetMark[] Read()
    {
        var count = Math.Min(Volatile.Read(ref _written), _marks.Length);
        var marks = new List<TargetMark>(count);
        for (var index = 0; index < count; index++)
            if (Volatile.Read(ref _marks[index].At) > 0) marks.Add(_marks[index]);
        marks.Sort(static (left, right) => left.At.CompareTo(right.At));
        return marks.ToArray();
    }

    private sealed class Marker(BenchmarkCompositorTargets owner, int output) : CompositionCustomVisualHandler
    {
        public override void OnRender(ImmediateDrawingContext drawingContext)
        {
            var at = Stopwatch.GetTimestamp();
            var index = Interlocked.Increment(ref owner._written) - 1;
            if (index >= owner._marks.Length) return;
            ref var mark = ref owner._marks[index];
            mark.Output = output;
            mark.Thread = Environment.CurrentManagedThreadId;
            Volatile.Write(ref mark.At, at);
        }
    }
}
