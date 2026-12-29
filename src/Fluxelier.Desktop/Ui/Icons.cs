using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace Fluxelier.Desktop;

/// <summary>Original line icons on a grid of 16 × 16 units.</summary>
internal enum IconKind
{
    Undo, Redo, Folder, Save, Add, Library, Monitor, Lock, Moon, Search, Copy, Cut, Paste, Trash, Select, Tiles, Show, Sliders,
    Nodes, Keys, Play, Pause, Stop, Next, Close, Panel, Chevron, Wave, Swap, Grip, Star, StarFilled, Loop, Refresh, More, Up
}

/// <summary>Draws one icon in the text color of the control around it.</summary>
internal sealed class Icon : DrawnControl
{
    private static readonly Dictionary<IconKind, (Geometry Shape, bool Filled)> Shapes = new()
    {
        [IconKind.Undo] = Lines("M5.5,3 L2.5,6 L5.5,9 M2.5,6 H9.5 A3.75,3.75 0 0 1 9.5,13.5 H6"),
        [IconKind.Redo] = Lines("M10.5,3 L13.5,6 L10.5,9 M13.5,6 H6.5 A3.75,3.75 0 0 0 6.5,13.5 H10"),
        [IconKind.Folder] = Lines("M1.75,12.75 V3.5 H6 L7.5,5.5 H14.25 V12.75 Z"),
        [IconKind.Save] = Lines("M2.5,2.5 H11 L13.5,5 V13.5 H2.5 Z M5,2.5 V6 H10 V2.5 M5,13.5 V9.5 H11 V13.5"),
        [IconKind.Add] = Lines("M8,3 V13 M3,8 H13"),
        [IconKind.Library] = Lines("M2,5.5 H11 V13.5 H2 Z M5,5.5 V2.5 H14 V10.5 H11"),
        [IconKind.Monitor] = Lines("M1.75,2.75 H14.25 V10.75 H1.75 Z M8,10.75 V13.5 M5,13.5 H11"),
        [IconKind.Lock] = Lines("M3.5,7.25 H12.5 V13.5 H3.5 Z M5.5,7.25 V5 A2.5,2.5 0 0 1 10.5,5 V7.25"),
        [IconKind.Moon] = Lines("M13.25,9.6 A5.6,5.6 0 1 1 6.4,2.75 A4.5,4.5 0 0 0 13.25,9.6 Z"),
        [IconKind.Search] = Lines("M10.25,10.25 L14,14 M2.25,6.75 A4.5,4.5 0 1 1 11.25,6.75 A4.5,4.5 0 1 1 2.25,6.75"),
        [IconKind.Copy] = Lines("M5.5,5.5 H13.5 V13.5 H5.5 Z M10.5,5.5 V2.5 H2.5 V10.5 H5.5"),
        [IconKind.Cut] = Lines("M4.2,9.9 A1.9,1.9 0 1 0 4.2,13.7 A1.9,1.9 0 1 0 4.2,9.9 M11.8,9.9 A1.9,1.9 0 1 0 11.8,13.7 A1.9,1.9 0 1 0 11.8,9.9 M5.3,10.2 L11,2.25 M10.7,10.2 L5,2.25"),
        [IconKind.Paste] = Lines("M5.5,3.5 H3.25 V13.75 H12.75 V3.5 H10.5 M5.5,2.25 H10.5 V5 H5.5 Z"),
        [IconKind.Trash] = Lines("M2.5,4.5 H13.5 M6,4.5 V2.5 H10 V4.5 M4,4.5 L4.7,13.5 H11.3 L12,4.5 M6.75,7 V11 M9.25,7 V11"),
        [IconKind.Select] = Lines("M2.5,5 V2.5 H5 M11,2.5 H13.5 V5 M13.5,11 V13.5 H11 M5,13.5 H2.5 V11 M5.25,8.25 L7.25,10.25 L11,6"),
        [IconKind.Tiles] = Lines("M2.25,2.75 H6.75 V7 H2.25 Z M9.25,2.75 H13.75 V7 H9.25 Z M2.25,9.25 H6.75 V13.5 H2.25 Z M9.25,9.25 H13.75 V13.5 H9.25 Z"),
        [IconKind.Show] = Lines("M2.5,2.5 L6.5,5 L2.5,7.5 Z M9,5 H13.75 M2.5,11 H13.75 M2.5,13.75 H9"),
        [IconKind.Sliders] = Lines("M4,2.5 V13.5 M8,2.5 V13.5 M12,2.5 V13.5 M2.4,10 H5.6 M6.4,5.25 H9.6 M10.4,8.5 H13.6"),
        [IconKind.Nodes] = Lines("M6,2.25 H10 V5.5 H6 Z M1.5,10.5 H5.5 V13.75 H1.5 Z M10.5,10.5 H14.5 V13.75 H10.5 Z M8,5.5 V8 M3.5,10.5 V8 H12.5 V10.5"),
        [IconKind.Keys] = Lines("M1.75,3.25 H14.25 V12.75 H1.75 Z M5.9,3.25 V8.25 M10.1,3.25 V8.25 M5.9,8.25 V12.75 M10.1,8.25 V12.75"),
        [IconKind.Play] = Solid("M4,2.5 L13.25,8 L4,13.5 Z"),
        [IconKind.Pause] = Solid("M4,2.75 H6.75 V13.25 H4 Z M9.25,2.75 H12 V13.25 H9.25 Z"),
        [IconKind.Stop] = Solid("M3.5,3.5 H12.5 V12.5 H3.5 Z"),
        [IconKind.Next] = Solid("M3,2.75 L10.5,8 L3,13.25 Z M11,2.75 H13.25 V13.25 H11 Z"),
        [IconKind.Close] = Lines("M3.75,3.75 L12.25,12.25 M12.25,3.75 L3.75,12.25"),
        [IconKind.Panel] = Lines("M1.75,2.75 H14.25 V13.25 H1.75 Z M9.75,2.75 V13.25"),
        [IconKind.Chevron] = Lines("M3.5,5.75 L8,10.25 L12.5,5.75"),
        [IconKind.Wave] = Lines("M1.5,8 C3.25,1.5 6,1.5 8,8 S12.75,14.5 14.5,8"),
        [IconKind.Swap] = Lines("M5,3 L2,6 L5,9 M2,6 H11 M11,7 L14,10 L11,13 M14,10 H5"),
        [IconKind.Grip] = Solid("M5,2.5 H7 V4.5 H5 Z M9,2.5 H11 V4.5 H9 Z M5,7 H7 V9 H5 Z M9,7 H11 V9 H9 Z M5,11.5 H7 V13.5 H5 Z M9,11.5 H11 V13.5 H9 Z"),
        [IconKind.More] = Solid("M2,8 A1.5,1.5 0 1 1 5,8 A1.5,1.5 0 1 1 2,8 Z M6.5,8 A1.5,1.5 0 1 1 9.5,8 A1.5,1.5 0 1 1 6.5,8 Z M11,8 A1.5,1.5 0 1 1 14,8 A1.5,1.5 0 1 1 11,8 Z"),
        [IconKind.Up] = Lines("M8,13 V3.5 M3.75,7.5 L8,3.25 L12.25,7.5"),
        [IconKind.Star] = Lines(StarPath),
        [IconKind.StarFilled] = Solid(StarPath),
        [IconKind.Loop] = Lines("M11,2 L13.5,4.5 L11,7 M13.5,4.5 H5 A2.75,2.75 0 0 0 2.25,7.25 V8 M5,14 L2.5,11.5 L5,9 M2.5,11.5 H11 A2.75,2.75 0 0 0 13.75,8.75 V8"),
        [IconKind.Refresh] = Lines("M13,3 V6.5 H9.5 M13,6.5 A5.25,5.25 0 1 0 13.2,9.75")
    };
    private const string StarPath = "M8,1.9 L9.85,5.85 L14.2,6.4 L11,9.4 L11.8,13.7 L8,11.6 L4.2,13.7 L5,9.4 L1.8,6.4 L6.15,5.85 Z";

