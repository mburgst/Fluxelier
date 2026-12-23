using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

/// <summary>One simple polygon in normalized output profile coordinates.</summary>
public sealed record OutputPolygonMask(ImmutableArray<OutputPoint> Vertices)
{
    public const int MaximumVertices = 16;
    private const double Epsilon = 1e-8;

    [JsonIgnore]
    public bool IsValid
    {
        get
        {
            if (Vertices.IsDefault || Vertices.Length is < 3 or > MaximumVertices ||
                Vertices.Any(point => !(point.X is >= 0 and <= 1 && point.Y is >= 0 and <= 1))) return false;
            var area = 0d;
            for (var i = 0; i < Vertices.Length; i++)
            {
                var next = (i+1)%Vertices.Length;
                var a = Vertices[i];
                var b = Vertices[next];
                var dx = b.X-a.X;
                var dy = b.Y-a.Y;
                if (dx*dx+dy*dy <= Epsilon) return false;
                area += a.X*b.Y-b.X*a.Y;
                for (var j = i+2; j < Vertices.Length; j++)
                {
                    if (i == 0 && j == Vertices.Length-1) continue;
                    if (Intersects(a, b, Vertices[j], Vertices[(j+1)%Vertices.Length])) return false;
                }
            }
            return Math.Abs(area) >= Epsilon;
        }
    }

    private static bool Intersects(OutputPoint a, OutputPoint b, OutputPoint c, OutputPoint d)
    {
        static double Cross(OutputPoint from, OutputPoint to, OutputPoint p) =>
            (to.X-from.X)*(p.Y-from.Y)-(to.Y-from.Y)*(p.X-from.X);
        static bool Touches(OutputPoint from, OutputPoint to, OutputPoint p, double cross) =>
            Math.Abs(cross) <= Epsilon && p.X >= Math.Min(from.X,to.X)-Epsilon && p.X <= Math.Max(from.X,to.X)+Epsilon &&
            p.Y >= Math.Min(from.Y,to.Y)-Epsilon && p.Y <= Math.Max(from.Y,to.Y)+Epsilon;
        var ac = Cross(a, b, c);
        var ad = Cross(a, b, d);
        var ca = Cross(c, d, a);
        var cb = Cross(c, d, b);
        return Math.Sign(ac) != Math.Sign(ad) && Math.Sign(ca) != Math.Sign(cb) ||
            Touches(a,b,c,ac) || Touches(a,b,d,ad) || Touches(c,d,a,ca) || Touches(c,d,b,cb);
    }
}
