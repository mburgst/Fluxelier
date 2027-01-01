using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Fluxelier.Midi;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private ControllerProfilesWindow? _controllerProfiles;

    private void OpenControllerProfiles()
    {
        if (_controllerProfiles is { } existing) { existing.Activate(); existing.FocusSearch(); return; }
        var window = _controllerProfiles = new ControllerProfilesWindow(_midi);
        window.Closed += (_, _) => _controllerProfiles = null;
        window.ShowTool(this);
    }
}

/// <summary>Read-only guide. Use the existing connection snapshot, including when inspecting an offline model.</summary>
internal sealed class ControllerProfilesWindow : Window
{
    private sealed record Guide(string Maker, string Setup, string Lights, params (string Control, string Action)[] Rows);
    private readonly MidiService _midi;
    private readonly TextBox _search = new() { PlaceholderText = "Search models, controls or actions…", MinHeight = 40 };
    private readonly ListBox _models = new();
    private readonly TextBlock _count = Ui.Text("", 13, StudioColors.Muted);
    private readonly StackPanel _details = Ui.Stack();
    private readonly ScrollViewer _scroll;
    private readonly Button _clear;
    private string[] _devices = [];
    private ControllerProfile? Selected => (_models.SelectedItem as ListBoxItem)?.Tag as ControllerProfile;

