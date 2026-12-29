using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>All knobs, pads and keys of a set in one list. A change in the editor beside it counts at once.</summary>
internal sealed class MidiMappingsWindow : Window
{
    private static readonly (MidiEncoding Value, string Name, string Tip)[] Knobs =
    [
        (MidiEncoding.Absolute, "Fixed ends", "A knob or fader that sends its position"),
        (MidiEncoding.Endless, "Endless", "An endless knob that counts steps up from 1 and down from 127 or 65"),
        (MidiEncoding.EndlessCentered, "Endless · 64", "An endless knob that counts its steps from 64 in both directions")
    ];
    private readonly MixerEngine _engine;
    private readonly TextBox _search = new() { PlaceholderText = "Search device, control or target…", MinHeight = 40 };
    private readonly ListBox _list = new();
    private readonly ValueBar _minimum = new("From") { DefaultValue = 0 }, _maximum = new("To", value => value.ToString("P0")) { DefaultValue = 1, Value = 1 };
    private readonly CheckBox _inverted = new() { Content = "Reversed", MinHeight = 40 };
    private readonly SegmentBar _knob = new([.. Knobs.Select(knob => knob.Name)]);
    private readonly TextBlock _count = Ui.Text("", 12, StudioColors.Muted), _status = Ui.Text("", 12, StudioColors.Muted), _target = Ui.Text("Select a mapping", 14, bold: true),
        _input = Ui.Text("", 12, StudioColors.Muted), _filterLabel = Ui.Help("");
    private readonly Grid _filterBar;
    private readonly StackPanel _range;
    private readonly Button _remove, _undo, _redo;
    private readonly List<(MidiBinding Binding, TextBlock Status)> _pickupRows = [];
    private MixerProject _project;
    private ControlTarget? _filterTarget;
    private bool _filling;
    private MidiBinding? Selected => (_list.SelectedItem as ListBoxItem)?.Tag as MidiBinding;

    /// <param name="commands">The commands of the main window that belong to mappings, such as loading a file.</param>
    public MidiMappingsWindow(MixerEngine engine, Action<bool> restoreEdit, params Button[] commands)
    {
        _engine = engine; _project = engine.Project;
        Title = $"MIDI mappings · {Program.ProductName}"; Width = 860; Height = 640; MinWidth = 720; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _remove = Ui.WithIcon(Ui.Button("Remove", Remove), IconKind.Close);
        _undo = Ui.Button("Undo", () => restoreEdit(false)); _redo = Ui.Button("Redo", () => restoreEdit(true));
        AutomationProperties.SetName(_search, "Search mappings");
        AutomationProperties.SetName(_list, "MIDI mappings");
        AutomationProperties.SetName(_minimum, "Minimum target value in percent");
        AutomationProperties.SetName(_maximum, "Maximum target value in percent");
        ScrollViewer.SetAllowAutoHide(_list, false);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _target.TextWrapping = _status.TextWrapping = TextWrapping.Wrap;
        _target.MaxLines = 3;
        _status.TextTrimming = TextTrimming.None;
        foreach (var text in new[] { _target, _input, _filterLabel }) text.Bind(ToolTip.TipProperty, text.GetObservable(TextBlock.TextProperty));
        for (var index = 0; index < Knobs.Length; index++) ToolTip.SetTip(_knob[index], Knobs[index].Tip);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 10, Margin = new Thickness(16) };
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Ui.Place(bar, _search, 0);
        Ui.Place(bar, Ui.Row(commands), 1);
        Ui.Place(root, bar, 0);
        var showAll = Ui.Button("Show all mappings", () => ShowMappings(null), "small");
        showAll.MinHeight = 36;
        _filterLabel.MaxLines = 2;
        _filterBar = Ui.Columns("*,Auto", _filterLabel, showAll);
        _filterBar.IsVisible = false;
        Ui.Place(root, _filterBar, 0, 1);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,330"), ColumnSpacing = 12 };
        Ui.Place(body, _list, 0);
        _range = Ui.Stack(Ui.Text("Range of the target", 12, StudioColors.Muted), _minimum, _maximum, _inverted, Ui.Text("Kind of knob", 12, StudioColors.Muted), _knob);
        _knob.HorizontalAlignment = HorizontalAlignment.Left;
        var editor = Ui.Stack(_target, _input, _range, _status, _remove);
        _remove.HorizontalAlignment = HorizontalAlignment.Left;
        editor.Spacing = 10;
        var editorCard = Ui.Card(editor, 14);
        editorCard.VerticalAlignment = VerticalAlignment.Top;
        Ui.Place(body, editorCard, 1);
        Ui.Place(root, body, 0, 2);

        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Ui.Place(footer, _count, 0);
        Ui.Place(footer, Ui.DialogFooter(_undo, _redo, close), 1);
        ((Border)footer.Children[1]).BorderThickness = default;
        ((Border)footer.Children[1]).Padding = default;
        Ui.Place(root, footer, 0, 3);
        Content = root;

