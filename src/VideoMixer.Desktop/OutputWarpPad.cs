using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed class OutputWarpPad : Control
{
    public OutputQuad Quad { get; set; }=new();
    public double Aspect { get; set; }=16d/9;
    public event Action<OutputQuad>? Edited;
    private int _corner=-1;
    private Rect Area {
        get { var width=Math.Min(Bounds.Width,Bounds.Height*Aspect); var height=width/Aspect; return new((Bounds.Width-width)/2,(Bounds.Height-height)/2,width,height); }
    }
    public override void Render(DrawingContext context)
    {
        var area=Area; var points=Quad.Points().Select(p=>new Point(area.X+p.X*area.Width,area.Y+p.Y*area.Height)).ToArray();
        for(var i=0;i<4;i++)context.DrawLine(new Pen(Ui.Brush(StudioColors.Accent),2),points[i],points[(i+1)%4]);
        for(var i=0;i<4;i++)context.DrawEllipse(Ui.Brush(i==_corner ? "#FFFFFF" : StudioColors.Accent),new Pen(Ui.Brush(StudioColors.Recessed),3),points[i],10,10);
    }
    internal bool MoveCorner(int index,OutputPoint point)
    {
        var quad=index switch { 0=>Quad with { TopLeft=point },1=>Quad with { TopRight=point },2=>Quad with { BottomRight=point },3=>Quad with { BottomLeft=point },_=>Quad };
        if(index is <0 or >3 || !quad.IsValid)return false;
        Quad=quad; InvalidateVisual(); Edited?.Invoke(quad); return true;
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)return;
        var pos=e.GetPosition(this); var area=Area;
        _corner=Array.FindIndex(Quad.Points(),p=>Math.Pow(pos.X-area.X-p.X*area.Width,2)+Math.Pow(pos.Y-area.Y-p.Y*area.Height,2)<=28*28);
        if(_corner<0)return; e.Pointer.Capture(this); e.Handled=true; InvalidateVisual();
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if(_corner<0)return; var p=e.GetPosition(this); var a=Area;
        if(a.Width>0 && a.Height>0)MoveCorner(_corner,new(Math.Clamp((p.X-a.X)/a.Width,0,1),Math.Clamp((p.Y-a.Y)/a.Height,0,1)));
        e.Handled=true;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { _corner=-1; e.Pointer.Capture(null); InvalidateVisual(); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { _corner=-1; InvalidateVisual(); }
}
