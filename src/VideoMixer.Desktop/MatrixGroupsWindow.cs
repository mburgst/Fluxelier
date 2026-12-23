using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal enum MatrixGroupKind { Columns, Area, Clips }

internal sealed record MatrixGroupClipChoice(Guid ClipId, string LayerName, int Slot, string Name);

internal sealed class MatrixGroupsWindow : Window
{
    private static readonly (string Name, string Color)[] Palette =
    [
        ("Ochre", StudioColors.Accent), ("Moss", "#899C77"), ("Copper", "#BC795F"),
        ("Slate blue", "#7996B5"), ("Heather", "#AA8DA9"), ("Teal", "#6D9B94")
    ];

    internal TextBox NameField { get; } = new() { MaxLength = MatrixColumnGroup.MaximumNameLength, PlaceholderText = "e.g. Intro", MinHeight = 44 };
    internal NumericUpDown FirstColumn { get; }
    internal NumericUpDown LastColumn { get; }
    internal NumericUpDown FirstLayer { get; }
    internal NumericUpDown LastLayer { get; }
    internal TextBox ColorField { get; } = new() { MaxLength = 7, PlaceholderText = "#RRGGBB", MinHeight = 44 };
    internal ComboBox GroupType { get; } = new() { ItemsSource = new[] { "Column groups", "Area groups", "Clip groups" }, Width = 152, MinHeight = 44 };
    internal ListBox GroupList { get; } = new();
    internal ListBox ClipList { get; } = new() { SelectionMode = SelectionMode.Multiple | SelectionMode.Toggle };
    internal Button ApplyButton { get; }
    internal Button RemoveButton { get; }
    internal TextBlock Validation { get; } = Ui.Help("");

    private readonly Border _swatch = new() { Width = 42, Height = 34, CornerRadius = new CornerRadius(4),
        BorderBrush = Ui.Brush(StudioColors.ControlBorder), BorderThickness = new Thickness(1) };
    private readonly int? _freeSlot;
    private readonly (int Row, int Slot)? _freeCell;
    private readonly ImmutableArray<MatrixColumnGroup> _columnGroups;
    private readonly ImmutableArray<MatrixAreaGroup> _areaGroups;
    private readonly ImmutableArray<MatrixClipGroup> _clipGroups;
    private readonly MatrixGroupClipChoice[] _clips;
    private readonly bool _clipsAvailable;
    private readonly Button _newGroup;
    private readonly Control _columnsPanel, _layersPanel, _clipsPanel;
    private readonly Grid _editor;
    private readonly TextBlock _emptyGroups = Ui.Help("");
    private readonly TextBlock _clipSelection = Ui.Help("");
    private readonly Func<IMatrixGroup?, IMatrixGroup?, string?> _commit;
    private MatrixGroupKind _kind;
    private bool _loading;

