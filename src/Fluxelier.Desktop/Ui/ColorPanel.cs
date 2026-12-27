using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Chooses a color directly: brightness and saturation in the field, the hue below it, or a hex code.</summary>
internal sealed class ColorPanel : StackPanel
{
    private static readonly string[] Basics = ["#FFFFFF", "#000000", "#FF0000", "#FFFF00", "#00FF00", "#00FFFF", "#0000FF", "#FF00FF"];
    // Shared by all fields, so one color can go to several places of a set.
    private static readonly List<string> Recent = ["#F28C28", "#D7AD73", "#7FB069", "#2A9D8F", "#3A86FF", "#8338EC", "#FF006E", "#6B705C"];

    private readonly Surface _field = new(hueOnly: false) { Height = 132 }, _hue = new(hueOnly: true) { Height = 22 };
    private readonly TextBox _hex = new() { MaxLength = 7, MinHeight = 36 };
    private readonly Border _swatch = new() { Width = 44, Height = 36, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(StudioColors.ControlBorder) };
    private readonly Grid _recent = new() { ColumnSpacing = 4 };
    private RgbColor _color;
    private double _hueValue, _saturation, _brightness;
    private bool _showing;

    /// <summary>Raised while the pointer moves, so the picture follows at once.</summary>
    internal event Action<RgbColor>? Changed;
    /// <summary>One gesture is complete and can become one undo step.</summary>
    internal event Action? Finished;
    internal TextBox Hex => _hex;

    public ColorPanel(string name, RgbColor color)
    {
        Spacing = 8;
        Width = 264;
        AutomationProperties.SetName(_field, name + " · saturation and brightness");
        AutomationProperties.SetName(_hue, name + " · hue");
        AutomationProperties.SetName(_hex, name + " · hex code");
        _field.Moved += (x, y) => Pick(_hueValue, x, 1 - y);
        _hue.Moved += (x, _) => Pick(x, _saturation, _brightness);
        _field.Released += Finish;
        _hue.Released += Finish;
        _hex.TextChanged += (_, _) =>
        {
            if (_showing || !RgbColor.TryParse(_hex.Text, out var typed) || typed == _color) return;
            Read(typed);
            Refresh(text: false);
            Changed?.Invoke(typed);
        };
        _hex.LostFocus += (_, _) => { Refresh(); Finish(); };
        var basics = new Grid { ColumnSpacing = 4 };
        Fill(basics, Basics);
        Children.AddRange([Ui.Text(name, 14, bold: true), _field, _hue, Ui.Columns("*,Auto", _hex, _swatch), basics, _recent]);
        Show(color);
    }

    internal void Show(RgbColor color)
    {
        Read(color);
        Refresh();
        Fill(_recent, Recent);
    }

    private void Read(RgbColor color)
    {
        _color = color;
        var (hue, saturation, brightness) = color.ToHsv();
        // Gray has no hue and black no saturation. The last ones stay, so the pointer does not jump.
        if (saturation > 0 && brightness > 0) _hueValue = hue;
        if (brightness > 0) _saturation = saturation;
        _brightness = brightness;
    }

    private void Pick(double hue, double saturation, double brightness)
    {
        (_hueValue, _saturation, _brightness) = (hue, saturation, brightness);
        var color = RgbColor.FromHsv(hue, saturation, brightness);
        var changed = color != _color;
        _color = color;
        Refresh();
        if (changed) Changed?.Invoke(color);
    }

    private void Refresh(bool text = true)
    {
        _showing = true;
        _field.Show(_hueValue, _saturation, 1 - _brightness);
        _hue.Show(_hueValue, _hueValue, .5);
        _swatch.Background = Ui.Brush(_color.Hex);
        if (text) _hex.Text = _color.Hex;
        _showing = false;
    }

    private void Finish()
    {
        if (!Basics.Contains(_color.Hex) && !Recent.Contains(_color.Hex))
        {
            Recent.Insert(0, _color.Hex);
            Recent.RemoveAt(Recent.Count - 1);
        }
        Finished?.Invoke();
    }

