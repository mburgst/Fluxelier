using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private readonly Grid _macroGrid = new() { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, RowSpacing = 8 };
    private readonly List<MacroCell> _macroCells = [];
    private MixerProject? _macroProject;
    private bool _showingMacros;

    /// <summary>One macro of the inspector: its name, its value and a fader that is wide enough for a finger.</summary>
    private sealed record MacroCell(PerformanceMacro Macro, ControlTarget Target, TextBlock Name, TextBlock Value, Slider Fader, Border Live, Border Card, Action Finish);

    private Control BuildMacroPanel()
    {
        for (var row = 0; row < 4; row++) _macroGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var open = Ui.WithIcon(Ui.Button("Targets, modulation & looks…", () => OpenPerformance()), IconKind.Sliders);
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.MinHeight = 40;
        ToolTip.SetTip(open, "Opens Perform: what a macro controls, LFOs, looks, gestures and the XY pad");
        return Ui.InspectorScroll(Ui.Stack(_macroGrid, open));
    }

    private void BuildMacroCells()
    {
        foreach (var cell in _macroCells) cell.Finish();
        _macroCells.Clear();
        _macroGrid.Children.Clear();
        var project = _macroProject = _engine.Project;
        for (var index = 0; index < project.Performance.Macros.Count; index++)
        {
            var macro = project.Performance.Macros[index];
            var target = new ControlTarget(ControlAction.MacroValue, MacroId: macro.Id);
            var name = Ui.Text(macro.Name, 12, bold: true);
            var value = Ui.Text("", 11, StudioColors.Muted);
            var fader = new Slider { Minimum = 0, Maximum = 1 };
            Ui.ConfigureFader(fader, macro.Name);
            var finish = GestureSlider.Connect(_engine, fader, () => ReferenceEquals(project, _engine.Project) ? target : null, () => _updating || _showingMacros);
            // The value that arrives at the targets, for example from an LFO or the sound input.
            var live = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = Ui.Brush(StudioColors.Live), HorizontalAlignment = HorizontalAlignment.Left };
            var track = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = Ui.Brush(StudioColors.Border), Child = live, Margin = new Thickness(6, 0) };
            var content = Ui.Stack(Ui.Columns("*,Auto", name, value), fader, track);
            content.Spacing = 0;
            var card = Ui.Card(content, 8);
            card.Padding = new Thickness(8, 6, 8, 7);
            ToolTip.SetTip(name, "Double-click to rename · right-click for targets");
            var cell = new MacroCell(macro, target, name, value, fader, live, card, finish);
            card.DoubleTapped += (_, args) =>
            {
                if (args.Source is not TextBlock) return;
                RenameMacro(cell);
                args.Handled = true;
            };
            card.ContextFlyout = MacroMenu(cell);
            _macroCells.Add(cell);
            Ui.Place(_macroGrid, card, index % 2, index / 2);
        }
    }

    private MenuFlyout MacroMenu(MacroCell cell)
    {
        var menu = new MenuFlyout();
        var on = Ui.MenuAction("Moves its targets", () => _engine.ConfigureMacro(cell.Macro.Id, cell.Macro.Name, !cell.Macro.Enabled));
        on.ToggleType = MenuItemToggleType.CheckBox;
        menu.Items.Add(Ui.MenuAction("Rename…", () => RenameMacro(cell)));
        menu.Items.Add(Ui.MenuAction("Targets…", () => OpenPerformance(macro: cell.Macro.Id)));
        menu.Items.Add(on);
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuAction("Learn MIDI or key", () => Learn(cell.Target)));
        menu.Opening += (_, args) =>
        {
            on.IsChecked = cell.Macro.Enabled;
            foreach (var item in menu.Items.OfType<MenuItem>()) item.IsEnabled = !_engine.PerformanceLocked;
        };
        return menu;
    }

    private void RenameMacro(MacroCell cell)
    {
        if (!CanEdit()) return;
        var input = new TextBox { Text = cell.Macro.Name, MaxLength = 64, MinWidth = 200 };
        AutomationProperties.SetName(input, "Macro name");
        var flyout = new Flyout { Content = input, Placement = PlacementMode.Bottom };
        input.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Enter) return;
            args.Handled = true;
            if (_engine.ConfigureMacro(cell.Macro.Id, input.Text ?? "", cell.Macro.Enabled)) flyout.Hide();
        };
        flyout.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        flyout.ShowAt(cell.Card);
    }

    private void RefreshMacroPanel()
    {
        if (!ReferenceEquals(_macroProject, _engine.Project)) BuildMacroCells();
        RefreshMacroValues(_engine.SamplePerformance());
    }

    private void RefreshMacroValues(PerformanceFrame frame)
    {
        if (_inspector.SelectedIndex != MacrosTab || !ReferenceEquals(_macroProject, _engine.Project)) return;
        _showingMacros = true;
        try
        {
            foreach (var cell in _macroCells)
            {
                var macro = cell.Macro;
                var live = frame.Read(cell.Target, macro.Value);
                cell.Name.Text = macro.Name;
                cell.Fader.Value = macro.Value;
                var used = macro.Bindings.Length > 0;
                cell.Value.Text = !used ? "free" : !macro.Enabled ? "off" : $"{live:P0}";
                cell.Name.Foreground = Ui.Brush(used && macro.Enabled ? StudioColors.Text : StudioColors.Muted);
                cell.Live.Width = Math.Max(0, (cell.Card.Bounds.Width - 30) * live);
                ToolTip.SetTip(cell.Value, !used ? "This macro has no targets yet. Choose Targets… or press Drive on an effect control."
                    : $"{macro.Bindings.Length} {(macro.Bindings.Length == 1 ? "target" : "targets")} · {_engine.DriverStatus(cell.Target)}");
            }
        }
        finally { _showingMacros = false; }
    }
}
