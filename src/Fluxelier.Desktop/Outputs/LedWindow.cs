using System.Globalization;
using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private LedWindow? _ledWindow;
    private int? _ledPortForTest;

    internal LedSettings Leds => _settings.Leds;
    internal LedOutput? LedOutput => _preview.ProgramLeds;

    private void OpenLeds()
    {
        if (_ledWindow is not null) { _ledWindow.Activate(); return; }
        var window = new LedWindow(this);
        _ledWindow = window;
        AttachBlackoutShortcut(window);
        window.Closed += (_, _) => _ledWindow = null;
        window.ShowTool(this);
    }

    /// <summary>Starts, changes or ends the output so that it matches the settings.</summary>
    internal void ApplyLeds(bool save = true)
    {
        if (save) SaveSettings();
        if (!Leds.Enabled || _closing) CloseLeds();
        else if (_preview.ProgramLeds is { } output) output.Update(Leds.Fixtures);
        else
        {
            _preview.ProgramLeds = new(Leds.Fixtures) { PortForTest = _ledPortForTest };
            _preview.RequestLiveFrame();
        }
    }

    private void CloseLeds()
    {
        var output = _preview.ProgramLeds;
        _preview.ProgramLeds = null;
        output?.Dispose();
    }
}

/// <summary>The lamps with the colors they have now, at their places in the picture.</summary>
internal sealed class LedPreview : DrawnControl
{
    private LedFixture? _fixture;
    private byte[]? _colors;

    internal void Show(LedFixture? fixture, byte[]? colors)
    {
        (_fixture, _colors) = (fixture, colors);
        InvalidateVisual();
    }

    protected override void Draw(DrawingContext context)
    {
        context.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
        if (_fixture is not { } fixture) return;
        // Program keeps its shape, so the part that the lamps show is visible as well.
        var scale = Math.Min(Bounds.Width / 16, Bounds.Height / 9);
        var picture = new Rect((Bounds.Width - 16 * scale) / 2, (Bounds.Height - 9 * scale) / 2, 16 * scale, 9 * scale);
        context.DrawRectangle(new Pen(Ui.Brush(StudioColors.ControlBorder)), picture.Deflate(.5));
        var area = new Rect(picture.X + picture.Width * fixture.Area.X, picture.Y + picture.Height * fixture.Area.Y,
            picture.Width * fixture.Area.Width, picture.Height * fixture.Area.Height);
        var (width, height) = (area.Width / fixture.Columns, area.Height / fixture.Rows);
        var radius = Math.Max(.75, Math.Min(Math.Min(width, height) * .42, 9));
        for (var index = 0; index < fixture.Lamps; index++)
        {
            var (column, row) = LedSampler.Place(fixture, index);
            var center = new Point(area.X + (column + .5) * width, area.Y + (row + .5) * height);
            context.DrawEllipse(new SolidColorBrush(ColorOf(fixture, index)), null, center, radius, radius);
        }
        if (fixture.Lamps > 1)
        {
            var (firstColumn, firstRow) = LedSampler.Place(fixture, 0);
            context.DrawEllipse(null, new Pen(Ui.Brush(StudioColors.Accent), 2), new Point(area.X + (firstColumn + .5) * width, area.Y + (firstRow + .5) * height), radius + 2, radius + 2);
        }
    }

    /// <summary>Undoes the correction for lamps, so the colors look the same on this screen.</summary>
    private Color ColorOf(LedFixture fixture, int index)
    {
        if (_colors is not { } colors || colors.Length != fixture.Lamps * 3) return Color.FromRgb(40, 40, 40);
        var (first, second, third) = (colors[index * 3], colors[index * 3 + 1], colors[index * 3 + 2]);
        var (red, green, blue) = fixture.Order switch
        {
            LedColorOrder.Grb => (second, first, third), LedColorOrder.Brg => (second, third, first), LedColorOrder.Rbg => (first, third, second),
            LedColorOrder.Gbr => (third, first, second), LedColorOrder.Bgr => (third, second, first), _ => (first, second, third)
        };
        byte Screen(byte value) => (byte)Math.Round(255 * Math.Pow(value / 255d, 1 / fixture.Gamma));
        return Color.FromRgb(Screen(red), Screen(green), Screen(blue));
    }
}