    private void Fill(Grid row, IReadOnlyList<string> colors)
    {
        row.Children.Clear();
        row.ColumnDefinitions.Clear();
        for (var index = 0; index < colors.Count; index++)
        {
            var hex = colors[index];
            var button = new Button { Background = Ui.Brush(hex), MinHeight = 28, Padding = default, HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "swatch" } };
            button.Click += (_, _) =>
            {
                if (!RgbColor.TryParse(hex, out var color)) return;
                Read(color);
                Refresh();
                Changed?.Invoke(color);
                Finish();
            };
            AutomationProperties.SetName(button, hex);
            ToolTip.SetTip(button, hex);
            row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Ui.Place(row, button, index);
        }
    }

    /// <summary>A flat area that reports where the pointer is, from 0 to 1 on both axes.</summary>
    private sealed class Surface(bool hueOnly) : DrawnControl
    {
        private static readonly IBrush Rainbow = Gradient(true, [.. Enumerable.Range(0, 7).Select(step => ToColor(RgbColor.FromHsv(step / 6d, 1, 1)))]),
            White = Gradient(true, [Colors.White, Color.FromArgb(0, 255, 255, 255)]), Black = Gradient(false, [Color.FromArgb(0, 0, 0, 0), Colors.Black]);
        private double _hue, _x, _y;
        private bool _dragging;

        internal event Action<double, double>? Moved;
        internal event Action? Released;

        internal void Show(double hue, double x, double y)
        {
            (_hue, _x, _y) = (hue, x, y);
            InvalidateVisual();
        }

        protected override void Draw(DrawingContext context)
        {
            var area = new Rect(Bounds.Size);
            if (area.Width < 8 || area.Height < 1) return;
            using (context.PushClip(new RoundedRect(area, 4)))
            {
                if (hueOnly) context.FillRectangle(Rainbow, area);
                else
                {
                    context.FillRectangle(new SolidColorBrush(ToColor(RgbColor.FromHsv(_hue, 1, 1))), area);
                    context.FillRectangle(White, area);
                    context.FillRectangle(Black, area);
                }
            }
            var at = new Point(_x * area.Width, _y * area.Height);
            if (hueOnly)
            {
                var handle = new Rect(Math.Clamp(at.X - 3, 0, area.Width - 6), 0, 6, area.Height);
                context.DrawRectangle(Brushes.White, new Pen(Brushes.Black), handle.Deflate(.5), 2, 2);
            }
            else
            {
                context.DrawEllipse(null, new Pen(Brushes.Black, 3), at, 6, 6);
                context.DrawEllipse(null, new Pen(Brushes.White, 1.5), at, 6, 6);
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _dragging = true;
            e.Pointer.Capture(this);
            e.PreventGestureRecognition();
            e.Handled = true;
            Move(e);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            if (_dragging) Move(e);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            e.Pointer.Capture(null);
            Released?.Invoke();
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            if (_dragging) Released?.Invoke();
            _dragging = false;
        }

        private void Move(PointerEventArgs e)
        {
            var at = e.GetPosition(this);
            Moved?.Invoke(Math.Clamp(at.X / Math.Max(1, Bounds.Width), 0, 1), Math.Clamp(at.Y / Math.Max(1, Bounds.Height), 0, 1));
        }

        private static Color ToColor(RgbColor color) => Color.FromRgb(color.Red, color.Green, color.Blue);

        private static LinearGradientBrush Gradient(bool horizontal, Color[] colors)
        {
            var brush = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = horizontal ? new RelativePoint(1, 0, RelativeUnit.Relative) : new RelativePoint(0, 1, RelativeUnit.Relative) };
            for (var index = 0; index < colors.Length; index++) brush.GradientStops.Add(new GradientStop(colors[index], index / (colors.Length - 1d)));
            return brush;
        }
    }
}
