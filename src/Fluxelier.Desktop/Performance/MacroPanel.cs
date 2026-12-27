using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private readonly Grid _macroGrid = new() { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 6, RowSpacing = 6 };
    private readonly List<MacroCell> _macroCells = [];
    private MixerProject? _macroProject;
    private bool _showingMacros;

    /// <summary>One macro of the inspector. Its bar shows the name, the value and what an input makes of it.</summary>
    private sealed record MacroCell(PerformanceMacro Macro, ControlTarget Target, ValueBar Bar, Action Finish);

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
            var bar = new ValueBar(macro.Name) { Height = 44, MinHeight = 44, DefaultValue = 0 };
            var finish = GestureSlider.Connect(_engine, bar, () => ReferenceEquals(project, _engine.Project) ? target : null, () => _updating || _showingMacros);
            var cell = new MacroCell(macro, target, bar, finish);
            bar.ContextFlyout = MacroMenu(cell);
            bar.Maps(target);
            _macroCells.Add(cell);
            Ui.Place(_macroGrid, bar, index % 2, index / 2);
        }
    }

    private MenuFlyout MacroMenu(MacroCell cell)
    {
        var menu = new MenuFlyout();
        var on = Ui.MenuAction("Moves its targets", () => _engine.ConfigureMacro(cell.Macro.Id, cell.Macro.Name, !cell.Macro.Enabled));
        on.ToggleType = MenuItemToggleType.CheckBox;
        menu.Items.Add(Ui.MenuAction("Rename…", () => Dispatcher.UIThread.Post(() => RenameMacro(cell))));
        menu.Items.Add(Ui.MenuAction("Type a value…", () => Dispatcher.UIThread.Post(cell.Bar.OpenEntry)));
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
        flyout.ShowAt(cell.Bar);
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
                var used = macro.Bindings.Length > 0;
                cell.Bar.Label = macro.Name + (!used ? " · free" : !macro.Enabled ? " · off" : "");
                cell.Bar.Value = macro.Value;
                cell.Bar.ShowLive(_engine.IsDriven(cell.Target) ? frame.Read(cell.Target, macro.Value) : null);
                AutomationProperties.SetName(cell.Bar, macro.Name);
                var tip = !used ? "This macro has no targets yet. Choose “Macro” in the Animate menu of an effect parameter, or right-click here for Targets…"
                    : $"{macro.Bindings.Length} {(macro.Bindings.Length == 1 ? "target" : "targets")} · {_engine.DriverStatus(cell.Target)}\nRight-click to rename it or to change its targets";
                if (!Equals(ToolTip.GetTip(cell.Bar), tip)) ToolTip.SetTip(cell.Bar, tip);
            }
        }
        finally { _showingMacros = false; }
    }
}
