using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed class EffectGeometryPad(EffectKind kind, EffectGeometry initial, double aspect) : DrawnControl
{
    private int _handle = -1;
    internal EffectGeometry Value { get; private set; } = initial;
    internal event Action? Edited;

    private Rect Area
    {
        get
        {
            var width = Math.Min(Bounds.Width, Bounds.Height*aspect);
            var height = width/aspect;
            return new((Bounds.Width-width)/2, (Bounds.Height-height)/2, width, height);
        }
    }

    private Point Center => new(Area.X+Value.X*Area.Width, Area.Y+Value.Y*Area.Height);
    private double ShortSide => Math.Max(1, Math.Min(Area.Width, Area.Height));
    private double Angle => (Value.Rotation-.5)*Math.PI;
    private Vector Tangent => new(Math.Cos(Angle), Math.Sin(Angle));
    private Vector Normal => new(-Math.Sin(Angle), Math.Cos(Angle));
    private bool Band => kind == EffectKind.TiltShift;
    private double Space => ShortSide*Value.Size/2;
    private Point SizePoint => Band ? Center+Normal*Math.Max(18,Space) : Center+new Vector(Math.Max(18,Value.Size*Area.Width),0);
    private Point AnglePoint => Center+Tangent*Math.Max(25,ShortSide*.25);

    protected override void Draw(DrawingContext context)
    {
        using var clip = context.PushClip(Area);
        context.DrawRectangle(Brushes.Transparent, null, Area);
        var pen = new Pen(Ui.Brush(StudioColors.Accent), 2);
        var center = Center;
        if (Band)
        {
            var line = Tangent*(Area.Width+Area.Height);
            foreach (var side in new[] { -1d, 1d })
            {
                var at = center+Normal*(Space*side);
                context.DrawLine(pen, at-line, at+line);
            }
            context.DrawLine(pen, center, AnglePoint);
            context.DrawEllipse(pen.Brush, null, AnglePoint, 7, 7);
        }
        else context.DrawEllipse(null, pen, center, Area.Width*Value.Size, Area.Height*Value.Size);
        context.DrawEllipse(pen.Brush, null, center, 8, 8);
        context.DrawEllipse(pen.Brush, null, SizePoint, 7, 7);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var position = e.GetPosition(this);
        if (!Area.Contains(position)) return;
        var points = Band ? new[] { Center, SizePoint, AnglePoint } : [Center, SizePoint];
        _handle = 0;
        var closest = 16d*16;
        for (var index = 0; index < points.Length; index++)
        {
            var offset = points[index]-position;
            var distance = offset.X*offset.X+offset.Y*offset.Y;
            if (distance > closest) continue;
            closest = distance;
            _handle = index;
        }
        e.Pointer.Capture(this);
        if (closest == 16d*16) Move(position);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_handle < 0) return;
        Move(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _handle = -1;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _handle = -1;

    private void Move(Point point)
    {
        var delta = point-Center;
        var size = Band ? 2*Math.Abs(delta.X*Normal.X+delta.Y*Normal.Y)/ShortSide : Math.Abs(delta.X)/Math.Max(1,Area.Width);
        var angle = Math.IEEERemainder(Math.Atan2(delta.Y, delta.X), Math.PI)/Math.PI+.5;
        Value = _handle switch
        {
            1 => Value with { Size = Math.Clamp(size, 0, 1) },
            2 => Value with { Rotation = Math.Clamp(angle, 0, 1) },
            _ => Value with
            {
                X = Math.Clamp((point.X-Area.X)/Math.Max(1,Area.Width), 0, 1),
                Y = Math.Clamp((point.Y-Area.Y)/Math.Max(1,Area.Height), 0, 1)
            }
        };
        InvalidateVisual();
        Edited?.Invoke();
    }
}

internal sealed class EffectGeometryWindow : Window
{
    internal EffectGeometryWindow(EffectKind kind, EffectGeometry starting, Bitmap bitmap, Action blackout)
    {
        var effect = EffectCatalog.Get(kind).Name;
        Title = effect + " · Position on image";
        Width = 690; Height = 470; MinWidth = 480; MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var image = new Image { Source = bitmap, Stretch = Stretch.Uniform, IsHitTestVisible = false };
        var pad = new EffectGeometryPad(kind, starting, bitmap.PixelSize.Width/(double)bitmap.PixelSize.Height);
        AutomationProperties.SetName(pad, effect + " positioning handles");
        var readout = Ui.Text("", 12, StudioColors.Muted);
        void Refresh() => readout.Text = $"X {pad.Value.X:P0} · Y {pad.Value.Y:P0} · " +
            (kind == EffectKind.TiltShift ? $"Width {pad.Value.Size:P0} · {(pad.Value.Rotation-.5)*180:0}°" : $"Radius {pad.Value.Size:P0}");
        pad.Edited += Refresh;
        Refresh();
        var grid = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8, Margin = new Thickness(14) };
        Ui.Place(grid, Ui.Help(kind == EffectKind.TiltShift ? "Drag the center, one band edge or the rotation handle."
            : "Drag the center or the outer radius handle."), 0);
        Ui.Place(grid, new Panel { Background = Ui.Brush(StudioColors.Recessed), Children = { image, pad } }, 0, 1);
        var cancel = Ui.Button("Cancel", Close);
        cancel.IsCancel = true;
        Ui.Place(grid, Ui.Columns("*,Auto,Auto", readout, cancel, Ui.Button("Apply", () => Close((EffectGeometry?)pad.Value), "primary")), 0, 2);
        Content = grid;
        AddHandler(KeyUpEvent, (_, e) =>
        {
            if (e.Key != Key.F12 || e.KeyModifiers != KeyModifiers.None) return;
            blackout();
            e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }
}

public sealed partial class MainWindow
{
    private bool _placingEffect;

    private async Task PlaceEffect(EffectDefinition effect)
    {
        if (_placingEffect || !CanEdit() || !EffectGeometry.Supports(effect.Kind)) return;
        _placingEffect = true;
        var project = _engine.Project;
        var editRevision = _engine.PerformanceLockRevision;
        var geometry = EffectGeometry.From(effect);
        try
        {
            var input = await _preview.CaptureEffectInputAsync(effect.Id, default);
            if (_closing || !ReferenceEquals(project, _engine.Project) || !CanEdit(editRevision) ||
                !ReferenceEquals(effect, _engine.FindEffect(effect.Id))) return;
            using var bitmap = Ui.BitmapFromPixels(input);
            var window = new EffectGeometryWindow(effect.Kind, geometry, bitmap, () => _engine.Execute(new(ControlAction.Blackout)));
            if (await window.ShowToolDialog<EffectGeometry?>(this) is { } next && CanEdit(editRevision) && ReferenceEquals(project, _engine.Project))
                SetStatus(_engine.ApplyEffectGeometry(effect, geometry, next) ? "Effect position applied · Undo available" : "Effect position changed. Open the editor again.");
        }
        catch (Exception error) when (error is IOException or TimeoutException or InvalidOperationException) { SetStatus(error.Message); }
        finally { _placingEffect = false; }
    }
}
