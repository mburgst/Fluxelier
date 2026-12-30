using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private ShortcutsWindow? _shortcutsWindow;

    private void OpenShortcuts()
    {
        if (_shortcutsWindow is not null) { _shortcutsWindow.Activate(); _shortcutsWindow.FocusSearch(); return; }
        var window = new ShortcutsWindow(_engine);
        _shortcutsWindow = window;
        window.Closed += (_, _) => _shortcutsWindow = null;
        window.ShowTool(this);
    }

    // Imported mappings can contain shortcuts that the keyboard learner would reject.
    internal static bool IsReservedBinding(MidiControlKey input)
    {
        var key = (Key)input.Number;
        if (key > LastLearnedKey || ReservedKeys.Contains(key)) return true;
        var modifiers = KeyModifiers.None;
        if ((input.Channel & 1) != 0) modifiers |= KeyModifiers.Shift;
        if ((input.Channel & 2) != 0) modifiers |= KeyModifiers.Control;
        if ((input.Channel & 4) != 0) modifiers |= KeyModifiers.Alt;
        return IsFixedShortcut(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = key, KeyModifiers = modifiers });
    }
}

internal sealed class ShortcutsWindow : Window
{
    private static readonly (string Title, (string Keys, string Action)[] Items)[] Groups =
    [
        ("Live", [
            ("F12", "Toggle blackout, including from tool windows"),
            ("Ctrl+Space", "Pause local VJ clips or resume the group. Pausing cancels queued starts and Follow."),
            ("1 … 8", "Launch columns in view in a VJ set"),
            ("Q … I", "Launch clips on the selected VJ layer using the row below the digits"),
            ("Alt+1 … Alt+8", "Launch a numbered node patch"),
            ("F9", "Start or stop recording Program"),
            ("F8", "Save Program as a still image"),
            ("Esc", "Close a menu or cancel a drag or cut")]),
        ("Set", [
            ("Ctrl+S", "Save"), ("Ctrl+O", "Open"), ("Ctrl+N", "New empty set"), ("Ctrl+I", "Add media at the selected slot"),
            ("Ctrl+Z", "Undo"), ("Ctrl+Y / Ctrl+Shift+Z", "Redo"),
            ("Ctrl+K", "Search commands, cues and recent sets"), ("Ctrl+M", "Map controls to MIDI and keys"), ("F1", "Keyboard shortcuts")]),
        ("Node patch editor", [
            ("Ctrl+F", "Find a node"), ("Ctrl+Enter", "Apply the patch"),
            ("Ctrl+Z / Ctrl+Y", "Undo or redo in the draft"), ("Esc", "Cancel wiring or close the editor")]),
        ("Clip matrix", [
            ("Enter / Space", "Launch the focused clip, or mark it in Select mode"),
            ("Arrow keys", "Move focus between tiles"),
            ("Ctrl+F", "Find clips"),
            ("Ctrl+Shift+F", "Matrix overview · 1–8 browse banks"),
            ("Ctrl+drag", "Copy clips to another slot"),
            ("F2 / Delete", "Rename or remove selected clips"),
            ("Ctrl+A", "Select all clips in the layer"),
            ("Ctrl+click / Shift+click", "Toggle a clip or select a range"),
            ("Ctrl+C / Ctrl+X", "Copy or cut the selection"),
            ("Ctrl+V", "Paste at the selected slot"),
            ("Ctrl+Page Up / Down", "Previous or next APC pad bank"),
            ("Shift+mouse wheel", "Scroll the columns"),
            ("Shift+F10 / Menu", "Actions for the focused clip")]),
        ("Media", [
            ("Down / Esc", "Move from search to the grid or clear the search"),
            ("Space", "Preview a single selected source"),
            ("Enter", "Add the selection or open a folder"),
            ("Ctrl+A", "Select all sources in the results"),
            ("Shift+arrow", "Extend the selection"),
            ("Backspace", "Go up a folder in Files"),
            ("F5", "Refresh Files or recheck originals in This set")]),
        ("Output window", [("F11", "Toggle full screen"), ("Esc", "Leave full screen")])
    ];