    internal ControllerProfilesWindow(MidiService midi)
    {
        _midi = midi;
        Title = $"{Program.ProductName} · Controller profiles";
        (Width, Height, MinWidth, MinHeight) = (880, 660, 650, 400);
        Background = Ui.Brush(StudioColors.Background);
        AutomationProperties.SetName(_search, "Search controller profiles");
        AutomationProperties.SetName(_models, "Controller models");
        ScrollViewer.SetHorizontalScrollBarVisibility(_models, ScrollBarVisibility.Disabled);
        _models.SelectionChanged += (_, _) => ShowProfile();
        _clear = Ui.Button("Clear", ClearFilter);
        _clear.MinHeight = 40;
        _search.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) Filter(); };
        _scroll = Ui.InspectorScroll(_details);
        var body = new Grid { ColumnDefinitions = new("234,*"), ColumnSpacing = 14 };
        Ui.Place(body, _models, 0);
        Ui.Place(body, _scroll, 1);
        var root = new Grid { Margin = new Thickness(18), RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 12 };
        Ui.Place(root, Ui.Columns("*,Auto", Ui.Text("Controller profiles", 22, bold: true), _count), 0);
        Ui.Place(root, Ui.Columns("*,Auto", _search, _clear), 0, 1);
        Ui.Place(root, body, 0, 2);
        var hint = Ui.Help("Learned mappings take priority. Use Ctrl+M in the main window to assign a different control.");
        var close = Ui.Button("Close", Close);
        close.Classes.Add("dialogAction");
        Ui.Place(root, Ui.Columns("*,Auto", hint, close), 0, 3);
        Content = root;
        AddHandler(KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
        Opened += (_, _) => FocusSearch();
        RefreshPorts();
    }

    internal void RefreshPorts()
    {
        _devices = [.. _midi.Devices];
        Filter();
    }

    internal void FocusSearch()
    {
        _search.Focus();
        _search.SelectAll();
    }

    private void ClearFilter()
    {
        _search.Text = "";
        FocusSearch();
    }

    private void Navigate(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.F && args.KeyModifiers == KeyModifiers.Control) FocusSearch();
        else if (args.Key == Key.Escape && args.KeyModifiers == KeyModifiers.None)
        {
            if (_clear.IsEnabled) ClearFilter();
            else Close();
        }
        else if (_search.IsFocused && args.Key == Key.Down && _models.SelectedItem is ListBoxItem row)
        {
            _models.ScrollIntoView(_models.SelectedIndex);
            row.Focus(NavigationMethod.Directional);
        }
        else return;
        args.Handled = true;
    }

    private void Filter()
    {
        var selected = Selected;
        var terms = (_search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _clear.IsEnabled = !string.IsNullOrEmpty(_search.Text);
        var items = new List<ListBoxItem>();
        foreach (var profile in ControllerProfile.All.OrderByDescending(p => _devices.Any(p.IsDevice)).ThenBy(p => p.Name))
        {
            var guide = Describe(profile);
            var ports = _devices.Where(profile.IsDevice).ToArray();
            var words = $"{guide.Maker} {profile.Name} {guide.Setup} {guide.Lights} " +
                string.Join(" ", guide.Rows.Select(r => r.Control + " " + r.Action)) + " " + string.Join(" ", ports);
            if (terms.Any(term => !words.Contains(term, StringComparison.OrdinalIgnoreCase))) continue;
            var connected = ports.Length > 0;
            var name = Ui.Text(profile.Name, 14, bold: true);
            var status = Ui.Text(guide.Maker + (connected ? " · Connected" : ""), 12, connected ? StudioColors.Live : StudioColors.Muted);
            var label = Ui.Stack(name, status);
            label.Spacing = 2;
            var item = new ListBoxItem { Tag = profile, Content = label, MinHeight = 48, Padding = new Thickness(10, 4) };
            AutomationProperties.SetName(item, $"{profile.Name} · {status.Text}");
            items.Add(item);
        }
        _count.Text = $"{items.Count} of {ControllerProfile.All.Count} profiles";
        _models.ItemsSource = items;
        if (items.Count > 0)
        {
            var row = items.FirstOrDefault(item => ReferenceEquals(item.Tag, selected)) ?? items[0];
            _models.SelectedItem = row;
            _models.ScrollIntoView(_models.SelectedIndex);
        }
        else ShowProfile();
    }

    private void ShowProfile()
    {
        _details.Children.Clear();
        _scroll.Offset = default;
        if (Selected is not { } profile)
        {
            _details.Children.Add(Ui.Help("No matching profiles. Clear the search or use Ctrl+M to map another controller."));
            return;
        }
        var guide = Describe(profile);
        var devices = _devices.Where(profile.IsDevice).ToArray();
        var input = devices.Length > 0 ? string.Join(" · ", devices) : "No matching input connected";
        var connection = Ui.Help(input);
        if (devices.Length > 0) connection.Foreground = Ui.Brush(StudioColors.Live);
        var title = Ui.Stack(Ui.Text($"{guide.Maker} · {profile.Name}", 18, bold: true), connection);
        title.Spacing = 4;
        _details.Children.Add(title);
        _details.Children.Add(Ui.Card(Ui.Stack(Ui.Text("Setup", 14, bold: true), Ui.Help(guide.Setup)), 12));
        var controls = Ui.Stack(Ui.Text(profile.SendsFeedback ? "Default controls" : "Fluxelier layout", 14, bold: true));
        foreach (var (control, action) in guide.Rows)
        {
            var label = Ui.Text(control, 13, StudioColors.Accent, true);
            label.TextWrapping = TextWrapping.Wrap;
            var description = Ui.Help(action);
            description.Foreground = Ui.Brush(StudioColors.Text);
            description.FontSize = 13;
            controls.Children.Add(Ui.Columns("134,*", label, description));
        }
        _details.Children.Add(Ui.Card(controls, 12));
        var output = profile.SendsFeedback ? _midi.Controllers.Contains(profile.Name) ? "Pad output connected" : "Pad output offline" : "Input only";
        _details.Children.Add(Ui.Card(Ui.Stack(Ui.Text(output, 14, bold: true), Ui.Help(guide.Lights)), 12));
    }

    private static Guide Describe(ControllerProfile profile) => profile switch
    {
        MidiMixProfile => new("Akai",
            "Use the MIDImix Editor to match these numbers on channel 1, left to right. Use absolute CCs and note buttons. Turn on pickup before using Send All.",
            "Fluxelier leaves the lamps to the device. Use Ctrl+M for the two spare knob rows and Record Arm.",
            ("Layer faders", "Opacity 1–8 · CC 19, 23, 27, 31, 49, 53, 57, 61"),
            ("Master fader", "Master opacity · CC 62"),
            ("Top knobs", "Macros 1–8 · CC 16, 20, 24, 28, 46, 50, 54, 58"),
            ("Mute", "Mute 1–8 · Notes 1, 4, 7, 10, 13, 16, 19, 22"),
            ("Solo + Mute", "Solo 1–8 · Notes 2, 5, 8, 11, 14, 17, 20, 23"),
            ("Bank left / right", "Previous / next bank · Notes 25 / 26")),
        TwisterProfile => new("DJ TechTools",
            "In Midi Fighter Utility, set up one bank. Count across each row from the top left. Turns send absolute CCs on channel 1. Pushes send momentary CCs on channel 2, with 127 on press and 0 on release.",
            "The Twister handles its own lights. Turn on Pick up faders / knobs in MIDI to avoid jumps.",
            ("Top two rows", "CC 0–7 · Turn for macros 1–8. Press to toggle layer solo 1–8."),
            ("Bottom two rows", "CC 8–15 · Turn for layer opacity 1–8. Press to toggle layer mute 1–8."),
            ("Other banks", "Use different CC numbers and Ctrl+M to add your own assignments.")),
        NanoKontrolProfile => new("Korg",
            "Use CC mode on channel 1. Match these CC numbers on the device. Use absolute faders and knobs, and momentary buttons sending 127 on press and 0 on release.",
            "The controller handles its own lamps. Turn on Pick up faders / knobs in MIDI to avoid jumps.",
            ("Sliders · 0–7", "Layer opacity 1–8"), ("Knobs · 16–23", "Macros 1–8"),
            ("Solo · 32–39", "Toggle solo on layers 1–8"), ("Mute · 48–55", "Toggle mute on layers 1–8"),
            ("Track · 58 / 59", "Previous / next bank")),
        Apc40Profile => new("Akai",
            "Use the APC40 mkII USB port. Fluxelier sets the pad mode on connection. Tracks run from left to right.",
            "A dim pad holds a clip. Playing clips pulse and queued clips flash.",
            ("8 × 5 pads", "Columns select layers. Rows launch slots 1–5 of the bank."),
            ("Faders", "Layers 1–8, master opacity and A/B crossfade"),
            ("Track knobs", "Macros 1–8"), ("Clip Stop", "Stop the corresponding layer"),
            ("Scene buttons", "Launch columns 1–5 of the bank"), ("Left / right", "Previous / next bank")),
        ApcMiniProfile or ApcMiniFirstProfile => new("Akai",
            "Use MIDI channel 1. The left column plays the first layer. The top row starts slot 1 of the current bank.",
            profile is ApcMiniProfile ? "Playing clips light up in their assigned colors. Orange indicates a queued clip."
                : "Yellow shows a loaded clip. Green means playing and blinking green means queued.",
            ("8 × 8 pads", "Columns select layers. Rows launch the eight slots in the bank."),
            ("Faders 1–8", "Layer opacity 1–8"), ("Fader 9", "Master opacity"), ("Below the grid", "Stop the corresponding layer")),
        LegacyLaunchpadProfile { Model: LaunchpadModel.Original or LaunchpadModel.S } =>
            PadGuide("Use the X-Y layout on MIDI channel 1.", "Amber means loaded, green means playing and red means queued.", 0, "note 8"),
        LegacyLaunchpadProfile { Model: LaunchpadModel.Mk2 } =>
            PadGuide("Use Session layout on MIDI channel 1.", "Playing pads pulse and queued pads flash.", 81, "note 89"),
        LegacyLaunchpadProfile =>
            PadGuide("Choose Programmer layout on MIDI channel 1. Connect the second USB MIDI port for standalone use.",
                "Green means playing and orange means queued.", 81, "CC 89"),
        LaunchpadProfile => PadGuide("Fluxelier selects Programmer mode. On devices with two ports, use the second MIDI port.",
            "Playing pads pulse and queued pads flash.", 81, "CC 89"),
        _ => throw new ArgumentOutOfRangeException(nameof(profile))
    };

    private static Guide PadGuide(string setup, string lights, int first, string stop) => new("Novation", setup, lights,
        ("8 × 8 pads", "Each row plays a layer. Columns launch the eight slots in the current bank."),
        ("Top left", $"Note {first} launches the first slot on layer 1."),
        ("Right edge", $"Stop the corresponding layer. Layer 1 uses {stop}."),
        ("Left / right", "Previous / next bank"));
}
