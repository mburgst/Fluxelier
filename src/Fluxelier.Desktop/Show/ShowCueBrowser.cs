using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed partial class ShowWindow
{
    private readonly ThumbnailCache _thumbnails;
    private readonly Action _refreshThumbnails;
    private readonly TextBlock _now = Ui.Text("—", 14, bold: true);
    private readonly TextBlock _next = Ui.Text("—", 14, bold: true);
    private readonly StackPanel _cueDetails = new() { Spacing = 6 };
    private readonly List<CueRow> _cueBrowserRows = [];
    private ImmutableArray<ShowCue> _displayedCues;
    private ShowCue? _detailCue;
    private string? _detailLook;
    private CueTarget[] _detailTargets = [];
    private readonly List<CuePoster> _posters = [];
    internal Button PreviewCueButton { get; }
    internal Button RehearseCueButton { get; }
    internal Button LoopExitButton { get; }
    internal CuePreviewWindow? CuePreview { get; private set; }
    private CueRehearsalWindow? _rehearsal;
    internal CueRehearsalWindow? Rehearsal => _rehearsal;
    internal string? RehearsalStatus => _rehearsal?.Status ?? _status.Text;
    private Task _rehearsalCleanup = Task.CompletedTask;
    internal IEnumerable<ClipDefinition> VisiblePosters => _detailTargets.Select(target => target.Clip).OfType<ClipDefinition>();
    private sealed record CueRow(ShowCue Cue, ListBoxItem Item, TextBlock Status);
    private sealed record CueTarget(Guid LayerId, string LayerName, ClipDefinition? Clip, string? ClipName);
    private sealed record CuePoster(CueTarget Target, Image Image, TextBlock Status);

    private Grid BuildCueSummary() => Ui.Columns("*,*",
        Ui.Card(Ui.Stack(Ui.Text("NOW", 11, StudioColors.Live, bold: true), _now), padding: 10),
        Ui.Card(Ui.Stack(Ui.Text("NEXT", 11, StudioColors.Pending, bold: true), _next), padding: 10));

    private void RefreshCueRows()
    {
        var cues = _project.Show.Cues;
        if (_displayedCues == cues) return;
        _displayedCues = cues;
        _cueBrowserRows.Clear();
        for (var index = 0; index < cues.Length; index++)
        {
            var cue = cues[index];
            var state = Ui.Text("", 11, StudioColors.Muted, bold: true);
            var summary = $"{cue.Clips.Length} layer{(cue.Clips.Length == 1 ? "" : "s")}";
            if (!string.IsNullOrWhiteSpace(cue.Note)) summary += " · " + cue.Note.Replace('\r', ' ').Replace('\n', ' ');
            var text = Ui.Stack(Ui.Text($"{index + 1:00}  {cue.Name}", 14, bold: true), Ui.Text(summary, 12, StudioColors.Muted));
            text.Spacing = 2;
            var item = new ListBoxItem
            {
                Tag = cue.Id,
                MinHeight = 46,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                Content = Ui.Columns("*,Auto", text, state)
            };
            item.Classes.Add("studioSelection");
            ToolTip.SetTip(item, string.IsNullOrWhiteSpace(cue.Note) ? cue.Name : cue.Note);
            _cueBrowserRows.Add(new(cue, item, state));
        }
        CueList.ItemsSource = _cueBrowserRows.Select(row => row.Item).ToArray();
    }

    private void SyncCueSelection(bool refreshDetails = false)
    {
        if (SelectedId != _engine.SelectedCueId)
            CueList.SelectedItem = _cueBrowserRows.FirstOrDefault(row => row.Cue.Id == _engine.SelectedCueId)?.Item;
        var selected = SelectedCue;
        if (refreshDetails || !ReferenceEquals(_detailCue, selected)) RefreshCueDetails(selected);
    }

    private void RefreshCueDetails(ShowCue? cue)
    {
        var targets = cue?.Clips.Select(target =>
        {
            var layer = _engine.Find(target.LayerId);
            var clip = layer?.Clips.FirstOrDefault(c => c?.Id == target.ClipId);
            return new CueTarget(target.LayerId, layer?.Name ?? "Missing layer", clip, clip?.Name);
        }).ToArray() ?? [];
        var look = cue?.LookId is { } lookId
            ? _project.Performance.Looks.FirstOrDefault(value => value.Id == lookId)?.Name ?? "Missing look"
            : null;
        if (ReferenceEquals(_detailCue, cue) && _detailLook == look && _detailTargets.SequenceEqual(targets) && _cueDetails.Children.Count > 0) return;

        _detailCue = cue;
        _detailLook = look;
        _detailTargets = targets;
        _posters.Clear();
        _cueDetails.Children.Clear();
        if (cue is null) _cueDetails.Children.Add(Ui.Help("A cue starts clips on several layers together. New cue makes the first one."));
        if (look is not null) _cueDetails.Children.Add(Ui.Help("Look · " + look));
        foreach (var target in targets)
        {
            var image = new Image { Width = 112, Height = 63, Stretch = Stretch.Uniform };
            var poster = new Border { Background = Ui.Brush(StudioColors.Recessed), CornerRadius = new CornerRadius(4), Child = image };
            var state = Ui.Text("", 11, StudioColors.Muted);
            var text = Ui.Stack(Ui.Text(target.LayerName + " · " + (target.ClipName ?? "Missing clip"), bold: true), state);
            (text.Spacing, text.VerticalAlignment) = (2, Avalonia.Layout.VerticalAlignment.Center);
            _cueDetails.Children.Add(Ui.Card(Ui.Columns("112,*", poster, text), padding: 6));
            _posters.Add(new(target, image, state));
        }
        if (cue is not null && !string.IsNullOrWhiteSpace(cue.Note)) _cueDetails.Children.Add(Ui.Help(cue.Note));
        _refreshThumbnails();
        RefreshPosters();
    }

    internal void RefreshPosters()
    {
        foreach (var poster in _posters)
        {
            var id = poster.Target.Clip?.Id;
            poster.Image.Source = id is { } value ? _thumbnails.Get(value) : null;
            ToolTip.SetTip(poster.Image, id is { } clipId ? _thumbnails.ErrorFor(clipId) : null);
        }
    }

    private CueLaunchPlan? ReadySelection() => CuePreparation.ReadyForSelection(_engine, _media, SelectedId);

    private void RefreshCueBrowser()
    {
        var plan = _engine.PreparedCue;
        var ready = ReadySelection();
        var current = _engine.CurrentCueId;
        var selected = _engine.SelectedCueId;
        _now.Text = _cueBrowserRows.FirstOrDefault(row => row.Cue.Id == current)?.Cue.Name ?? "—";
        _next.Text = SelectedCue?.Name ?? "—";
        foreach (var row in _cueBrowserRows)
        {
            row.Status.Text = plan?.Cue.Id == row.Cue.Id ? (_engine.CueQueued ? "QUEUED" : ready is not null ? "READY" : "ARMED")
                : current == row.Cue.Id ? "NOW" : selected == row.Cue.Id ? "NEXT" : "";
            row.Status.Foreground = Ui.Brush(row.Status.Text is "NOW" or "READY" ? StudioColors.Live : StudioColors.Pending);
        }
        foreach (var poster in _posters)
        {
            var clip = poster.Target.Clip;
            var target = plan?.Clips.FirstOrDefault(t => ReferenceEquals(t.Clip, clip));
            var status = target is not null ? _media.PreparationStatus(target)
                : clip is null ? "Missing placement" : clip.Kind.IsLiveInput() ? "Local input · matrix start only"
                : clip.Kind.IsFileBacked() && _thumbnails.IsMissing(clip.Source) ? "Missing source file" : ClipPresentation.TypeLabel(clip);
            poster.Status.Text = status;
            poster.Status.Foreground = Ui.Brush(status.StartsWith("Ready", StringComparison.Ordinal) ? StudioColors.Live
                : clip is null || status.StartsWith("Missing", StringComparison.Ordinal) ? StudioColors.Danger : StudioColors.Muted);
        }
        _readiness.Text = (ready is not null && !_engine.CueQueued ? $"Ready · {ready.Cue.Name}" : _engine.CueStatus) +
            (_engine.FollowActive ? "\n" + _engine.FollowStatus : "") +
            (plan is not null && plan.Cue.Id != selected ? $"\n{plan.Cue.Name} is prepared · select it for Go." : "");
        GoButton.IsEnabled = ready is not null && !_engine.CueQueued && !_engine.IsRecordingGesture;
        PreviewCueButton.IsEnabled = ready is not null;
        RehearseCueButton.IsEnabled = (ready is not null && _rehearsalCleanup.IsCompleted) || _rehearsal is not null;
        LoopExitButton.IsEnabled = ready is not null && ready.Clips.Any(target => _engine.CanGoCueAfterLoop(target.Layer.Id));
        if (_rehearsal is { } rehearsal && !rehearsal.LivePlan.IsCurrent(_engine)) rehearsal.Close();
        if (CuePreview is { } preview)
        {
            if (!ReferenceEquals(preview.Plan, ready)) CloseCuePreview();
            else preview.RefreshRenderStatus();
        }
    }

    private void OpenCuePreview()
    {
        if (ReadySelection() is not { } plan) return;
        if (CuePreview is { } existing) { existing.Activate(); return; }
        try
        {
            var preview = new CuePreviewWindow(_engine, _media, plan);
            CuePreview = preview;
            preview.Closed += (_, _) => CuePreview = null;
            preview.ShowTool(this);
        }
        catch (Exception error) { CloseCuePreview(); _status.Text = "Cue preview · " + error.Message; }
    }

    private void CloseCuePreview() => CuePreview?.Close();

    private void OpenCueRehearsal()
    {
        if (_rehearsal is { } existing) { existing.Activate(); return; }
        if (ReadySelection() is not { } plan || !_rehearsalCleanup.IsCompleted) return;
        try
        {
            var window = new CueRehearsalWindow(_engine, plan);
            _rehearsal = window;
            window.Closed += (_, _) => { _rehearsal = null; _rehearsalCleanup = window.Cleanup; };
            window.ShowTool(this);
        }
        catch (Exception error) { _rehearsal?.Close(); _status.Text = "Cue rehearsal · " + error.Message; }
    }

    private void SelectLoopExit()
    {
        if (ReadySelection() is not { } plan) return;
        var eligible = plan.Clips.Where(target => _engine.CanGoCueAfterLoop(target.Layer.Id)).ToArray();
        if (eligible.Length == 1) { _engine.GoCueAfterLoop(eligible[0].Layer.Id); return; }
        if (eligible.Length == 0) return;
        var flyout = new MenuFlyout();
        foreach (var target in eligible)
        {
            var item = new MenuItem { Header = target.Layer.Name };
            item.Click += (_, _) =>
            {
                if (ReferenceEquals(ReadySelection(), plan)) _engine.GoCueAfterLoop(target.Layer.Id);
            };
            flyout.Items.Add(item);
        }
        flyout.ShowAt(LoopExitButton);
    }
}
