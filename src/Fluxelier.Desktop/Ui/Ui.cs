using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal static class Ui
{
    public static unsafe Bitmap BitmapFromPixels(ThumbnailPixels pixels)
    {
        fixed (byte* data = pixels.Rgba)
            return new Bitmap(PixelFormat.Rgba8888, pixels.Premultiplied ? AlphaFormat.Premul : AlphaFormat.Unpremul,
                (IntPtr)data, new PixelSize(pixels.Width, pixels.Height), new Vector(96, 96), pixels.Width * 4);
    }

    public static IBrush Brush(string hex) => StudioColors.Brush(hex);
    public static void ConfigureFader(Slider slider,string name)
    {
        slider.MinHeight = 36; slider.SmallChange = .01; slider.LargeChange = .1;
        slider.Height = 36;
        slider.Resources["SliderPreContentMargin"] = new GridLength(6);
        slider.Resources["SliderPostContentMargin"] = new GridLength(6);
        Avalonia.Automation.AutomationProperties.SetName(slider,name);
    }
    public static Control Fader(Slider slider,string name,bool inlineValue = false)
    {
        ConfigureFader(slider,name);
        var value = Text($"{slider.Value*100:0}%",12,StudioColors.Text,true);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        slider.PropertyChanged += (_,e) => { if (e.Property == Slider.ValueProperty) value.Text = $"{slider.Value*100:0}%"; };
        if (inlineValue) return Columns("*,44",slider,value);
        var panel = Stack(value,slider); panel.Spacing = 0; panel.VerticalAlignment = VerticalAlignment.Center;
        return panel;
    }
    public static TextBlock Text(string value, double size = 13, string color = StudioColors.Text, bool bold = false) => new()
    {
        Text = value, FontSize = size, Foreground = Brush(color), FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };
    public static Button Button(string label, Action click, string? style = null)
    {
        var button = new Button { Content = label, VerticalAlignment = VerticalAlignment.Center };
        if (style is not null) button.Classes.Add(style);
        button.Click += (_, _) => click();
        return button;
    }
    /// <summary>Adds an icon to a button. Its content stays the plain text, so the text can still be read and replaced.</summary>
    public static T WithIcon<T>(T button, IconKind icon, IconRoom room = IconRoom.KeepsBoth, double size = 16) where T : ContentControl
    {
        button.ContentTemplate = new FuncDataTemplate<string>((text, _) => new IconLabel(icon, text, room, size));
        if (room is IconRoom.IconOnly or IconRoom.DropsLabel && string.IsNullOrEmpty(AutomationProperties.GetName(button)) && button.Content is string name)
            AutomationProperties.SetName(button, name.TrimEnd('▾', ' '));
        return button;
    }
    /// <summary>A button for a bar: no outline until the pointer or the focus is on it.</summary>
    public static Button BarButton(string label, IconKind icon, Action click, IconRoom room = IconRoom.KeepsBoth, string? tip = null)
    {
        var button = WithIcon(Button(label, click, "quiet"), icon, room);
        if (tip is not null) ToolTip.SetTip(button, tip);
        return button;
    }
    public static Button BarMenu(string label, IconKind icon, FlyoutBase flyout, IconRoom room = IconRoom.KeepsBoth, string? tip = null)
    {
        var button = WithIcon(new Button { Content = label, Flyout = flyout, VerticalAlignment = VerticalAlignment.Center, Classes = { "quiet" } }, icon, room);
        if (tip is not null) ToolTip.SetTip(button, tip);
        return button;
    }
    public static ToggleButton BarToggle(ToggleButton toggle, IconKind icon, IconRoom room = IconRoom.KeepsBoth)
    {
        toggle.Classes.Add("quiet");
        toggle.VerticalAlignment = VerticalAlignment.Center;
        return WithIcon(toggle, icon, room);
    }
    public static Border Separator() => new()
    {
        Width = 1, Height = 22, Background = Brush(StudioColors.Border), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0)
    };
    public static MenuItem MenuAction(string label, Action click)
    {
        var item = new MenuItem { Header = label };
        item.Click += (_, _) => click();
        return item;
    }
    public static StackPanel Stack(params Control[] controls)
    {
        var panel = new StackPanel { Spacing = 8 };
        foreach (var control in controls) panel.Children.Add(control);
        return panel;
    }
    public static StackPanel Row(params Control[] controls)
    {
        var panel = Stack(controls); panel.Orientation = Orientation.Horizontal;
        foreach (var control in controls) control.VerticalAlignment = VerticalAlignment.Center;
        return panel;
    }
    public static Grid Columns(string widths, params Control[] controls)
    {
        var grid = new Grid { ColumnDefinitions = new(widths), ColumnSpacing = 8 };
        for (var i = 0; i < controls.Length; i++)
        { controls[i].VerticalAlignment = VerticalAlignment.Center; Place(grid, controls[i], i); }
        return grid;
    }
    public static Control Field(string label, Control input)
    {
        input.HorizontalAlignment = HorizontalAlignment.Stretch;
        var caption = Text(label, 12, StudioColors.Muted);
        if (input.Focusable && string.IsNullOrEmpty(AutomationProperties.GetName(input)) &&
            AutomationProperties.GetLabeledBy(input) is null)
            AutomationProperties.SetLabeledBy(input, caption);
        var field = Stack(caption, input);
        field.Spacing = 5;
        return field;
    }
    public static ScrollViewer InspectorScroll(Control content)
    {
        var scroll = new ScrollViewer
        {
            Content = content, AllowAutoHide = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BringIntoViewOnFocusChange = true
        };
        scroll.Classes.Add("inspectorScroll");
        // The cards keep the width of the pinned ones above them as long as nothing has to scroll.
        void Fit() => scroll.Padding = new Thickness(0, 0, scroll.Extent.Height > scroll.Viewport.Height + .5 ? 6 : 0, 0);
        scroll.ScrollChanged += (_, _) => Fit();
        scroll.SizeChanged += (_, _) => Fit();
        return scroll;
    }
    public static Border DialogFooter(params Button[] actions)
    {
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 8, LineSpacing = 8 };
        foreach (var action in actions)
        {
            action.Classes.Add("dialogAction");
            row.Children.Add(action);
        }
        return new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Brush(StudioColors.Border),
            Padding = new Thickness(0, 12, 0, 0), Child = row
        };
    }
    public static TextBlock Help(string text)
    {
        var block = Text(text, 12, StudioColors.Muted); block.TextWrapping = TextWrapping.Wrap;
        block.TextTrimming = TextTrimming.None; return block;
    }
    public static Border Card(Control child, int padding = 16) => new()
    {
        Background = Brush(StudioColors.Surface), BorderBrush = Brush(StudioColors.Border), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(5), Padding = new Thickness(padding), Child = child
    };
    public static void Place(Grid grid, Control control, int column, int row = 0)
    { Grid.SetColumn(control, column); Grid.SetRow(control, row); grid.Children.Add(control); }
}