    private const int PageSize = 8;
    private readonly MixerEngine _engine;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly TextBox _search = new() { PlaceholderText = "Search keys, actions or clip names…", MinHeight = 40 };
    private readonly CheckBox _learnedOnly = new() { Content = "Learned only", MinHeight = 40 };
    private readonly Button _clear, _previous, _next;
    private readonly TextBlock _count = Ui.Text("", 13, StudioColors.Muted), _empty = Ui.Help(""), _range = Ui.Text("", 13);
    private readonly StackPanel _learnedRows = Ui.Stack(), _left = new() { Spacing = 12 }, _right = new() { Spacing = 12 };
    private readonly Border _learned;
    private readonly Grid _columns = new() { RowDefinitions = new("Auto,Auto"), ColumnSpacing = 12 };
    private readonly ScrollViewer _scroll;
    private readonly List<(Border Card, (Control Row, string Words)[] Entries)> _sections = [];
    private (string Keys, string Action)[] _mappings = [], _matches = [];
    private int _page;

    internal ShortcutsWindow(MixerEngine engine)
    {
        _engine = engine;
        Title = $"{Program.ProductName} · Keyboard shortcuts";
        Width = 920; Height = 720; MinWidth = 520; MinHeight = 380;
        Background = Ui.Brush(StudioColors.Background);
        AutomationProperties.SetName(_search, "Search keyboard shortcuts");
        _clear = Ui.Button("Clear", ClearFilter);
        _clear.MinHeight = 40;
        var bar = Ui.Columns("*,Auto,Auto", _search, _clear, _learnedOnly);
        _count.HorizontalAlignment = HorizontalAlignment.Right;

        _previous = Ui.Button("Previous", () => ShowPage(_page - 1));
        _next = Ui.Button("Next", () => ShowPage(_page + 1));
        _previous.MinHeight = _next.MinHeight = 40;
        var heading = Ui.Columns("*,Auto,Auto,Auto", Ui.Text("Learned in this set", 14, bold: true), _range, _previous, _next);
        _learned = Ui.Card(Ui.Stack(heading, _learnedRows), 12);
        foreach (var group in Groups)
        {
            var panel = Ui.Stack(Ui.Text(group.Title, 14, bold: true));
            var card = Ui.Card(panel, 12);
            var entries = group.Items.Select(item =>
            {
                var row = Row(item);
                panel.Children.Add(row);
                return (row, $"{group.Title} {item.Keys} {item.Action}");
            }).ToArray();
            _sections.Add((card, entries));
            (_sections.Count <= 3 ? _left : _right).Children.Add(card);
        }
        Ui.Place(_columns, _left, 0);
        Ui.Place(_columns, _right, 1);
        var results = Ui.Stack(_empty, _learned, _columns);
        results.Spacing = 12;
        _scroll = Ui.InspectorScroll(results);
        _scroll.SizeChanged += (_, _) => ArrangeSections();

        var close = Ui.Button("Close", Close);
        var footer = Ui.DialogFooter(close);
        var hint = Ui.Help("Ctrl+F to search  ·  Esc to clear or close");
        hint.VerticalAlignment = VerticalAlignment.Center;
        var actions = (Control)footer.Child!;
        footer.Child = null;
        footer.Child = Ui.Columns("*,Auto", hint, actions);
        var tips = Ui.Help("Learned keys take priority over the two VJ launch rows. Focus the matrix to use them. Fields, menus, lists and the media grid keep their own keys.");
        var layout = new Grid { Margin = new Thickness(20, 16), RowDefinitions = new("Auto,Auto,Auto,*,Auto"), RowSpacing = 10 };
        Ui.Place(layout, Ui.Columns("*,Auto", Ui.Text("Keyboard shortcuts", 22, bold: true), _count), 0);
        Ui.Place(layout, bar, 0, 1);
        Ui.Place(layout, tips, 0, 2);
        Ui.Place(layout, _scroll, 0, 3);
        Ui.Place(layout, footer, 0, 4);
        Content = layout;

        _search.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) Filter(); };
        _learnedOnly.IsCheckedChanged += (_, _) => Filter();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Opened += (_, _) => FocusSearch();
        // A rename also changes key destinations. Coalesce editor gestures without watching live frames.
        _engine.HistoryChanged += _refresh.Start;
        _refresh.Tick += (_, _) => { _refresh.Stop(); RefreshBindings(); };
        Closed += (_, _) => { _engine.HistoryChanged -= _refresh.Start; _refresh.Stop(); };
        RefreshBindings(initial: true);
    }

    internal void FocusSearch()
    {
        _search.Focus();
        _search.SelectAll();
    }

    private void ClearFilter()
    {
        _search.Text = "";
        _learnedOnly.IsChecked = false;
        FocusSearch();
    }

    private void OnKey(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.F && args.KeyModifiers == KeyModifiers.Control) FocusSearch();
        else if (args.Key == Key.Escape && args.KeyModifiers == KeyModifiers.None)
        {
            if (_clear.IsEnabled) ClearFilter();
            else Close();
        }
        else return;
        args.Handled = true;
    }

    private void RefreshBindings(bool initial = false)
    {
        var mappings = _engine.Project.MidiBindings
            .Where(binding => binding is { Device: KeyboardControl.Device, Kind: MidiMessageKind.Note, Channel: >= 0 and < 8 })
            .Select(binding =>
            {
                var key = MidiControlKey.From(binding);
                var destination = _engine.DescribeMidiTarget(binding.Target);
                if (MainWindow.IsReservedBinding(key)) destination = "Reserved key · unavailable · " + destination;
                return (Keys: MainWindow.KeyName(key), Action: destination);
            })
            .OrderBy(item => item.Keys, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!initial && mappings.SequenceEqual(_mappings)) return;
        _mappings = mappings;
        Filter();
    }

    private void Filter()
    {
        var query = _search.Text ?? "";
        var only = _learnedOnly.IsChecked == true;
        _clear.IsEnabled = only || query.Length != 0;
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool Matches(string words) => terms.All(word => words.Contains(word, StringComparison.OrdinalIgnoreCase));
        _matches = _mappings.Where(item => Matches($"Learned in this set {item.Keys} {item.Action}")).ToArray();
        ShowPage(0);
        var count = _matches.Length;
        foreach (var (card, entries) in _sections)
        {
            var before = count;
            foreach (var (row, words) in entries)
            {
                row.IsVisible = !only && Matches(words);
                if (row.IsVisible) count++;
            }
            card.IsVisible = count > before;
        }
        _count.Text = (count == 1 ? "1 shortcut" : $"{count} shortcuts") + $" · {_matches.Length} learned";
        _empty.IsVisible = count == 0;
        _empty.Text = only && _mappings.Length == 0
            ? "No keys learned in this set. Use Ctrl+M in the main window to assign a key."
            : "No matching shortcuts. Try a key like F12 or an action like preview.";
        ArrangeSections();
        _scroll.Offset = default;
    }

    private void ArrangeSections()
    {
        _left.IsVisible = _left.Children.Any(child => child.IsVisible);
        _right.IsVisible = _right.Children.Any(child => child.IsVisible);
        _columns.IsVisible = _left.IsVisible || _right.IsVisible;
        var wide = _scroll.Bounds.Width >= 780 && _left.IsVisible && _right.IsVisible;
        if (_columns.ColumnDefinitions.Count != (wide ? 2 : 1))
            _columns.ColumnDefinitions = new(wide ? "*,*" : "*");
        Grid.SetColumn(_right, wide ? 1 : 0);
        Grid.SetRow(_right, wide ? 0 : 1);
        _right.Margin = !wide && _left.IsVisible ? new Thickness(0, 12, 0, 0) : default;
    }

    private void ShowPage(int page)
    {
        _page = Math.Clamp(page, 0, Math.Max(0, (_matches.Length - 1) / PageSize));
        var start = _page * PageSize;
        _learned.IsVisible = _matches.Length > 0;
        _previous.IsVisible = _next.IsVisible = _range.IsVisible = _matches.Length > PageSize;
        _previous.IsEnabled = start > 0;
        _next.IsEnabled = start + PageSize < _matches.Length;
        _range.Text = $"{start + 1}–{Math.Min(start + PageSize, _matches.Length)} of {_matches.Length}";
        _learnedRows.Children.Clear();
        foreach (var item in _matches.Skip(start).Take(PageSize)) _learnedRows.Children.Add(Row(item));
    }

    private static Control Row((string Keys, string Action) item)
    {
        var keys = Ui.Text(item.Keys, 12, StudioColors.Accent, true);
        keys.TextWrapping = TextWrapping.Wrap;
        keys.TextTrimming = TextTrimming.None;
        var action = Ui.Help(item.Action);
        action.Foreground = Ui.Brush(StudioColors.Text);
        var row = Ui.Columns("135,*", keys, action);
        keys.VerticalAlignment = VerticalAlignment.Top;
        return row;
    }
}
