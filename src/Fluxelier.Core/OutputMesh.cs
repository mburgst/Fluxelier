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
    public const int MinimumPoints = 2, MaximumPoints = 9;

    public static OutputMesh Flat(int columns, int rows, bool smooth = true) => new(columns, rows,
        [.. from row in Enumerable.Range(0, rows) from column in Enumerable.Range(0, columns) select Place(column, row, columns, rows)], smooth);

    /// <summary>A point may leave the slice by its whole width or height, because a curve can bulge beyond its corners.</summary>
    [JsonIgnore] public bool IsValid => Columns is >= MinimumPoints and <= MaximumPoints && Rows is >= MinimumPoints and <= MaximumPoints &&
        !Points.IsDefault && Points.Length == Columns * Rows && Points.All(point => point.X is >= -1 and <= 2 && point.Y is >= -1 and <= 2) &&
        Enumerable.Range(0, Points.Length).All(index => !IsCorner(index) || Points[index] == Place(index % Columns, index / Columns, Columns, Rows));

    public bool IsCorner(int index) => index % Columns is var column && (column == 0 || column == Columns - 1) &&
        (index < Columns || index >= Columns * (Rows - 1));

    public OutputMesh Move(int index, OutputPoint point) =>
        IsCorner(index) ? this : this with { Points = Points.SetItem(index, new(Math.Clamp(point.X, -1, 2), Math.Clamp(point.Y, -1, 2))) };

    /// <summary>Another number of points for the same shape.</summary>
    public OutputMesh Resample(int columns, int rows)
    {
        var mesh = Flat(columns, rows, Smooth);
        return mesh with { Points = [.. mesh.Points.Select((point, index) => mesh.IsCorner(index) ? point : At(point.X, point.Y))] };
    }

    /// <summary>Where a place of the flat slice lies on the bent one.</summary>
    public OutputPoint At(double x, double y)
    {
        Span<OutputPoint> column = stackalloc OutputPoint[MaximumPoints];
        Span<OutputPoint> row = stackalloc OutputPoint[MaximumPoints];
        for (var i = 0; i < Rows; i++)
        {
            for (var j = 0; j < Columns; j++) row[j] = Points[i * Columns + j];
            column[i] = Along(row[..Columns], x);
        }
        return Along(column[..Rows], y);
    }

    private OutputPoint Along(ReadOnlySpan<OutputPoint> points, double place)
    {
        var last = points.Length - 1;
        var at = Math.Clamp(place, 0, 1) * last;
        var from = Math.Min((int)at, last - 1);
        var t = at - from;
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

    /// <summary>
    /// Triangles for the renderer, five numbers per corner: the output point in homogeneous coordinates (x·w, y·w, w) and its place in the flat slice.
    /// The graphics card divides by w, which keeps the perspective of the destination corners exact.
    /// </summary>
    public float[] Triangulate(OutputHomography map)
    {
        const int detail = 8;
        int across = (Columns - 1) * detail, down = (Rows - 1) * detail;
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