    public MatrixGroupsWindow(MixerProject project, int slotCount, int preferredSlot, int preferredRow,
        MatrixGroupKind kind, Guid? groupId, Func<IMatrixGroup?, IMatrixGroup?, string?> commit, IMatrixGroup? draft = null)
    {
        _commit = commit;
        _columnGroups = project.MatrixGroups;
        _areaGroups = project.MatrixAreaGroups;
        _clipGroups = project.MatrixClipGroups;
        _freeSlot = Enumerable.Range(0, slotCount).Where(slot => !_columnGroups.Any(g => g.FirstSlot <= slot && g.LastSlot >= slot))
            .OrderBy(slot => Math.Abs(slot - preferredSlot)).Select(slot => (int?)slot).FirstOrDefault();
        _freeCell = (from row in Enumerable.Range(0, project.Layers.Count)
                     from slot in Enumerable.Range(0, slotCount)
                     where !_areaGroups.Any(area => area.FirstRow <= row && row <= area.LastRow && area.FirstSlot <= slot && slot <= area.LastSlot)
                     orderby Math.Abs(row - preferredRow) + Math.Abs(slot - preferredSlot)
                     select ((int Row, int Slot)?)(row, slot)).FirstOrDefault();
        _clips = project.Layers.SelectMany(layer => layer.Clips.Select((clip, slot) => (clip, slot))
            .Where(item => item.clip is not null)
            .Select(item => new MatrixGroupClipChoice(item.clip!.Id, layer.Name, item.slot, item.clip.Name))).ToArray();
        _clipsAvailable = _clips.Length > _clipGroups.Sum(group => group.ClipIds.Length);
        Title = "Fluxelier · Matrix groups";
        Width = 720; Height = 570; MinWidth = 590; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FirstColumn = ColumnField(slotCount, "First column");
        LastColumn = ColumnField(slotCount, "Last column");
        FirstLayer = ColumnField(project.Layers.Count, "First layer");
        LastLayer = ColumnField(project.Layers.Count, "Last layer");
        AutomationProperties.SetName(NameField, "Group name");
        AutomationProperties.SetName(ColorField, "Group color in hex");
        AutomationProperties.SetName(GroupType, "Matrix group type");
        AutomationProperties.SetName(GroupList, "Matrix groups in this set");
        AutomationProperties.SetName(ClipList, "Clips available for this group");
        Validation.Foreground = Ui.Brush(StudioColors.Danger);
        Validation.MinHeight = 18;

        foreach (var listBox in new[] { GroupList, ClipList })
        {
            ScrollViewer.SetAllowAutoHide(listBox, false);
            ScrollViewer.SetHorizontalScrollBarVisibility(listBox, ScrollBarVisibility.Disabled);
            listBox.ContainerPrepared += (_, e) =>
            {
                e.Container.Classes.Add("studioSelection");
                e.Container.MinHeight = 44;
                if (e.Container is ListBoxItem item) item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            };
        }
        GroupList.ItemTemplate = new FuncDataTemplate<IMatrixGroup>((group, _) =>
        {
            if (group is null) return null;
            var color = new Border { Width = 6, Height = 25, Background = Ui.Brush(group.Color), CornerRadius = new CornerRadius(2) };
            var detail = Ui.Stack(Ui.Text(group.Name, 13, StudioColors.Text, true),
                Ui.Text(Describe(group), 11, StudioColors.Muted));
            detail.Spacing = 1;
            var row = Ui.Columns("6,*", color, detail);
            row.Margin = new Thickness(0, 4);
            ToolTip.SetTip(row, $"{group.Name} · {Describe(group)}");
            return row;
        });
        ClipList.ItemTemplate = new FuncDataTemplate<MatrixGroupClipChoice>((clip, _) =>
        {
            if (clip is null) return null;
            var label = Ui.Text($"{clip.LayerName} / {clip.Slot + 1:00}", 11, StudioColors.Muted);
            var row = Ui.Columns("2*,3*", label, Ui.Text(clip.Name));
            row.Margin = new Thickness(2, 3);
            ToolTip.SetTip(row, $"{clip.LayerName} · Slot {clip.Slot + 1:00} · {clip.Name}");
            return row;
        });
        GroupList.SelectionChanged += (_, _) => { if (!_loading) ShowGroup(SelectedGroup); };

        _newGroup = Ui.Button("New group", () =>
        {
            if (GroupList.SelectedItem is null) ShowGroup(null);
            else GroupList.SelectedItem = null;
            NameField.Focus();
        });
        _newGroup.HorizontalAlignment = HorizontalAlignment.Stretch;
        _newGroup.MinHeight = 44;
        var list = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 8 };
        Ui.Place(list, GroupList, 0);
        _emptyGroups.Margin = new Thickness(12);
        _emptyGroups.VerticalAlignment = VerticalAlignment.Top;
        _emptyGroups.IsHitTestVisible = false;
        Ui.Place(list, _emptyGroups, 0);
        Ui.Place(list, _newGroup, 0, 1);
        ApplyButton = Ui.Button("Add group", Save, "primary");
        RemoveButton = Ui.Button("Remove group", () =>
        {
            if (SelectedGroup is { } group) Complete(group, null);
        });
        RemoveButton.Foreground = Ui.Brush(StudioColors.Danger);
        var cancel = Ui.Button("Cancel", () => Close());
        cancel.IsCancel = true;
        var palette = new Grid { ColumnDefinitions = new("*,*,*,*,*,*"), ColumnSpacing = 6 };
        for (var i = 0; i < Palette.Length; i++)
        {
            var (name, color) = Palette[i];
            var button = Ui.Button("", () => ColorField.Text = color);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(6, 0);
            button.MinHeight = 44;
            button.Content = new Border { Background = Ui.Brush(color), Height = 20, CornerRadius = new CornerRadius(3) };
            ToolTip.SetTip(button, $"{name} · {color}");
            AutomationProperties.SetName(button, $"Use {name}");
            Ui.Place(palette, button, i);
        }
        _columnsPanel = Ui.Columns("*,*", Ui.Field("First column", FirstColumn), Ui.Field("Last column", LastColumn));
        _layersPanel = Ui.Columns("*,*", Ui.Field("First layer", FirstLayer), Ui.Field("Last layer", LastLayer));
        var clipsPanel = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 6 };
        Ui.Place(clipsPanel, Ui.Help("Select clips from any layer. Select again to deselect."), 0);
        Ui.Place(clipsPanel, _clipSelection, 0, 1);
        Ui.Place(clipsPanel, ClipList, 0, 2);
        _clipsPanel = clipsPanel;
        var fields = Ui.Stack(Ui.Columns("*,158", Ui.Field("Group name", NameField),
            Ui.Field("Hex color", Ui.Columns("*,Auto", ColorField, _swatch))), palette, _columnsPanel, _layersPanel);
        _editor = new Grid();
        Ui.Place(_editor, new ScrollViewer { Content = fields, AllowAutoHide = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, 0);
        Ui.Place(_editor, _clipsPanel, 0, 1);
        var body = new Grid { ColumnDefinitions = new("166,*"), ColumnSpacing = 16 };
        Ui.Place(body, list, 0);
        Ui.Place(body, _editor, 1);
        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 12, Margin = new Thickness(22) };
        Ui.Place(root, Ui.Columns("*,Auto", Ui.Text("Matrix groups", 22, bold: true), GroupType), 0);
        Ui.Place(root, body, 0, 1);
        Ui.Place(root, Ui.Stack(Validation, Ui.DialogFooter(RemoveButton, cancel, ApplyButton)), 0, 2);
        Content = root;

        NameField.TextChanged += (_, _) => VerifyDraft();
        ColorField.TextChanged += (_, _) => VerifyDraft();
        FirstColumn.ValueChanged += (_, _) => VerifyDraft();
        LastColumn.ValueChanged += (_, _) => VerifyDraft();
        FirstLayer.ValueChanged += (_, _) => VerifyDraft();
        LastLayer.ValueChanged += (_, _) => VerifyDraft();
        ClipList.SelectionChanged += (_, _) => VerifyDraft();
        GroupType.SelectedIndex = (int)kind;
        ShowKind(kind, groupId, draft);
        GroupType.SelectionChanged += (_, _) => { if (GroupType.SelectedIndex >= 0) ShowKind((MatrixGroupKind)GroupType.SelectedIndex); };
        if (SelectedGroup is null) Opened += (_, _) => NameField.Focus();
    }

    internal static string FormatRange(MatrixColumnGroup group) => FormatRange(group.FirstSlot, group.LastSlot);

    private static string FormatRange(int first, int last) => first == last ? $"{first + 1:00}" : $"{first + 1:00}–{last + 1:00}";

    internal static string Describe(IMatrixGroup group) => group switch
    {
        MatrixColumnGroup columns => $"Columns {FormatRange(columns)}",
        MatrixAreaGroup area => $"Layers {FormatRange(area.FirstRow, area.LastRow)} · Cols {FormatRange(area.FirstSlot, area.LastSlot)}",
        MatrixClipGroup clips => $"{clips.ClipIds.Length} {(clips.ClipIds.Length == 1 ? "clip" : "clips")}",
        _ => ""
    };

    private IMatrixGroup? SelectedGroup => GroupList.SelectedItem as IMatrixGroup;

    private bool CanAdd => _kind switch
    {
        MatrixGroupKind.Columns => _freeSlot.HasValue,
        MatrixGroupKind.Area => _freeCell.HasValue,
        _ => _clipsAvailable
    };

    private void ShowKind(MatrixGroupKind kind, Guid? groupId = null, IMatrixGroup? draft = null)
    {
        _kind = kind;
        var groups = kind switch
        {
            MatrixGroupKind.Columns => _columnGroups.Cast<IMatrixGroup>(),
            MatrixGroupKind.Area => _areaGroups.Cast<IMatrixGroup>(),
            _ => _clipGroups.Cast<IMatrixGroup>()
        };
        var items = groups.ToArray();
        var initial = items.FirstOrDefault(group => group.Id == groupId) ?? (CanAdd ? null : items.FirstOrDefault());
        _loading = true;
        GroupList.ItemsSource = items;
        _emptyGroups.IsVisible = items.Length == 0;
        _emptyGroups.Text = kind switch
        {
            MatrixGroupKind.Columns => "No column groups yet.",
            MatrixGroupKind.Area => "No area groups yet.",
            _ => "No clip groups yet."
        };
        GroupList.SelectedItem = initial;
        _columnsPanel.IsVisible = kind != MatrixGroupKind.Clips;
        _layersPanel.IsVisible = kind == MatrixGroupKind.Area;
        _clipsPanel.IsVisible = kind == MatrixGroupKind.Clips;
        _editor.RowDefinitions = kind == MatrixGroupKind.Clips ? new("*,*") : new("*,Auto");
        _editor.RowDefinitions[0].MaxHeight = kind == MatrixGroupKind.Clips ? 124 : double.PositiveInfinity;
        _editor.RowSpacing = kind == MatrixGroupKind.Clips ? 6 : 0;
        _newGroup.IsEnabled = CanAdd;
        _loading = false;
        ShowGroup(initial, draft);
    }

    private static NumericUpDown ColumnField(int slotCount, string name)
    {
        var field = new NumericUpDown { Minimum = 1, Maximum = slotCount, Increment = 1, FormatString = "0", MinHeight = 44 };
        AutomationProperties.SetName(field, name);
        return field;
    }

    private void ShowGroup(IMatrixGroup? group, IMatrixGroup? draft = null)
    {
        _loading = true;
        var input = group ?? draft;
        NameField.Text = input?.Name ?? "";
        var defaultSlot = (_kind == MatrixGroupKind.Area ? _freeCell?.Slot : _freeSlot) ?? 0;
        FirstColumn.Value = (input switch { MatrixColumnGroup columns => columns.FirstSlot, MatrixAreaGroup area => area.FirstSlot, _ => defaultSlot }) + 1;
        LastColumn.Value = (input switch { MatrixColumnGroup columns => columns.LastSlot, MatrixAreaGroup area => area.LastSlot, _ => defaultSlot }) + 1;
        FirstLayer.Value = ((input as MatrixAreaGroup)?.FirstRow ?? _freeCell?.Row ?? 0) + 1;
        LastLayer.Value = ((input as MatrixAreaGroup)?.LastRow ?? _freeCell?.Row ?? 0) + 1;
        ColorField.Text = input?.Color ?? Palette[GroupList.ItemCount % Palette.Length].Color;
        if (_kind == MatrixGroupKind.Clips)
        {
            var unavailable = _clipGroups.Where(other => other.Id != group?.Id).SelectMany(other => other.ClipIds).ToHashSet();
            var choices = _clips.Where(clip => !unavailable.Contains(clip.ClipId)).ToArray();
            ClipList.ItemsSource = choices;
            ClipList.SelectedItems!.Clear();
            if (input is MatrixClipGroup members)
                foreach (var clip in choices.Where(clip => members.ClipIds.Contains(clip.ClipId))) ClipList.SelectedItems.Add(clip);
        }
        RemoveButton.IsEnabled = RemoveButton.IsVisible = group is not null;
        ApplyButton.Content = group is null ? "Add group" : "Save group";
        _loading = false;
        VerifyDraft();
    }

    private void VerifyDraft()
    {
        if (_loading) return;
        var color = ColorField.Text;
        var validColor = color is { Length: 7 } && color[0] == '#' && RgbColor.TryParse(color, out _);
        _swatch.Background = Ui.Brush(validColor ? color! : StudioColors.Recessed);
        var selectedCount = ClipList.SelectedItems?.Count ?? 0;
        _clipSelection.Text = selectedCount == 0 && ClipList.ItemCount == 0 ? "No clips are available for this group." : $"{selectedCount} selected";
        var validColumns = _kind == MatrixGroupKind.Clips || ReadRange(FirstColumn, LastColumn) is not null;
        var validRows = _kind != MatrixGroupKind.Area || ReadRange(FirstLayer, LastLayer) is not null;
        Validation.Text = !validColor ? "Enter a six-digit hex color, such as #7996B5." :
            !validColumns ? "Choose whole column numbers in order." : !validRows ? "Choose whole layer numbers in order." : "";
        ApplyButton.IsEnabled = validColor && validColumns && validRows && !string.IsNullOrWhiteSpace(NameField.Text) &&
            (_kind != MatrixGroupKind.Clips || selectedCount > 0) && (SelectedGroup is not null || CanAdd);
    }

    private static (int First, int Last)? ReadRange(NumericUpDown first, NumericUpDown last) =>
        first.Value is decimal from && last.Value is decimal to && decimal.Truncate(from) == from && decimal.Truncate(to) == to &&
        from >= first.Minimum && to <= last.Maximum && to >= from ? ((int)from - 1, (int)to - 1) : null;

    private void Save()
    {
        VerifyDraft();
        if (!ApplyButton.IsEnabled) return;
        var group = SelectedGroup;
        var id = group?.Id ?? Guid.NewGuid();
        var name = NameField.Text!.Trim();
        var color = ColorField.Text!;
        var columns = ReadRange(FirstColumn, LastColumn).GetValueOrDefault();
        var rows = ReadRange(FirstLayer, LastLayer).GetValueOrDefault();
        IMatrixGroup updated = _kind switch
        {
            MatrixGroupKind.Columns => new MatrixColumnGroup(id, name, columns.First, columns.Last, color),
            MatrixGroupKind.Area => new MatrixAreaGroup(id, name, rows.First, rows.Last, columns.First, columns.Last, color),
            _ => new MatrixClipGroup(id, name, ClipList.SelectedItems!.Cast<MatrixGroupClipChoice>().Select(clip => clip.ClipId).ToImmutableArray(), color)
        };
        Complete(group, updated);
    }

    private void Complete(IMatrixGroup? original, IMatrixGroup? updated)
    {
        if (_commit(original, updated) is { } error) Validation.Text = error;
        else Close();
    }
}
