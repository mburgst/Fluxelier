using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private readonly MatrixGroupsBand _matrixGroupsBand = new() { Name = "MatrixGroupsBand" };
    private readonly Dictionary<(int Row, int Slot), MatrixAreaGroup> _areaGroupsByCell = [];
    private readonly Dictionary<Guid, MatrixClipGroup> _clipGroupsById = [];
    private ImmutableArray<MatrixColumnGroup> _displayedColumnGroups;
    private MatrixAreaOverlay _matrixAreaOverlay = null!;
    private MatrixBody _matrixBody = null!;
    private MenuItem _matrixGroupsButton = null!;
    private MatrixGroupsWindow? _matrixGroupsWindow;

    private void BuildMatrixGroups(Grid captions)
    {
        Ui.Place(captions, _matrixGroupsBand, 1);
        BuildMatrixGroupTools(captions);
    }

    private Control BuildMatrixBody()
    {
        _matrixAreaOverlay = new MatrixAreaOverlay(row => _rowViews.GetValueOrDefault(_engine.Project.Layers[row].Id)?.ClipStrip);
        _matrixBody = new MatrixBody(_rows, _matrixAreaOverlay);
        _matrixBody.PointerMoved += (_, e) => MoveGroupPointer(e);
        _matrixBody.PointerReleased += (_, e) => ReleaseGroupPointer(e);
        _matrixBody.PointerCaptureLost += (_, e) => { if (ReferenceEquals(e.Pointer, _groupPointer)) CancelMatrixGrouping(); };
        return _matrixBody;
    }

    private sealed class MatrixBody : Panel
    {
        private readonly StackPanel _rows;
        private readonly MatrixAreaOverlay _overlay;

        internal MatrixBody(StackPanel rows, MatrixAreaOverlay overlay)
        {
            _rows = rows;
            _overlay = overlay;
            Children.Add(rows);
            Children.Add(overlay);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            _rows.Measure(availableSize);
            _overlay.Measure(_rows.DesiredSize);
            return _rows.DesiredSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var bounds = new Rect(finalSize);
            _rows.Arrange(bounds);
            // Resolve area corners only after the current row views have their final positions.
            _overlay.InvalidateArrange();
            _overlay.Arrange(bounds);
            return finalSize;
        }
    }

    private void RefreshMatrixGroups()
    {
        RefreshColumnGroups(_engine.Project.MatrixGroups);
        _areaGroupsByCell.Clear();
        foreach (var area in _engine.Project.MatrixAreaGroups)
            for (var row = area.FirstRow; row <= area.LastRow; row++)
                for (var slot = area.FirstSlot; slot <= area.LastSlot; slot++)
                    _areaGroupsByCell.Add((row, slot), area);
        RefreshAreaOutlines();
        _clipGroupsById.Clear();
        foreach (var group in _engine.Project.MatrixClipGroups)
            foreach (var clipId in group.ClipIds) _clipGroupsById.Add(clipId, group);
    }

    private void RefreshAreaOutlines()
    {
        // An outline drawn across a folded row would imply the summary is part of the rectangle.
        var project = _engine.Project;
        bool Visible(MatrixAreaGroup area)
        {
            for (var index = area.FirstRow; index <= area.LastRow; index++)
                if (!_rowViews[project.Layers[index].Id].Container.IsVisible) return false;
            return true;
        }
        _matrixAreaOverlay.SetGroups(_groupSummaries.Count == 0 ? project.MatrixAreaGroups
            : [.. project.MatrixAreaGroups.Where(Visible)]);
    }

    private void RefreshColumnGroups(ImmutableArray<MatrixColumnGroup> groups)
    {
        if (_displayedColumnGroups == groups) return;
        _displayedColumnGroups = groups;
        _matrixGroupsBand.Children.Clear();
        foreach (var group in groups)
        {
            var stripe = new Border { Name = "MatrixGroupStripe", Background = Ui.Brush(group.Color) };
            var label = Ui.Text(group.Name, 12, StudioColors.Text, true);
            label.Margin = new Thickness(7, 0);
            var content = new Grid { RowDefinitions = new("3,*"), ClipToBounds = true };
            Ui.Place(content, stripe, 0);
            Ui.Place(content, label, 0, 1);
            var marker = Ui.Button("", () => _ = OpenMatrixGroups(groupId: group.Id));
            marker.Tag = group;
            marker.Content = content;
            marker.MinHeight = 0;
            marker.MinWidth = 0;
            marker.Height = 27;
            marker.Padding = new Thickness(1);
            marker.HorizontalAlignment = HorizontalAlignment.Stretch;
            marker.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            marker.VerticalContentAlignment = VerticalAlignment.Stretch;
            marker.Background = Ui.Brush("#28" + group.Color[1..]);
            marker.BorderBrush = Ui.Brush("#78" + group.Color[1..]);
            var description = $"{group.Name} · Columns {MatrixGroupsWindow.FormatRange(group)}";
            AutomationProperties.SetName(marker, description);
            ToolTip.SetTip(marker, $"{description} · {group.Color}");
            _matrixGroupsBand.Children.Add(marker);
        }
        _matrixGroupsBand.UpdateVisibility();
        _matrixGroupsBand.IsVisible = !groups.IsDefaultOrEmpty && _directGroupKind is null;
    }

    private async Task OpenMatrixGroups(Guid? groupId = null, MatrixGroupKind kind = MatrixGroupKind.Columns, IMatrixGroup? draft = null)
    {
        if (_matrixGroupsWindow is not null || _directGroupKind is not null || !CanEdit()) return;
        var project = _engine.Project;
        var columns = project.MatrixGroups;
        var areas = project.MatrixAreaGroups;
        var clips = project.MatrixClipGroups;
        var lockRevision = _engine.PerformanceLockRevision;
        var structureRevision = _matrixStructureRevision;
        var preferredRow = Math.Max(0, project.Layers.FindIndex(layer => layer.Id == _selectedLayer));
        var window = new MatrixGroupsWindow(project, _engine.SlotCount, _selectedSlot, preferredRow, kind, groupId, Commit, draft);
        _matrixGroupsWindow = window;
        try { await window.ShowToolDialog(this); }
        finally { _matrixGroupsWindow = null; }

        string? Commit(IMatrixGroup? original, IMatrixGroup? updated)
        {
            if (draft is not null && structureRevision != _matrixStructureRevision)
                return "The matrix changed after that selection. Make a new selection in the matrix.";
            var error = (updated ?? original) switch
            {
                MatrixColumnGroup => _engine.ApplyMatrixGroups(project, columns, Edit(columns, original, updated), lockRevision),
                MatrixAreaGroup => _engine.ApplyMatrixAreaGroups(project, areas, Edit(areas, original, updated), lockRevision),
                MatrixClipGroup => _engine.ApplyMatrixClipGroups(project, clips, Edit(clips, original, updated), lockRevision),
                _ => "Choose a matrix group."
            };
            if (error is null)
                SetStatus(updated is null ? $"Removed matrix group {original!.Name}." :
                    $"{updated.Name} · {MatrixGroupsWindow.Describe(updated)}");
            return error;
        }
    }

    private static ImmutableArray<T> Edit<T>(ImmutableArray<T> groups, IMatrixGroup? original, IMatrixGroup? updated) where T : class, IMatrixGroup
    {
        if (original is not T previous) return groups.Add((T)updated!);
        return updated is T value ? groups.Replace(previous, value) : groups.Remove(previous);
    }

    private static Rect MatrixGroupSpan(Layoutable target, int firstSlot, int lastSlot, double offset, double width, double height)
    {
        var columnWidth = MatrixColumnWidth(width);
        var pitch = columnWidth + MatrixColumnGap;
        var left = (firstSlot - offset) * pitch;
        var lastColumnLeft = (lastSlot - offset) * pitch;
        if (target.UseLayoutRounding)
        {
            // Match each tile's pixel rounding before assembling the whole span.
            var scale = LayoutHelper.GetLayoutScale(target);
            left = LayoutHelper.RoundLayoutValue(left, scale);
            lastColumnLeft = LayoutHelper.RoundLayoutValue(lastColumnLeft, scale);
            columnWidth = MatrixTileWidth(target, columnWidth);
        }
        left = Math.Clamp(left, 0, width);
        var right = Math.Clamp(lastColumnLeft + columnWidth, left, width);
        return new Rect(left, 0, right - left, height);
    }

    private sealed class MatrixAreaOverlay : Panel
    {
        private readonly Func<int, Control?> _row;
        private readonly Border _draft = new()
        {
            Name = "MatrixAreaDraft", BorderBrush = Ui.Brush(StudioColors.Selection), Background = Ui.Brush("#2BB5C7D9"),
            BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(4), IsVisible = false
        };
        private ImmutableArray<MatrixAreaGroup> _groups;
        private double _offset;

        internal MatrixAreaOverlay(Func<int, Control?> row)
        {
            _row = row;
            IsHitTestVisible = false;
            ClipToBounds = true;
            Children.Add(_draft);
        }

        internal void SetOffset(double offset)
        {
            if (_offset == offset) return;
            _offset = offset;
            UpdateVisibility();
            InvalidateArrange();
        }

        internal void SetGroups(ImmutableArray<MatrixAreaGroup> groups)
        {
            if (_groups == groups)
            {
                InvalidateArrange();
                return;
            }
            _groups = groups;
            Children.Clear();
            foreach (var group in groups)
            {
                var label = new Border
                {
                    Background = Ui.Brush(StudioColors.Recessed),
                    Padding = new Thickness(5, 1), Margin = new Thickness(5, 19, 5, 0),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Child = Ui.Text(group.Name, 11, StudioColors.Text, true)
                };
                Children.Add(new Border
                {
                    Name = "MatrixAreaMarker", Tag = group, BorderBrush = Ui.Brush(group.Color),
                    BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(4), Background = Ui.Brush("#0E" + group.Color[1..]),
                    Child = label, ClipToBounds = true
                });
            }
            Children.Add(_draft);
            UpdateVisibility();
        }

        internal void SetDraft(MatrixAreaGroup? area)
        {
            _draft.Tag = area;
            if (area is null) _draft.IsVisible = false;
            else UpdateVisibility();
            InvalidateArrange();
        }

        private void UpdateVisibility()
        {
            foreach (var child in Children)
                if (child.Tag is MatrixAreaGroup group)
                    child.IsVisible = group.LastSlot + 1 > _offset && group.FirstSlot < _offset + MatrixColumns;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            foreach (var child in Children)
                if (child.IsVisible) child.Measure(availableSize);
            return default;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            if (Parent is not Control origin) return finalSize;
            foreach (var child in Children)
            {
                if (!child.IsVisible || child.Tag is not MatrixAreaGroup group ||
                    _row(group.FirstRow) is not { } firstRow || _row(group.LastRow) is not { } lastRow ||
                    firstRow.TranslatePoint(default, origin) is not { } start ||
                    lastRow.TranslatePoint(new Point(0, lastRow.Bounds.Height), origin) is not { } end) continue;
                var span = MatrixGroupSpan(this, group.FirstSlot, group.LastSlot, _offset, firstRow.Bounds.Width, Math.Max(0, end.Y - start.Y));
                child.Arrange(new Rect(start.X + span.X, start.Y, span.Width, span.Height));
            }
            return finalSize;
        }
    }

    private sealed class MatrixGroupsBand : Panel
    {
        private double _offset;

        public MatrixGroupsBand() { ClipToBounds = true; }

        public void SetOffset(double offset)
        {
            if (_offset == offset) return;
            _offset = offset;
            UpdateVisibility();
            InvalidateMeasure();
        }

        public void UpdateVisibility()
        {
            foreach (var child in Children)
                if (child.Tag is MatrixColumnGroup group)
                    child.IsVisible = group.LastSlot + 1 > _offset && group.FirstSlot < _offset + MatrixColumns;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 0;
            foreach (var child in Children)
                if (child.IsVisible && child.Tag is MatrixColumnGroup group)
                    child.Measure(new Size(VisibleBounds(group, width, availableSize.Height).Width, availableSize.Height));
            return new Size(width, 34);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (var child in Children)
                if (child.IsVisible && child.Tag is MatrixColumnGroup group)
                    child.Arrange(VisibleBounds(group, finalSize.Width, finalSize.Height));
            return finalSize;
        }

        private Rect VisibleBounds(MatrixColumnGroup group, double width, double height)
            => MatrixGroupSpan(this, group.FirstSlot, group.LastSlot, _offset, width, height);
    }
}
