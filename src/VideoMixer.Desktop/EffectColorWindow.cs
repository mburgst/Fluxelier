using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed class EffectColorWindow : Window
{
    internal TextBox Hex { get; } = new() { MaxLength = 32, MinHeight = 40 };
    internal Button ApplyButton { get; }
    internal Image SnapshotImage { get; } = new() { Stretch = Stretch.Uniform, Cursor = new Cursor(StandardCursorType.Cross), Height = 250 };
    internal ThumbnailPixels? Snapshot { get; private set; }
    internal RgbColor Draft { get; private set; }
    private readonly NumericUpDown[] _rgb = Enumerable.Range(0,3).Select(_ => new NumericUpDown { Minimum = 0,Maximum = 255,Increment = 1,FormatString = "0",MinHeight = 40 }).ToArray();
    private readonly Border _swatch = new() { Width = 56,Height = 40,CornerRadius = new CornerRadius(6),BorderThickness = new Thickness(1),BorderBrush = Ui.Brush(StudioColors.Muted) };
    private readonly TextBlock _status = Ui.Help("Reading the input to this effect…"), _validation = Ui.Help("");
    private readonly Button _captureButton;
    private readonly Func<CancellationToken,Task<ThumbnailPixels>> _capture;
    private readonly CancellationTokenSource _stop = new();
    private Bitmap? _bitmap;
    private bool _updating, _closed;
    private Task _captureTask = Task.CompletedTask;

    public EffectColorWindow(string label,RgbColor initial,Func<CancellationToken,Task<ThumbnailPixels>> capture)
    {
        _capture = capture; Draft = initial;
        Title = "Fluxelier · " + label; Width = 680; Height = 700; MinWidth = 520; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ApplyButton = Ui.Button("Apply color",() => { if (RgbColor.TryParse(Hex.Text,out var color)) Close((RgbColor?)color); },"primary");
        ApplyButton.MinHeight = 40;
        var cancel = Ui.Button("Cancel",() => Close()); cancel.MinHeight = 40; cancel.IsCancel = true;
        _captureButton = Ui.Button("Refresh snapshot",() => _captureTask = Capture());
        Hex.TextChanged += (_,_) => {
            if (_updating) return;
            var valid = RgbColor.TryParse(Hex.Text,out var color); ApplyButton.IsEnabled = valid;
            _validation.Text = valid ? "" : "Enter #RRGGBB or #RGB.";
            if (valid) ShowColor(color,false);
        };
        foreach (var field in _rgb) field.ValueChanged += (_,_) => {
            if (_updating) return;
            if (_rgb.All(n => n.Value is >= 0 and <= 255)) ShowColor(new((byte)_rgb[0].Value!,(byte)_rgb[1].Value!,(byte)_rgb[2].Value!));
            else { ApplyButton.IsEnabled = false; _validation.Text = "Enter red, green and blue values from 0 to 255."; }
        };
        var palette = new Grid { ColumnDefinitions = new("*,*,*,*,*,*,*,*"),ColumnSpacing = 6 };
        var colors = new[] { "#00FF00","#0000FF","#FF0000","#00FFFF","#FF00FF","#FFFF00","#FFFFFF","#000000" };
        for (var i=0;i<colors.Length;i++)
        {
            RgbColor.TryParse(colors[i],out var color);
            var button = Ui.Button("",() => ShowColor(color)); button.MinHeight = 36; button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Background = Ui.Brush(color.Hex); ToolTip.SetTip(button,color.Hex);
            Avalonia.Automation.AutomationProperties.SetName(button,label+" "+color.Hex); Ui.Place(palette,button,i);
        }
        SnapshotImage.PointerPressed += (_,e) => {
            if (e.Pointer.Type == PointerType.Touch || e.GetCurrentPoint(SnapshotImage).Properties.IsLeftButtonPressed)
            { Pick(e.GetPosition(SnapshotImage)); e.Handled = true; }
        };
        var content = Ui.Stack(Ui.Text(label,22,bold:true),
            Ui.Help("Click or tap a color in the snapshot of this effect's input. Playback continues."),
            Ui.Card(Ui.Stack(SnapshotImage,Ui.Columns("*,Auto",_status,_captureButton)),12),
            Ui.Field("HEX COLOR",Ui.Columns("*,Auto",Hex,_swatch)),
            Ui.Columns("*,*,*",Ui.Field("RED",_rgb[0]),Ui.Field("GREEN",_rgb[1]),Ui.Field("BLUE",_rgb[2])),palette,_validation);
        var root = new Grid { RowDefinitions = new("*,Auto"),RowSpacing = 16,Margin = new Thickness(24) };
        Ui.Place(root,new ScrollViewer { Content = content,AllowAutoHide = false,HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },0);
        Ui.Place(root,Ui.Columns("*,Auto,Auto",Ui.Text("This effect · one undo step",11,StudioColors.Muted),cancel,ApplyButton),0,1); Content = root;
        ShowColor(initial);
        Opened += (_,_) => _captureTask = Capture();
        Closed += (_,_) => { _closed = true; _stop.Cancel(); SnapshotImage.Source = null; _bitmap?.Dispose(); _bitmap = null; Snapshot = null;
            _ = _captureTask.ContinueWith(_ => _stop.Dispose(),TaskScheduler.Default); };
    }
    private void ShowColor(RgbColor color,bool updateHex = true)
    {
        _updating = true;
        try { Draft = color; if (updateHex) Hex.Text = color.Hex; _rgb[0].Value = color.Red; _rgb[1].Value = color.Green; _rgb[2].Value = color.Blue;
            _swatch.Background = Ui.Brush(color.Hex); ApplyButton.IsEnabled = true; _validation.Text = ""; }
        finally { _updating = false; }
    }
    private async Task Capture()
    {
        if (!_captureButton.IsEnabled || _closed) return;
        _captureButton.IsEnabled = false; _status.Text = "Reading effect input…";
        try
        {
            var pixels = await _capture(_stop.Token); if (_closed) return;
            var bitmap = Ui.BitmapFromPixels(pixels); SnapshotImage.Source = bitmap; _bitmap?.Dispose(); _bitmap = bitmap; Snapshot = pixels;
            _status.Text = "Frozen input · click to sample";
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException)
        {
            if (!_closed) { SnapshotImage.Source = null; _bitmap?.Dispose(); _bitmap = null; Snapshot = null; _status.Text = error.Message; }
        }
        finally { if (!_closed) _captureButton.IsEnabled = true; }
    }
    internal bool Pick(Point point)
    {
        if (Snapshot is not { } pixels) return false;
        var scale = Math.Min(SnapshotImage.Bounds.Width/pixels.Width,SnapshotImage.Bounds.Height/pixels.Height);
        if (scale <= 0) return false;
        var x = (point.X-(SnapshotImage.Bounds.Width-pixels.Width*scale)*.5)/scale;
        var y = (point.Y-(SnapshotImage.Bounds.Height-pixels.Height*scale)*.5)/scale;
        if (x < 0 || y < 0 || x >= pixels.Width || y >= pixels.Height) return false;
        if (!ColorSampling.TryRead(pixels,(int)x,(int)y,out var color)) { _status.Text = "Choose a visible pixel with enough opacity."; return false; }
        ShowColor(color); _status.Text = "Sampled "+color.Hex+" · Apply to keep"; return true;
    }
}

