using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Fluxelier.Desktop;

internal sealed class XyPad : DrawnControl
{
    public event Action? BeginGesture,EndGesture;
    public event Action<double,double>? Changed;
    private bool _dragging;
    private string _nameX="",_nameY="";
    internal double X { get; private set; }
    internal double Y { get; private set; }
    public XyPad() { Focusable=true; MinHeight=180; Avalonia.Automation.AutomationProperties.SetName(this,"XY macro pad · arrow keys adjust · Shift for larger steps"); }
    public void SetValues(double x,double y) { if(X==x && Y==y)return; X=x; Y=y; InvalidateVisual(); }
    /// <summary>The names of the two macros, written along the edges.</summary>
    public void SetNames(string x,string y) { if(_nameX==x && _nameY==y)return; _nameX=x; _nameY=y; InvalidateVisual(); }
    protected override void Draw(DrawingContext context)
    {
        var area=new Rect(Bounds.Size); context.DrawRectangle(Ui.Brush(StudioColors.Recessed),new Pen(Ui.Brush(StudioColors.ControlBorder),1),area,10,10);
        for(var i=1;i<4;i++) { var pen=new Pen(Ui.Brush(StudioColors.Border),1); context.DrawLine(pen,new(area.Width*i/4,0),new(area.Width*i/4,area.Height)); context.DrawLine(pen,new(0,area.Height*i/4),new(area.Width,area.Height*i/4)); }
        var point=new Point(12+X*Math.Max(1,area.Width-24),12+(1-Y)*Math.Max(1,area.Height-24)); var line=new Pen(Ui.Brush(StudioColors.Accent),1);
        context.DrawLine(line,new(0,point.Y),new(area.Width,point.Y)); context.DrawLine(line,new(point.X,0),new(point.X,area.Height));
        context.DrawEllipse(Ui.Brush(StudioColors.Accent),new Pen(Ui.Brush(StudioColors.Focus),2),point,10,10);
        FormattedText Label(string text)=>new(text,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),12,Ui.Brush(StudioColors.Muted))
        { MaxTextWidth=Math.Max(40,area.Width/2-16),MaxLineCount=1,Trimming=TextTrimming.CharacterEllipsis };
        var right=Label($"{_nameX} {X:P0} →"); context.DrawText(right,new(area.Width-12-right.WidthIncludingTrailingWhitespace,area.Height-10-right.Height));
        context.DrawText(Label($"↑ {_nameY} {Y:P0}"),new(12,10));
    }
    private void Move(Point point) { SetValues(Math.Clamp((point.X-12)/Math.Max(1,Bounds.Width-24),0,1),Math.Clamp(1-(point.Y-12)/Math.Max(1,Bounds.Height-24),0,1)); Changed?.Invoke(X,Y); }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if(e.Pointer.Type==PointerType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)return;
        Focus(); BeginGesture?.Invoke(); _dragging=true; e.Pointer.Capture(this); Move(e.GetPosition(this)); e.Handled=true;
    }
    protected override void OnPointerMoved(PointerEventArgs e) { if(_dragging) { Move(e.GetPosition(this)); e.Handled=true; } }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { if(_dragging) { _dragging=false; EndGesture?.Invoke(); e.Pointer.Capture(null); e.Handled=true; } }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { if(_dragging) { _dragging=false; EndGesture?.Invoke(); } }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if(e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) { base.OnKeyDown(e); return; }
        var step=e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? .1 : .01; BeginGesture?.Invoke();
        SetValues(Math.Clamp(X+(e.Key==Key.Left ? -step : e.Key==Key.Right ? step : 0),0,1),Math.Clamp(Y+(e.Key==Key.Down ? -step : e.Key==Key.Up ? step : 0),0,1));
        Changed?.Invoke(X,Y); EndGesture?.Invoke(); e.Handled=true;
    }
}
