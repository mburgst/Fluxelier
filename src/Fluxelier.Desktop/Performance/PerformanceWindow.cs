using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Eight macros to play with, and beside them the XY pad, everything that moves by itself, looks, gestures and the morph.</summary>
internal sealed partial class PerformanceWindow : Window
{
    internal const int XyTab = 0, AnimationTab = 1, LooksTab = 2, GestureTab = 3, MorphTab = 4;
    private readonly MixerEngine _engine;
    private readonly Action<ControlTarget> _learn;
    private readonly Action _openAudio;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(66) };
    private readonly List<Control> _configurationControls = [];
    private readonly ComboBox _x = new(), _y = new();
    private readonly TextBlock _status = Ui.Help("Drag a macro, or give it targets with its menu.");
    private readonly TextBlock _lockStatus = Ui.Text("Edits are locked. Macros, looks and the pad still work.", 12, StudioColors.Accent);
    private readonly TextBlock _midi = Ui.Help("");
    private MixerProject _project;
    private MixerEngine.ControlGesture? _xyGesture;
    private bool _refreshing;
    private sealed record MacroOption(Guid Id, string Name) { public override string ToString() => Name; }

    internal TabControl Tabs { get; } = new();
    internal XyPad Pad { get; } = new() { Height = double.NaN };

    private static ScrollViewer Scroll(Control content) => new()
    {
        Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 10, 8, 0), AllowAutoHide = false
    };

    private static Button Action(string name, Action click, string? style = null)
    {
        var button = Ui.Button(name, click, style);
        button.MinHeight = 40;
        return button;
    }

    private Button ConfigurationAction(string name, Action click, string? style = null)
    {
        var button = Action(name, () => { if (!_engine.PerformanceLocked) click(); }, style);
        _configurationControls.Add(button);
        return button;
    }

    public PerformanceWindow(MixerEngine engine, Action<ControlTarget> learn, Action openAudio)
    {
        (_engine, _learn, _openAudio, _project) = (engine, learn, openAudio, engine.Project);
        Title = "Fluxelier · Perform";
        (Width, Height, MinWidth, MinHeight) = (1140, 850, 960, 600);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Tabs.ItemsSource = new[]
        {
            new TabItem { Header = "XY pad", Content = BuildXy() }, new TabItem { Header = "Animation", Content = BuildAnimation() },
            new TabItem { Header = "Looks", Content = BuildLooks() }, new TabItem { Header = "Gesture", Content = Scroll(BuildGesture()) },
            new TabItem { Header = "Morph", Content = Scroll(BuildLookMorph()) }
        };
        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(20) };
        Ui.Place(root, Ui.Columns("*,Auto,Auto", Ui.Text("Perform", 26, bold: true), Action("Sound input…", openAudio), Action("Close", Close)), 0);
        var body = new Grid { ColumnDefinitions = new("*,440"), ColumnSpacing = 18 };
        Ui.Place(body, new ScrollViewer
        {
            Content = _macroGrid, Padding = new Thickness(0, 0, 8, 0), AllowAutoHide = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, BringIntoViewOnFocusChange = true
        }, 0);
        Ui.Place(body, Tabs, 1);
        Ui.Place(root, body, 0, 1);
        Ui.Place(root, Ui.Stack(_lockStatus, _status, _midi), 0, 2);
        Content = root;
        BuildMacros();
        RefreshChoices();
        RefreshLooks();
        _engine.Changed += Changed;
        _engine.PerformanceLockChanged += RefreshLock;
        RefreshLock();
        _timer.Tick += (_, _) => RefreshLive();
        Opened += (_, _) => { _timer.Start(); RefreshLive(); };
        Closed += (_, _) =>
        {
            FinishGestures();
            _timer.Stop();
            _engine.Changed -= Changed;
            _engine.PerformanceLockChanged -= RefreshLock;
        };
    }

    private void RefreshLock()
    {
        var editable = !_engine.PerformanceLocked;
        _lockStatus.IsVisible = !editable;
        foreach (var control in _configurationControls) control.IsEnabled = editable;
        RefreshMacroTargets();
        ShowSelectedAnimation();
        RefreshLive();
    }

    private void Changed(ChangeKind kind)
    {
        if (kind == ChangeKind.LookMorphValues) return;
        if (!ReferenceEquals(_project, _engine.Project))
        {
            FinishGestures();
            _project = _engine.Project;
            _lookTargets.Clear();
            BuildMacros();
            RefreshChoices();
            RefreshLooks(projectChanged: true);
            _status.Text = "Another set is open. The controls now belong to it.";
        }
        else if (kind is ChangeKind.Structure or ChangeKind.Effects) RefreshChoices();
        else if (kind == ChangeKind.Performance)
        {
            RefreshMacroTargets();
            RefreshMacroOptions();
            RefreshAnimations();
            RefreshLooks();
        }
        RefreshLive();
    }

    /// <summary>Everything that depends on which layers, clips and effects exist.</summary>
    private void RefreshChoices()
    {
        _parameters = _engine.PerformanceTargetsForUi().Select(entry => new ParameterChoice(entry.Target, entry.Label)).ToArray();
        RefreshMacroTargets();
        RefreshMacroOptions();
        RefreshAnimations();
        RefreshLookTargets();
    }

    private void RefreshMacroOptions()
    {
        _refreshing = true;
        var performance = _project.Performance;
        var options = performance.Macros.Select(macro => new MacroOption(macro.Id, macro.Name)).ToArray();
        _x.ItemsSource = _y.ItemsSource = options;
        _x.SelectedItem = options.Single(macro => macro.Id == performance.XMacroId);
        _y.SelectedItem = options.Single(macro => macro.Id == performance.YMacroId);
        RefreshGestureMacros(options);
        _refreshing = false;
    }

    private void FinishGestures()
    {
        foreach (var card in _macroCards) card.Finish();
        _xyGesture?.Commit("XY gesture");
        _xyGesture = null;
    }

    private Grid BuildXy()
    {
        _configurationControls.AddRange([_x, _y]);
        AutomationProperties.SetName(_x, "Macro from left to right");
        AutomationProperties.SetName(_y, "Macro from bottom to top");
        foreach (var box in new[] { _x, _y }) (box.HorizontalAlignment, box.MinHeight) = (HorizontalAlignment.Stretch, 40);
        ControlTarget X() => new(ControlAction.MacroValue, MacroId: _project.Performance.XMacroId);
        ControlTarget Y() => new(ControlAction.MacroValue, MacroId: _project.Performance.YMacroId);
        Pad.BeginGesture += () => _xyGesture = _engine.BeginControlGesture([X(), Y()]);
        Pad.Changed += (x, y) => _xyGesture?.Update(new(X(), x), new(Y(), y));
        Pad.EndGesture += () => { _xyGesture?.Commit("XY gesture"); _xyGesture = null; };
        void Choose(bool horizontal)
        {
            if (_refreshing || _x.SelectedItem is not MacroOption x || _y.SelectedItem is not MacroOption y) return;
            FinishGestures();
            var (left, bottom) = (x.Id, y.Id);
            // Choosing the macro of the other axis swaps them.
            if (left == bottom) (left, bottom) = (_project.Performance.YMacroId, _project.Performance.XMacroId);
            _engine.SetXyMacros(left, bottom);
            RefreshMacroOptions();
        }
        _x.SelectionChanged += (_, _) => Choose(true);
        _y.SelectionChanged += (_, _) => Choose(false);
        var page = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10, Margin = new Thickness(0, 10, 0, 0) };
        Ui.Place(page, Ui.Columns("*,*", Ui.Field("Left to right", _x), Ui.Field("Bottom to top", _y)), 0);
        Ui.Place(page, Pad, 0, 1);
        Ui.Place(page, Ui.Help("Drag or touch the pad. The arrow keys work, too; Shift makes larger steps."), 0, 2);
        return page;
    }

    private void RefreshLive()
    {
        _refreshing = true;
        try
        {
            var frame = _engine.SamplePerformance();
            RefreshMacroValues(frame);
            var performance = _project.Performance;
            var (x, y) = (_engine.FindMacro(performance.XMacroId)!, _engine.FindMacro(performance.YMacroId)!);
            Pad.SetValues(frame.Read(new(ControlAction.MacroValue, MacroId: x.Id), x.Value), frame.Read(new(ControlAction.MacroValue, MacroId: y.Id), y.Value));
            Pad.SetNames(x.Name, y.Name);
            RefreshAnimationValues(frame);
            _gestureStatus.Text = _engine.GestureStatus;
            RefreshLookMorph();
            _midi.Text = _engine.LastMidiFeedback is { } feedback
                ? $"MIDI · {feedback.State} · {feedback.Message.Device} / {feedback.Message.Number} · " + (feedback.Target is { } target ? _engine.DescribeMidiTarget(target) : "not mapped") : "";
            _midi.IsVisible = _midi.Text.Length > 0;
        }
        finally { _refreshing = false; }
    }
}
