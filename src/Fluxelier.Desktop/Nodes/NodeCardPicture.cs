using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

internal sealed partial class NodeCard
{
    private const double StaleAfter = 3000;
    private sealed record OutputChoice(Guid Id, string Name) { public override string ToString() => Name; }

    private readonly Image _picture = new() { Name = "NodeMonitorImage", Stretch = Stretch.Uniform };
    private readonly TextBlock _pictureNote = Ui.Help("");
    private readonly ComboBox _outputs = new() { Name = "NodeMonitorOutput", HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
    private readonly TextBlock _numbers = Ui.Help("");
    private readonly Border _details = new() { Background = Ui.Brush(StudioColors.Recessed), CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 8), IsVisible = false };
    private readonly Queue<(double Fps, double Milliseconds)> _history = [];
    private Bitmap? _bitmap;
    private NodeMonitorClient? _channel;
    private bool _fetching, _wanted = true, _small;
    private long _generation;
    private double _received, _nextPicture, _nextSample;
    private Guid _pictureLayout;
    private string _refusal = "";

    /// <summary>The picture comes as soon as the node allows it. This only turns it off here.</summary>
    internal bool ShowsPicture
    {
        get => _wanted;
        set
        {
            if (_wanted == value) return;
            _wanted = value;
            _refusal = "";
            _nextPicture = 0;
            ReleasePicture();
            Refresh();
        }
    }

    internal bool SmallPicture
    {
        get => _small;
        set
        {
            _small = value;
            ClearPicture();
        }
    }

    internal bool ShowsDetails
    {
        get => _details.IsVisible;
        set
        {
            _details.IsVisible = value;
            Refresh();
        }
    }

    private bool MayShow => Client.Connected && Client.State.Monitor is { Version: 1, Enabled: true };
    private Guid? OutputId => (_outputs.SelectedItem as OutputChoice)?.Id;

