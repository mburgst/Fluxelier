using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private sealed record ClipDrag(MixerProject Project, Guid LayerId, Guid[] Ids, long EditRevision);
    private static readonly DataFormat<ClipDrag> ClipDragFormat = DataFormat.CreateInProcessFormat<ClipDrag>("videomixer-clips");
    private readonly ClipSelection _selection = new();
    private readonly List<Button> _slotHeaders = [];
    private readonly List<Button> _columnButtons = [];
    private readonly MatrixClipStrip _matrixHeader = new();
    private readonly ScrollBar _matrixHorizontalScroll = new()
    {
        Name = "MatrixHorizontalScroll", Orientation = Orientation.Horizontal, MinHeight = 24,
        Minimum = 0, Maximum = 0, SmallChange = 1, LargeChange = MatrixColumns, ViewportSize = MatrixColumns,
        AllowAutoHide = false, Visibility = ScrollBarVisibility.Visible, Focusable = true
    };
    private readonly TextBlock _matrixRange = Ui.Text("", 11, StudioColors.Text, true);
    private readonly TextBlock _bankLabel = Ui.Text("", 11, StudioColors.Text, true);
    private Grid _matrixScrollRow = null!;
    private StackPanel _bankControls = null!;
    private Button _previousBank = null!, _nextBank = null!, _addBank = null!, _cutButton = null!, _pasteButton = null!;
    private Button _previousColumns = null!, _nextColumns = null!;
    private ClipDrag? _cutClips;
    private bool _dragInProgress, _importing;
    private bool _selectionMode;
    private Button _selectModeButton = null!;
    private Button _findMatrixClipButton = null!;
    private Guid? _dropLayer;
    private int _dropSlot = -1;
    private const int MatrixColumns = MixerProject.SlotsPerBank;
    /// <summary>Layer controls, clips and fader. The headings and the scroll bar follow the same columns.</summary>
    private const string MatrixRowColumns = "132,*,96";
    private const double MatrixColumnGap = 5;
    private MixerProject? _matrixProject;
    private bool _syncingMatrixScroll;
    private double _matrixOffset;
    private int _renderedBank;
    private int BankOffset => _engine.Project.SlotBank*MixerProject.SlotsPerBank;
    private int _firstVisibleSlot => (int)_matrixOffset;
    private int VisibleSlotCount => MatrixColumns + (_matrixOffset > _firstVisibleSlot ? 1 : 0);

    private void BuildMatrixColumnControls(Grid captions, Grid matrix, ScrollViewer verticalScroll)
    {
        for (var i = 0; i < _engine.Limits.MaxSlotsPerLayer; i++)
        {
            var slot = i;
            var button = Ui.Button($"▶ {slot + 1:00}", () => TriggerColumn(slot));
            button.Padding = new Thickness(4, 5);
            button.MinHeight = 40;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            AutomationProperties.SetName(button, $"Launch column {slot + 1:00}");
            ToolTip.SetTip(button, $"Launch column {slot + 1:00} · protected layers and empty cells keep playing · follows launch grid");
            _columnButtons.Add(button);
        }
        Ui.Place(captions, _matrixHeader, 1, 1);

        // Match the padded, vertically scrolling rows so the scrollbar covers just the clips.
        var scrollRow = _matrixScrollRow = new Grid { ColumnDefinitions = new ColumnDefinitions(MatrixRowColumns), ColumnSpacing = 8, Margin = captions.Margin };
        _previousColumns = Ui.Button("«", () => ScrollMatrixTo(_matrixOffset - MatrixColumns), "small");
        _nextColumns = Ui.Button("»", () => ScrollMatrixTo(_matrixOffset + MatrixColumns), "small");
        foreach (var button in new[] { _previousColumns, _nextColumns })
        {
            button.Width = 44;
            button.MinHeight = 36;
            button.FontSize = 17;
            button.Padding = new Thickness(0);
        }
        AutomationProperties.SetName(_previousColumns, "Scroll eight clip columns left");
        AutomationProperties.SetName(_nextColumns, "Scroll eight clip columns right");
        ToolTip.SetTip(_previousColumns, "Scroll eight clip columns left");
        ToolTip.SetTip(_nextColumns, "Scroll eight clip columns right");
        ToolTip.SetTip(_matrixRange, "Visible clip columns / total columns");
        AutomationProperties.SetHelpText(verticalScroll, "Arrow keys move clip focus. Enter or Space activates a slot. Drop onto a slot to insert to the right.");
        Ui.Place(scrollRow, Ui.Columns("*,Auto", _matrixRange, _previousColumns), 0);
        Ui.Place(scrollRow, _nextColumns, 2);
        AutomationProperties.SetName(_matrixHorizontalScroll, "Scroll clip columns horizontally");
        ToolTip.SetTip(_matrixHorizontalScroll, "Scroll through the clip columns · Shift + mouse wheel also scrolls horizontally");
        _matrixHorizontalScroll.ValueChanged += (_, _) =>
        {
            if (!_syncingMatrixScroll) ScrollMatrixTo(_matrixHorizontalScroll.Value);
        };
        _matrixHorizontalScroll.KeyDown += (_, e) =>
        {
            var target = e.Key switch
            {
                Key.Left => _matrixOffset - 1, Key.Right => _matrixOffset + 1,
                Key.PageUp => _matrixOffset - MatrixColumns, Key.PageDown => _matrixOffset + MatrixColumns,
                Key.Home => 0, Key.End => _matrixHorizontalScroll.Maximum, _ => _matrixOffset
            };
            if (target == _matrixOffset) return;
            ScrollMatrixTo(target);
            e.Handled = true;
        };
        Ui.Place(scrollRow, _matrixHorizontalScroll, 1);
        Ui.Place(matrix, scrollRow, 0, 3);

        verticalScroll.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.Delta.X == 0 && !e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return;
            ScrollMatrixTo(_matrixOffset - (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y));
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    private void ApplyMatrixOffset(double offset)
    {
        var maximum = Math.Max(0, _engine.SlotCount - MatrixColumns);
        _matrixOffset = Math.Clamp(offset, 0, maximum);
        _previousColumns.IsEnabled = _matrixOffset > 0;
        _nextColumns.IsEnabled = _matrixOffset < maximum;
        _syncingMatrixScroll = true;
        try
        {
            _matrixHorizontalScroll.Maximum = maximum;
            _matrixHorizontalScroll.Value = _matrixOffset;
            _matrixHorizontalScroll.IsEnabled = maximum > 0;
        }
        finally { _syncingMatrixScroll = false; }

        var fraction = _matrixOffset - _firstVisibleSlot;
        _matrixHeader.SetFraction(fraction);
        _matrixGroupsBand.SetOffset(_matrixOffset);
        _matrixAreaOverlay.SetOffset(_matrixOffset);
        foreach (var row in _rowViews.Values) row.SetViewport(_firstVisibleSlot, VisibleSlotCount, fraction);
        _matrixRange.Text = $"View {_firstVisibleSlot + 1:00}–{_firstVisibleSlot + VisibleSlotCount:00}";
        ToolTip.SetTip(_matrixRange, $"{_matrixRange.Text} · {_engine.SlotCount} total clip columns");
    }

    private void ScrollMatrixTo(double offset)
    {
        var first = _firstVisibleSlot;
        var count = VisibleSlotCount;
        var focus = FocusManager?.GetFocusedElement() as ClipTile;
        var focusedSlot = focus?.Slot;
        ApplyMatrixOffset(offset);
        if (first == _firstVisibleSlot && count == VisibleSlotCount) return;
        RefreshMatrixColumns();
        foreach (var row in _rowViews.Values) row.RefreshSlots();
        RefreshVisibleThumbnails();
        if (focus is not null && focusedSlot is { } slot && (focus.Slot != slot || !focus.IsVisible))
        {
            if (FindTile(focus.LayerId, slot) is { } matching) matching.Focus();
            else _matrixHorizontalScroll.Focus();
        }
    }

    private void RevealMatrixSlot(int slot)
    {
        if (slot < _matrixOffset) ScrollMatrixTo(slot);
        else if (slot + 1 > _matrixOffset + MatrixColumns) ScrollMatrixTo(slot + 1 - MatrixColumns);
    }

    private static double MatrixColumnWidth(double width) =>
        Math.Max(0, (width - (MatrixColumns - 1) * MatrixColumnGap) / MatrixColumns);

    // Tiles use whole pixels. Rounding up would push the border of the last column out of view.
    private static double MatrixTileWidth(Layoutable target, double columnWidth)
    {
        var scale = LayoutHelper.GetLayoutScale(target);
        return Math.Floor(columnWidth * scale + 1e-6) / scale;
    }

    private sealed class MatrixClipStrip : Panel
    {
        private double _fraction;

        public MatrixClipStrip() { ClipToBounds = true; }

        public void SetFraction(double fraction)
        {
            if (_fraction == fraction) return;
            _fraction = fraction;
            InvalidateArrange();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsFinite(availableSize.Width) ? availableSize.Width : MatrixColumns * 64 + (MatrixColumns - 1) * MatrixColumnGap;
            var childWidth = MatrixColumnWidth(width);
            var height = 0d;
            foreach (var child in Children)
            {
                if (!child.IsVisible) continue;
                child.Measure(new Size(childWidth, availableSize.Height));
                height = Math.Max(height, child.DesiredSize.Height);
            }
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var width = MatrixColumnWidth(finalSize.Width);
            var tileWidth = MatrixTileWidth(this, width);
            for (var i = 0; i < Children.Count; i++)
                if (Children[i].IsVisible) Children[i].Arrange(new Rect((i - _fraction) * (width + MatrixColumnGap), 0, tileWidth, finalSize.Height));
            return finalSize;
        }
    }

    private Border BuildMatrixToolbar()
    {
        _previousBank = Ui.Button("‹", () => _engine.SetSlotBank(_engine.Project.SlotBank-1), "small");
        _nextBank = Ui.Button("›", () => _engine.SetSlotBank(_engine.Project.SlotBank+1), "small");
        _addBank = Ui.Button("+ 8 slots", () =>
        {
            if (_engine.AddClipBank(selectNewBank: false)) ScrollMatrixTo(_engine.SlotCount - MatrixColumns);
        }, "small");
        ToolTip.SetTip(_addBank, $"Add eight columns across the matrix · up to {_engine.Limits.MaxSlotsPerLayer} clips per layer");
        ToolTip.SetTip(_bankLabel, "Current APC pad bank. Scrolling the matrix keeps this bank selected.");
        ToolTip.SetTip(_previousBank, "Previous APC pad bank · hover here during a drag");
        ToolTip.SetTip(_nextBank, "Next APC pad bank · hover here during a drag");
        AutomationProperties.SetName(_previousBank, "Previous APC clip bank");
        AutomationProperties.SetName(_nextBank, "Next APC clip bank");
        WireBankHover(_previousBank, -1); WireBankHover(_nextBank, 1);
        _cutButton = Ui.Button("Cut", CutSelection, "small");
        _pasteButton = Ui.Button("Move here", PasteSelection, "small");
        _copyButton = Ui.Button("Copy", CopySelection, "small");
        _deleteButton = Ui.Button("Delete", DeleteSelection, "small");
        ToolTip.SetTip(_deleteButton, "Remove selected clips from the matrix · Undo available · source files are kept");
        _selectModeButton = Ui.Button("Select", () => { _selectionMode = !_selectionMode; Refresh(); }, "small");
        ToolTip.SetTip(_selectModeButton, "Touch selection mode: tap clips to mark a group without launching. Turn off to play clips.");
        _findMatrixClipButton = Ui.Button("Find clips…", () => _ = FindMatrixClip(), "small");
        ToolTip.SetTip(_findMatrixClipButton, "Find a placed clip and show its slot (Ctrl+F)");
        AutomationProperties.SetName(_compactMatrix, "Use compact clip tiles");
        ToolTip.SetTip(_compactMatrix, "Show more layers with shorter touch-sized clip tiles");
        _compactMatrix.IsCheckedChanged += (_, _) =>
        {
            foreach (var row in _rowViews.Values) row.SetTileDensity(_compactMatrix.IsChecked == true);
        };
        foreach (var button in new[] { _previousBank, _nextBank, _addBank, _cutButton, _pasteButton, _selectModeButton, _copyButton, _deleteButton, _findMatrixClipButton })
            button.MinHeight = 40;
        _previousBank.Width = _nextBank.Width = 36;
        // Transport and editing share one line in a full HD window. A smaller one wraps between the groups.
        var toolbar = BuildTransportPanel();
        _bankControls = Ui.Row(_previousBank, _bankLabel, _nextBank);
        var tools = Ui.Row(_addBank, _findMatrixClipButton, _compactMatrix);
        var editing = Ui.Row(_selectModeButton, _copyButton, _cutButton, _pasteButton, _deleteButton);
        foreach (var group in new[] { tools, _bankControls, editing })
        {
            group.Spacing = 4;
            toolbar.Children.Add(group);
        }
        return Ui.Card(toolbar, 10);
    }

    private void RefreshMatrixToolbar()
    {
        RefreshMatrixGroupTools();
        var bankStart = _engine.Project.SlotBank * MatrixColumns;
        _bankLabel.Text = $"APC {_engine.Project.SlotBank + 1}/{_engine.BankCount} · {bankStart + 1:00}–{bankStart + MatrixColumns:00}";
        // With a single bank there is nothing to choose.
        _bankControls.IsVisible = _engine.BankCount > 1;
        _previousBank.IsEnabled = _engine.Project.SlotBank > 0;
        _nextBank.IsEnabled = _engine.Project.SlotBank < _engine.BankCount-1;
        var editable = !_engine.PerformanceLocked;
        _addBank.IsEnabled = editable && _engine.SlotCount < _engine.Limits.MaxSlotsPerLayer;
        _cutButton.IsEnabled = _deleteButton.IsEnabled = editable && _selection.Ids.Count > 0;
        _copyButton.IsEnabled = _selection.Ids.Count > 0;
        _pasteButton.IsEnabled = editable && (_cutClips is not null || _copiedClips is not null);
        _selectModeButton.IsEnabled = editable;
        _pasteButton.Content = _cutClips is not null ? "Move here" : "Paste";
        _selectModeButton.Content = _selectionMode ? "Selecting ✓" : "Select";
        _selectModeButton.Background = Ui.Brush(_selectionMode ? "#343E46" : StudioColors.Raised);
        // The corner of the matrix has room for the number, so a selection does not move the toolbar.
        _matrixRowsHeading.Text = _selection.Ids.Count > 1 ? $"{_selection.Ids.Count} selected" : IsPresentationSet ? "Feeds" : "Layers ↑";
        _matrixRowsHeading.Foreground = Ui.Brush(_selection.Ids.Count > 1 ? StudioColors.Accent : StudioColors.Muted);
        _matrixScrollRow.IsVisible = _engine.SlotCount > MatrixColumns;
        RefreshMatrixColumns();
    }

    private void RefreshMatrixColumns()
    {
        if (_slotHeaders.Count != VisibleSlotCount || !ReferenceEquals(_slotHeaders[0], _columnButtons[_firstVisibleSlot]))
        {
            var focusedHeader = FocusManager?.GetFocusedElement() as Button;
            var retainFocus = focusedHeader is not null && _slotHeaders.Contains(focusedHeader);
            _slotHeaders.Clear();
            _matrixHeader.Children.Clear();
            for (var i = 0; i < VisibleSlotCount; i++)
            {
                var button = _columnButtons[_firstVisibleSlot + i];
                _slotHeaders.Add(button);
                _matrixHeader.Children.Add(button);
            }
            if (retainFocus && focusedHeader is not null)
            {
                if (_slotHeaders.Contains(focusedHeader)) focusedHeader.Focus();
                else _matrixHorizontalScroll.Focus();
            }
        }
        for (var i = 0; i < _slotHeaders.Count; i++)
        {
            var slot = _firstVisibleSlot + i; var button = _slotHeaders[i];
            button.IsEnabled = !IsPresentationSet && _directGroupKind is null &&
                _engine.Project.Layers.Any(l => !l.IgnoreColumnLaunch && l.Clips.ElementAtOrDefault(slot) is not null);
        }
    }

    private void SelectModified(Guid layerId, int slot, KeyModifiers modifiers, bool preserveSelection = false)
    {
        if (_engine.Find(layerId) is not { } layer) return;
        _selectedLayer = layerId; _selectedSlot = slot;
        var mode = modifiers.HasFlag(KeyModifiers.Shift)
            ? modifiers.HasFlag(KeyModifiers.Control) ? ClipSelectionMode.AddRange : ClipSelectionMode.Range
            : modifiers.HasFlag(KeyModifiers.Control) ? ClipSelectionMode.Toggle : ClipSelectionMode.Replace;
        if (!preserveSelection || mode != ClipSelectionMode.Replace) _selection.Select(layer, slot, mode);
        Refresh();
    }

    private ClipDrag? SelectedDrag() => _selection.LayerId is { } id && _selection.Ids.Count > 0
        ? new(_engine.Project, id, _selection.Ids.ToArray(), _engine.PerformanceLockRevision) : null;

    private async Task BeginClipDrag(PointerPressedEventArgs press)
    {
        if (_dragInProgress || !CanEdit() || SelectedDrag() is not { } clips) return;
        _dragInProgress = true;
        var data = new DataTransfer(); data.Add(DataTransferItem.Create(ClipDragFormat, clips));
        SetStatus($"Moving {clips.Ids.Length} clip(s) · drop onto a slot to insert · Esc cancels");
        try
        {
            var result = await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Move | DragDropEffects.Copy);
            if (result == DragDropEffects.None) SetStatus("Move cancelled · clips unchanged");
        }
        catch (Exception error) { ShowError(error); }
        finally { _dragInProgress = false; ClearDropHighlight(); }
    }

    private void MoveSelection(ClipDrag drag, Guid targetLayer, int targetSlot)
    {
        if (!CanEdit(drag.EditRevision)) return;
        if (!ReferenceEquals(drag.Project, _engine.Project)) { SetStatus("This drag belongs to a different session."); return; }
        _learnTarget = null;
        var result = _engine.MoveClips(drag.LayerId, drag.Ids, targetLayer, targetSlot);
        if (!result.Success) { SetStatus(result.Error!); return; }
        _cutClips = null;
        SelectPlaced(targetLayer, targetSlot, result.ClipIds);
        SetStatus($"Moved {result.ClipIds.Count} clip(s) to {_engine.Find(targetLayer)!.Name}, slot {targetSlot+1} · existing clips kept");
    }

    private void SelectPlaced(Guid layerId, int slot, IReadOnlyList<Guid> ids)
    {
        var layer = _engine.Find(layerId)!;
        _selectedLayer = layerId; _selectedSlot = slot;
        _selection.Set(layer, ids, slot);
        RevealMatrixSlot(slot);
        Refresh();
        FocusSelectedTile();
    }

    private void FocusSelectedTile(NavigationMethod method = NavigationMethod.Unspecified) =>
        FindTile(_selectedLayer, _selectedSlot)?.Focus(method);

    private ClipTile? FindTile(Guid layerId, int slot) =>
        _rowViews.TryGetValue(layerId, out var row) ? row.FindTile(slot) : null;

    private void MoveTileFocus(Guid layerId, int slot, Key key)
    {
        var layers = _engine.Project.Layers;
        if (key is Key.Up or Key.Down)
        {
            var index = layers.FindIndex(layer => layer.Id == layerId);
            var adjacent = index + (key == Key.Up ? -1 : 1);
            if (index < 0 || adjacent < 0 || adjacent >= layers.Count) return;
            layerId = layers[adjacent].Id;
        }
        else
        {
            slot += key == Key.Left ? -1 : 1;
        }
        if (slot < 0 || slot >= _engine.SlotCount) return;
        RevealMatrixSlot(slot);
        FindTile(layerId, slot)?.Focus(NavigationMethod.Directional);
    }

    private void CutSelection()
    {
        if (!CanEdit()) return;
        _cutClips = SelectedDrag();
        if (_cutClips is not null) SetStatus($"{_cutClips.Ids.Length} clip(s) ready to move · select a destination, then Move here / Ctrl+V");
        Refresh();
    }
    private void PasteSelection() { if (_cutClips is { } clips) MoveSelection(clips, _selectedLayer, _selectedSlot); else PasteCopies(); }

    private bool HandleMatrixKey(KeyEventArgs args)
    {
        if (_directGroupKind is not null) return false;
        if (args.Key == Key.F && args.KeyModifiers == KeyModifiers.Control)
        { _ = FindMatrixClip(); args.Handled = true; return true; }
        if (args.Key == Key.Escape && _cutClips is not null)
        { _cutClips = null; SetStatus("Cut cancelled"); Refresh(); args.Handled = true; return true; }
        if (FocusManager?.GetFocusedElement() is not ClipTile) return false;
        if (args.Key == Key.Delete) { DeleteSelection(); args.Handled = true; return true; }
        if (args.Key == Key.F2) { _ = RenameSelection(false); args.Handled = true; return true; }
        if (!args.KeyModifiers.HasFlag(KeyModifiers.Control)) return false;
        switch (args.Key)
        {
            case Key.A:
                var layer = _engine.Find(_selectedLayer)!;
                _selection.Set(layer, layer.Clips.OfType<ClipDefinition>().Select(c => c.Id), _selectedSlot); Refresh(); break;
            case Key.X: CutSelection(); break;
            case Key.C: CopySelection(); break;
            case Key.V: PasteSelection(); break;
            case Key.PageUp: _engine.SetSlotBank(_engine.Project.SlotBank-1); break;
            case Key.PageDown: _engine.SetSlotBank(_engine.Project.SlotBank+1); break;
            default: return false;
        }
        args.Handled = true; return true;
    }

    private void WireDropTarget(Control control, Guid layerId, Func<int> targetSlot)
    {
        DragDrop.SetAllowDrop(control, true);
        control.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.Handled = true; e.DragEffects = DragDropEffects.None;
            if (_importing || _engine.PerformanceLocked) return;
            var slot = targetSlot();
            if (e.DataTransfer.TryGetValue(ClipDragFormat) is { } clips && ReferenceEquals(clips.Project, _engine.Project) && clips.EditRevision == _engine.PerformanceLockRevision)
            {
                var plan = _engine.MoveClips(clips.LayerId, clips.Ids, layerId, slot, preview: true);
                if (plan.Success) e.DragEffects = DragDropEffects.Move;
                else SetStatus(plan.Error!);
            }
            else if (e.DataTransfer.TryGetValue(ResourceTransfer.Format) is { } resources && ReferenceEquals(resources.Project,_engine.Project) && resources.EditRevision == _engine.PerformanceLockRevision)
            {
                var plan = _engine.PlaceResources(resources.ResourceIds,layerId,slot,preview:true);
                if (plan.Success) e.DragEffects = DragDropEffects.Copy; else SetStatus(plan.Error!);
            }
            else if (e.DataTransfer.Contains(DataFormat.File) && slot < _engine.Limits.MaxSlotsPerLayer)
                e.DragEffects = DragDropEffects.Copy;
            else if (e.DataTransfer.Contains(DataFormat.Text))
            {
                if (e.DataTransfer.TryGetText() is { } link && IsYoutubeLink(link) && _engine.InsertClips(layerId,slot,[YoutubePlaceholder(YoutubeLink.Parse(link).Url)],preview:true).Success)
                    e.DragEffects = DragDropEffects.Copy;
                else if (e.DataTransfer.TryGetText() is { } shaderLink && IsShadertoyLink(shaderLink) && _engine.InsertClips(layerId,slot,[ShadertoyPlaceholder(ShadertoyLink.Parse(shaderLink).Url)],preview:true).Success)
                    e.DragEffects = DragDropEffects.Copy;
                else SetStatus("Drop a YouTube / Shadertoy link or local media files. The destination also needs a free slot.");
            }
            if (e.DragEffects != DragDropEffects.None)
            {
                if (_dropLayer != layerId || _dropSlot != slot)
                {
                    _dropLayer = layerId; _dropSlot = slot; Refresh();
                    SetStatus($"Insert into {_engine.Find(layerId)?.Name} at slot {slot+1} → occupied slots move right");
                }
            }
            else ClearDropHighlight();
        });
        control.AddHandler(DragDrop.DragLeaveEvent, (_, e) => { e.Handled = true; ClearDropHighlight(); });
        control.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            e.Handled = true; e.DragEffects = DragDropEffects.None;
            var slot = targetSlot();
            ClearDropHighlight();
            if (_importing || _engine.PerformanceLocked) return;
            try
            {
                if (e.DataTransfer.TryGetValue(ClipDragFormat) is { } clips && ReferenceEquals(clips.Project, _engine.Project) && clips.EditRevision == _engine.PerformanceLockRevision)
                {
                    if (_engine.MoveClips(clips.LayerId, clips.Ids, layerId, slot, preview: true).Success)
                    { MoveSelection(clips, layerId, slot); e.DragEffects = DragDropEffects.Move; }
                }
                else if (e.DataTransfer.TryGetValue(ResourceTransfer.Format) is { } resources && ReferenceEquals(resources.Project,_engine.Project) && resources.EditRevision == _engine.PerformanceLockRevision)
                {
                    if (_engine.PlaceResources(resources.ResourceIds,layerId,slot,preview:true).Success)
                    { InsertLibraryResources(resources,layerId,slot); e.DragEffects = DragDropEffects.Copy; }
                }
                else if (e.DataTransfer.TryGetFiles() is { } files)
                {
                    // Copy paths before the native data transfer is disposed. Never move the source files.
                    var paths = files.Select(f => f.TryGetLocalPath()).Where(p => p is not null).Cast<string>().ToArray();
                    e.DragEffects = DragDropEffects.Copy;
                    await ImportPaths(paths, layerId, slot);
                }
                else if (e.DataTransfer.TryGetText() is { } link && IsYoutubeLink(link))
                { e.DragEffects = DragDropEffects.Copy; await OpenYoutubeImport(link,layerId,slot); }
                else if (e.DataTransfer.TryGetText() is { } shaderLink && IsShadertoyLink(shaderLink))
                { e.DragEffects = DragDropEffects.Copy; await OpenShadertoyImport(shaderLink,layerId,slot); }
            }
            catch (Exception error) { ShowError(error); }
        });
    }

    private void ClearDropHighlight()
    {
        if (_dropLayer is null) return;
        _dropLayer = null; _dropSlot = -1; Refresh();
    }

    private void WireBankHover(Button button, int delta)
    {
        DragDrop.SetAllowDrop(button, true);
        var hover = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        hover.Tick += (_, _) => { hover.Stop(); if (!_engine.PerformanceLocked) _engine.SetSlotBank(_engine.Project.SlotBank+delta); };
        button.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.Handled = true; e.DragEffects = DragDropEffects.None;
            if (_engine.PerformanceLocked) { hover.Stop(); return; }
            if ((e.DataTransfer.Contains(ClipDragFormat) || e.DataTransfer.Contains(ResourceTransfer.Format) || e.DataTransfer.Contains(DataFormat.File)) && !hover.IsEnabled) hover.Start();
        });
        button.AddHandler(DragDrop.DragLeaveEvent, (_, _) => hover.Stop());
        Closed += (_, _) => hover.Stop();
    }

    private Task ImportPaths(string[] paths, Guid layerId, int slot) => PrepareImport(paths,_engine.Limits.MaxSlotsPerLayer,batch =>
    {
            if (_media.FfmpegPath is null && batch.Clips.Any(c => c.Kind != SourceKind.Shader))
                throw new InvalidOperationException($"FFmpeg is missing. Run scripts/Install-Ffmpeg.ps1, then restart {Program.ProductName}.");
            _learnTarget = null;
            var result = _engine.InsertClips(layerId, slot, batch.Clips);
            if (!result.Success) { SetStatus(result.Error!); return; }
            SelectPlaced(layerId, slot, result.ClipIds);
            LibraryStatus($"Imported {batch.Clips.Count} clip(s) from slot {slot+1}."+ImportWarnings(batch));
    });

    // Defer launch until mouse release. A drag or modifier-selection must never launch a clip.
    private sealed class ClipTile : Button
    {
        protected override Type StyleKeyOverride => typeof(Button);
        private readonly MainWindow _host;
        private readonly Guid _layerId;
        internal Guid LayerId => _layerId;
        internal int Slot { get; private set; }
        private PointerPressedEventArgs? _press;
        private int _pressedSlot;
        private Point _origin;
        private KeyModifiers _modifiers;
        private bool _toggleOnRelease;
        private ControlTarget? _held;

        public ClipTile(MainWindow host, Guid layerId, int slot)
        {
            _host = host;
            _layerId = layerId;
            Slot = slot;
            FocusAdorner = new FuncTemplate<Control>(() => new Border
            {
                BorderBrush = Ui.Brush(StudioColors.Focus),
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(4),
                IsHitTestVisible = false
            });
        }

        internal void SetSlot(int slot)
        {
            if (Slot == slot) return;
            if (_press is { } press && ReferenceEquals(press.Pointer.Captured, this)) press.Pointer.Capture(null);
            _press = null;
            PseudoClasses.Set(":pressed", false);
            Release();
            Slot = slot;
        }

        protected override void OnGotFocus(FocusChangedEventArgs e)
        {
            base.OnGotFocus(e);
            if (_host._directGroupKind is null && (e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional) &&
                (_host._selectedLayer != _layerId || _host._selectedSlot != Slot))
                _host.SelectModified(_layerId, Slot, KeyModifiers.None, preserveSelection: _host._selectionMode);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            var contextKey = e.Key == Key.Apps && e.KeyModifiers == KeyModifiers.None ||
                e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift;
            if (contextKey && _host.OpenTileMenu(this, _layerId, Slot, keyboard: true))
            {
                e.Handled = true;
                return;
            }
            if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
            {
                _host.MoveTileFocus(_layerId, Slot, e.Key);
                e.Handled = true;
                return;
            }
            if (e.Key is Key.Enter or Key.Space && e.KeyModifiers == KeyModifiers.None && (_held is not null || Hold()))
            {
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (_held is not null && e.Key is Key.Enter or Key.Space)
            {
                Release();
                e.Handled = true;
                return;
            }
            base.OnKeyUp(e);
        }

        protected override void OnLostFocus(FocusChangedEventArgs e)
        {
            Release();
            base.OnLostFocus(e);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            Release();
            base.OnDetachedFromVisualTree(e);
        }

        /// <summary>Starts a clip that runs only as long as the button, the finger or the key is down.</summary>
        private bool Hold()
        {
            if (_host._selectionMode || _host._directGroupKind is not null || _host.IsPresentationSet ||
                _host._engine.Find(_layerId)?.Clips.ElementAtOrDefault(Slot) is not { Trigger: ClipTrigger.Hold }) return false;
            _held = new(ControlAction.LaunchClip, _layerId, Slot);
            PseudoClasses.Set(":pressed", true);
            _host._engine.Execute(_held);
            return true;
        }

        internal void Release()
        {
            if (_held is not { } target) return;
            _held = null;
            PseudoClasses.Set(":pressed", false);
            _host._engine.Execute(target, 0);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (_host.PressGroupPointer(this, e)) return;
            var point = e.GetCurrentPoint(this);
            if (point.Properties.IsRightButtonPressed)
            {
                _host.SelectModified(_layerId, Slot, KeyModifiers.None, _host._selection.LayerId == _layerId &&
                    _host._engine.Find(_layerId)?.Clips.ElementAtOrDefault(Slot) is { } clip && _host._selection.Ids.Contains(clip.Id));
                e.Handled = true; Focus(NavigationMethod.Pointer); return;
            }
            if (!point.Properties.IsLeftButtonPressed && e.Pointer.Type != PointerType.Touch) return;
            Focus(NavigationMethod.Pointer); _press = e; _pressedSlot = Slot; _origin = e.GetPosition(this); _modifiers = e.KeyModifiers;
            if (_host._selectionMode) _modifiers |= KeyModifiers.Control;
            var selected = _host._engine.Find(_layerId)?.Clips.ElementAtOrDefault(Slot) is { } current &&
                _host._selection.LayerId == _layerId && _host._selection.Ids.Contains(current.Id);
            _toggleOnRelease = selected && _modifiers.HasFlag(KeyModifiers.Control) && !_modifiers.HasFlag(KeyModifiers.Shift);
            _host.SelectModified(_layerId, Slot, _toggleOnRelease ? KeyModifiers.None : _modifiers, selected);
            if (_modifiers == KeyModifiers.None && Hold())
            {
                // A finger that slips while it holds the clip neither moves the clip nor scrolls the matrix.
                _press = null;
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }
            PseudoClasses.Set(":pressed", true);
            if (e.Pointer.Type != PointerType.Touch || _host._selectionMode) { e.Pointer.Capture(this); e.Handled = true; }
        }
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            if (_host._directGroupKind is not null) return;
            var distance = e.GetPosition(this)-_origin;
            if (_press is not { } press || _pressedSlot != Slot || distance.X*distance.X+distance.Y*distance.Y < 64) return;
            if (e.Pointer.Type == PointerType.Touch && !_host._selectionMode)
            { _press = null; PseudoClasses.Set(":pressed", false); return; } // Let the parent scroll in play mode.
            if (_host._engine.Find(_layerId)?.Clips.ElementAtOrDefault(Slot) is not { } clip || !_host._selection.Ids.Contains(clip.Id)) return;
            _press = null; PseudoClasses.Set(":pressed", false); e.Handled = true;
            e.Pointer.Capture(null);
            _ = _host.BeginClipDrag(press);
        }
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (_host._directGroupKind is not null) return;
            if (e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonReleased)
            {
                _host.OpenTileMenu(this, _layerId, Slot);
                e.Handled = true;
                return;
            }
            if (_held is not null)
            {
                Release();
                e.Pointer.Capture(null);
                e.Handled = true;
                return;
            }
            var click = _press is not null && _pressedSlot == Slot && new Rect(Bounds.Size).Contains(e.GetPosition(this));
            _press = null; PseudoClasses.Set(":pressed", false); e.Pointer.Capture(null); e.Handled = true;
            if (click && _toggleOnRelease) _host.SelectModified(_layerId, Slot, KeyModifiers.Control);
            else if (click && !_modifiers.HasFlag(KeyModifiers.Control) && !_modifiers.HasFlag(KeyModifiers.Shift))
                _host.Select(_layerId, Slot, true);
        }
        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { Release(); _press = null; PseudoClasses.Set(":pressed", false); base.OnPointerCaptureLost(e); }
        protected override void OnClick()
        {
            if (_host.ActivateGroupTile(this)) return;
            if (_host._selectionMode) _host.SelectModified(_layerId, Slot, KeyModifiers.Control);
            else _host.Select(_layerId, Slot, true);
        }
    }
}
