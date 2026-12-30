using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Fluxelier.Core;

/// <summary>
/// Bends a slice for pillars, domes and folds. The points lie on the flat slice, row by row, with (0, 0) at its top left and (1, 1) at its
/// bottom right corner. The destination corners then place the bent slice, so the four corner points of the grid never move.
/// </summary>
/// <param name="Smooth">A curve through the points. Otherwise straight lines with a fold at each point.</param>
public sealed record OutputMesh(int Columns, int Rows, ImmutableArray<OutputPoint> Points, bool Smooth = true)
{
    public const int MinimumPoints = 2, MaximumPoints = 24;

    public static OutputMesh Flat(int columns, int rows, bool smooth = true) => new(columns, rows,
        [.. from row in Enumerable.Range(0, rows) from column in Enumerable.Range(0, columns) select Place(column, row, columns, rows)], smooth);

    [JsonIgnore]
    public bool IsValid
    {
        get
        {
            if (Columns is < MinimumPoints or > MaximumPoints || Rows is < MinimumPoints or > MaximumPoints ||
                Points.IsDefault || Points.Length != Columns * Rows) return false;
            if (Points[0] != new OutputPoint(0, 0) || Points[Columns - 1] != new OutputPoint(1, 0) ||
                Points[^Columns] != new OutputPoint(0, 1) || Points[^1] != new OutputPoint(1, 1)) return false;
            foreach (var point in Points)
                if (!(point.X is >= -1 and <= 2 && point.Y is >= -1 and <= 2)) return false;
            return true;
        }
    }

    public bool IsCorner(int index) => index % Columns is var column && (column == 0 || column == Columns - 1) &&
        (index < Columns || index >= Columns * (Rows - 1));

    private static OutputPoint Bounded(OutputPoint point) => new(Math.Clamp(point.X, -1, 2), Math.Clamp(point.Y, -1, 2));

    public OutputMesh Move(int index, OutputPoint point)
    {
        var next = Bounded(point);
        return IsCorner(index) || next == Points[index] ? this : this with { Points = Points.SetItem(index, next) };
    }

    /// <summary>Restore a single knot to its position on the unbent slice.</summary>
    public OutputMesh ResetPoint(int index) => Move(index, Place(index % Columns, index / Columns, Columns, Rows));

    /// <summary>Another number of points for the same shape.</summary>
    public OutputMesh Resample(int columns, int rows)
    {
        if (Columns == columns && Rows == rows) return this;
        var mesh = Flat(columns, rows, Smooth);
        return mesh with { Points = [.. mesh.Points.Select((point, index) => mesh.IsCorner(index) ? point : Bounded(At(point.X, point.Y)))] };
    }

    /// <summary>Where a place of the flat slice lies on the bent one.</summary>
    public OutputPoint At(double x, double y)
    {
        // A sample depends on at most four neighboring rows and columns, even on a large mesh.
        var u = Math.Clamp(x, 0, 1) * (Columns - 1);
        var v = Math.Clamp(y, 0, 1) * (Rows - 1);
        var left = Math.Min((int)u, Columns - 2);
        var top = Math.Min((int)v, Rows - 2);
        var count = Smooth ? Math.Min(Rows, 4) : 2;
        var first = Smooth ? Math.Clamp(top - 1, 0, Rows - count) : top;
        Span<OutputPoint> column = stackalloc OutputPoint[4];
        for (var i = 0; i < count; i++)
            column[i] = Along(Points.AsSpan((first + i) * Columns, Columns), left, u - left);
        return Along(column[..count], top - first, v - top);
    }

    private OutputPoint Along(ReadOnlySpan<OutputPoint> points, int from, double t)
    {
        var last = points.Length - 1;
        OutputPoint start = points[from], end = points[from + 1];
        if (!Smooth || last == 1) return Blend(start, end, t);
        // Catmull-Rom. The missing neighbors at both ends continue the curve, so that three points give a parabola.
        var before = from > 0 ? points[from - 1] : Continue(points[0], points[1], points[2]);
        var after = from + 2 <= last ? points[from + 2] : Continue(points[last], points[last - 1], points[last - 2]);
        double a = ((-t + 2) * t - 1) * t / 2, b = ((3 * t - 5) * t * t + 2) / 2, c = ((-3 * t + 4) * t + 1) * t / 2, d = (t - 1) * t * t / 2;
        return new(a * before.X + b * start.X + c * end.X + d * after.X, a * before.Y + b * start.Y + c * end.Y + d * after.Y);
    }

    private static OutputPoint Blend(OutputPoint a, OutputPoint b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
    private static OutputPoint Continue(OutputPoint end, OutputPoint next, OutputPoint third) =>
        new(3 * end.X - 3 * next.X + third.X, 3 * end.Y - 3 * next.Y + third.Y);
    private static OutputPoint Place(int column, int row, int columns, int rows) => new((double)column / (columns - 1), (double)row / (rows - 1));

    // Keep eight steps per interval on legacy meshes. Dense grids retain every knot
    // and stay within the same 64 by 64 cell budget. The editor uses these steps too.
    public static int Segments(int points)
    {
        if (points is < MinimumPoints or > MaximumPoints) throw new ArgumentOutOfRangeException(nameof(points));
        var intervals = points - 1;
        return intervals * Math.Min(8, 64 / intervals);
    }

    /// <summary>
    /// Triangles for the renderer, five numbers per corner: the output point in homogeneous coordinates (x·w, y·w, w) and its place in the flat slice.
    /// The graphics card divides by w, which keeps the perspective of the destination corners exact.
    /// </summary>
    public float[] Triangulate(OutputHomography map)
    {
        int across = Segments(Columns), down = Segments(Rows);
        var corners = new float[(across + 1) * (down + 1) * 5];
        for (var j = 0; j <= down; j++)
            for (var i = 0; i <= across; i++)
            {
                double u = (double)i / across, v = (double)j / down;
                var (x, y, w) = map.Place(At(u, v));
                ReadOnlySpan<float> corner = [(float)x, (float)y, (float)w, (float)u, (float)v];
                corner.CopyTo(corners.AsSpan((j * (across + 1) + i) * 5));
            }
        var triangles = new float[across * down * 6 * 5];
        var next = 0;
        for (var j = 0; j < down; j++)
            for (var i = 0; i < across; i++)
            {
                var first = j * (across + 1) + i;
                foreach (var corner in (ReadOnlySpan<int>)[first, first + 1, first + across + 1, first + across + 1, first + 1, first + across + 2])
                {
                    corners.AsSpan(corner * 5, 5).CopyTo(triangles.AsSpan(next));
                    next += 5;
                }
            }
        return triangles;
    }
}