    private Control BuildPicture()
    {
        (_pictureNote.TextAlignment, _pictureNote.VerticalAlignment, _pictureNote.HorizontalAlignment) = (TextAlignment.Center, VerticalAlignment.Center, HorizontalAlignment.Center);
        _pictureNote.Margin = new Thickness(10);
        AutomationProperties.SetName(_outputs, "Output in the picture");
        _outputs.SelectionChanged += (_, _) =>
        {
            ClearPicture();
            _history.Clear();
        };
        var frame = new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(3), ClipToBounds = true, Width = 208, Height = 117, Child = new Panel { Children = { _picture, _pictureNote } } };
        var side = Ui.Stack(frame, _outputs);
        side.Width = 208;
        side.VerticalAlignment = VerticalAlignment.Top;
        return side;
    }

    private Control BuildDetails()
    {
        _details.Child = _numbers;
        return _details;
    }

    private void ClearPicture()
    {
        _generation++;
        _picture.Source = null;
        _bitmap?.Dispose();
        _bitmap = null;
        _received = 0;
    }

    private void ReleasePicture()
    {
        _channel?.Dispose();
        _channel = null;
        ClearPicture();
    }

    /// <summary>Called several times a second: the condition of the node, the age of its picture and the numbers.</summary>
    internal void Refresh()
    {
        if (_released) return;
        var (state, now) = (Client.State, Client.ClockNowMs);
        var condition = NodeMonitoring.Condition(state, Client.Connected, Client.StatusAgeMs);
        (_condition.Text, var color) = Describe(condition);
        _condition.Foreground = _dot.Background = Ui.Brush(color);
        ShowOutputs(state.Health?.Outputs ?? []);
        if (_pictureLayout != state.Layout)
        {
            _pictureLayout = state.Layout;
            ClearPicture();
            _history.Clear();
        }
        if (!MayShow && (_bitmap is not null || _channel is not null)) ReleasePicture();
        var output = state.Health?.Outputs.FirstOrDefault(entry => entry.Id == OutputId);
        if (now >= _nextSample && Client.Connected && Client.StatusAgeMs <= StaleAfter && output is not null)
        {
            _nextSample = now + 1000;
            _history.Enqueue((output.Fps, output.CpuP95Ms));
            while (_history.Count > 60) _history.Dequeue();
        }
        var old = _bitmap is not null && (now - _received > StaleAfter || !Client.Connected || Client.StatusAgeMs > StaleAfter);
        _picture.Opacity = old ? .3 : 1;
        _pictureNote.IsVisible = _bitmap is null || old;
        _pictureNote.Text = old ? "Old picture" : !_wanted ? "The picture is turned off here." : state.Monitor is not { Version: 1 } ? "This node is too old to share its picture."
            : !MayShow ? "It does not share its picture. That is turned on there, under “This computer”." : output is null ? "No output open" : _refusal.Length > 0 ? _refusal : "Waiting for the picture…";
        if (_details.IsVisible) _numbers.Text = Numbers(state, output);
        if (_wanted && MayShow && OutputId is { } id && _window.ShowsCards && !_fetching && now >= _nextPicture) _ = Fetch(id);
    }

    private void ShowOutputs(NodeRenderStatus[] outputs)
    {
        if (_outputs.ItemsSource is OutputChoice[] known && known.Select(choice => (choice.Id, choice.Name)).SequenceEqual(outputs.Select(output => (output.Id, output.Name)))) return;
        var selected = OutputId;
        _outputs.ItemsSource = outputs.Select(output => new OutputChoice(output.Id, output.Name)).ToArray();
        _outputs.SelectedIndex = Math.Max(outputs.Length > 0 ? 0 : -1, Array.FindIndex(outputs, output => output.Id == selected));
        _outputs.IsVisible = outputs.Length > 1;
    }

    private static (string Text, string Color) Describe(NodeCondition condition) => condition switch
    {
        NodeCondition.Running => ("Running", StudioColors.Live),
        NodeCondition.Blackout => ("Blackout", StudioColors.Pending),
        NodeCondition.Slow => ("Below 20 fps", StudioColors.Pending),
        NodeCondition.MediaTime => ("Media out of step", StudioColors.Pending),
        NodeCondition.NoOutput => ("No output open", StudioColors.Pending),
        NodeCondition.Stalled => ("Picture stands still", StudioColors.Danger),
        NodeCondition.Error => ("Error", StudioColors.Danger),
        NodeCondition.NoAnswer => ("No answer", StudioColors.Danger),
        _ => ("Offline", StudioColors.Danger)
    };

    private string Numbers(NodeState state, NodeRenderStatus? output)
    {
        var lines = new List<string> { $"Last answer {Client.StatusAgeMs / 1000:0.0} s ago" + (Client.LastRequestMs is { } answer ? $", after {answer:0} ms" : "") };
        if (output is not null) lines.Add($"{output.Name}: {output.Width} × {output.Height}, {output.Fps:0.0} fps, last picture {output.FrameAgeMs / 1000:0.0} s ago, {output.EffectPasses} effect passes. A picture takes {output.CpuMedianMs:0.0} ms of work, 95 % stay below {output.CpuP95Ms:0.0} ms");
        if (_history.Count > 1) lines.Add($"Last {_history.Count} s: {_history.Min(entry => entry.Fps):0} to {_history.Max(entry => entry.Fps):0} fps, at most {_history.Max(entry => entry.Milliseconds):0.0} ms of work");
        foreach (var decoder in state.Health?.Decoders ?? [])
            lines.Add($"{decoder.Layer} · {decoder.Clip}: " + (decoder.Error ?? $"{(decoder.Ended ? "ended" : decoder.Paused ? "paused" : "running")}, {decoder.Frames} pictures read, {decoder.PipeWaitMs:0.0} ms wait"));
        if (!IsPresentation) lines.Add($"Launch grid {state.Quantization}, {state.Queued} queued");
        lines.Add($"Videos at most {state.MediaQuality}");
        lines.Add(state.Timing is not { Version: 1 } ? "Clock: this node cannot start at a set time" : Client.ClockEstimate is not { } clock ? "Clock: not compared yet"
            : $"Clock: {(clock.Usable(Client.ClockNowMs) ? "compared" : "compared too long ago")}, {clock.OffsetMs:+0.0;-0.0;0.0} ms off, sure to {clock.UncertaintyAt(Client.ClockNowMs):0.0} ms");
        lines.Add(state.MediaTime is not { Version: 1 } ? "Media time: this node cannot keep step" : state.MediaTime.Run is not { } run ? "Media time: its own"
            : $"Media time: {run.Phase}, {run.Seconds:0.00} s, rate {run.Rate:0.0000}, {run.PhaseErrorSeconds * 1000:+0.0;-0.0;0.0} ms off" +
              (run.FrameErrorSeconds is { } gap ? $", picture {gap * 1000:+0.0;-0.0;0.0} ms off" : "") + $", {run.Corrections} corrections. {run.Detail}");
        return string.Join('\n', lines);
    }

    private async Task Fetch(Guid output)
    {
        _fetching = true;
        var (generation, small) = (_generation, _small);
        try
        {
            _channel ??= await Client.OpenMonitorAsync(_window.Stopping);
            if (_released || generation != _generation) return;
            var reply = await _channel.PollAsync(output, small ? 160 : 320, small ? 90 : 180, _window.Stopping);
            if (_released || generation != _generation) return;
            _refusal = reply.Accepted ? "" : reply.Error ?? "The picture is not available.";
            if (!reply.Accepted) { ClearPicture(); return; }
            var bitmap = ToBitmap(reply.Frame!);
            var previous = _bitmap;
            _picture.Source = _bitmap = bitmap;
            previous?.Dispose();
            _received = Client.ClockNowMs;
        }
        catch (Exception)
        {
            if (_released) return;
            // The picture has a connection of its own. Control goes on without it, and the next try comes later.
            if (generation == _generation) ReleasePicture();
            _refusal = "The picture is interrupted.";
            _nextPicture = Client.ClockNowMs + 4000;
        }
        finally
        {
            _fetching = false;
            _nextPicture = Math.Max(_nextPicture, Client.ClockNowMs + (small ? 1000 : 500));
            if (_released || !_wanted) ReleasePicture();
        }
    }

    private static unsafe Bitmap ToBitmap(NodeMonitorFrame frame)
    {
        var (count, rgb) = (frame.Width * frame.Height, frame.Rgb);
        var rgba = new byte[count * 4];
        for (int pixel = 0, from = 0, to = 0; pixel < count; pixel++, from += 3, to += 4)
            (rgba[to], rgba[to + 1], rgba[to + 2], rgba[to + 3]) = (rgb[from], rgb[from + 1], rgb[from + 2], 255);
        fixed (byte* data = rgba)
            return new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Opaque, (IntPtr)data, new PixelSize(frame.Width, frame.Height), new Vector(96, 96), frame.Width * 4);
    }
}
