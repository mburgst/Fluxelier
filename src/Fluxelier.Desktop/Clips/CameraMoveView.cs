using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed partial class CameraMoveView(bool overview) : DrawnControl
{
    private static readonly Pen StartPen = new(Ui.Brush("#62E0BC"), 2);
    private static readonly Pen EndPen = new(Ui.Brush("#FFAA62"), 2);
    private static readonly Pen PathPen = new(Brushes.White, 1.5);
    private static readonly Pen ReturnPen = new(Ui.Brush("#FFD28A"), 2, DashStyle.Dash);
    private static readonly Pen ReturnHandlePen = new(ReturnPen.Brush, 1.5);
    private (CameraMove? Move, CameraGeometry Geometry, Rect Area) _pathKey;
    private StreamGeometry? _outwardLine, _returnLine;
    internal Bitmap? Frame { get; set; }
    internal CameraGeometry Geometry { get; set; }
    internal CameraMove? Move { get; set; }
    internal bool EditEnd { get; set; }
    internal bool DrawNew { get; set; }
    internal double Seconds { get; set; }
    internal bool Returning { get; set; }
    internal double? InspectedProgress { get; set; }
    internal event Action<CameraCrop>? Edited;
    private IPointer? _pointer;
    private CameraCrop _original;
    private Point _origin, _anchor;
    private bool _resize, _newCrop;

    internal Rect Area
    {
        get
        {
            double aspect = overview ? Geometry.SourceAspect : Geometry.CanvasAspect;
            if (aspect <= 0) return default;
            var available = Bounds.Size;
            if (WaypointLeg.HasValue && Move is { } move)
            {
                // Allow a grip to turn towards any edge. Existing crop insets count towards the clearance.
                var margin = Math.Min(45, Math.Min(available.Width, available.Height) * .17);
                var size = Math.Min(move.Start.Size, move.End.Size);
                double Fit(double extent, double fraction) => Math.Min(extent, (extent - 2 * margin) / Math.Max(.001, 1 - fraction));
                available = new(Fit(available.Width, Geometry.MaxWidth * size), Fit(available.Height, Geometry.MaxHeight * size));
            }
            var width = Math.Min(available.Width, available.Height * aspect);
            var height = width / aspect;
            return new((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height);
        }
    }

    private static Rect Map(CameraView crop, Rect area) => new(area.X + crop.X * area.Width, area.Y + crop.Y * area.Height,
        crop.Width * area.Width, crop.Height * area.Height);

    protected override void Draw(DrawingContext context)
    {
        context.DrawRectangle(Brushes.Black, null, new Rect(Bounds.Size));
        if (Frame is not { } bitmap || Move is not { } move || Area is not { Width: > 0, Height: > 0 } area) return;
        var current = InspectedProgress is { } progress ? Geometry.ViewAtProgress(move, progress, Returning)
            : Geometry.ViewAtPosition(move, Seconds, Returning);
        var pixels = new Rect(bitmap.Size);
        using (context.PushClip(area))
        {
            context.DrawImage(bitmap, overview ? pixels : Map(current, pixels), area);
            if (!overview) return;
            DrawOverview(context, move, area, current);
        }
        DrawStrengthGrips(context);
    }

    private void DrawOverview(DrawingContext context, CameraMove move, Rect area, CameraView current)
    {
        if (_pathKey != (move, Geometry, area))
        {
            _outwardLine = PathLine(move, area, false);
            _returnLine = HasSeparateReturnPath(move) ? PathLine(move, area, true) : null;
            _pathKey = (move, Geometry, area);
        }
        context.DrawGeometry(null, PathPen, _outwardLine!);
        if (_returnLine is not null) context.DrawGeometry(null, ReturnPen, _returnLine);
        var start = Map(Geometry.View(move.Start), area);
        var end = Map(Geometry.View(move.End), area);
        var selected = EditEnd ? end : start;
        var pen = EditEnd ? EndPen : StartPen;
        context.DrawRectangle(null, EditEnd ? StartPen : EndPen, EditEnd ? start : end);
        context.DrawRectangle(null, pen, selected);
        if (WaypointLeg is { } leg)
        {
            if (_returnLine is not null) DrawWaypoints(context, move, area, !leg);
            DrawWaypoints(context, move, area, leg);
        }
        else
            foreach (var corner in new[] { selected.TopLeft, selected.TopRight, selected.BottomLeft, selected.BottomRight })
                context.DrawEllipse(pen.Brush, null, corner, 5, 5);
        context.DrawEllipse(Returning && _returnLine is not null ? ReturnPen.Brush : Brushes.White, null, Map(current, area).Center, 3, 3);
    }

    private static bool HasSeparateReturnPath(CameraMove move)
    {
        if (move.Loop != CameraLoop.PingPong) return false;
        var outward = move.LegPath(false);
        var back = move.LegPath(true);
        if (outward.Path != back.Path || outward.Path == CameraPath.Sine &&
            (outward.Amplitude != back.Amplitude || outward.Cycles != back.Cycles)) return true;
        if (outward.Waypoints is not { } forward) return back.Waypoints is not null;
        if (back.Waypoints is not { } reverse || forward.Points.Length != reverse.Points.Length) return true;
        if (outward.Path == CameraPath.Sine && move.LegSmoothingStrength(false) != move.LegSmoothingStrength(true)) return true;
        for (var i = 0; i < forward.Points.Length; i++)
        {
            var a = forward.Points[i];
            var b = reverse.Points[i];
            var outwardJoin = move.WaypointJoin(a, false);
            var returnJoin = move.WaypointJoin(b, true);
            if (a.X != b.X || a.Y != b.Y || outwardJoin != (returnJoin.Common, returnJoin.After, returnJoin.Before)) return true;
            var linked = move.LegSmoothWaypoints(false) && a.OutwardAngles.Linked;
            if (linked != (move.LegSmoothWaypoints(true) && b.ReturnAngles.Linked)) return true;
            if ((linked || outwardJoin.Before > 0) && a.OutwardAngles.Before != b.ReturnAngles.Ray(false) ||
                (linked || outwardJoin.After > 0) && a.OutwardAngles.Ray(false) != b.ReturnAngles.Before) return true;
        }
        return false;
    }

    private StreamGeometry PathLine(CameraMove move, Rect area, bool returning)
    {
        var settings = move.LegPath(returning);
        int segments = SamplesPerSection(settings, move.LegSmoothWaypoints(returning), returning) * ((settings.Waypoints?.Points.Length ?? 0) + 1);
        var line = new StreamGeometry();
        using var path = line.Open();
        path.BeginFigure(Map(Geometry.View(move.Start), area).Center, false);
        for (var i = 1; i <= segments; i++)
            path.LineTo(Map(Geometry.ViewAtProgress(move, (double)i / segments, returning), area).Center);
        path.EndFigure(false);
        return line;
    }

    private Point Normalized(Point point) => new(Math.Clamp((point.X - Area.X) / Area.Width, 0, 1),
        Math.Clamp((point.Y - Area.Y) / Area.Height, 0, 1));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var p = e.GetPosition(this);
        if (!overview || Move is null || _pointer is not null ||
            e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var onGrip = PickStrengthGrip(p);
        if (!onGrip && !Area.Contains(p)) return;
        Focus();
        if (onGrip && e.ClickCount == 2 && _gripDrag is { } reset)
        {
            GripEdited?.Invoke(reset.Before, reset.Grip.Override, null);
            EndDrag();
            e.Handled = true;
            return;
        }
        if (WaypointLeg is { } leg)
        {
            if (onGrip || PickWaypoint(p, leg))
            {
                _pointDragged = false;
                _pointer = e.Pointer;
                e.Pointer.Capture(this);
                if (onGrip) WaypointInspectionChanged?.Invoke();
            }
            e.Handled = true;
            return;
        }
        _original = Geometry.Constrain(EditEnd ? Move.End : Move.Start);
        var rect = Map(Geometry.View(_original), Area);
        _origin = Normalized(p);
        _newCrop = DrawNew || !rect.Contains(p);
        _resize = false;
        _anchor = _origin;
        var corner = new Point(p.X < rect.Center.X ? rect.X : rect.Right, p.Y < rect.Center.Y ? rect.Y : rect.Bottom);
        if (!DrawNew && Math.Abs(p.X - corner.X) <= 11 && Math.Abs(p.Y - corner.Y) <= 11)
        {
            _anchor = Normalized(new(rect.X + rect.Right - corner.X, rect.Y + rect.Bottom - corner.Y));
            _resize = true;
            _newCrop = false;
        }
        _pointer = e.Pointer;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void Drag(Point point)
    {
        if (_gripDrag.HasValue)
        {
            DragStrengthGrip(point);
            return;
        }
        var p = Normalized(point);
        if (WaypointLeg.HasValue)
        {
            if (p != _origin || _pointDragged)
            {
                _pointDragged = true;
                MoveWaypoint(_anchor.X + p.X - _origin.X, _anchor.Y + p.Y - _origin.Y);
            }
            return;
        }
        if (!_resize && !_newCrop)
        {
            Edited?.Invoke(Geometry.Constrain(_original with { X = _original.X + p.X - _origin.X, Y = _original.Y + p.Y - _origin.Y }));
            return;
        }
        var dx = p.X - _anchor.X;
        var dy = p.Y - _anchor.Y;
        if (_newCrop && Math.Abs(dx) * Area.Width < 4 && Math.Abs(dy) * Area.Height < 4)
        {
            Edited?.Invoke(Geometry.Constrain(_original with { X = p.X, Y = p.Y }));
            return;
        }
        var sx = dx >= 0 ? 1 : -1;
        var sy = dy >= 0 ? 1 : -1;
        var size = Math.Max(Math.Abs(dx) / Geometry.MaxWidth, Math.Abs(dy) / Geometry.MaxHeight);
        var room = Math.Min((sx > 0 ? 1 - _anchor.X : _anchor.X) / Geometry.MaxWidth,
            (sy > 0 ? 1 - _anchor.Y : _anchor.Y) / Geometry.MaxHeight);
        size = Math.Clamp(Math.Min(size, room), CameraCrop.MinimumSize, 1);
        Edited?.Invoke(Geometry.Constrain(new(_anchor.X + sx * Geometry.MaxWidth * size / 2,
            _anchor.Y + sy * Geometry.MaxHeight * size / 2, size)));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.Pointer != _pointer) return;
        Drag(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer != _pointer) return;
        Drag(e.GetPosition(this));
        e.Pointer.Capture(null);
        EndDrag();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => EndDrag();

    private void EndDrag()
    {
        var wasGrip = _gripDrag.HasValue;
        _gripDrag = null;
        _pointer = null;
        if (wasGrip) WaypointInspectionChanged?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!overview || Move is null || _gripDrag.HasValue) return;
        if (WaypointLeg.HasValue)
        {
            EditWaypointKey(e);
            return;
        }
        var crop = EditEnd ? Move.End : Move.Start;
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? .05 : .005;
        switch (e.Key)
        {
            case Key.Left: crop = crop with { X = crop.X - step }; break;
            case Key.Right: crop = crop with { X = crop.X + step }; break;
            case Key.Up: crop = crop with { Y = crop.Y - step }; break;
            case Key.Down: crop = crop with { Y = crop.Y + step }; break;
            case Key.Add: case Key.OemPlus: crop = crop with { Size = crop.Size - step }; break;
            case Key.Subtract: case Key.OemMinus: crop = crop with { Size = crop.Size + step }; break;
            default: return;
        }
        Edited?.Invoke(Geometry.Constrain(crop));
        e.Handled = true;
    }
}