    private readonly Geometry _shape;
    private readonly bool _filled;

    static Icon() => AffectsRender<Icon>(TextElement.ForegroundProperty);

    public Icon(IconKind kind, double size = 16)
    {
        (_shape, _filled) = Shapes[kind];
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
    }

    protected override void Draw(DrawingContext context) => Draw(context, _shape, _filled, new Rect(Bounds.Size), TextElement.GetForeground(this));

    /// <summary>For controls that draw themselves.</summary>
    internal static void Draw(DrawingContext context, IconKind kind, Rect area, IBrush color) => Draw(context, Shapes[kind].Shape, Shapes[kind].Filled, area, color);

    private static void Draw(DrawingContext context, Geometry shape, bool filled, Rect area, IBrush? color)
    {
        using var place = context.PushTransform(Matrix.CreateScale(area.Width / 16, area.Height / 16) * Matrix.CreateTranslation(area.X, area.Y));
        context.DrawGeometry(filled ? color : null, filled ? null : new Pen(color, 1.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), shape);
    }

    private static (Geometry, bool) Lines(string path) => (Geometry.Parse(path), false);
    private static (Geometry, bool) Solid(string path) => (Geometry.Parse(path), true);
}

/// <summary>What a button with an icon gives up in a bar that has no room for everything.</summary>
internal enum IconRoom { KeepsBoth, DropsLabel, DropsIcon, IconOnly }

/// <summary>Icon and text of a button. A text that ends with ▾ gets the arrow as an icon, too.</summary>
internal sealed class IconLabel : StackPanel
{
    /// <summary>Set on a bar to make its buttons narrower.</summary>
    public static readonly AttachedProperty<bool> NarrowProperty =
        AvaloniaProperty.RegisterAttached<IconLabel, Control, bool>("Narrow", inherits: true);

    private readonly Control _icon;
    private readonly TextBlock _label;
    private readonly IconRoom _room;

    public IconLabel(IconKind icon, string? text, IconRoom room, double size)
    {
        _room = room;
        Orientation = Orientation.Horizontal;
        Spacing = 7;
        HorizontalAlignment = HorizontalAlignment.Center;
        var menu = text?.EndsWith(" ▾", StringComparison.Ordinal) == true;
        _icon = new Icon(icon, size);
        _label = new TextBlock { Text = menu ? text![..^2] : text, VerticalAlignment = VerticalAlignment.Center };
        Children.Add(_icon);
        Children.Add(_label);
        if (menu) Children.Add(new Icon(IconKind.Chevron, 9));
        Arrange();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == NarrowProperty) Arrange();
    }

    private void Arrange()
    {
        var narrow = GetValue(NarrowProperty);
        _label.IsVisible = _room != IconRoom.IconOnly && !(narrow && _room == IconRoom.DropsLabel);
        _icon.IsVisible = !(narrow && _room == IconRoom.DropsIcon);
    }
}
