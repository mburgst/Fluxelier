using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed class OutputPolygonPad : DrawnControl
{
    private int _dragIndex = -1;
    internal double Aspect { get; set; } = 16d/9;
    internal OutputQuad Quad { get; set; } = new();
    internal ImmutableArray<OutputPoint> Points { get; private set; } = [];
    internal event Action? Edited;

    internal OutputPolygonPad() => AutomationProperties.SetName(this, "Output polygon vertices");

    private Rect Area
    {
        get
        {
            var width = Math.Min(Bounds.Width, Bounds.Height*Aspect);
            var height = width/Aspect;
            return new((Bounds.Width-width)/2, (Bounds.Height-height)/2, width, height);
        }
    }

    internal void Update(ImmutableArray<OutputPoint> points)
    {
        Points = points;
        InvalidateVisual();
        Edited?.Invoke();
    }

    private Point ToPixel(OutputPoint point) => new(Area.X+point.X*Area.Width, Area.Y+point.Y*Area.Height);
    private OutputPoint ToProfile(Point point) => new(Math.Clamp((point.X-Area.X)/Math.Max(1,Area.Width),0,1),
        Math.Clamp((point.Y-Area.Y)/Math.Max(1,Area.Height),0,1));

    protected override void Draw(DrawingContext context)
    {
        var area = Area;
        context.DrawRectangle(Brushes.Transparent, null, area);
        var quad = Quad.Points();
        var border = new Pen(Ui.Brush(StudioColors.Muted), 1);
        for (var i = 0; i < quad.Length; i++)
            context.DrawLine(border, ToPixel(quad[i]), ToPixel(quad[(i+1)%quad.Length]));
        var pen = new Pen(Ui.Brush(new OutputPolygonMask(Points).IsValid ? StudioColors.Accent : StudioColors.Pending), 2);
        for (var i = 0; i < Points.Length; i++)
        {
            var position = ToPixel(Points[i]);
            if (i+1 < Points.Length || Points.Length >= 3)
                context.DrawLine(pen, position, ToPixel(Points[(i+1)%Points.Length]));
            context.DrawEllipse(pen.Brush, new Pen(Ui.Brush(StudioColors.Recessed), 2), position, 7, 7);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var position = e.GetPosition(this);
        if (!Area.Contains(position) || e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        for (var index = 0; index < Points.Length; index++)
        {
            var offset = ToPixel(Points[index])-position;
            if (offset.X*offset.X+offset.Y*offset.Y > 225) continue;
            _dragIndex = index;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (Points.Length >= OutputPolygonMask.MaximumVertices) return;
        Update(Points.Add(ToProfile(position)));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_dragIndex < 0 || _dragIndex >= Points.Length) return;
        Update(Points.SetItem(_dragIndex, ToProfile(e.GetPosition(this))));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_dragIndex < 0) return;
        _dragIndex = -1;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _dragIndex = -1;
}
