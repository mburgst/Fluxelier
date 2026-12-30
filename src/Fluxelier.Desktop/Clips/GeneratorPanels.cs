using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>The settings of a text clip, right in the Clip tab. The picture follows while somebody types.</summary>
internal sealed class TextClipPanel : StackPanel
{
    private static readonly (TitleMotion Motion, string Name, string Tip)[] Motions =
    [
        (TitleMotion.Still, "Still", "The text just stands there"),
        (TitleMotion.Typewriter, "Typewriter", "One letter after the other"),
        (TitleMotion.Rise, "Letters rise", "Each letter comes up from its line"),
        (TitleMotion.Fade, "Letters fade in", "Each letter appears softly"),
        (TitleMotion.Wave, "Wave", "The line moves like a flag"),
        (TitleMotion.Beat, "On the beat", "The text jumps with every beat"),
        (TitleMotion.Ticker, "Ticker", "One long line from right to left, again and again"),
        (TitleMotion.Credits, "Credits", "All lines from the bottom to the top"),
        (TitleMotion.ScaleUp, "Scale up", "Grow from the start scale to the chosen size"),
        (TitleMotion.ScaleDown, "Scale down", "Shrink from the chosen size to the end scale"),
        (TitleMotion.Bounce, "Bounce", "Spring into place at the chosen size")
    ];
    // They have pictures instead of letters.
    private static readonly string[] Symbols = ["Webdings", "Wingdings", "Symbol", "MDL2", "Icons", "Emoji", "Marlett", "HoloLens", "Dingbats"];
    private static string[]? _fonts;
    private static readonly TitleAlignment[] Alignments = [TitleAlignment.Left, TitleAlignment.Center, TitleAlignment.Right];

