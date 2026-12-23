using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed class RelinkReviewWindow : Window
{
    private const int PageSize = 16;
    private readonly RelinkPlan _plan;
    private readonly HashSet<Guid> _selected;
    private readonly StackPanel _rows = new() { Spacing = 8 };
    private readonly ScrollViewer _results = new() { AllowAutoHide = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBlock _summary = Ui.Help("");
    private readonly Button _apply, _previous, _next, _selectMatches, _clear;
    private readonly int _availableCount;
    private int _page;
    internal IReadOnlyList<RelinkCandidate> Selected => _plan.Candidates.Where(c => _selected.Contains(c.Resource.Id)).ToArray();
    public RelinkReviewWindow(RelinkPlan plan)
    {
        _plan = plan; _selected = plan.Candidates.Where(c => c.Replacement is not null).Select(c => c.Resource.Id).ToHashSet();
        _availableCount = _selected.Count;
        Title = $"{Program.ProductName} · Review replacements"; Width = 790; Height = 620; MinWidth = 640; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new Grid { Margin = new Thickness(20), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 12 };
        Ui.Place(root,Ui.Stack(Ui.Text("Review replacements",23,bold:true),
            Ui.Help("Compare each original path with the suggested replacement. Use Relink… to resolve ambiguous or conflicting matches.")),0);
        _previous = Ui.Button("‹",() => ChangePage(-1)); _next = Ui.Button("›",() => ChangePage(1));
        _previous.MinWidth = _next.MinWidth = 44;
        AutomationProperties.SetName(_previous,"Previous replacement page"); ToolTip.SetTip(_previous,"Previous replacement page");
        AutomationProperties.SetName(_next,"Next replacement page"); ToolTip.SetTip(_next,"Next replacement page");
        _selectMatches = Ui.Button("Select matches",() =>
        {
            _selected.UnionWith(plan.Candidates.Where(c => c.Replacement is not null).Select(c => c.Resource.Id));
            Rebuild();
        });
        _clear = Ui.Button("Clear",() => { _selected.Clear(); Rebuild(); });
        AutomationProperties.SetName(_clear,"Clear replacement selection");
        foreach (var action in new[] { _previous, _next, _selectMatches, _clear }) action.Classes.Add("dialogAction");
        Ui.Place(root,Ui.Columns("*,Auto,Auto,Auto,Auto",_summary,_previous,_next,_selectMatches,_clear),0,1);
        _results.Content = _rows;
        Ui.Place(root,_results,0,2);
        _apply = Ui.Button("Apply selected",() => Close(Selected),"primary");
        var cancel = Ui.Button("Cancel",() => Close()); cancel.IsCancel = true;
        Ui.Place(root,Ui.DialogFooter(cancel,_apply),0,3); Content = root; Rebuild();
    }
    private void ChangePage(int delta)
    {
        _page += delta;
        _results.Offset = default;
        Rebuild();
    }
    private void Rebuild()
    {
        _rows.Children.Clear();
        foreach (var candidate in _plan.Candidates.Skip(_page*PageSize).Take(PageSize))
        {
            var check = new CheckBox { Content = candidate.Resource.Name, FontSize = 14,
                IsChecked = _selected.Contains(candidate.Resource.Id), IsEnabled = candidate.Replacement is not null,
                MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Stretch };
            var from = Ui.Help("From: "+candidate.Resource.Source);
            var to = Ui.Help(candidate.Replacement is { } path ? "To: "+path : candidate.Status);
            to.Foreground = Ui.Brush(candidate.Replacement is null ? StudioColors.Danger : StudioColors.Accent);
            ToolTip.SetTip(to,string.Join("\n",candidate.Matches.Take(20)));
            _rows.Children.Add(Ui.Card(Ui.Stack(check,from,to),12));
            check.IsCheckedChanged += (_,_) => { if (check.IsChecked == true) _selected.Add(candidate.Resource.Id); else _selected.Remove(candidate.Resource.Id); RefreshSummary(); };
        }
        _previous.IsEnabled = _page > 0; _next.IsEnabled = (_page+1)*PageSize < _plan.Candidates.Count; RefreshSummary();
    }
    private void RefreshSummary()
    {
        _summary.Text = $"{_plan.Candidates.Count} missing · {_selected.Count} selected · page {_page+1}/{Math.Max(1,(_plan.Candidates.Count+PageSize-1)/PageSize)}";
        ToolTip.SetTip(_summary,$"{_plan.FilesScanned:N0} files searched");
        _selectMatches.IsEnabled = _selected.Count < _availableCount;
        _clear.IsEnabled = _apply.IsEnabled = _selected.Count > 0;
    }
}
