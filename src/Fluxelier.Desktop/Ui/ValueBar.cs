using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;

namespace Fluxelier.Desktop;

/// <summary>
/// Drag anywhere on the bar. Shift drags finely, Ctrl+click or a double click resets the value.
/// Double-click the number or press Enter to type a value.
/// </summary>
internal sealed class ValueBar : Slider
{
    private const double Inset = 8, Edge = 2, DragThreshold = 3, TouchThreshold = 8, FineSpeed = .1;
    private static readonly IBrush Field = Ui.Brush(StudioColors.Recessed), Filled = Ui.Brush("#4B3D29"), Handle = Ui.Brush(StudioColors.Accent),
        QuietFill = Ui.Brush("#35312B"), QuietHandle = Ui.Brush("#A39786"), Moving = Ui.Brush("#3B4934"), MovingHandle = Ui.Brush(StudioColors.Live),
        Letters = Ui.Brush(StudioColors.Text), Off = Ui.Brush("#857A6B");
    private static readonly IPen Outline = Line(StudioColors.Border), Hovered = Line("#857A6B"), Focused = Line(StudioColors.Focus, 1.5);
    private enum Grip { None, Waiting, Dragging }

    private readonly Func<double, string> _format;
    private string _label;
    private double? _live;
    private Grip _grip;
    private bool _relative;
    private Point _last;
    private (string Text, double Width, IBrush Brush, FormattedText Layout)? _nameText, _numberText;

    /// <summary>The value that a double click brings back. Null leaves the value as it is.</summary>
    internal double? DefaultValue { get; init; }
    /// <summary>Values in the middle of a range that has a neutral point fill the bar from there.</summary>
    internal double Origin { get; init; }
    /// <summary>A bar that repeats in every row of a list stays in the background until somebody uses it.</summary>
    internal bool Quiet { get; init; }
    /// <summary>A pointer gesture or a typed value is complete, so it can become one undo step.</summary>
    internal event Action? Finished;

    protected override Type StyleKeyOverride => typeof(ValueBar);

    static ValueBar() => AffectsRender<ValueBar>(ValueProperty, IsPointerOverProperty, IsFocusedProperty, IsEffectivelyEnabledProperty);

    public ValueBar(string label, Func<double, string>? format = null)
    {
        _label = label;
        _format = format ?? (value => value.ToString("P0"));
        (Minimum, Maximum, SmallChange, LargeChange) = (0, 1, .01, .1);
        Height = MinHeight = 30;
        MinWidth = 60;
        Focusable = true;
        FocusAdorner = null;
        AutomationProperties.SetHelpText(this, "Drag to adjust. Hold Shift for fine steps. Press Enter or double-click the number to type a value.");
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Center;
    }

    internal string Label
    {
        get => _label;
        set
        {
            if (_label == value) return;
            _label = value;
            InvalidateVisual();
        }
    }

    /// <summary>The value that a macro or a modulation shows right now, or null while the bar itself decides.</summary>
    internal void ShowLive(double? value)
    {
        if (_live is { } old && value is { } next && Math.Abs(old - next) * Math.Max(1, Bounds.Width) < .5 && _format(old) == _format(next)) return;
        if (_live == value) return;
        _live = value;
        InvalidateVisual();
    }