    private readonly TextBox _text = new() { PlaceholderText = "Your text", TextWrapping = TextWrapping.Wrap },
        _subtitle = new() { PlaceholderText = "Second line, smaller (optional)", MaxLength = TitleGraphic.MaximumCharacters, MinHeight = 36 },
        _time = new() { MinHeight = 36, Width = 84, MaxLength = 8 };
    private readonly ComboBox _font = new() { MinHeight = 36, HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420 };
    private readonly ToggleButton _bold = new() { Content = "B", FontWeight = FontWeight.Bold, Width = 36, MinHeight = 36, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly Button _color = new() { Width = 44, MinHeight = 36, Classes = { "swatch" } };
    private readonly SegmentBar _look = new("Box", "Plain", "Shadow", "Outline"), _align = new("Left", "Center", "Right");
    private readonly ComboBox _motion = new() { MinHeight = 36, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _loop = new() { Content = "Loop", MinHeight = 36 };
    private readonly ValueBar _duration = new("Duration", value => $"{SecondsAt(value):0.##} s") { DefaultValue = TimePlace(1) },
        _scale = new("Start scale", value => ScaleAt(value).ToString("P0")) { DefaultValue = ScalePlace(.5) };
    private readonly Button _pasteStyle;
    private TitleGraphic? _style;
    private readonly ValueBar _size = new("Size", value => SizeAt(value).ToString("P0")) { DefaultValue = PlaceOf(1) },
        _speed = new("Speed", value => new TitleGraphic("") { Speed = value }.SpeedFactor.ToString("0.0#×")) { DefaultValue = .5, Origin = .5 },
        _x = new("Left – right", OffsetText) { DefaultValue = .5, Origin = .5 }, _y = new("Up – down", OffsetText) { DefaultValue = .5, Origin = .5 };
    private readonly Control _timeRow;
    private readonly TextBlock _hint = Ui.Help("");
    private ClipDefinition? _clip;
    private TitleGraphic _graphic = new("");
    private bool _filling;

    /// <summary>A new graphic, and a name for the field that changed. Changes of one field in a row are one step in the history.</summary>
    internal event Action<TitleGraphic, string>? Changed;
    internal event Action? Finished;

    public TextClipPanel()
    {
        Spacing = 6;
        ScrollViewer.SetVerticalScrollBarVisibility(_text, ScrollBarVisibility.Auto);
        _color.Click += (_, _) => OpenColor();
        ToolTip.SetTip(_bold, "Bold letters");
        ToolTip.SetTip(_color, "Color of the letters");
        _font.ItemTemplate = new FuncDataTemplate<string>((name, _) => new TextBlock { Text = name, FontFamily = name is null ? FontFamily.Default : new FontFamily(name), TextTrimming = TextTrimming.CharacterEllipsis });
        _timeRow = Ui.Columns("*,Auto", Ui.Text("Counts down from", 13), _time);
        foreach (var (control, name) in new (Control, string)[] { (_text, "Text"), (_subtitle, "Second line"), (_time, "Time in minutes and seconds"), (_font, "Font"), (_bold, "Bold"), (_color, "Text color"),
            (_motion, "Motion of the text"), (_look, "Background of the letters"), (_align, "Alignment") }) AutomationProperties.SetName(control, name);
        AutomationProperties.SetName(_loop, "Loop text motion");
        AutomationProperties.SetName(_duration, "Motion duration in seconds");
        ToolTip.SetTip(_duration, "Seconds in one direction. Loop adds a return trip of the same duration.");
        ToolTip.SetTip(_loop, "Return to the starting size and repeat.");
        ToolTip.SetTip(_scale, "Percentage of the chosen size at the small end of the movement.");
        var copy = Ui.Button("Copy style", CopyStyle);
        _pasteStyle = Ui.Button("Paste style", PasteStyle);
        _pasteStyle.IsEnabled = false;
        var reset = Ui.Button("Reset", () => Commit("reset", graphic => new(graphic.Text, graphic.Subtitle, graphic.Seconds)));
        AutomationProperties.SetName(reset, "Reset title style");
        ToolTip.SetTip(copy, "Remember the appearance, position and motion for another title.");
        ToolTip.SetTip(_pasteStyle, "Keep this title's words and countdown. Unsupported motion stays as it is.");
        ToolTip.SetTip(reset, "Restore the default style, position and motion. Keep the words and countdown.");
        foreach (var button in new[] { copy, _pasteStyle, reset })
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.MinHeight = 36;
            button.Padding = new Thickness(5, 2);
        }
        var styles = Ui.Columns("*,*,Auto", copy, _pasteStyle, reset);
        styles.ColumnSpacing = 4;
        var place = Ui.Columns("*,*", _x, _y);
        var moving = Ui.Columns("*,*", _motion, Ui.Stack(_speed, _loop));
        var face = Ui.Columns("*,Auto,Auto", _font, _bold, _color);
        place.ColumnSpacing = moving.ColumnSpacing = face.ColumnSpacing = 6;
        Children.AddRange([_text, _subtitle, _timeRow, face, _look, _align, _size, moving, _duration, _scale, place, styles, _hint]);

        _text.TextChanged += (_, _) => Change("text", graphic => graphic with { Text = _text.Text ?? "" });
        _subtitle.TextChanged += (_, _) => Change("subtitle", graphic => graphic with { Subtitle = (_subtitle.Text ?? "").Trim() });
        _time.TextChanged += (_, _) => { if (TitleGraphic.ReadTime(_time.Text) is { } seconds) Change("time", graphic => graphic with { Seconds = seconds }); };
        foreach (var box in new[] { _text, _subtitle, _time }) box.LostFocus += (_, _) => { Finished?.Invoke(); if (_clip is { } clip) Show(clip); };
        _font.DropDownOpened += (_, _) => FillFonts();
        _font.SelectionChanged += (_, _) => { if (_font.SelectedItem is string name) Commit("font", graphic => graphic with { Font = name == DefaultFont ? null : name }); };
        _bold.IsCheckedChanged += (_, _) => Commit("bold", graphic => graphic with { Light = _bold.IsChecked != true });
        _look.Chosen += index => Commit("look", graphic => graphic with { Look = (TitleLook)index });
        _align.Chosen += index => Commit("align", graphic => graphic with { Alignment = Alignments[index] });
        _motion.SelectionChanged += (_, _) => { if (_motion.SelectedItem is ComboBoxItem { Tag: TitleMotion motion }) Commit("motion", graphic => graphic with { Motion = motion }); };
        Wire(_size, "size", (graphic, value) => graphic with { Size = Math.Round(SizeAt(value), 3) });
        Wire(_speed, "speed", (graphic, value) => graphic with { Speed = value });
        Wire(_duration, "duration", (graphic, value) => graphic with { MotionSeconds = Math.Round(SecondsAt(value), 2) });
        Wire(_scale, "scale", (graphic, value) => graphic with { MotionScale = Math.Round(ScaleAt(value), 2) });
        _loop.IsCheckedChanged += (_, _) => Commit("loop", graphic => graphic with { MotionLoop = _loop.IsChecked == true });
        Wire(_x, "x", (graphic, value) => graphic with { X = OffsetAt(value) });
        Wire(_y, "y", (graphic, value) => graphic with { Y = OffsetAt(value) });
    }

    internal TextBox TextField => _text;
    internal ComboBox Motion => _motion;
    internal SegmentBar Look => _look;
    internal ValueBar Size => _size;

    private void CopyStyle()
    {
        _style = _graphic with { Text = "", Subtitle = "", Seconds = 60 };
        _pasteStyle.IsEnabled = true;
        _hint.Text = "Style copied. Select another title to paste it.";
        _hint.IsVisible = true;
    }

    private void PasteStyle()
    {
        if (_clip is null || _style is not { } style) return;
        var compatible = TitleGraphic.MotionsFor(_clip.Source).Contains(style.Motion);
        if (!compatible)
            style = style with
            {
                Motion = _graphic.Motion, Speed = _graphic.Speed, MotionLoop = _graphic.MotionLoop,
                MotionScale = _graphic.MotionScale, MotionSeconds = _graphic.MotionSeconds
            };
        Commit("paste", graphic => style with { Text = graphic.Text, Subtitle = graphic.Subtitle, Seconds = graphic.Seconds });
        if (!compatible)
        {
            _hint.Text = "This title keeps its own motion. The copied motion is unavailable here.";
            _hint.IsVisible = true;
        }
    }

    // Logarithmic travel keeps short entrances easy to adjust.
    private static double SecondsAt(double value) => TitleGraphic.MinimumMotionSeconds *
        Math.Pow(TitleGraphic.MaximumMotionSeconds / TitleGraphic.MinimumMotionSeconds, value);
    private static double TimePlace(double seconds) => Math.Log(seconds / TitleGraphic.MinimumMotionSeconds) /
        Math.Log(TitleGraphic.MaximumMotionSeconds / TitleGraphic.MinimumMotionSeconds);
    private static double ScaleAt(double value) => TitleGraphic.MinimumMotionScale +
        value * (TitleGraphic.MaximumMotionScale - TitleGraphic.MinimumMotionScale);
    private static double ScalePlace(double scale) => (scale - TitleGraphic.MinimumMotionScale) /
        (TitleGraphic.MaximumMotionScale - TitleGraphic.MinimumMotionScale);

    private const string DefaultFont = "Segoe UI";
    private static double SizeAt(double place) => TitleGraphic.MinimumSize * Math.Pow(TitleGraphic.MaximumSize / TitleGraphic.MinimumSize, place);
    private static double PlaceOf(double size) => Math.Log(size / TitleGraphic.MinimumSize) / Math.Log(TitleGraphic.MaximumSize / TitleGraphic.MinimumSize);
    private static double OffsetAt(double place) => Math.Round((place - .5) * 2 * TitleGraphic.MaximumOffset, 4);
    private static string OffsetText(double place) => (OffsetAt(place) * 100).ToString("+0' %';-0' %';0' %'", CultureInfo.CurrentCulture);

    private void Wire(ValueBar bar, string field, Func<TitleGraphic, double, TitleGraphic> write)
    {
        bar.ValueChanged += (_, _) => Change(field, graphic => write(graphic, bar.Value));
        bar.Finished += () => Finished?.Invoke();
    }

    private void Commit(string field, Func<TitleGraphic, TitleGraphic> write)
    {
        Change(field, write);
        if (!_filling) Finished?.Invoke();
    }

    private void Change(string field, Func<TitleGraphic, TitleGraphic> write)
    {
        if (_filling || _clip is not { } clip) return;
        var next = write(_graphic);
        // An empty field while somebody types is no text yet. The picture keeps the last one until then.
        _hint.Text = next.IsValidFor(clip) ? "" : string.IsNullOrWhiteSpace(next.Text) && clip.Source != GeneratorCatalog.Countdown ? "The clip shows the last text until you type a new one." : "This text is too long.";
        _hint.IsVisible = _hint.Text.Length > 0;
        if (_hint.IsVisible || next == _graphic) return;
        _graphic = next;
        Changed?.Invoke(next, field);
    }

    internal void Show(ClipDefinition clip)
    {
        var other = !ReferenceEquals(_clip, clip);
        _clip = clip;
        _graphic = TitleGraphic.For(clip);
        var (timer, text) = (clip.Source == GeneratorCatalog.Countdown, clip.Source == GeneratorCatalog.Text);
        _filling = true;
        try
        {
            void Fill(TextBox box, string value) { if ((other || !box.IsKeyboardFocusWithin) && box.Text != value) box.Text = value; }
            _text.AcceptsReturn = text;
            _text.MaxLength = text ? TitleGraphic.MaximumTextCharacters : TitleGraphic.MaximumCharacters;
            _text.MinHeight = text ? 68 : 36;
            _text.MaxHeight = 150;
            _text.PlaceholderText = timer ? "Label (optional)" : "Your text";
            Fill(_text, _graphic.Text);
            Fill(_subtitle, _graphic.Subtitle);
            Fill(_time, $"{_graphic.Seconds / 60}:{_graphic.Seconds % 60:00}");
            _subtitle.IsVisible = !timer;
            _timeRow.IsVisible = timer;
            var font = _graphic.Font ?? DefaultFont;
            if (_font.ItemsSource is not string[] known || !known.Contains(font)) _font.ItemsSource = new[] { font };
            _font.SelectedItem = font;
            _bold.IsChecked = !_graphic.Light;
            _color.Background = Ui.Brush(RgbColor.FromPacked(_graphic.Color).Hex);
            _look.SelectedIndex = (int)_graphic.Look;
            _align.SelectedIndex = _graphic.Alignment == TitleAlignment.Automatic ? clip.Source == GeneratorCatalog.LowerThird ? 0 : 1 : Array.IndexOf(Alignments, _graphic.Alignment);
            _size.Value = PlaceOf(_graphic.Size);
            _speed.Value = _graphic.Speed;
            (_x.Value, _y.Value) = (.5 + _graphic.X / 2 / TitleGraphic.MaximumOffset, .5 + _graphic.Y / 2 / TitleGraphic.MaximumOffset);
            var motions = TitleGraphic.MotionsFor(clip.Source);
            if (other)
            {
                _motion.ItemsSource = Motions.Where(entry => motions.Contains(entry.Motion)).Select(entry =>
                {
                    var item = new ComboBoxItem { Content = entry.Name, Tag = entry.Motion };
                    ToolTip.SetTip(item, entry.Tip);
                    return item;
                }).ToArray();
                _hint.IsVisible = false;
            }
            _motion.SelectedItem = _motion.Items.OfType<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, _graphic.Motion));
            _speed.IsVisible = !_graphic.IsScaleMotion;
            _speed.IsEnabled = _graphic.Motion is not (TitleMotion.Still or TitleMotion.Beat);
            _duration.IsVisible = _scale.IsVisible = _loop.IsVisible = _graphic.IsScaleMotion;
            if (_graphic.IsScaleMotion)
            {
                _scale.Label = _graphic.Motion == TitleMotion.ScaleDown ? "End scale" : "Start scale";
                AutomationProperties.SetName(_scale, _scale.Label);
                _scale.Value = ScalePlace(_graphic.MotionScale);
                _duration.Value = TimePlace(_graphic.MotionSeconds);
                _loop.IsChecked = _graphic.MotionLoop;
            }
        }
        finally { _filling = false; }
    }

    /// <summary>For a new clip: the next key replaces the example text.</summary>
    internal void StartTyping()
    {
        _text.Focus();
        _text.SelectAll();
    }

    private void FillFonts()
    {
        if (ReferenceEquals(_font.ItemsSource, _fonts) && _fonts is not null) return;
        _fonts ??= [.. FontManager.Current.SystemFonts.Select(family => family.Name).Where(name => name.Length > 0 && !name.StartsWith('@') && !Symbols.Any(symbol => name.Contains(symbol, StringComparison.OrdinalIgnoreCase)))
            .Append(DefaultFont).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];
        var selected = _graphic.Font ?? DefaultFont;
        _filling = true;
        _font.ItemsSource = _fonts.Contains(selected) ? _fonts : [selected, .. _fonts];
        _font.SelectedItem = selected;
        _filling = false;
    }

    private void OpenColor()
    {
        var panel = new ColorPanel("Text color", RgbColor.FromPacked(_graphic.Color));
        panel.Changed += color => { Change("color", graphic => graphic with { Color = color.Packed }); _color.Background = Ui.Brush(color.Hex); };
        panel.Finished += () => Finished?.Invoke();
        new Flyout { Content = panel, Placement = PlacementMode.LeftEdgeAlignedTop }.ShowAt(_color);
    }
}

