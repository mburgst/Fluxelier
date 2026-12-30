using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Corners of a slice and the points of its curve, drawn over the preview.</summary>
internal sealed class OutputWarpPad : DrawnControl
{
    private const double CornerRadius = 10, PointRadius = 6, Reach = 28;
    private static readonly Pen CurvePen = new(Ui.Brush(StudioColors.Accent), 1.2), EdgePen = new(Ui.Brush(StudioColors.Accent), 2), HandlePen = new(Ui.Brush(StudioColors.Recessed), 3);

    private static readonly Pen NeighborPen = new(Ui.Brush(StudioColors.Muted), 1.5, DashStyle.Dash);
    internal OutputProfile? Profile { get; set; }
    internal Guid SliceId { get; set; }
    internal event Action<Guid>? SlicePicked;
    public OutputQuad Quad { get; set; } = new();
    public OutputMesh? Mesh { get; set; }
    public double Aspect { get; set; } = 16d / 9;
    /// <summary>One pixel of the output, the step of the arrow keys.</summary>
    public OutputPoint Step { get; set; } = new(1d / 1920, 1d / 1080);
    public event Action<OutputQuad>? Edited;
    public event Action<OutputMesh>? MeshEdited;
    /// <summary>Handles 0–3 are the corners, the others the points of the mesh. The last one stays selected for the arrow keys.</summary>
    internal int Selected { get; set; } = -1;
    private bool _dragging;

    public OutputWarpPad()
    {
        Focusable = true;
        AutomationProperties.SetName(this, "Slice corners and curve");
        LostFocus += (_, _) => InvalidateVisual();
    }