public sealed partial class MainWindow
{
    private bool _editingEffectColor;
    private async Task EditEffectColor(Guid effectId, EffectColorSlot slot)
    {
        if (_editingEffectColor || !CanEdit() || _engine.FindEffect(effectId) is not { } effect) return;
        var label = (effect.Kind, slot) switch
        {
            (EffectKind.ChromaKey, EffectColorSlot.Source) => "Key color",
            (EffectKind.ColorReplace, EffectColorSlot.Source) => "Source color",
            (EffectKind.ColorReplace, EffectColorSlot.Replacement) => "Replacement color",
            _ => null
        };
        if (label is null) return;
        var editRevision = _engine.PerformanceLockRevision;
        var project = _engine.Project; _editingEffectColor = true;
        bool IsCurrent() => ReferenceEquals(project,_engine.Project) && ReferenceEquals(effect,_engine.FindEffect(effectId));
        try
        {
            var dialog = new EffectColorWindow(label,RgbColor.FromEffect(effect,slot),cancellation =>
                IsCurrent()
                ? _preview.CaptureEffectInputAsync(effectId,cancellation)
                : Task.FromException<ThumbnailPixels>(new InvalidOperationException("The effect or session has changed.")));
            if (await dialog.ShowToolDialog<RgbColor?>(this) is { } color && CanEdit(editRevision))
            {
                var applied = IsCurrent() && (effect.Kind == EffectKind.ChromaKey
                    ? _engine.SetChromaColor(effectId,color)
                    : _engine.SetColorReplaceColor(effectId,slot,color));
                SetStatus(applied ? label+" · "+color.Hex+" · Undo available" : "Effect is no longer available; nothing changed.");
            }
        }
        finally { _editingEffectColor = false; }
    }
}
