using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed partial class PerformanceWindow
{
    private const int VisibleTargets = 3;
    private readonly Grid _macroGrid = new() { ColumnDefinitions = new("*,*"), RowDefinitions = new("Auto,Auto,Auto,Auto"), ColumnSpacing = 10, RowSpacing = 10 };
    private readonly List<MacroCard> _macroCards = [];
    internal IReadOnlyList<Slider> MacroSliders => _macroCards.Select(card => card.Bar).ToArray();

    /// <summary>One macro: a wide bar to play and, below it, what it moves.</summary>
    private sealed record MacroCard(PerformanceMacro Macro, ControlTarget Target, ValueBar Bar, StackPanel Targets, Button More, Action Finish);

    private void BuildMacros()
    {
        _macroGrid.Children.Clear();
        _macroCards.Clear();
        var project = _project;
        for (var index = 0; index < project.Performance.Macros.Count; index++)
        {
            var macro = project.Performance.Macros[index];
            var target = new ControlTarget(ControlAction.MacroValue, MacroId: macro.Id);
            var bar = new ValueBar(macro.Name) { Height = 52, MinHeight = 52, DefaultValue = 0 };
            AutomationProperties.SetName(bar, "Macro " + (index + 1));
            var finish = GestureSlider.Connect(_engine, bar, () => ReferenceEquals(project, _engine.Project) ? target : null, () => _refreshing);
            var targets = Ui.Stack();
            targets.Spacing = 0;
            var more = Ui.WithIcon(new Button { Content = $"Macro {index + 1} commands", Classes = { "quiet" } }, IconKind.More, IconRoom.IconOnly);
            (more.MinWidth, more.Padding) = (32, default);
            var card = new MacroCard(macro, target, bar, targets, more, finish);
            more.Click += (_, _) => MacroMenu(card).ShowAt(more);
            bar.ContextRequested += (_, args) => { MacroMenu(card).ShowAt(bar, true); args.Handled = true; };
            var row = Ui.Columns("*,Auto", bar, more);
            row.ColumnSpacing = 4;
            var content = Ui.Stack(row, targets);
            content.Spacing = 4;
            _macroCards.Add(card);
            Ui.Place(_macroGrid, Ui.Card(content, 8), index % 2, index / 2);
        }
        RefreshMacroTargets();
    }

    private MenuFlyout MacroMenu(MacroCard card)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        void Add(string label, Action run, bool enabled = true)
        {
            // A flyout that opens another one has to close first.
            var item = Ui.MenuAction(label, () => Dispatcher.UIThread.Post(run));
            item.IsEnabled = enabled;
            menu.Items.Add(item);
        }
        var editable = !_engine.PerformanceLocked;
        Add("Add a target…", () => AddTarget(card), editable && card.Macro.Bindings.Length < PerformanceState.MaxBindings);
        Add("Rename…", () => RenameMacro(card), editable);
        Add("Type a value…", card.Bar.OpenEntry);
        var on = Ui.MenuAction("Moves its targets", () => _engine.ConfigureMacro(card.Macro.Id, card.Macro.Name, !card.Macro.Enabled));
        (on.ToggleType, on.IsChecked, on.IsEnabled) = (MenuItemToggleType.CheckBox, card.Macro.Enabled, editable);
        menu.Items.Add(on);
        menu.Items.Add(new Separator());
        Add("Learn MIDI or key", () =>
        {
            _learn(card.Target);
            _status.Text = card.Macro.Name + " · move a knob or fader, or press a key.";
        }, editable);
        return menu;
    }

    private void RenameMacro(MacroCard card)
    {
        var input = new TextBox { Text = card.Macro.Name, MaxLength = 64, MinWidth = 220 };
        AutomationProperties.SetName(input, "Macro name");
        var flyout = new Flyout { Content = input, Placement = PlacementMode.Bottom };
        input.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Enter) return;
            args.Handled = true;
            if (_engine.ConfigureMacro(card.Macro.Id, input.Text ?? "", card.Macro.Enabled)) flyout.Hide();
        };
        flyout.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        flyout.ShowAt(card.Bar);
    }

    private void AddTarget(MacroCard card)
    {
        var picker = new ParameterPicker(_parameters.Where(choice => card.Macro.Bindings.All(binding => binding.Target != choice.Target)).ToArray()) { Width = 380 };
        var flyout = new Flyout { Content = picker, Placement = PlacementMode.Bottom };
        picker.Chosen += choice =>
        {
            flyout.Hide();
            var value = PerformanceTargets.Read(_project, choice.Target) ?? 0;
            // The present value stays one end of the way, so the picture does not jump far.
            var (from, to) = value < .75 ? (value, 1d) : (0d, value);
            _status.Text = _engine.AssignDriver(choice.Target, card.Macro.Id, null, from, to)
                ? $"{card.Macro.Name} moves {choice.Short} · click the target to change its range" : "This target cannot be added.";
        };
        flyout.Opened += (_, _) => picker.Search.Focus();
        flyout.ShowAt(card.Bar);
    }

    private void RefreshMacroTargets()
    {
        var editable = !_engine.PerformanceLocked;
        foreach (var card in _macroCards)
        {
            card.Targets.Children.Clear();
            var bindings = card.Macro.Bindings;
            foreach (var binding in bindings.Take(bindings.Length > VisibleTargets ? VisibleTargets - 1 : VisibleTargets))
            {
                var available = PerformanceTargets.Available(_project, binding.Target);
                var name = _engine.DescribeMidiTarget(binding.Target);
                var select = Ui.Button("", () => SelectTarget(binding.Target), "quiet");
                select.Content = Ui.Columns("*,Auto", Ui.Text((available ? "" : "Missing · ") + ParameterChoice.Shorten(name), 12, available ? StudioColors.Muted : StudioColors.Danger),
                    Ui.Text($"{binding.From:P0} → {binding.To:P0}", 11, StudioColors.Muted));
                select.HorizontalAlignment = select.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                (select.MinHeight, select.Padding) = (28, new Thickness(8, 2));
                ToolTip.SetTip(select, name + "\nClick to change its range");
                var remove = Ui.WithIcon(Ui.Button("Remove " + name, () => _engine.RemoveDriver(binding.Target), "quiet"), IconKind.Close, IconRoom.IconOnly, 10);
                (remove.MinHeight, remove.MinWidth, remove.Padding, remove.IsEnabled) = (28, 28, default, editable);
                var row = Ui.Columns("*,Auto", select, remove);
                row.ColumnSpacing = 0;
                card.Targets.Children.Add(row);
            }
            if (bindings.Length > VisibleTargets)
            {
                var rest = Ui.Button($"{bindings.Length - VisibleTargets + 1} more…", () => ShowMacroTargets(card.Macro), "quiet");
                (rest.MinHeight, rest.Padding, rest.FontSize) = (28, new Thickness(8, 2), 12);
                card.Targets.Children.Add(rest);
            }
            else if (bindings.IsEmpty)
            {
                var add = Ui.WithIcon(Ui.Button("Add a target…", () => AddTarget(card), "quiet"), IconKind.Add, size: 11);
                (add.MinHeight, add.Padding, add.FontSize, add.IsEnabled) = (28, new Thickness(8, 2), 12, editable);
                add.Foreground = Ui.Brush(StudioColors.Muted);
                card.Targets.Children.Add(add);
            }
        }
    }

    private void RefreshMacroValues(PerformanceFrame frame)
    {
        foreach (var (macro, target, bar, _, _, _) in _macroCards)
        {
            bar.Label = macro.Name + (macro.Enabled ? "" : " · off");
            bar.Value = macro.Value;
            bar.ShowLive(_engine.IsDriven(target) ? frame.Read(target, macro.Value) : null);
            var tip = _engine.DriverStatus(target) is { } status and not "Manual" ? "Moved by " + status : "Drag to play. Right-click for its commands.";
            if (!Equals(ToolTip.GetTip(bar), tip)) ToolTip.SetTip(bar, tip);
        }
    }

    internal void SelectMacro(Guid id)
    {
        if (_engine.FindMacro(id) is { } macro) ShowMacroTargets(macro);
    }
}
