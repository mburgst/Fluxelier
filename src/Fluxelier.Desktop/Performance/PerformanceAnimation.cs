using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed partial class PerformanceWindow
{
    private readonly StackPanel _animationRows = new() { Spacing = 2 };
    private readonly ContentControl _animationEditor = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _animationHeading = Ui.Text("", 13, StudioColors.Muted, true), _noAnimation = Ui.Help("Nothing moves by itself yet. Choose a parameter, or use the wave button beside any effect control.");
    private readonly List<(ControlTarget Target, double Base, ValueBar Bar)> _animationBars = [];
    private readonly Button _allAnimations = Ui.Button("Show all", () => { }, "small");
    private ParameterChoice[] _parameters = [];
    private Guid? _shownMacro;
    private ControlTarget? _selected;

    internal AnimatePanel? Animation => _animationEditor.Tag as AnimatePanel;
    internal ControlTarget? SelectedAnimation => _selected;

    /// <summary>What moves in this set, and the editor for one of these parameters.</summary>
    private Grid BuildAnimation()
    {
        var find = ConfigurationAction("Find a parameter…", () => { });
        Ui.WithIcon(find, IconKind.Search, size: 14);
        find.Click += (_, _) =>
        {
            if (_engine.PerformanceLocked) return;
            var picker = new ParameterPicker(_parameters) { Width = 400 };
            var flyout = new Flyout { Content = picker, Placement = PlacementMode.BottomEdgeAlignedRight };
            picker.Chosen += choice => { flyout.Hide(); SelectTarget(choice.Target); };
            flyout.Opened += (_, _) => picker.Search.Focus();
            flyout.ShowAt(find);
        };
        _allAnimations.Click += (_, _) => { _shownMacro = null; RefreshAnimations(); };
        _allAnimations.MinHeight = 32;
        var page = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10, Margin = new Thickness(0, 10, 0, 0) };
        Ui.Place(page, Ui.Columns("*,Auto,Auto", _animationHeading, _allAnimations, find), 0);
        Ui.Place(page, new ScrollViewer { Content = Ui.Stack(_noAnimation, _animationRows), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 8, 0), AllowAutoHide = false }, 0, 1);
        Ui.Place(page, _animationEditor, 0, 2);
        return page;
    }

    private void ShowMacroTargets(PerformanceMacro macro)
    {
        Tabs.SelectedIndex = AnimationTab;
        _shownMacro = macro.Id;
        RefreshAnimations();
        if (macro.Bindings.FirstOrDefault() is { } first) Edit(first.Target);
    }

    /// <summary>Opens the editor for a parameter, whether something moves it or not.</summary>
    internal void SelectTarget(ControlTarget target)
    {
        Tabs.SelectedIndex = AnimationTab;
        target = PerformanceTargets.Canonical(target);
        if (_shownMacro is { } macro && _engine.ReadDriver(target).MacroId != macro) _shownMacro = null;
        Edit(target);
        RefreshAnimations();
    }

    private void Edit(ControlTarget target)
    {
        _selected = target;
        ShowSelectedAnimation();
    }

    private void ShowSelectedAnimation()
    {
        if (_selected is not { } target || !PerformanceTargets.Available(_project, target))
        {
            _selected = null;
            _animationEditor.Content = _animationEditor.Tag = null;
            return;
        }
        var name = ParameterChoice.Shorten(_engine.PerformanceTargetsForUi().FirstOrDefault(entry => entry.Target == target).Label ?? _engine.DescribeMidiTarget(target));
        var panel = new AnimatePanel(_engine, target, name, Format(target), _openAudio, null) { Width = double.NaN };
        _animationEditor.Content = Ui.Card(panel, 12);
        _animationEditor.Tag = panel;
    }

    private Func<double, string> Format(ControlTarget target)
    {
        if (target.EffectId is not { } id || _engine.FindEffect(id) is not { } effect || target.ParameterKey is not { } key || EffectParameters.Get(effect, key) is not { } parameter)
            return value => value.ToString("P0");
        return parameter.Format;
    }

    private void RefreshAnimations()
    {
        var performance = _project.Performance;
        var macro = _shownMacro is { } id ? _engine.FindMacro(id) : null;
        var targets = (macro is not null ? macro.Bindings.Select(binding => binding.Target)
            : performance.Drivers.Select(driver => driver.Target).Concat(performance.Macros.SelectMany(entry => entry.Bindings).Select(binding => binding.Target))).Distinct().ToArray();
        _animationHeading.Text = macro is not null ? $"{macro.Name} · {targets.Length} of {PerformanceState.MaxBindings} targets" : targets.Length == 0 ? "" : $"{targets.Length} moving";
        _allAnimations.IsVisible = macro is not null;
        _noAnimation.IsVisible = targets.Length == 0;
        _animationRows.Children.Clear();
        _animationBars.Clear();
        foreach (var target in targets)
        {
            var available = PerformanceTargets.Available(_project, target);
            var place = _engine.DescribeMidiTarget(target);
            var value = PerformanceTargets.Read(_project, target) ?? 0;
            var bar = new ValueBar(ParameterChoice.Shorten(place), Format(target)) { IsHitTestVisible = false, Focusable = false, Value = value };
            var owner = Ui.Text(available ? _engine.DriverStatus(target) : "Missing", 11, available ? StudioColors.Muted : StudioColors.Danger);
            var select = Ui.Button("", () => Edit(target), "quiet");
            select.Content = Ui.Columns("*,118", bar, owner);
            select.HorizontalAlignment = select.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            (select.MinHeight, select.Padding, select.IsEnabled) = (36, new Thickness(3), available);
            AutomationProperties.SetName(select, place);
            ToolTip.SetTip(select, place + "\n" + _engine.DriverStatus(target));
            var remove = Ui.WithIcon(Ui.Button("Stop moving " + place, () => _engine.RemoveDriver(target), "quiet"), IconKind.Close, IconRoom.IconOnly, 10);
            (remove.MinHeight, remove.MinWidth, remove.Padding, remove.IsEnabled) = (32, 30, default, !_engine.PerformanceLocked);
            ToolTip.SetTip(remove, "Let nothing move this parameter · Undo available");
            var row = Ui.Columns("*,Auto", select, remove);
            row.ColumnSpacing = 0;
            _animationRows.Children.Add(row);
            _animationBars.Add((target, value, bar));
        }
        if (_selected is { } shown && !PerformanceTargets.Available(_project, shown)) ShowSelectedAnimation();
    }

    private void RefreshAnimationValues(PerformanceFrame frame)
    {
        if (Tabs.SelectedIndex != AnimationTab) return;
        foreach (var (target, value, bar) in _animationBars) bar.ShowLive(_engine.IsDriven(target) ? frame.Read(target, value) : null);
    }
}
