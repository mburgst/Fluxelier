using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private ShortcutsWindow? _shortcutsWindow;

    private void OpenShortcuts()
    {
        if (_shortcutsWindow is not null) { _shortcutsWindow.Activate(); return; }
        var window = new ShortcutsWindow();
        _shortcutsWindow = window;
        AttachBlackoutShortcut(window);
        window.Closed += (_, _) => _shortcutsWindow = null;
        window.ShowTool(this);
    }
}

internal sealed class ShortcutsWindow : Window
{
    internal static readonly (string Title, (string Keys, string Action)[] Items)[] Groups =
    [
        ("Live", [
            ("F12", "Blackout on or off, also from every tool window"),
            ("Esc", "Close a menu, cancel a drag or a cut"),
            ("1 … 8", "Launch the columns in view"),
            ("Q … I", "Launch the clips of the selected layer · the row of keys below the digits"),
            ("Enter / Space", "Launch the focused clip · hold it for clips that run while held"),
            ("Alt+1 … Alt+8", "Launch the node patch with this number"),
            ("F9", "Start or stop the recording of Program"),
            ("F8", "Save Program as a still image")]),
        ("Set", [
            ("Ctrl+S", "Save"), ("Ctrl+O", "Open"), ("Ctrl+N", "New empty set"), ("Ctrl+I", "Add media files at the selected slot"),
            ("Ctrl+Z", "Undo"), ("Ctrl+Y / Ctrl+Shift+Z", "Redo"),
            ("Ctrl+K", "Search commands, cues and recent sets"), ("Ctrl+M", "Map controls to MIDI and keys"), ("F1", "This overview")]),
        ("Clip matrix", [
            ("Arrow keys", "Move the focus between tiles"),
            ("Ctrl+F", "Find clips"),
            ("F2 / Delete", "Rename / remove the selected clips"),
            ("Ctrl+A", "Select all clips of the layer"),
            ("Ctrl+click / Shift+click", "Add a clip / select a range"),
            ("Ctrl+C / X / V", "Copy / cut / place at the selected slot"),
            ("Ctrl+Page Up / Down", "Previous / next APC pad bank"),
            ("Shift+mouse wheel", "Scroll the columns"),
            ("Shift+F10 / Menu key", "Actions of the focused clip")]),
        ("Output window", [("F11", "Full screen on or off"), ("Esc", "Leave full screen")]),
        ("Node patch editor", [
            ("Ctrl+F", "Find a node"), ("Ctrl+Enter", "Apply the patch"),
            ("Ctrl+Z / Ctrl+Y", "Undo / redo in the draft"), ("Esc", "Cancel wiring · otherwise close")])
    ];

    internal ShortcutsWindow()
    {
        Title = $"{Program.ProductName} · Keyboard shortcuts";
        Width = 860; Height = 668; MinWidth = 520; MinHeight = 360;
        Background = Ui.Brush(StudioColors.Background);
        var columns = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 12 };
        var left = Ui.Stack(Groups.Take(2).Select(Section).ToArray());
        var right = Ui.Stack(Groups.Skip(2).Select(Section).ToArray());
        left.Spacing = right.Spacing = 12;
        Ui.Place(columns, left, 0);
        Ui.Place(columns, right, 1);
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        var layout = new Grid { Margin = new Thickness(20, 16), RowDefinitions = new("Auto,*,Auto"), RowSpacing = 12 };
        Ui.Place(layout, Ui.Text("Keyboard shortcuts", 22, bold: true), 0);
        Ui.Place(layout, Ui.InspectorScroll(columns), 0, 1);
        Ui.Place(layout, Ui.DialogFooter(close), 0, 2);
        Content = layout;
        Opened += (_, _) => close.Focus();
    }

    private static Control Section((string Title, (string Keys, string Action)[] Items) group)
    {
        var grid = new Grid { ColumnDefinitions = new("148,*"), ColumnSpacing = 10, RowSpacing = 7 };
        foreach (var (keys, action) in group.Items)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new(GridLength.Auto));
            var name = Ui.Text(keys, 12, StudioColors.Accent, true);
            name.TextWrapping = TextWrapping.Wrap;
            name.VerticalAlignment = VerticalAlignment.Top;
            Ui.Place(grid, name, 0, row);
            var description = Ui.Help(action);
            description.Foreground = Ui.Brush(StudioColors.Text);
            Ui.Place(grid, description, 1, row);
        }
        return Ui.Card(Ui.Stack(Ui.Text(group.Title, 14, bold: true), grid), 12);
    }
}
