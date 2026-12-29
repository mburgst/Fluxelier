using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Draws a QR code with whole device pixels and the white border that cameras need.</summary>
internal sealed class QrView : DrawnControl
{
    private const int QuietZone = 4;
    private QrCode? _code;

    internal QrCode? Code
    {
        get => _code;
        set { _code = value; InvalidateVisual(); }
    }

    protected override void Draw(DrawingContext context)
    {
        if (_code is not { } code) return;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var modules = code.Size + 2 * QuietZone;
        var module = Math.Max(1, Math.Floor(Math.Min(Bounds.Width, Bounds.Height) * scale / modules)) / scale;
        var origin = new Point(Math.Floor((Bounds.Width - module * modules) / 2 * scale) / scale, Math.Floor((Bounds.Height - module * modules) / 2 * scale) / scale);
        context.FillRectangle(Brushes.White, new Rect(origin, new Size(module * modules, module * modules)));
        for (var y = 0; y < code.Size; y++)
            for (var x = 0; x < code.Size;)
            {
                var end = x;
                while (end < code.Size && code[end, y]) end++;
                if (end > x)
                    context.FillRectangle(Brushes.Black, new Rect(origin.X + (x + QuietZone) * module, origin.Y + (y + QuietZone) * module, (end - x) * module, module));
                x = end + 1;
            }
    }
}