internal sealed class LedWindow : Window
{
    private static readonly string[] Cables = ["Row by row", "Rows, back and forth", "Column by column", "Columns, back and forth"];
    private static readonly string[] Corners = ["Top left", "Top right", "Bottom left", "Bottom right"];
    private readonly MainWindow _host;
    private readonly ListBox _list = new() { MinHeight = 140 };
    private readonly CheckBox _enabled = new() { Content = "Send Program to these lamps", MinHeight = 36 };
    private readonly TextBox _name = new() { MinHeight = 36 }, _address = new() { MinHeight = 36, PlaceholderText = "192.168.2.40" };
    private readonly ComboBox _protocol = Choice(["DDP · WLED", "Art-Net"]), _corner = Choice(Corners), _cable = Choice(Cables),
        _order = Choice(Enum.GetNames<LedColorOrder>().Select(name => name.ToUpperInvariant()).ToArray());
    private readonly NumericUpDown _columns = Number(1, LedFixture.MaximumLamps), _rows = Number(1, LedFixture.MaximumLamps), _universe = Number(0, LedFixture.MaximumUniverse),
        _left = Number(0, 100), _top = Number(0, 100), _areaWidth = Number(1, 100), _areaHeight = Number(1, 100), _brightness = Number(0, 100), _gamma = Number(1, 3, .1m, "0.0");
    private readonly LedPreview _preview = new() { Height = 180 };
    private readonly TextBlock _problem = Ui.Help(""), _status = Ui.Help("");
    private readonly Control _form, _universeField;
    private readonly Button _add, _remove;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private Guid? _selected;
    private bool _refreshing;

    internal CheckBox EnabledBox => _enabled;
    internal Button Add => _add;
    internal TextBox Address => _address;
    internal NumericUpDown Columns => _columns;
    internal string? Problem => _problem.Text;

    private LedFixture? Fixture => _host.Leds.Fixtures.Find(fixture => fixture.Id == _selected);