/// <summary>The settings of a color clip.</summary>
internal sealed class ColorClipPanel : StackPanel
{
    private readonly SegmentBar _shape = new("Plain", "Linear", "Round"), _end = new("First", "Second");
    private readonly ColorPanel _picker = new("Color", RgbColor.FromPacked(ColorFill.DefaultColor)) { Width = double.NaN };
    private readonly ValueBar _angle = new("Direction", value => $"{value * 360:0}°") { DefaultValue = .25 };
    private readonly Grid _stops;
    private ColorFill _fill = new();
    private bool _filling;

    internal event Action<ColorFill, string>? Changed;
    internal event Action? Finished;
    internal SegmentBar Shape => _shape;
    internal ColorPanel Picker => _picker;

    public ColorClipPanel()
    {
        Spacing = 8;
        AutomationProperties.SetName(_shape, "Kind of color");
        AutomationProperties.SetName(_end, "Edited color");
        var swap = Ui.Button("Swap stops", () =>
        {
            if (_fill.Shape == FillShape.Plain) return;
            Change(_fill with { Color = _fill.Second, Second = _fill.Color }, "swap");
            ShowColor();
            Finished?.Invoke();
        });
        swap.MinHeight = 36;
        swap.Padding = new Thickness(6, 2);
        ToolTip.SetTip(swap, "Exchange the two colors without changing the gradient shape or direction.");
        _shape.HorizontalAlignment = _end.HorizontalAlignment = HorizontalAlignment.Left;
        _stops = Ui.Columns("*,Auto", _end, swap);
        Children.AddRange([_shape, _stops, _picker, _angle]);
        _shape.Chosen += index => { Change(_fill with { Shape = (FillShape)index }, "shape"); Finished?.Invoke(); };
        _end.Chosen += _ => ShowColor();
        _picker.Changed += color => Change(_end.SelectedIndex == 0 || _fill.Shape == FillShape.Plain ? _fill with { Color = color.Packed } : _fill with { Second = color.Packed }, "color" + _end.SelectedIndex);
        _picker.Finished += () => Finished?.Invoke();
        _angle.ValueChanged += (_, _) => Change(_fill with { Angle = Math.Round(_angle.Value * 360) }, "angle");
        _angle.Finished += () => Finished?.Invoke();
    }

