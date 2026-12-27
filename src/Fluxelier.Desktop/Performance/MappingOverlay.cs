using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Tells what a control does, so that a knob, a pad or a key can do the same.</summary>
internal static class Mappable
{
    private static readonly AttachedProperty<Func<ControlTarget?>?> TargetProperty =
        AvaloniaProperty.RegisterAttached<Control, Func<ControlTarget?>?>("Target", typeof(Mappable));

    /// <param name="target">Null while the control has nothing to do, for example without a selected clip.</param>
    internal static T Maps<T>(this T control, Func<ControlTarget?> target) where T : Control
    {
        control.SetValue(TargetProperty, target);
        return control;
    }

    internal static T Maps<T>(this T control, ControlTarget target) where T : Control => control.Maps(() => target);
    internal static ControlTarget? Read(Control control) => control.GetValue(TargetProperty)?.Invoke();
    internal static bool Is(Control control) => control.GetValue(TargetProperty) is not null;
}

/// <summary>
/// Lies over a window while controls are mapped. It covers each control that can be mapped with a field that names its knob, pad or
/// key. Everything between the fields keeps working, so other tabs, layers and menus stay in reach.
/// </summary>
internal sealed class MappingOverlay : DrawnControl
{
    private sealed record Spot(Rect Area, ControlTarget Target, string Label);
    private static readonly IBrush Free = Ui.Brush("#40B5C7D9"), Used = Ui.Brush("#66D7AD73"), Plate = Ui.Brush("#E6141311"), Letters = Ui.Brush(StudioColors.Focus);
    private static readonly IPen FreeLine = Line(StudioColors.Selection, 1), UsedLine = Line(StudioColors.Accent, 1), ChosenLine = Line(StudioColors.Focus, 2.5);
    private readonly MixerEngine _engine;
    private readonly Visual _root;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private Spot[] _spots = [];
    private ControlTarget? _chosen;

    internal event Action<ControlTarget>? Picked;
    internal event Action<ControlTarget>? Cleared;

    public MappingOverlay(MixerEngine engine, Visual root)
    {
        (_engine, _root) = (engine, root);
        Cursor = new Cursor(StandardCursorType.Hand);
        AutomationProperties.SetName(this, "Controls that can be mapped");
        _timer.Tick += (_, _) => Refresh();
        AttachedToVisualTree += (_, _) => { Refresh(); _timer.Start(); };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    internal ControlTarget? Chosen
    {
        get => _chosen;
        set
        {
            _chosen = value;
            InvalidateVisual();
        }
    }

    internal IReadOnlyList<ControlTarget> Targets => [.. _spots.Select(spot => spot.Target)];
    internal string? LabelOf(ControlTarget target) => _spots.FirstOrDefault(spot => spot.Target == target)?.Label;
    internal Rect? AreaOf(ControlTarget target) => _spots.FirstOrDefault(spot => spot.Target == target)?.Area;

    /// <summary>The controls move while a list scrolls or another tab opens, so the fields follow them.</summary>
    internal void Refresh()
    {
        var used = _engine.Project.MidiBindings.ToLookup(binding => _engine.ResolveMidiTarget(binding.Target));
        var spots = new List<Spot>();
        foreach (var control in _root.GetVisualDescendants().OfType<Control>())
        {
            if (!Mappable.Is(control) || !control.IsEffectivelyVisible || Mappable.Read(control) is not { } target || VisibleArea(control) is not { } area) continue;
            spots.Add(new(area, target, Describe([.. used[_engine.ResolveMidiTarget(target)]])));
        }
        if (spots.SequenceEqual(_spots)) return;
        _spots = [.. spots];
        InvalidateVisual();
    }

    private Rect? VisibleArea(Control control)
    {
        if (control.TransformToVisual(_root) is not { } way) return null;
        var area = new Rect(control.Bounds.Size).TransformToAABB(way);
        for (var parent = control.GetVisualParent(); parent is not null && parent != _root; parent = parent.GetVisualParent())
            if (parent.ClipToBounds && parent.TransformToVisual(_root) is { } outer) area = area.Intersect(new Rect(parent.Bounds.Size).TransformToAABB(outer));
        return area is { Width: >= 8, Height: >= 8 } ? area : null;
    }

    internal static string Describe(IReadOnlyList<MidiBinding> bindings)
    {
        if (bindings.Count == 0) return "";
        var first = bindings[0];
        var name = first.Device == KeyboardControl.Device ? MainWindow.KeyName(MidiControlKey.From(first))
            : (first.Channel == 0 ? "" : (first.Channel + 1).ToString(CultureInfo.InvariantCulture) + "·") + (first.Kind == MidiMessageKind.Note ? "N " : "CC ") + first.Number.ToString(CultureInfo.InvariantCulture);
        return bindings.Count == 1 ? name : $"{name} +{bindings.Count - 1}";
    }

    protected override void Draw(DrawingContext context)
    {
        foreach (var spot in _spots)
        {
            var area = spot.Area.Deflate(.5);
            var chosen = spot.Target == _chosen;
            context.DrawRectangle(spot.Label.Length > 0 ? Used : Free, chosen ? ChosenLine : spot.Label.Length > 0 ? UsedLine : FreeLine, chosen ? area.Deflate(1) : area, 3, 3);
            var text = chosen && spot.Label.Length == 0 ? "?" : spot.Label;
            if (text.Length == 0) continue;
            var label = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI", weight: FontWeight.SemiBold), 11, Letters)
            { MaxTextWidth = Math.Max(10, area.Width - 6), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            var size = new Size(label.WidthIncludingTrailingWhitespace + 6, Math.Min(area.Height, label.Height + 1));
            var plate = new Rect(area.Center - new Point(size.Width / 2, size.Height / 2), size);
            context.DrawRectangle(Plate, null, plate, 2, 2);
            context.DrawText(label, new Point(plate.X + 3, area.Center.Y - label.Height / 2));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        // Small controls can lie inside a larger one.
        if (_spots.Where(spot => spot.Area.Contains(e.GetPosition(this))).MinBy(spot => spot.Area.Width * spot.Area.Height) is not { } spot) return;
        e.Handled = true;
        var point = e.GetCurrentPoint(this).Properties;
        if (point.IsRightButtonPressed) Cleared?.Invoke(spot.Target);
        else Picked?.Invoke(spot.Target);
    }

    private static ImmutablePen Line(string color, double width) => new(Color.Parse(color).ToUInt32(), width);
}
