using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed class CurveEditor : DrawnControl
{
    private readonly double[] _values = new double[ColorCurves.PointCount];
    private int _point = -1;
    internal event Action<int, double>? Edited;
    internal event Action? EditFinished;

    internal CurveEditor()
    {
        Height = 142;
        AutomationProperties.SetName(this, "Color curve graph");
        ToolTip.SetTip(this, "Drag a point vertically to change the output level. The sliders provide keyboard control.");
    }

    private Rect Area => new(12, 12, Math.Max(1, Bounds.Width-24), Math.Max(1, Bounds.Height-24));

    internal void Refresh(string channel, EffectDefinition effect)
    {
        for (var point = 0; point < _values.Length; point++)
            _values[point] = effect.Parameter(ColorCurves.Key(channel, point));
        InvalidateVisual();
    }

    private Point Position(int index) => new(Area.X + index*Area.Width/4, Area.Bottom - _values[index]*Area.Height);

    protected override void Draw(DrawingContext context)
    {
        var area = Area;
        var grid = new Pen(Ui.Brush(StudioColors.ControlBorder), 1);
        var line = new Pen(Ui.Brush(StudioColors.Accent), 2);
        context.DrawRectangle(Ui.Brush(StudioColors.Recessed), null, new Rect(Bounds.Size), 4, 4);
        for (var index = 0; index < _values.Length; index++)
        {
            var x = area.X+index*area.Width/4;
            var y = area.Y+index*area.Height/4;
            context.DrawLine(grid, new(x, area.Top), new(x, area.Bottom));
            context.DrawLine(grid, new(area.Left, y), new(area.Right, y));
        }
        context.DrawLine(grid, area.BottomLeft, area.TopRight);
        for (var index = 1; index < _values.Length; index++)
            context.DrawLine(line, Position(index - 1), Position(index));
        for (var index = 0; index < _values.Length; index++)
            context.DrawEllipse(Ui.Brush(index == _point ? StudioColors.Text : StudioColors.Accent), null, Position(index), 5, 5);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var position = e.GetPosition(this);
        var index = Math.Clamp((int)Math.Round((position.X-Area.X)*4/Area.Width), 0, _values.Length-1);
        var offset = position-Position(index);
        if (offset.X*offset.X+offset.Y*offset.Y > 400) return;
        _point = index;
        e.Pointer.Capture(this);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_point < 0) return;
        Edited?.Invoke(_point, Math.Clamp((Area.Bottom-e.GetPosition(this).Y)/Area.Height, 0, 1));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_point < 0) return;
        EndEdit();
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => EndEdit();

    private void EndEdit()
    {
        if (_point < 0) return;
        _point = -1;
        EditFinished?.Invoke();
        InvalidateVisual();
    }
}
