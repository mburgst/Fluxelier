using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal static class CuePreparation
{
    public static CueLaunchPlan? ReadyForSelection(MixerEngine engine, MediaPool media, Guid? selection) =>
        engine.PreparedCue is { } plan && plan.Cue.Id == selection && selection == engine.SelectedCueId &&
        plan.IsCurrent(engine) && media.AppearsReady(plan) ? plan : null;
}

public sealed partial class MainWindow
{
    private readonly TextBlock _liveCueNow = Ui.Text("—", 13, bold: true);
    private readonly TextBlock _liveCueReadiness = Ui.Text("", 12, StudioColors.Muted, bold: true);
    private readonly TextBlock _liveCueDetail = Ui.Text("", 12, StudioColors.Muted);
    private readonly ComboBox _liveCueNext = new()
    {
        MinHeight = 40, MaxDropDownHeight = 320, PlaceholderText = "Choose cue",
        HorizontalAlignment = HorizontalAlignment.Stretch,
        ItemTemplate = new FuncDataTemplate<ShowCue>((cue, _) => cue is null ? null : Ui.Text(cue.Name))
    };
    private Control _liveCueSummary = null!;
    private Grid _liveCueActions = null!;
    private Button _liveCueSetup = null!;
    private Button _liveCuePrepare = null!, _liveCueGo = null!, _liveCueCancel = null!;
    private ImmutableArray<ShowCue> _liveCueOptions;
    private bool _syncingLiveCueSelection;
    private long _nextLiveCueRefresh;