    private void Change(ColorFill fill, string field)
    {
        if (_filling || fill == _fill) return;
        _fill = fill;
        Changed?.Invoke(fill, field);
    }

    internal void Show(ClipDefinition clip)
    {
        var next = ColorFill.For(clip);
        _filling = true;
        try
        {
            var refresh = _fill != next;
            _fill = next;
            _shape.SelectedIndex = (int)_fill.Shape;
            _stops.IsVisible = _fill.Shape != FillShape.Plain;
            _angle.IsVisible = _fill.Shape == FillShape.Linear;
            _angle.Value = _fill.Angle / 360;
            if (_fill.Shape == FillShape.Plain && _end.SelectedIndex != 0)
            {
                _end.SelectedIndex = 0;
                refresh = true;
            }
            if (refresh || !_shown) ShowColor();
            _shown = true;
        }
        finally { _filling = false; }
    }
    private bool _shown;

    private void ShowColor() => _picker.Show(RgbColor.FromPacked(_end.SelectedIndex == 0 ? _fill.Color : _fill.Second));
}

public sealed partial class MainWindow
{
    private readonly TextClipPanel _textClip = new();
    private readonly ColorClipPanel _colorClip = new();
    private Control _textCard = null!, _colorCard = null!;

    private void BuildGeneratorCards()
    {
        _textCard = EditOnly(Ui.Card(_textClip, 8));
        _colorCard = EditOnly(Ui.Card(_colorClip, 8));
        _textClip.Changed += (graphic, field) =>
        {
            if (SelectedClip is { } clip) _engine.SetTitleGraphic(_selectedLayer, clip, clip.TitleGraphic, graphic, $"title:{clip.Id}:{field}");
        };
        _colorClip.Changed += (fill, field) =>
        {
            if (SelectedClip is { } clip) _engine.SetColorFill(_selectedLayer, clip, fill, $"fill:{clip.Id}:{field}");
        };
        _textClip.Finished += _engine.EndEditGroup;
        _colorClip.Finished += _engine.EndEditGroup;
    }

    private void RefreshGeneratorCards(ClipDefinition? clip)
    {
        _textCard.IsVisible = clip is not null && TitleGraphic.Supports(clip);
        // The color below an imported shader never shows.
        _colorCard.IsVisible = clip is not null && ColorFill.Supports(clip) && GeneratorCatalog.DrawnBy(clip) is null;
        if (_textCard.IsVisible) _textClip.Show(clip!);
        if (_colorCard.IsVisible) _colorClip.Show(clip!);
    }
}