    internal LedWindow(MainWindow host)
    {
        _host = host;
        Title = $"{Program.ProductName} · LED lamps";
        Width = 760; SizeToContent = SizeToContent.Height; CanResize = false;
        foreach (var (control, name) in new (Control, string)[] { (_name, "Name"), (_address, "IP address of the controller"), (_protocol, "Protocol"), (_columns, "Lamps across"),
            (_rows, "Lamps down"), (_universe, "First universe"), (_corner, "First lamp"), (_cable, "Cable"), (_order, "Color order"), (_left, "Left edge in percent"),
            (_top, "Top edge in percent"), (_areaWidth, "Width in percent"), (_areaHeight, "Height in percent"), (_brightness, "Brightness in percent"), (_gamma, "Gamma"), (_list, "Controllers") })
            AutomationProperties.SetName(control, name);
        ToolTip.SetTip(_gamma, "Lamps are linear, screens are not. 2.2 looks like the picture. Use 1 if the controller corrects colors itself.");
        ToolTip.SetTip(_order, "Leave RGB if the controller knows the order of its lamps, as WLED does.");
        ToolTip.SetTip(_cable, "WLED with a configured matrix expects rows from the top left.");
        _list.ItemTemplate = new FuncDataTemplate<LedFixture>((fixture, _) =>
        {
            if (fixture is null) return null;
            var row = Ui.Stack(Ui.Text(fixture.Name), Ui.Text($"{(fixture.Address.Length > 0 ? fixture.Address : "no address")} · {fixture.Lamps} lamps", 11, StudioColors.Muted));
            row.Spacing = 1;
            return row;
        });
        _add = Ui.Button("Add", AddFixture);
        _remove = Ui.Button("Remove", RemoveFixture);
        _add.MinHeight = _remove.MinHeight = 40;
        _universeField = Ui.Field("First universe", _universe);
        var form = Ui.Stack(
            Ui.Columns("*,*", Ui.Field("Name", _name), Ui.Field("Controller IP", _address)),
            Ui.Columns("*,*,*", Ui.Field("Protocol", _protocol), Ui.Field("Lamps across", _columns), Ui.Field("Lamps down", _rows)),
            Ui.Columns("*,*,*", Ui.Field("First lamp", _corner), Ui.Field("Cable", _cable), Ui.Field("Color order", _order)),
            Ui.Columns("*,*,*,*", Ui.Field("From left (%)", _left), Ui.Field("From top (%)", _top), Ui.Field("Width (%)", _areaWidth), Ui.Field("Height (%)", _areaHeight)),
            Ui.Columns("*,*,*", Ui.Field("Brightness (%)", _brightness), Ui.Field("Gamma", _gamma), _universeField),
            _problem);
        form.Spacing = 8;
        _form = form;
        var body = new Grid { ColumnDefinitions = new("200,*"), ColumnSpacing = 16 };
        Ui.Place(body, Ui.Stack(_list, Ui.Row(_add, _remove)), 0);
        Ui.Place(body, form, 1);
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        Content = new Border
        {
            Padding = new Thickness(20, 16),
            Child = Ui.Stack(Ui.Text("LED lamps", 22, bold: true),
                Ui.Help("Strips and matrices show Program. Works with WLED and other controllers that understand DDP or Art-Net, over your network."),
                _preview, body, Ui.Columns("Auto,*", _enabled, _status), Ui.DialogFooter(close))
        };

        _list.SelectionChanged += (_, _) =>
        {
            if (_refreshing || _list.SelectedItem is not LedFixture fixture) return;
            _selected = fixture.Id;
            Refresh();
        };
        _enabled.IsCheckedChanged += (_, _) =>
        {
            if (_refreshing) return;
            _host.Leds.Enabled = _enabled.IsChecked == true;
            _host.ApplyLeds();
            RefreshStatus();
        };
        _name.TextChanged += (_, _) => Edit();
        _address.TextChanged += (_, _) => Edit();
        foreach (var box in new[] { _protocol, _corner, _cable, _order }) box.SelectionChanged += (_, _) => Edit();
        foreach (var number in new[] { _columns, _rows, _universe, _left, _top, _areaWidth, _areaHeight, _brightness, _gamma }) number.ValueChanged += (_, _) => Edit();
        _timer.Tick += (_, _) => RefreshStatus();
        Opened += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
        _selected = _host.Leds.Fixtures.FirstOrDefault()?.Id;
        Refresh();
    }

    private void AddFixture()
    {
        if (_host.Leds.Fixtures.Count >= LedSettings.MaximumFixtures) return;
        var fixture = new LedFixture("Lamps " + (_host.Leds.Fixtures.Count + 1).ToString(CultureInfo.InvariantCulture), "", 60, 1) { Area = new(0, .4, 1, .2) };
        _host.Leds.Fixtures.Add(fixture);
        _selected = fixture.Id;
        _host.ApplyLeds();
        Refresh();
        _address.Focus();
    }

    private void RemoveFixture()
    {
        if (Fixture is not { } fixture) return;
        _host.Leds.Fixtures.Remove(fixture);
        _selected = _host.Leds.Fixtures.FirstOrDefault()?.Id;
        _host.ApplyLeds();
        Refresh();
    }

    private void Edit()
    {
        if (_refreshing || Fixture is not { } fixture) return;
        foreach (var number in new[] { _columns, _rows, _universe, _left, _top, _areaWidth, _areaHeight, _brightness, _gamma }) if (number.Value is null) return;
        double Fraction(NumericUpDown box) => (double)box.Value!.Value / 100;
        var (left, top) = (Math.Min(Fraction(_left), .99), Math.Min(Fraction(_top), .99));
        var edited = fixture with
        {
            Name = string.IsNullOrWhiteSpace(_name.Text) ? "Lamps" : _name.Text.Trim(), Address = _address.Text?.Trim() ?? "",
            Protocol = (LedProtocol)_protocol.SelectedIndex, Columns = (int)_columns.Value!, Rows = (int)_rows.Value!, Universe = (int)_universe.Value!,
            Start = (LedCorner)_corner.SelectedIndex, Vertical = _cable.SelectedIndex >= 2, Zigzag = _cable.SelectedIndex % 2 == 1, Order = (LedColorOrder)_order.SelectedIndex,
            Area = new(left, top, Math.Min(Fraction(_areaWidth), 1 - left), Math.Min(Fraction(_areaHeight), 1 - top)),
            Brightness = Fraction(_brightness), Gamma = (double)_gamma.Value!
        };
        if (edited == fixture) return;
        ShowProblem(edited);
        // An impossible number of lamps is neither stored nor drawn. A missing address is, because it is still being typed.
        if ((long)edited.Columns * edited.Rows > LedFixture.MaximumLamps) return;
        _host.Leds.Fixtures[_host.Leds.Fixtures.IndexOf(fixture)] = edited;
        _host.ApplyLeds();
        RefreshList();
    }