    private Rect Area
    {
        get
        {
            var width = Math.Min(Bounds.Width, Bounds.Height * Aspect);
            var height = width / Aspect;
            return new((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height);
        }
    }

    private Point ToPixel(OutputPoint point) => new(Area.X + point.X * Area.Width, Area.Y + point.Y * Area.Height);

    /// <summary>Null behind the horizon of a strong perspective.</summary>
    private OutputPoint? PlaceOf(OutputPoint onSlice) => OutputHomography.TryCreate(Quad, out var map) && map.Place(onSlice) is { W: > 1e-6 } at
        ? new(at.X / at.W, at.Y / at.W) : null;

    internal OutputPoint? HandlePlace(int handle) => handle < 0 ? null : handle < 4 ? Quad.Points()[handle]
        : Mesh is { } mesh && handle - 4 < mesh.Points.Length ? PlaceOf(mesh.Points[handle - 4]) : null;

    private IEnumerable<int> Handles()
    {
        for (var i = 0; i < 4; i++) yield return i;
        for (var i = 0; i < (Mesh?.Points.Length ?? 0); i++) if (!Mesh!.IsCorner(i)) yield return i + 4;
    }

    protected override void Draw(DrawingContext context)
    {
        // Takes presses beside the small points as well.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        if (Profile is { } profile)
            foreach (var slice in profile.Slices)
            {
                if (slice.Id == SliceId || !slice.Enabled || slice.Mesh is not null || slice.Mask is not null) continue;
                var other = slice.Destination.Points();
                for (var i = 0; i < 4; i++)
                    context.DrawLine(NeighborPen, ToPixel(other[i]), ToPixel(other[(i + 1) % 4]));
            }
        if (Mesh is { } mesh)
        {
            for (var row = 0; row < mesh.Rows; row++) Line(step => mesh.At(step, (double)row / (mesh.Rows - 1)), row == 0 || row == mesh.Rows - 1);
            for (var column = 0; column < mesh.Columns; column++) Line(step => mesh.At((double)column / (mesh.Columns - 1), step), column == 0 || column == mesh.Columns - 1);
        }
        else
        {
            var points = Quad.Points().Select(ToPixel).ToArray();
            for (var i = 0; i < 4; i++) context.DrawLine(EdgePen, points[i], points[(i + 1) % 4]);
        }
        foreach (var handle in Handles())
            if (HandlePlace(handle) is { } place)
                context.DrawEllipse(Ui.Brush(handle == Selected && (_dragging || IsFocused) ? "#FFFFFF" : StudioColors.Accent), HandlePen, ToPixel(place),
                    handle < 4 ? CornerRadius : PointRadius, handle < 4 ? CornerRadius : PointRadius);

        void Line(Func<double, OutputPoint> along, bool edge)
        {
            const int steps = 48;
            Point? last = null;
            for (var i = 0; i <= steps; i++)
            {
                Point? next = PlaceOf(along((double)i / steps)) is { } place ? ToPixel(place) : null;
                if (last is { } from && next is { } to) context.DrawLine(edge ? EdgePen : CurvePen, from, to);
                last = next;
            }
        }
    }

    internal bool MoveCorner(int index, OutputPoint point)
    {
        var quad = index switch
        {
            0 => Quad with { TopLeft = point }, 1 => Quad with { TopRight = point }, 2 => Quad with { BottomRight = point }, 3 => Quad with { BottomLeft = point }, _ => Quad
        };
        if (index is < 0 or > 3 || !quad.IsValid) return false;
        Quad = quad;
        InvalidateVisual();
        Edited?.Invoke(quad);
        return true;
    }

    /// <summary>Moves a corner or a point of the curve to a place of the output.</summary>
    internal bool MoveHandle(int handle, OutputPoint point)
    {
        point = new(Math.Clamp(point.X, 0, 1), Math.Clamp(point.Y, 0, 1));
        if (handle < 4) return MoveCorner(handle, point);
        if (Mesh is not { } mesh || handle - 4 >= mesh.Points.Length || !OutputHomography.TryCreate(Quad, out var map)) return false;
        var bent = mesh.Move(handle - 4, map.Map(point));
        if (!bent.IsValid) return false;
        Mesh = bent;
        InvalidateVisual();
        MeshEdited?.Invoke(bent);
        return true;
    }

    // Only the plain, visible quads have exact outlines in this overlay.
    // Moving a handle always wins. The list still reaches hidden and covered slices.
    internal bool PickSlice(OutputPoint point)
    {
        if (Profile is not { } profile) return false;
        for (var i = profile.Slices.Length - 1; i >= 0; i--)
        {
            var slice = profile.Slices[i];
            if (!slice.Enabled || slice.Mesh is not null || slice.Mask is not null) continue;
            var corners = slice.Destination.Points();
            var inside = true;
            for (var index = 0; index < 4; index++)
            {
                var a = corners[index];
                var b = corners[(index + 1) % 4];
                if ((b.X - a.X) * (point.Y - a.Y) >= (b.Y - a.Y) * (point.X - a.X)) continue;
                inside = false;
                break;
            }
            if (!inside) continue;
            if (slice.Id == SliceId) return false;
            SlicePicked?.Invoke(slice.Id);
            return true;
        }
        return false;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var position = e.GetPosition(this);
        double Distance(int handle) => HandlePlace(handle) is { } place ? Point.Distance(ToPixel(place), position) : double.MaxValue;
        var nearest = Handles().MinBy(Distance);
        Selected = Distance(nearest) <= Reach ? nearest : -1;
        InvalidateVisual();
        if (Selected < 0)
        {
            var area = Area;
            if (area.Width > 0 && area.Height > 0)
                e.Handled = PickSlice(new((position.X - area.X) / area.Width, (position.Y - area.Y) / area.Height));
            return;
        }
        Focus();
        _dragging = true;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (!_dragging) return;
        var position = e.GetPosition(this);
        var area = Area;
        if (area.Width > 0 && area.Height > 0) MoveHandle(Selected, new((position.X - area.X) / area.Width, (position.Y - area.Y) / area.Height));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _dragging = false;
        e.Pointer.Capture(null);
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _dragging = false;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var (x, y) = e.Key switch { Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1), _ => (0, 0) };
        if ((x, y) == (0, 0) || HandlePlace(Selected) is not { } place) return;
        var pixels = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        MoveHandle(Selected, new(place.X + x * pixels * Step.X, place.Y + y * pixels * Step.Y));
        e.Handled = true;
    }

    /// <summary>Another slice has other points.</summary>
    internal void Deselect()
    {
        Selected = -1;
        _dragging = false;
        InvalidateVisual();
    }
}
