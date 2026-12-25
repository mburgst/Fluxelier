using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Fluxelier.Desktop.Rendering;

namespace Fluxelier.Desktop;

internal sealed class ProgramScopesWindow : Window
{
    private const int SampleWidth = 160, Levels = 128;
    private readonly MixerSurface _source;
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly ComboBox _mode = new() { ItemsSource = new[] { "Luma waveform", "RGB parade" }, SelectedIndex = 0, MinHeight = 40 };
    private readonly TextBlock _status = Ui.Help("Waiting for Program…");
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly CancellationTokenSource _stop = new();
    private WriteableBitmap? _bitmap;
    private bool _sampling;

    internal ProgramScopesWindow(MixerSurface source, Action blackout)
    {
        _source = source;
        Title = "Program scopes";
        Width = 580; Height = 380; MinWidth = 380; MinHeight = 270;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8, Margin = new Thickness(14) };
        AutomationProperties.SetName(_mode, "Scope mode");
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        Ui.Place(layout, Ui.Columns("Auto,*,Auto", _mode, Ui.Text("Program · 8-bit SDR", 12, StudioColors.Muted), close), 0);
        var plot = Ui.Columns("34,*", Scale(), new Border { Background = Ui.Brush(StudioColors.Recessed), Child = _image });
        // Columns centers its content. The scale has to cover the full height of the plot.
        foreach (var part in plot.Children) part.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
        Ui.Place(layout, plot, 0, 1);
        _status.Text = "Waiting for Program…";
        Ui.Place(layout, _status, 0, 2);
        Content = layout;
        AddHandler(KeyUpEvent, (_, e) =>
        {
            if (e.Key != Key.F12 || e.KeyModifiers != KeyModifiers.None) return;
            blackout();
            e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        Opened += (_, _) => { _timer.Start(); _ = Sample(); };
        _timer.Tick += (_, _) => _ = Sample();
        Closed += (_, _) =>
        {
            _timer.Stop();
            _stop.Cancel();
            _image.Source = null;
            _bitmap?.Dispose();
            if (!_sampling) _stop.Dispose();
        };
    }

    private static Grid Scale()
    {
        var marks = new Grid { RowDefinitions = new("*,*,*,*") };
        for (var index = 0; index < 4; index++)
        {
            var label = Ui.Text(new[] { "255", "192", "128", "64" }[index], 11, StudioColors.Muted);
            label.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
            Ui.Place(marks, label, 0, index);
        }
        var zero = Ui.Text("0", 11, StudioColors.Muted);
        zero.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom;
        Ui.Place(marks, zero, 0, 3);
        return marks;
    }

    private async Task Sample()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            var token = _stop.Token;
            var frame = await _source.CaptureOutputAsync(SampleWidth, 90, token);
            var parade = _mode.SelectedIndex == 1;
            var pixels = await Task.Run(() => Plot(frame, parade), token);
            if (token.IsCancellationRequested || parade != (_mode.SelectedIndex == 1)) return;
            UpdateBitmap(pixels, parade ? SampleWidth*3 : SampleWidth);
            _status.Text = "Program preview · 160 × 90 sample · up to 2 fps";
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or InvalidOperationException)
        {
            if (!_stop.IsCancellationRequested)
            {
                _image.Source = null;
                _status.Text = "Program sample unavailable";
            }
        }
        finally
        {
            _sampling = false;
            if (_stop.IsCancellationRequested) _stop.Dispose();
        }
    }

    internal static byte[] Plot(OutputMonitorPixels frame, bool parade)
    {
        var width = frame.Width*(parade ? 3 : 1);
        var counts = new int[width*Levels];
        for (var y = 0; y < frame.Height; y++)
            for (var x = 0; x < frame.Width; x++)
            {
                var src = (y*frame.Width+x)*3;
                if (parade)
                {
                    for (var channel = 0; channel < 3; channel++)
                        counts[(Levels-1-frame.Rgb[src+channel]/2)*width+x+channel*frame.Width]++;
                }
                else
                {
                    var luma = (54*frame.Rgb[src]+183*frame.Rgb[src+1]+19*frame.Rgb[src+2]+128)>>8;
                    counts[(Levels-1-luma/2)*width+x]++;
                }
            }
        var pixels = new byte[counts.Length*4];
        for (var index = 0; index < counts.Length; index++)
        {
            var x = index%width;
            var y = index/width;
            var grid = y%32 == 0 || y == Levels-1 || parade && x%frame.Width == 0 ? 31 : 9;
            var intensity = counts[index] > 0 ? Math.Min(238, 32 + 28*Math.Sqrt(counts[index])) : 0;
            for (var channel = 0; channel < 3; channel++)
                pixels[index*4+channel] = (byte)Math.Min(255, grid + (parade && x/frame.Width != channel ? intensity*.16 : intensity));
            pixels[index*4+3] = 255;
        }
        return pixels;
    }

    private unsafe void UpdateBitmap(byte[] pixels, int width)
    {
        if (_bitmap?.PixelSize.Width != width)
        {
            _image.Source = null;
            _bitmap?.Dispose();
            _bitmap = new(new PixelSize(width, Levels), new(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        }
        using (var buffer = _bitmap!.Lock())
            for (var row = 0; row < Levels; row++)
                pixels.AsSpan(row*width*4, width*4).CopyTo(new Span<byte>((byte*)buffer.Address + row*buffer.RowBytes, width*4));
        _image.Source = _bitmap;
        _image.InvalidateVisual();
    }
}

public sealed partial class MainWindow
{
    private ProgramScopesWindow? _programScopes;

    private void OpenProgramScopes()
    {
        if (_programScopes is not null) { _programScopes.Activate(); return; }
        var window = new ProgramScopesWindow(_preview, () => _engine.Execute(new(Fluxelier.Core.ControlAction.Blackout)));
        window.Closed += (_, _) => _programScopes = null;
        _programScopes = window;
        window.ShowTool(this);
    }
}