    private void Refresh()
    {
        RefreshList();
        _refreshing = true;
        var fixture = Fixture;
        _form.IsEnabled = _remove.IsEnabled = fixture is not null;
        _add.IsEnabled = _host.Leds.Fixtures.Count < LedSettings.MaximumFixtures;
        _enabled.IsChecked = _host.Leds.Enabled;
        var shown = fixture ?? new LedFixture("", "", 60, 1);
        (_name.Text, _address.Text) = (shown.Name, shown.Address);
        (_protocol.SelectedIndex, _corner.SelectedIndex, _order.SelectedIndex) = ((int)shown.Protocol, (int)shown.Start, (int)shown.Order);
        _cable.SelectedIndex = (shown.Vertical ? 2 : 0) + (shown.Zigzag ? 1 : 0);
        (_columns.Value, _rows.Value, _universe.Value) = (shown.Columns, shown.Rows, shown.Universe);
        static decimal Percent(double value) => (decimal)Math.Round(value * 100);
        (_left.Value, _top.Value, _areaWidth.Value, _areaHeight.Value) = (Percent(shown.Area.X), Percent(shown.Area.Y), Percent(shown.Area.Width), Percent(shown.Area.Height));
        (_brightness.Value, _gamma.Value) = (Percent(shown.Brightness), (decimal)shown.Gamma);
        _refreshing = false;
        ShowProblem(fixture);
        RefreshStatus();
    }

    private void RefreshList()
    {
        _refreshing = true;
        _list.ItemsSource = _host.Leds.Fixtures.ToArray();
        _list.SelectedItem = Fixture;
        _refreshing = false;
    }

    private void ShowProblem(LedFixture? fixture)
    {
        _universeField.IsVisible = fixture?.Protocol == LedProtocol.ArtNet;
        _problem.Text = fixture is null ? "Add a controller to begin." : fixture.Problem ??
            (fixture.Protocol == LedProtocol.ArtNet ? $"Uses universes {fixture.Universe} to {fixture.Universe + fixture.Universes - 1}, with {ArtNetPacket.LampsPerUniverse} lamps each." : "");
        _problem.Foreground = Ui.Brush(fixture?.Problem is null ? StudioColors.Muted : StudioColors.Danger);
    }

    private void RefreshStatus()
    {
        var fixture = Fixture;
        var output = _host.LedOutput;
        _preview.Show(fixture, fixture is null ? null : output?.CopyColors(fixture.Id));
        var ready = _host.Leds.Fixtures.Count(entry => entry.Problem is null);
        _status.Text = output is null ? "" : output.Error ?? (ready == 0 ? "No controller is ready." :
            $"Sending up to {LedOutput.FramesPerSecond} pictures per second to {ready} {(ready == 1 ? "controller" : "controllers")}. They do not answer, so look at the lamps." +
            (_host.IsPresentationSet ? " They show the selected feed." : ""));
        _status.Foreground = Ui.Brush(output?.Error is null ? StudioColors.Muted : StudioColors.Danger);
    }

    private static ComboBox Choice(string[] items) => new() { ItemsSource = items, SelectedIndex = 0, MinHeight = 36, HorizontalAlignment = HorizontalAlignment.Stretch };
    private static NumericUpDown Number(decimal minimum, decimal maximum, decimal increment = 1, string format = "0") =>
        new() { Minimum = minimum, Maximum = maximum, Increment = increment, FormatString = format, MinHeight = 36, HorizontalAlignment = HorizontalAlignment.Stretch };
}