        _search.TextChanged += (_, _) => Refresh();
        _list.SelectionChanged += (_, _) => FillEditor();
        _list.KeyDown += (_, args) => { if (args.Key == Key.Delete) { Remove(); args.Handled = true; } };
        // One end pushes the other, so the range always stays valid.
        _minimum.ValueChanged += (_, _) => { if (!_filling && _maximum.Value < _minimum.Value) _maximum.Value = _minimum.Value; };
        _maximum.ValueChanged += (_, _) => { if (!_filling && _minimum.Value > _maximum.Value) _minimum.Value = _maximum.Value; };
        _minimum.Finished += Commit;
        _maximum.Finished += Commit;
        _inverted.IsCheckedChanged += (_, _) => Commit();
        _knob.Chosen += _ => Commit();
        _engine.Changed += OnChanged; _engine.HistoryChanged += RefreshHistory; _engine.PerformanceLockChanged += RefreshEditing;
        Closed += (_, _) => { _engine.Changed -= OnChanged; _engine.HistoryChanged -= RefreshHistory; _engine.PerformanceLockChanged -= RefreshEditing; };
        Refresh(); RefreshHistory();
    }

    internal ValueBar From => _minimum;
    internal ValueBar To => _maximum;
    internal CheckBox Reversed => _inverted;
    internal SegmentBar Knob => _knob;

    private void OnChanged(ChangeKind kind) { if (kind is ChangeKind.Mapping or ChangeKind.Structure or ChangeKind.Effects) Refresh(); }

    public void ShowMappings(ControlTarget? target)
    {
        if (target is null && _filterTarget is null) return;
        _filterTarget = target;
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
        : $"{input.Device} · Ch {input.Channel + 1} · {(input.Kind == MidiMessageKind.Note ? "Note" : "CC")} {input.Number}";

    private void Refresh()
    {
        if (!ReferenceEquals(_project, _engine.Project))
        {
            _project = _engine.Project;
            _filterTarget = null;
            _list.SelectedItem = null;
        }
        var selectedKey = Selected is { } selected ? MidiControlKey.From(selected) : (MidiControlKey?)null;
        var query = _search.Text?.Trim() ?? "";
        var filter = _filterTarget;
        _filterBar.IsVisible = filter is not null;
        _filterLabel.Text = filter is null ? "" : _engine.DescribeMidiTarget(filter);
        var matches = _project.MidiBindings.Where(binding => (filter is null || _engine.ResolveMidiTarget(binding.Target) == filter) &&
            (query.Length == 0 || (InputLabel(binding) + " " + _engine.DescribeMidiTarget(binding.Target)).Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        _pickupRows.Clear();
        var rows = matches.Select(binding =>
        {
            var target = _engine.DescribeMidiTarget(filter ?? binding.Target);
            var detail = Ui.Text(filter is null ? InputLabel(binding) : "", 12, StudioColors.Muted);
            if (filter is not null) _pickupRows.Add((binding, detail));
            var caption = Ui.Stack(Ui.Text(filter is null ? target : InputLabel(binding), 13), detail);
            caption.Spacing = 1;
            var row = new ListBoxItem { Tag = binding, MinHeight = 46, Padding = new Thickness(10, 5), Content = caption };
            ToolTip.SetTip(row, InputLabel(binding) + "\n" + target);
            return row;
        }).ToArray();
        _list.ItemsSource = rows;
        _list.SelectedItem = rows.FirstOrDefault(row => MidiControlKey.From((MidiBinding)row.Tag!) == selectedKey)
            ?? (filter is not null ? rows.FirstOrDefault() : null);
        var total = _project.MidiBindings.Count;
        _count.Text = total == 0 ? "No mappings yet · turn on Map controls, click a control and move a knob or press a key"
            : (matches.Length == total ? "" : $"{matches.Length} of ") + (total == 1 ? "1 mapping" : $"{total} mappings");
        RefreshPickup();
        FillEditor();
    }

    private void FillEditor()
    {
        var binding = Selected;
        var continuous = binding is { Kind: MidiMessageKind.ControlChange } && MixerEngine.IsContinuousMidiAction(binding.Target.Action);
        var editable = !_engine.PerformanceLocked;
        _filling = true;
        try
        {
            _remove.IsEnabled = editable && binding is not null;
            _remove.IsVisible = binding is not null;
            _range.IsVisible = continuous;
            _range.IsEnabled = editable;
            _target.Text = binding is null ? "Select a mapping" : _engine.DescribeMidiTarget(_filterTarget ?? binding.Target);
            _input.Text = binding is null ? "" : InputLabel(binding);
            _input.IsVisible = binding is not null;
            (_minimum.Value, _maximum.Value) = (binding?.Minimum ?? 0, binding?.Maximum ?? 1);
            _inverted.IsChecked = binding?.Inverted ?? false;
            _knob.SelectedIndex = Math.Max(0, Array.FindIndex(Knobs, knob => knob.Value == binding?.Encoding));
        }
        finally { _filling = false; }
        _status.Text = !editable ? "Edits are locked. Mapped controls keep working." :
            binding is null ? "Your mappings come before the fixed layout of a known controller. Without yours, the controller does what it did before." :
            !continuous ? "This one starts an action, so it has no range." :
            binding.Encoding == MidiEncoding.Absolute ? "With pickup on, a knob waits until it reaches the current value." :
            "An endless knob moves in steps from the current value. Pickup is skipped.";
    }

    /// <summary>Changes from the editor count at once and are one step in the history each.</summary>
    internal void Commit()
    {
        if (_filling || _engine.PerformanceLocked || Selected is not { } binding || !_range.IsVisible) return;
        if (!_engine.EditMidiBinding(binding, _minimum.Value, _maximum.Value, _inverted.IsChecked == true, Knobs[_knob.SelectedIndex].Value))
            _status.Text = "The mapping changed meanwhile. Select it again.";
    }

    private void Remove()
    {
        if (_engine.PerformanceLocked || Selected is not { } binding) return;
        var place = _list.SelectedIndex;
        if (!_engine.RemoveMidiBinding(binding)) { _status.Text = "The mapping changed meanwhile. Select it again."; return; }
        if (_list.ItemCount > 0) _list.SelectedIndex = Math.Min(place, _list.ItemCount - 1);
    }
}
