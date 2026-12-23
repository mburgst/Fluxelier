using System.Collections.Immutable;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed partial class CameraMoveView
{
    private static readonly Pen HandleOutline = new(Brushes.Black, 2);
    internal bool? WaypointLeg { get; private set; }
    internal int SelectedWaypoint { get; private set; } = -1;
    internal event Action? WaypointInspectionChanged;
    internal event Action<bool, CameraWaypoints?>? WaypointsEdited;
    private bool _pointDragged;

    internal void SetWaypointLeg(bool? returning)
    {
        _pointer?.Capture(null);
        WaypointLeg = returning;
        SelectedWaypoint = -1;
    }

    private static int SamplesPerSection(CameraPathSettings path, bool smooth, bool returning)
    {
        int samples = path.Path == CameraPath.Sine ? path.Cycles * 24 : smooth && path.Waypoints is not null ? 24 : 1;
        // Resolve even the short turn at a linked grip with zero authored strength.
        return smooth && path.Waypoints is { } points && points.Points.Any(p => p.GripAngles(returning).Linked)
            ? Math.Max(96, samples) : samples;
    }

    private Point PathPoint(CameraMove move, Rect area, bool returning, double t) =>
        Map(Geometry.ViewAtProgress(move, t, returning), area).Center;

    private void DrawWaypoints(DrawingContext context, CameraMove move, Rect area, bool returning)
    {
        var count = move.LegPath(returning).Waypoints?.Points.Length ?? 0;
        for (var i = 0; i < count; i++)
        {
            var center = PathPoint(move, area, returning, (i + 1d) / (count + 1));
            if (WaypointLeg != returning)
            {
                context.DrawEllipse(Brushes.Black, returning ? ReturnHandlePen : PathPen, center, 3.5, 3.5);
                continue;
            }
            if (i == SelectedWaypoint) context.DrawEllipse(Brushes.Black, PathPen, center, 9, 9);
            context.DrawEllipse(returning ? ReturnPen.Brush : PathPen.Brush, HandleOutline, center, 5, 5);
        }
    }

    private bool PickWaypoint(Point position, bool returning)
    {
        var move = Move!;
        var path = move.LegPath(returning);
        var points = path.Waypoints?.Points ?? [];
        var area = Area;
        var nearest = -1;
        var distance = 12d * 12;
        for (var i = 0; i < points.Length; i++)
        {
            var handle = PathPoint(move, area, returning, (i + 1d) / (points.Length + 1));
            var delta = position - handle;
            var squared = delta.X * delta.X + delta.Y * delta.Y;
            if (squared > distance) continue;
            nearest = i;
            distance = squared;
        }
        _origin = Normalized(position);
        if (nearest >= 0)
        {
            SelectedWaypoint = nearest;
            WaypointInspectionChanged?.Invoke();
        }
        else
        {
            if (points.Length >= CameraWaypoints.Maximum) return false;
            SelectedWaypoint = NearestSection(move, path, area, returning, position);
            points = points.Insert(SelectedWaypoint, new(_origin.X, _origin.Y));
            PublishPoints(returning, points);
        }
        _anchor = Normalized(PathPoint(Move!, area, returning, (SelectedWaypoint + 1d) / (points.Length + 1)));
        return true;
    }

    private int NearestSection(CameraMove move, CameraPathSettings path, Rect area, bool returning, Point position)
    {
        if (path.Waypoints is null) return 0;
        var samples = SamplesPerSection(path, move.LegSmoothWaypoints(returning), returning);
        var count = (path.Waypoints.Points.Length + 1) * samples;
        var previous = PathPoint(move, area, returning, 0);
        var distance = double.PositiveInfinity;
        var nearest = 0;
        for (var i = 1; i <= count; i++)
        {
            var next = PathPoint(move, area, returning, (double)i / count);
            var edge = next - previous;
            var offset = position - previous;
            var lengthSquared = edge.X * edge.X + edge.Y * edge.Y;
            var t = lengthSquared == 0 ? 0 : Math.Clamp((offset.X * edge.X + offset.Y * edge.Y) / lengthSquared, 0, 1);
            var dx = offset.X - t * edge.X;
            var dy = offset.Y - t * edge.Y;
            var squared = dx * dx + dy * dy;
            if (squared < distance) { distance = squared; nearest = (i - 1) / samples; }
            previous = next;
        }
        return nearest;
    }

    private void MoveWaypoint(double x, double y)
    {
        if (WaypointLeg is not { } leg || Move?.LegPath(leg).Waypoints is not { } waypoints ||
            (uint)SelectedWaypoint >= waypoints.Points.Length) return;
        var point = waypoints.Points[SelectedWaypoint] with { X = Math.Clamp(x, 0, 1), Y = Math.Clamp(y, 0, 1) };
        if (waypoints.Points[SelectedWaypoint] != point)
            PublishPoints(leg, waypoints.Points.SetItem(SelectedWaypoint, point));
    }

    internal void DeleteWaypoint()
    {
        if (WaypointLeg is not { } leg || Move?.LegPath(leg).Waypoints is not { } waypoints ||
            (uint)SelectedWaypoint >= waypoints.Points.Length) return;
        var points = waypoints.Points.RemoveAt(SelectedWaypoint);
        SelectedWaypoint = -1;
        PublishPoints(leg, points);
    }

    private void PublishPoints(bool returning, ImmutableArray<CameraWaypoint> points) =>
        WaypointsEdited?.Invoke(returning, points.IsEmpty ? null : new(points));

    private void EditWaypointKey(KeyEventArgs e)
    {
        if (WaypointLeg is not { } leg || Move?.LegPath(leg).Waypoints is not { } waypoints ||
            (uint)SelectedWaypoint >= waypoints.Points.Length) return;
        var center = Normalized(PathPoint(Move, Area, leg, (SelectedWaypoint + 1d) / (waypoints.Points.Length + 1)));
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? .05 : .005;
        switch (e.Key)
        {
            case Key.Delete: DeleteWaypoint(); break;
            case Key.Left: MoveWaypoint(center.X - step, center.Y); break;
            case Key.Right: MoveWaypoint(center.X + step, center.Y); break;
            case Key.Up: MoveWaypoint(center.X, center.Y - step); break;
            case Key.Down: MoveWaypoint(center.X, center.Y + step); break;
            default: return;
        }
        e.Handled = true;
    }
}
