using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Draws one cycle of a driver. Dragging across it sets its points, one after the other.</summary>
internal sealed class ShapeEditor : DrawnControl
{
    private static readonly IBrush Field = Ui.Brush(StudioColors.Recessed), Bar = Ui.Brush("#4A3D2A"), Line = Ui.Brush(StudioColors.Accent), Head = Ui.Brush(StudioColors.Live);
    private ImmutableArray<double> _points = ParameterDriver.Ramp;
    private bool _steps, _dragging;
    private double? _place;

    internal event Action<ImmutableArray<double>>? Changed;

    public ShapeEditor()
    {
        Height = 92;
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    internal void Show(ImmutableArray<double> points, bool steps)
    {
        if (_dragging) return;
        (_points, _steps) = (points, steps);
        InvalidateVisual();
    }

    /// <summary>Where the running cycle is, from 0 to 1.</summary>
    internal void ShowPlace(double? place)
    {
        if (_place == place) return;
        _place = place;
        InvalidateVisual();
    }

    protected override void Draw(DrawingContext context)
    {
        var size = Bounds.Size;
        if (size.Width < 12 || size.Height < 12) return;
        context.DrawRectangle(Field, new Pen(Ui.Brush(StudioColors.Border)), new Rect(size).Deflate(.5), 4, 4);
        var inner = new Rect(size).Deflate(5);
        var step = inner.Width / _points.Length;
        double Y(double level) => inner.Bottom - level * inner.Height;
        for (var index = 0; index < _points.Length; index++)
        {
            var top = Y(_points[index]);
            context.FillRectangle(Bar, new Rect(inner.X + index * step + 1, top, Math.Max(1, step - 2), inner.Bottom - top));
        }
        var pen = new Pen(Line, 1.8, lineJoin: PenLineJoin.Round);
        var line = new StreamGeometry();
        using (var drawing = line.Open())
        {
            for (var index = 0; index < _points.Length; index++)
            {
                if (_steps)
                {
                    var left = new Point(inner.X + index * step, Y(_points[index]));
                    if (index == 0) drawing.BeginFigure(left, false); else drawing.LineTo(left);
                    drawing.LineTo(left + new Point(step, 0));
                }
                else
                {
                    var point = new Point(inner.X + index * inner.Width / (_points.Length - 1), Y(_points[index]));
                    if (index == 0) drawing.BeginFigure(point, false); else drawing.LineTo(point);
                }
            }
            drawing.EndFigure(false);
        }
        context.DrawGeometry(null, pen, line);
        if (_place is { } place) context.FillRectangle(Head, new Rect(inner.X + Math.Clamp(place, 0, 1) * inner.Width - 1, inner.Y, 2, inner.Height));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        e.Pointer.Capture(this);
        e.Handled = true;
        Draw(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_dragging) Draw(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _dragging = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _dragging = false;

    private void Draw(PointerEventArgs e)
    {
        var at = e.GetPosition(this);
        var inner = new Rect(Bounds.Size).Deflate(5);
        var index = Math.Clamp((int)((at.X - inner.X) / Math.Max(1, inner.Width) * _points.Length), 0, _points.Length - 1);
        var level = Math.Round(Math.Clamp((inner.Bottom - at.Y) / Math.Max(1, inner.Height), 0, 1), 3);
        if (_points[index] == level) return;
        _points = _points.SetItem(index, level);
        InvalidateVisual();
        Changed?.Invoke(_points);
    }
}