    internal double? Live => _live;
    internal Func<double, string> Format => _format;

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        if (area.Width < 12) return;
        var enabled = IsEffectivelyEnabled;
        var quiet = Quiet && !IsPointerOver && !IsFocused;
        var number = Text(ref _numberText, _format(_live ?? Value), area.Width - 2 * Inset, !enabled ? Off : _live is null ? Letters : MovingHandle);
        var numberWidth = number.WidthIncludingTrailingWhitespace;
        var room = area.Width - 3 * Inset - numberWidth;
        var name = room < 12 ? null : Text(ref _nameText, _label, room, enabled ? Letters : Off);
        using (context.PushClip(new RoundedRect(area.Deflate(.5), 4)))
        {
            context.FillRectangle(Field, area);
            double X(double value) => Edge + Math.Clamp(value, 0, 1) * (area.Width - 2 * Edge);
            void Fill(double value, IBrush brush)
            {
                var (from, to) = (X(Origin), X(value));
                context.FillRectangle(brush, new Rect(Origin == 0 ? 0 : Math.Min(from, to), 0, Origin == 0 ? to : Math.Abs(to - from), area.Height));
            }
            // The line would cross the letters, so it stops above and goes on below them.
            void Mark(double value, IBrush brush, bool ends = false)
            {
                var x = X(value) - 1;
                var crosses = x > area.Width - Inset - numberWidth - 3 && x < area.Width - Inset + 1 || name is not null && x > Inset - 3 && x < Inset + name.WidthIncludingTrailingWhitespace + 1;
                if (!crosses && !ends) { context.FillRectangle(brush, new Rect(x, 0, 2, area.Height)); return; }
                var part = ends ? 4 : Math.Max(3, (area.Height - number.Height) / 2);
                context.FillRectangle(brush, new Rect(x, 0, 2, part));
                context.FillRectangle(brush, new Rect(x, area.Height - part, 2, part));
            }
            if (_live is { } live)
            {
                Fill(live, Moving);
                Mark(live, MovingHandle);
                // The stored value stays visible as two small marks.
                Mark(Value, Handle, ends: true);
            }
            else
            {
                Fill(Value, quiet ? QuietFill : Filled);
                Mark(Value, !enabled ? Off : quiet ? QuietHandle : Handle);
            }
        }
        context.DrawRectangle(null, IsFocused ? Focused : IsPointerOver && enabled ? Hovered : Outline, area.Deflate(IsFocused ? .75 : .5), 4, 4);
        context.DrawText(number, new Point(area.Width - Inset - numberWidth, (area.Height - number.Height) / 2));
        if (name is not null) context.DrawText(name, new Point(Inset, (area.Height - name.Height) / 2));
    }

    private static ImmutablePen Line(string color, double width = 1) => new(Color.Parse(color).ToUInt32(), width);

    private static FormattedText Text(ref (string Text, double Width, IBrush Brush, FormattedText Layout)? cache, string text, double width, IBrush brush)
    {
        if (cache is { } known && known.Text == text && known.Width == width && ReferenceEquals(known.Brush, brush)) return known.Layout;
        var layout = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, brush)
        { MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        cache = (text, width, brush, layout);
        return layout;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _last = e.GetPosition(this);
        if (e.Pointer.Type == PointerType.Touch)
        {
            // A finger may also want to scroll. Only a sideways move belongs to the bar.
            _grip = Grip.Waiting;
            return;
        }
        e.Handled = true;
        Focus(NavigationMethod.Pointer);
        if (e.ClickCount == 2 && _last.X > Bounds.Width - 56) { _grip = Grip.None; OpenEntry(); return; }
        if (e.ClickCount == 2 || e.KeyModifiers.HasFlag(KeyModifiers.Control)) { _grip = Grip.None; Reset(); return; }
        // The first click of a double-click must never move a live fader, even for one frame.
        _grip = Grip.Waiting;
        _relative = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_grip == Grip.None) return;
        var at = e.GetPosition(this);
        if (_grip == Grip.Waiting)
        {
            var touch = e.Pointer.Type == PointerType.Touch;
            if (Math.Abs(at.X - _last.X) < (touch ? TouchThreshold : DragThreshold)) return;
            _grip = Grip.Dragging;
            if (touch)
            {
                _relative = true;
                _last = at;
                e.Pointer.Capture(this);
                e.PreventGestureRecognition();
                return;
            }
        }
        var fine = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        _relative |= fine;
        SetCurrentValue(ValueProperty, _relative
            ? Math.Clamp(Value + (at.X - _last.X) / Math.Max(1, Bounds.Width - 2 * Edge) * (fine ? FineSpeed : 1), 0, 1) : Share(at.X));
        _last = at;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_grip == Grip.None) return;
        var dragged = _grip == Grip.Dragging;
        _grip = Grip.None;
        if (!dragged && e.Pointer.Type == PointerType.Touch) return;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (dragged) Finished?.Invoke();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (_grip == Grip.Dragging) Finished?.Invoke();
        _grip = Grip.None;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Enter)
        {
            e.Handled = true;
            OpenEntry();
            return;
        }
        if (e.KeyModifiers == KeyModifiers.Shift && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            SetCurrentValue(ValueProperty, Math.Clamp(Value + (e.Key is Key.Right or Key.Up ? .001 : -.001), 0, 1));
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        Finished?.Invoke();
    }

    private double Share(double x) => Math.Clamp((x - Edge) / Math.Max(1, Bounds.Width - 2 * Edge), 0, 1);

    internal void Reset()
    {
        if (DefaultValue is not { } value) return;
        SetCurrentValue(ValueProperty, value);
        Finished?.Invoke();
    }

    /// <summary>A small field for an exact value in the unit that the bar shows.</summary>
    internal void OpenEntry()
    {
        if (!IsEffectivelyEnabled) return;
        var original = _format(Value);
        var box = new TextBox { Text = original, Width = 132 };
        AutomationProperties.SetName(box, "Value of " + _label);
        var flyout = new Flyout { Content = box, Placement = PlacementMode.BottomEdgeAlignedRight };
        box.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape || args.Key == Key.Enter && box.Text == original) flyout.Hide();
            else if (args.Key == Key.Enter)
            {
                if (Parse(box.Text) is not { } value) { box.SelectAll(); args.Handled = true; return; }
                flyout.Hide();
                SetCurrentValue(ValueProperty, value);
                Finished?.Invoke();
            }
            else return;
            args.Handled = true;
        };
        flyout.Opened += (_, _) => Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
        flyout.Closed += (_, _) => Focus();
        flyout.ShowAt(this);
    }

    // Linear controls can convert a typed number directly without searching rounded display strings.
    internal Func<double, double>? FromUnits { get; set; }

    /// <summary>Convert a typed number to a slider position. Nonlinear controls use the monotonic label function.</summary>
    internal double? Parse(string? text)
    {
        if (Number(text) is not { } wanted || !double.IsFinite(wanted)) return null;
        if (FromUnits is { } convert) return Math.Clamp(convert(wanted), 0, 1);
        if (Number(_format(0)) is not { } first || Number(_format(1)) is not { } last || first == last) return null;
        var rising = last > first;
        if (rising ? wanted <= first : wanted >= first) return 0;
        if (rising ? wanted >= last : wanted <= last) return 1;
        var (low, high) = (0d, 1d);
        // The text is rounded, so the middle between the two ends of the matching stretch is the best answer.
        for (var step = 0; step < 40; step++)
        {
            var middle = (low + high) / 2;
            if (Number(_format(middle)) is not { } number) return null;
            if (rising ? number < wanted : number > wanted) low = middle; else high = middle;
        }
        var start = high;
        (low, high) = (start, 1);
        for (var step = 0; step < 40; step++)
        {
            var middle = (low + high) / 2;
            if (Number(_format(middle)) is not { } number) return null;
            if (rising ? number <= wanted : number >= wanted) low = middle; else high = middle;
        }
        return Math.Clamp((start + low) / 2, 0, 1);
    }

    private static double? Number(string? text)
    {
        var clean = new string([.. (text ?? "").Trim().Replace('−', '-').Replace(',', '.').TakeWhile((letter, index) =>
            char.IsAsciiDigit(letter) || letter == '.' || index == 0 && letter is '-' or '+')]);
        return double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
    }
}

/// <summary>A row of short choices of which exactly one is active.</summary>
internal sealed class SegmentBar : Border
{
    private readonly List<ToggleButton> _buttons = [];
    private int _selected;

    internal event Action<int>? Chosen;

    public SegmentBar(params string[] labels)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (var index = 0; index < labels.Length; index++)
        {
            var choice = index;
            var button = new ToggleButton { Content = labels[index], Classes = { "segment" } };
            button.Click += (_, _) =>
            {
                SelectedIndex = choice;
                Chosen?.Invoke(choice);
            };
            _buttons.Add(button);
            row.Children.Add(button);
        }
        Background = Ui.Brush(StudioColors.Recessed);
        BorderBrush = Ui.Brush(StudioColors.Border);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(5);
        Padding = new Thickness(2);
        Child = row;
        SelectedIndex = 0;
    }

    /// <summary>Changes the marked choice without raising the event.</summary>
    internal int SelectedIndex
    {
        get => _selected;
        set
        {
            _selected = value;
            for (var index = 0; index < _buttons.Count; index++) _buttons[index].IsChecked = index == value;
        }
    }

    internal ToggleButton this[int index] => _buttons[index];
}
