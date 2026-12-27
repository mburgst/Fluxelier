using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed class MidiMappingsWindow : Window
{
    private readonly MixerEngine _engine;
    private readonly TextBox _search = new() { PlaceholderText = "Search device, control or target…", MinHeight = 40 };
    private readonly ListBox _list = new();
    private readonly NumericUpDown _minimum = new() { Minimum = 0, Maximum = 100, Value = 0, Increment = 1, MinHeight = 40, FormatString = "0.0" };
    private readonly NumericUpDown _maximum = new() { Minimum = 0, Maximum = 100, Value = 100, Increment = 1, MinHeight = 40, FormatString = "0.0" };
    private readonly CheckBox _inverted = new() { Content = "Invert direction", MinHeight = 40 };
    private readonly TextBlock _pageLabel = Ui.Text("",11), _status = Ui.Text("",12,StudioColors.Muted), _target = Ui.Text("Select a mapping",12,StudioColors.Accent);
    private readonly TextBlock _filterLabel = Ui.Help("");
    private readonly Grid _filterBar;
    private readonly Button _apply, _remove, _previous, _next, _undo, _redo;
    private readonly List<(MidiBinding Binding, TextBlock Status)> _pickupRows = [];
    private MixerProject _project;
    private ControlTarget? _filterTarget;
    private int _page;
    private MidiBinding? Selected => (_list.SelectedItem as ListBoxItem)?.Tag as MidiBinding;

    public MidiMappingsWindow(MixerEngine engine,Action<bool> restoreEdit)
    {
        _engine = engine; _project = engine.Project;
        Title = $"MIDI mappings · {Program.ProductName}"; Width = 840; Height = 660; MinWidth = 760; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _apply = Ui.Button("Apply range",Apply,"primary"); _remove = Ui.Button("Remove selected",Remove);
        _previous = Ui.Button("‹",() => { _page--; Refresh(); }); _next = Ui.Button("›",() => { _page++; Refresh(); });
        _undo = Ui.Button("Undo",() => restoreEdit(false)); _redo = Ui.Button("Redo",() => restoreEdit(true));
        foreach (var arrow in new[] { _previous, _next }) { arrow.MinWidth = 44; arrow.MinHeight = 40; }
        AutomationProperties.SetName(_previous, "Previous mapping page");
        AutomationProperties.SetName(_next, "Next mapping page");
        AutomationProperties.SetName(_search, "Search mappings");
        AutomationProperties.SetName(_list, "MIDI mappings");
        AutomationProperties.SetName(_minimum, "Minimum target value in percent");
        AutomationProperties.SetName(_maximum, "Maximum target value in percent");
        ScrollViewer.SetAllowAutoHide(_list, false);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _target.TextWrapping = _status.TextWrapping = TextWrapping.Wrap;
        _target.MaxLines = 2;
        _target.Bind(ToolTip.TipProperty, _target.GetObservable(TextBlock.TextProperty));
        _status.MaxLines = 4;
        _status.Bind(ToolTip.TipProperty, _status.GetObservable(TextBlock.TextProperty));
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 10, Margin = new Thickness(20) };
        var showAll = Ui.Button("Show all mappings", () => ShowMappings(null), "small");
        showAll.MinHeight = 40;
        _filterLabel.MaxLines = 2;
        _filterLabel.Bind(ToolTip.TipProperty, _filterLabel.GetObservable(TextBlock.TextProperty));
        _filterBar = Ui.Columns("*,Auto", _filterLabel, showAll);
        _filterBar.IsVisible = false;
        var heading = Ui.Stack(Ui.Text("MIDI mappings", 23, bold: true), Ui.Help("Custom mappings take priority. Removing one restores the APC default where available."), _filterBar);
        heading.Spacing = 4;
        Ui.Place(root, heading, 0);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,340"), ColumnSpacing = 16 };
        var browser = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8 };
        Ui.Place(browser, _search, 0);
        Ui.Place(browser, _list, 0, 1);
        Ui.Place(browser, Ui.Row(_previous, _pageLabel, _next), 0, 2);
        Ui.Place(body, browser, 0);

        var range = Ui.Columns("*,*", Ui.Field("Minimum %", _minimum), Ui.Field("Maximum %", _maximum));
        var editor = Ui.Stack(_target, range, _inverted, _status, Ui.DialogFooter(_remove, _apply));
        var editorCard = Ui.Card(editor, 12);
        editorCard.VerticalAlignment = VerticalAlignment.Top;
        Ui.Place(body, editorCard, 1);
        Ui.Place(root, body, 0, 1);

        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        Ui.Place(root, Ui.DialogFooter(_undo, _redo, close), 0, 2);
        Content = root;
        _search.TextChanged += (_,_) => { _page = 0; Refresh(); };
        _list.SelectionChanged += (_,_) => FillEditor();
        _engine.Changed += OnChanged; _engine.HistoryChanged += RefreshHistory; _engine.PerformanceLockChanged += RefreshEditing;
        Closed += (_,_) => { _engine.Changed -= OnChanged; _engine.HistoryChanged -= RefreshHistory; _engine.PerformanceLockChanged -= RefreshEditing; };
        Refresh(); RefreshHistory();
    }
    private void OnChanged(ChangeKind kind) { if (kind is ChangeKind.Mapping or ChangeKind.Structure or ChangeKind.Effects) Refresh(); }

    public void ShowMappings(ControlTarget? target)
    {
        if (target is null && _filterTarget is null) return;
        _filterTarget = target;
        _page = 0;
        _list.SelectedItem = null;
        _search.Text = "";
        Refresh();
    }

    internal static string PickupLabel(MidiInputState? state) => state switch
    {
        MidiInputState.Waiting => "MIDI waiting for pickup",
        MidiInputState.Applied => "MIDI picked up",
        MidiInputState.OutsideRange => "MIDI outside range",
        _ => "MIDI direct"
    };

    public void RefreshPickup()
    {
        if (_filterTarget is not { } target || _pickupRows.Count == 0) return;
        var baseValue = target.Action == ControlAction.LookMorph
            ? _engine.IsRecordingGesture ? null : _engine.CurrentLookMorph?.Position
            : PerformanceTargets.Read(_project, target);
        var live = baseValue is { } value ? _engine.SamplePerformance().Read(target, value) : (double?)null;
        foreach (var (binding, status) in _pickupRows)
        {
            var label = live is { } normalized ? PickupLabel(_engine.MidiPickupState(binding, normalized)) : "Target unavailable";
            if (status.Text != label) status.Text = label;
        }
    }

    private void RefreshEditing() { FillEditor(); RefreshHistory(); }
    private void RefreshHistory()
    {
        _undo.IsEnabled = !_engine.PerformanceLocked && _engine.UndoLabel is not null;
        _redo.IsEnabled = !_engine.PerformanceLocked && _engine.RedoLabel is not null;
    }
    private static string InputLabel(MidiBinding binding) => InputLabel(MidiControlKey.From(binding));
    internal static string InputLabel(MidiControlKey input) => input.Device == KeyboardControl.Device ? $"{input.Device} · {MainWindow.KeyName(input)}"
        : $"{input.Device} · Ch {input.Channel+1} · {(input.Kind == MidiMessageKind.Note ? "Note" : "CC")} {input.Number}";
    private void Refresh()
    {
        if (!ReferenceEquals(_project, _engine.Project))
        {
            _project = _engine.Project;
            _filterTarget = null;
            _page = 0;
            _list.SelectedItem = null;
        }
        var selectedKey = Selected is { } selected ? MidiControlKey.From(selected) : (MidiControlKey?)null;
        var query = _search.Text?.Trim() ?? "";
        var filter = _filterTarget;
        _filterBar.IsVisible = filter is not null;
        _filterLabel.Text = filter is null ? "" : _engine.DescribeMidiTarget(filter);
        var matches = _project.MidiBindings.Where(b => (filter is null || _engine.ResolveMidiTarget(b.Target) == filter) &&
            (query.Length == 0 || (InputLabel(b) + " " + _engine.DescribeMidiTarget(b.Target)).Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        _page = Math.Clamp(_page,0,Math.Max(0,(matches.Length-1)/8));
        _pickupRows.Clear();
        var rows = matches.Skip(_page*8).Take(8).Select(b =>
        {
            var target = _engine.DescribeMidiTarget(filter ?? b.Target);
            var detail = Ui.Text(filter is null ? target : "", 11, StudioColors.Muted);
            if (filter is not null) _pickupRows.Add((b, detail));
            var caption = Ui.Stack(Ui.Text(InputLabel(b), 12, bold: true), detail);
            caption.Spacing = 2;
            var row = new ListBoxItem { Tag = b, MinHeight = 50, Padding = new Thickness(10, 6), Content = caption, Classes = { "studioSelection" } };
            ToolTip.SetTip(row,InputLabel(b)+"\n"+target); return row;
        }).ToArray();
        _list.ItemsSource = rows;
        _list.SelectedItem = rows.FirstOrDefault(r => MidiControlKey.From((MidiBinding)r.Tag!) == selectedKey)
            ?? (filter is not null ? rows.FirstOrDefault() : null);
        _pageLabel.Text = $"{matches.Length} / {_project.MidiBindings.Count} mappings · page {_page+1}/{Math.Max(1,(matches.Length+7)/8)}";
        _previous.IsEnabled = _page > 0; _next.IsEnabled = (_page+1)*8 < matches.Length;
        RefreshPickup();
        FillEditor();
    }
    private void FillEditor()
    {
        var binding = Selected;
        var continuous = binding is { Kind: MidiMessageKind.ControlChange } && MixerEngine.IsContinuousMidiAction(binding.Target.Action);
        var editable = !_engine.PerformanceLocked;
        _remove.IsEnabled = editable && binding is not null;
        _apply.IsEnabled = _minimum.IsEnabled = _maximum.IsEnabled = _inverted.IsEnabled = editable && continuous;
        _target.Text = binding is null ? "Select a mapping" : _engine.DescribeMidiTarget(_filterTarget ?? binding.Target);
        _minimum.Value = (decimal)(binding?.Minimum ?? 0)*100; _maximum.Value = (decimal)(binding?.Maximum ?? 1)*100;
        _inverted.IsChecked = binding?.Inverted ?? false;
        _status.Text = !editable ? "Performance lock is on. Playback controls remain available." :
            continuous ? "Range is the target's normalized value. Pickup waits if the current value is outside this range." :
            binding is null ? "Learn controls in the mixer, then inspect or remove them here." : "Button mappings trigger actions; range editing is available for continuous CC controls.";
    }
    private void Apply()
    {
        if (_engine.PerformanceLocked || Selected is not { } binding || _minimum.Value is not { } min || _maximum.Value is not { } max) return;
        var ok = _engine.EditMidiBinding(binding,(double)min/100,(double)max/100,_inverted.IsChecked == true);
        _status.Text = ok ? "Range saved · pickup rearmed · Undo available." : "Use 0 ≤ minimum ≤ maximum ≤ 100. Reselect the mapping if it changed.";
    }
    private void Remove()
    {
        if (_engine.PerformanceLocked || Selected is not { } binding) return;
        _status.Text = _engine.RemoveMidiBinding(binding) ? "Mapping removed · device default restored if available · Undo available." : "Mapping changed; select it again.";
    }
}
