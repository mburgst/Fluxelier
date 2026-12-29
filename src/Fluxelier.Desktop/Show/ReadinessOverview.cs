using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed partial class ShowCheckWindow
{
    private readonly SegmentBar _pages = new("Overview", "Media", "Next cue", "Diagnostics");
    private readonly TextBlock _overviewState = Ui.Text("", 13, bold: true);
    private readonly TextBlock _asOf = Ui.Text("", 12, StudioColors.Muted);
    private readonly ReadinessGroup _mediaGroup = new("Media");
    private readonly ReadinessGroup _outputGroup = new("Outputs");
    private readonly ReadinessGroup _nodeGroup = new("Render nodes");
    private readonly Button _viewReport;
    private readonly Button _mapping;
    private readonly Button _cancelScan;
    private readonly Func<ReadinessSnapshot> _readiness;
    private readonly MediaChecks _mediaChecks;
    private readonly Control[] _sections;
    private CancellationTokenSource? _scan;

    internal ReadinessSnapshot? Overview { get; private set; }
    internal int CurrentPage => _pages.SelectedIndex;

    internal void ShowPage(int index)
    {
        _pages.SelectedIndex = index;
        for (var i = 0; i < _sections.Length; i++)
            _sections[i].IsVisible = i == index;
        RefreshLive();
    }

    private Control BuildOverview(Action openNodes)
    {
        var nodes = Ui.Button("Open nodes", openNodes, "small");
        _mediaGroup.AddAction(_viewReport);
        _outputGroup.AddAction(_mapping);
        _nodeGroup.AddAction(nodes);
        var overview = Ui.Stack(Ui.Columns("*,Auto", _overviewState, _asOf),
            _mediaGroup, _outputGroup, _nodeGroup,
            Ui.Help("Files reflect the last check. Output and node reports cannot confirm what the audience sees."));
        overview.Spacing = 12;
        return overview;
    }

    private void RefreshOverview()
    {
        var snapshot = _readiness();
        Overview = snapshot;
        _asOf.Text = $"Updated {DateTime.Now:HH:mm:ss}";
        var state = snapshot.State;
        _overviewState.Foreground = Ui.Brush(ReadinessSnapshot.Color(state));
        _overviewState.Text = state switch
        {
            ReadinessState.Error => "Resolve the errors below",
            ReadinessState.Attention => "Review before the show",
            ReadinessState.Unknown => "Checks outstanding",
            ReadinessState.Observed => "No issues reported",
            _ => "No checks available"
        };
        _mediaGroup.Update(snapshot.Media);
        _outputGroup.Update(snapshot.Outputs);
        _nodeGroup.Update(snapshot.Nodes);
        _mapping.IsEnabled = !_editsLocked();
        _viewReport.IsEnabled = Report is not null || _mediaChecks.Failure is not null;
    }

    // Keep headings, buttons and scroll position stable while the live reports change.
    private sealed class ReadinessGroup : Border
    {
        private readonly StackPanel _rows = new() { Spacing = 9 };
        private readonly Grid _heading;
        private IReadOnlyList<ReadinessItem>? _previous;

        internal ReadinessGroup(string title)
        {
            Background = Ui.Brush(StudioColors.Surface);
            BorderBrush = Ui.Brush(StudioColors.Border);
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(6);
            Padding = new Thickness(14, 9, 14, 14);
            _heading = Ui.Columns("*,Auto", Ui.Text(title, 16, bold: true));
            Child = Ui.Stack(_heading, _rows);
        }

        internal void AddAction(Button action)
        {
            action.MinHeight = 32;
            action.VerticalAlignment = VerticalAlignment.Center;
            Ui.Place(_heading, action, 1);
        }

        internal void Update(IReadOnlyList<ReadinessItem> items)
        {
            if (_previous is not null && _previous.SequenceEqual(items)) return;
            _previous = items;
            while (_rows.Children.Count > items.Count) _rows.Children.RemoveAt(_rows.Children.Count - 1);
            for (var index = 0; index < items.Count; index++)
            {
                if (_rows.Children.Count == index)
                {
                    var name = Ui.Help("");
                    name.Foreground = Ui.Brush(StudioColors.Text);
                    var detail = Ui.Help("");
                    name.FontSize = detail.FontSize = 13;
                    var row = Ui.Columns("88,2*,5*", Ui.Text("", 12, bold: true), name, detail);
                    row.ColumnSpacing = 12;
                    _rows.Children.Add(row);
                }
                var item = items[index];
                var fields = ((Grid)_rows.Children[index]).Children;
                var state = (TextBlock)fields[0];
                state.Text = ReadinessSnapshot.Label(item.State);
                state.Foreground = Ui.Brush(ReadinessSnapshot.Color(item.State));
                ((TextBlock)fields[1]).Text = item.Name;
                ((TextBlock)fields[2]).Text = item.Detail;
            }
        }
    }
}