    private Control BuildLiveCueSummary()
    {
        AutomationProperties.SetName(_liveCueNext, "Next cue");
        AutomationProperties.SetLiveSetting(_liveCueReadiness, AutomationLiveSetting.Polite);
        _liveCueNext.SelectionChanged += (_, _) =>
        {
            if (!_syncingLiveCueSelection && !IsPresentationSet && _liveCueNext.SelectedItem is ShowCue cue)
                _engine.SelectCue(cue.Id);
        };

        var names = new Grid { ColumnDefinitions = new("*,1.4*"), RowDefinitions = new("Auto,40"), ColumnSpacing = 8, RowSpacing = 1 };
        Ui.Place(names, Ui.Text("Now", 12, StudioColors.Live, bold: true), 0);
        var nextHeading = Ui.Columns("Auto,Auto,*", Ui.Text("Next", 12, StudioColors.Pending, bold: true), _liveCueReadiness, _liveCueDetail);
        nextHeading.ColumnSpacing = 6;
        Ui.Place(names, nextHeading, 1);
        Ui.Place(names, new Border
        {
            Background = Ui.Brush(StudioColors.Recessed), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 0), Child = _liveCueNow
        }, 0, 1);
        _liveCueSetup = Ui.Button("New cue…", () =>
        {
            if (IsPresentationSet || !_engine.Project.Show.Cues.IsEmpty) return;
            OpenShow();
            _showWindow?.OpenFirstCueEditor();
        });
        _liveCueSetup.MinHeight = 40;
        _liveCueSetup.HorizontalAlignment = HorizontalAlignment.Stretch;
        Ui.Place(names, new Panel { Children = { _liveCueNext, _liveCueSetup } }, 1, 1);
        return _liveCueSummary = names;
    }

    private Control BuildLiveCueActions()
    {
        _liveCuePrepare = Ui.Button("Prepare", PrepareLiveCue);
        _liveCueGo = Ui.Button("Go", GoLiveCue, "primary");
        _liveCueCancel = Ui.Button("Cancel", () => { if (!IsPresentationSet && CanCancelLiveCue) _engine.CancelCue(); });
        ToolTip.SetTip(_liveCuePrepare, "Prepare the selected cue.");
        ToolTip.SetTip(_liveCueGo, "Start the selected, ready cue on the launch grid.");
        ToolTip.SetTip(_liveCueCancel, "Cancel cue preparation, queued Go or automatic follow.");
        foreach (var button in new[] { _liveCuePrepare, _liveCueGo, _liveCueCancel, _blackout })
        {
            button.MinHeight = 44;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(7, 5);
        }
        _blackout.MinWidth = 94;
        _liveCueActions = Ui.Columns("1.2*,*,1.1*", _liveCuePrepare, _liveCueGo, _liveCueCancel);
        _liveCueActions.ColumnSpacing = 6;
        var actions = Ui.Columns("*,Auto", _liveCueActions, _blackout);
        actions.ColumnSpacing = 10;
        return actions;
    }

    private bool CanCancelLiveCue => _engine.PreparedCue is not null || _engine.CueQueued || _engine.FollowActive;

    private void PrepareLiveCue()
    {
        if (IsPresentationSet || _liveCueNext.SelectedItem is not ShowCue cue || cue.Id != _engine.SelectedCueId) return;
        if (_showWindow?.HasPendingCueEdits == true)
        {
            SetStatus(ShowWindow.PendingCueEditsMessage);
            return;
        }
        if (!_engine.PrepareCue(cue.Id)) RefreshLiveCues();
    }

    private void GoLiveCue()
    {
        if (!IsPresentationSet && !_engine.CueQueued && !_engine.IsRecordingGesture &&
            CuePreparation.ReadyForSelection(_engine, _media, (_liveCueNext.SelectedItem as ShowCue)?.Id) is not null &&
            _engine.GoCue()) return;
        RefreshLiveCues();
    }

    private void RefreshLiveCues()
    {
        _nextLiveCueRefresh = _clock.ElapsedMilliseconds + 150;
        _liveCueSummary.IsVisible = _liveCueActions.IsVisible = !IsPresentationSet;
        if (IsPresentationSet) return;

        var cues = _engine.Project.Show.Cues;
        var selection = cues.FirstOrDefault(cue => cue.Id == _engine.SelectedCueId);
        if (_liveCueOptions != cues || !ReferenceEquals(_liveCueNext.SelectedItem, selection))
        {
            _syncingLiveCueSelection = true;
            try
            {
                if (_liveCueOptions != cues)
                {
                    _liveCueOptions = cues;
                    _liveCueNext.ItemsSource = cues;
                }
                _liveCueNext.SelectedItem = selection;
            }
            finally { _syncingLiveCueSelection = false; }
        }

        var now = cues.FirstOrDefault(cue => cue.Id == _engine.CurrentCueId)?.Name;
        _liveCueNow.Text = now ?? "—";
        ToolTip.SetTip(_liveCueNow, now);
        ToolTip.SetTip(_liveCueNext, selection?.Name);
        _liveCueNext.IsVisible = !cues.IsEmpty;
        _liveCueSetup.IsVisible = cues.IsEmpty;
        if (cues.IsEmpty)
        {
            var locked = _engine.PerformanceLocked;
            _liveCueSetup.Content = locked ? "Open Show…" : "New cue…";
            ToolTip.SetTip(_liveCueSetup, locked ? "Unlock edits to create a cue." : "Open the editor for the first cue.");
        }

        var ready = CuePreparation.ReadyForSelection(_engine, _media, selection?.Id) is not null;
        _liveCuePrepare.IsEnabled = selection is not null;
        _liveCueGo.IsEnabled = ready && !_engine.CueQueued && !_engine.IsRecordingGesture;
        _liveCueCancel.IsEnabled = CanCancelLiveCue;

        var (label, color, detail) = LiveCueReadiness(selection, _engine.PreparedCue, ready);
        var follow = _engine.FollowActive ? _engine.FollowStatus : null;
        ToolTip.SetTip(_liveCueDetail, follow is null ? detail : detail + "\n" + follow);
        ToolTip.SetTip(_liveCueReadiness, detail);
        _liveCueReadiness.Text = label;
        _liveCueReadiness.Foreground = Ui.Brush(color);
        // The general hint does not fit beside the state. Both controls show it as their tooltip.
        _liveCueDetail.Text = follow ?? (detail == MixerEngine.CueHint ? "" : detail);
    }

    private (string Label, string Color, string Detail) LiveCueReadiness(ShowCue? selection, CueLaunchPlan? plan, bool ready)
    {
        if (_engine.Project.Show.Cues.IsEmpty) return ("No cues", StudioColors.Muted, "");
        if (plan is null) return ("Not prepared", StudioColors.Muted, _engine.CueStatus);
        if (_engine.CueQueued) return ("Queued", StudioColors.Pending, plan.Cue.Name);
        if (plan.Cue.Id != selection?.Id) return ("Armed", StudioColors.Pending, plan.Cue.Name);
        if (ready)
        {
            var detail = _engine.IsRecordingGesture ? "Go locked during gesture recording"
                : plan.Clips.Length == 1 ? "1 layer" : $"{plan.Clips.Length} layers";
            return ("Ready", StudioColors.Live, detail);
        }
        if (!plan.IsCurrent(_engine)) return ("Unavailable", StudioColors.Danger, "Cue changed · prepare again.");

        var waiting = _engine.CueStatus;
        foreach (var target in plan.Clips)
        {
            var status = _media.PreparationStatus(target);
            if (status.StartsWith("Ready", StringComparison.Ordinal)) continue;
            var detail = target.Layer.Name + " · " + status;
            if (status != "Preparing first frame") return ("Unavailable", StudioColors.Danger, detail);
            waiting = detail;
        }
        return ("Preparing", StudioColors.Pending, waiting);
    }
}
