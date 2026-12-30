using Avalonia.Controls;
using Avalonia.Layout;

namespace Fluxelier.Desktop;

internal sealed partial class OutputMappingWindow
{
    internal TextBlock PointHint { get; } = Ui.Help("");
    internal ComboBox PointColumn { get; } = PointPicker();
    internal ComboBox PointRow { get; } = PointPicker();
    private Control _pointTools = null!;
    private Button _resetPoint = null!;
    private bool _readingPoint;

    private static ComboBox PointPicker() => new()
    {
        MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Choose"
    };

    private Control BuildPointTools()
    {
        var locate = Button("Select center", () =>
        {
            if (Warp.Mesh is not { } mesh) return;
            Warp.SelectPoint(mesh.Columns / 2, mesh.Rows / 2);
            Warp.Focus();
        });
        _resetPoint = Button("Reset point", () =>
        {
            Warp.ResetPoint();
            Warp.Focus();
        });
        ToolTip.SetTip(locate, "Select a central point without moving it (Ctrl + Home in the preview).");
        ToolTip.SetTip(_resetPoint, "Return one curve point to its flat position. The corners and other points stay in place.");
        locate.VerticalAlignment = _resetPoint.VerticalAlignment = VerticalAlignment.Bottom;
        _pointTools = Ui.Stack(Ui.Columns("*,*,Auto,Auto",
            Field("Column", PointColumn, "Curve point column"), Field("Row", PointRow, "Curve point row"), locate, _resetPoint),
            Ui.Help("Ctrl + arrows select a point. Arrows move one pixel, Shift moves ten. Backspace resets a curve point."));
        PointColumn.SelectionChanged += (_, _) => SelectCurvePoint();
        PointRow.SelectionChanged += (_, _) => SelectCurvePoint();
        Warp.SelectionChanged += UpdatePointHint;
        return _pointTools;
    }

    private void SelectCurvePoint()
    {
        if (_readingPoint || _loading || Warp.Mesh is not { } mesh) return;
        Warp.SelectPoint(PointColumn.SelectedIndex < 0 ? mesh.Columns / 2 : PointColumn.SelectedIndex,
            PointRow.SelectedIndex < 0 ? mesh.Rows / 2 : PointRow.SelectedIndex);
    }

    // Selection belongs to the editor. Browsing the mesh never publishes an output override.
    private void UpdatePointHint()
    {
        var mesh = Warp.Mesh;
        var index = Warp.SelectedPoint;
        _pointTools.IsVisible = mesh is not null;
        if (mesh is not null)
        {
            _readingPoint = true;
            try
            {
                if (PointColumn.ItemCount != mesh.Columns) PointColumn.ItemsSource = Enumerable.Range(1, mesh.Columns).ToArray();
                if (PointRow.ItemCount != mesh.Rows) PointRow.ItemsSource = Enumerable.Range(1, mesh.Rows).ToArray();
                PointColumn.SelectedIndex = index < 0 ? -1 : index % mesh.Columns;
                PointRow.SelectedIndex = index < 0 ? -1 : index / mesh.Columns;
            }
            finally { _readingPoint = false; }
        }
        _resetPoint.IsEnabled = mesh is not null && index >= 0 && !mesh.IsCorner(index);
        if (!Warp.IsVisible)
            PointHint.Text = "Click to place vertices. Drag a vertex to adjust its position.";
        else if (mesh is null)
            PointHint.Text = "Drag corners or use arrows. Click a dashed slice to select it.";
        else if (index < 0)
            PointHint.Text = $"{mesh.Columns} × {mesh.Rows} · Ctrl + Home selects the center";
        else
        {
            var position = Warp.HandlePlace(Warp.Selected) is { } p
                ? $"{p.X / Warp.Step.X:0}, {p.Y / Warp.Step.Y:0} px" : "Off screen";
            PointHint.Text = $"Column {index % mesh.Columns + 1} · Row {index / mesh.Columns + 1} · {position}";
        }
    }
}
