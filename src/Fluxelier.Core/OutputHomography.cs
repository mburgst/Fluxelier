namespace Fluxelier.Core;

/// <summary>Inverse projective map from an output quad to a unit source rectangle.</summary>
public sealed record OutputHomography(double A,double B,double C,double D,double E,double F,double G,double H)
{
    public OutputPoint Map(OutputPoint point)
    {
        var w=G*point.X+H*point.Y+1;
        return new((A*point.X+B*point.Y+C)/w,(D*point.X+E*point.Y+F)/w);
    }
    /// <summary>The way back, from a point of the unit rectangle to the output, as x·w, y·w and w. Behind the horizon w is not positive.</summary>
    public (double X, double Y, double W) Place(OutputPoint point)
    {
        // The adjugate matrix is the inverse up to a factor. Its sign makes w positive inside the quad.
        double x = (E - F * H) * point.X + (C * H - B) * point.Y + B * F - C * E;
        double y = (F * G - D) * point.X + (A - C * G) * point.Y + C * D - A * F;
        double w = (D * H - E * G) * point.X + (B * G - A * H) * point.Y + A * E - B * D;
        var sign = Math.Sign((D * H - E * G + B * G - A * H) / 2 + A * E - B * D);
        return (x * sign, y * sign, w * sign);
    }
    public static bool TryCreate(OutputQuad quad,out OutputHomography result)
    {
        result=new(1,0,0,0,1,0,0,0); if(!quad.IsValid)return false;
        var from=quad.Points(); OutputPoint[] to=[new(0,0),new(1,0),new(1,1),new(0,1)]; var m=new double[8,9];
        for(var i=0;i<4;i++) {
            var (x,y)=from[i]; var (u,v)=to[i]; var r=i*2;
            m[r,0]=x; m[r,1]=y; m[r,2]=1; m[r,6]=-u*x; m[r,7]=-u*y; m[r,8]=u;
            m[r+1,3]=x; m[r+1,4]=y; m[r+1,5]=1; m[r+1,6]=-v*x; m[r+1,7]=-v*y; m[r+1,8]=v;
        }
        for(var col=0;col<8;col++) {
            var pivot=col; for(var r=col+1;r<8;r++)if(Math.Abs(m[r,col])>Math.Abs(m[pivot,col]))pivot=r;
            if(Math.Abs(m[pivot,col])<1e-10)return false;
            if(pivot!=col)for(var j=col;j<9;j++)(m[col,j],m[pivot,j])=(m[pivot,j],m[col,j]);
            var divisor=m[col,col]; for(var j=col;j<9;j++)m[col,j]/=divisor;
            for(var r=0;r<8;r++)if(r!=col) { var scale=m[r,col]; for(var j=col;j<9;j++)m[r,j]-=scale*m[col,j]; }
        }
        var v8=Enumerable.Range(0,8).Select(r=>m[r,8]).ToArray(); if(v8.Any(v=>!double.IsFinite(v) || Math.Abs(v)>1e8))return false;
        result=new(v8[0],v8[1],v8[2],v8[3],v8[4],v8[5],v8[6],v8[7]);
        return from.All(p=>Math.Abs(resultDenominator(p,v8))>1e-8);
    }
    private static double resultDenominator(OutputPoint p,double[] v)=>v[6]*p.X+v[7]*p.Y+1;
}
