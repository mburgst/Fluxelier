using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

internal sealed partial class NodesWindow
{
    private static readonly double[] StartLeads = [0, 2000, 3000, 5000];
    private readonly List<NodeCueGroup> _sharedTimes = [];
    private readonly ComboBox _start = new() { Name = "NodeCueStart", ItemsSource = new[] { "At once", "Together in 2 s", "Together in 3 s", "Together in 5 s" }, SelectedIndex = 0, MinWidth = 160 };
    private readonly CheckBox _sharedTime = new() { Name = "SharedNodeMediaTime", Content = "Keep media in step" };
    private readonly TextBlock _cueNotice = Ui.Help("");
    private Button _prepareCues = null!, _goCues = null!, _cancelCues = null!, _releaseTime = null!;
    private NodeCueGroup? _cueGroup;
    private bool _cueBusy;

    internal NodeCueGroup? CueGroup => _cueGroup;
    internal bool ChoosesCues => !_cueBusy && _cueGroup is not { Finished: false };
    private double StartLead => StartLeads[Math.Max(0, _start.SelectedIndex)];

    private Control BuildCueBar()
    {
        _prepareCues = Ui.Button("Prepare", () => _ = PrepareNodeCues());
        _goCues = Ui.Button("Go", () => _ = StartNodeCues(), "primary");
        _cancelCues = Ui.Button("Cancel", () => _ = CancelNodeCues());
        _releaseTime = Ui.Button("Stop keeping step", () => _ = ReleaseNodeMediaTime());
        _goCues.MinWidth = 90;
        ToolTip.SetTip(_prepareCues, "Loads the cue that is chosen on each ticked node. The outputs do not change.");
        ToolTip.SetTip(_goCues, "Starts the prepared cues");
        ToolTip.SetTip(_start, "“At once” starts as soon as each node gets the command. “Together” compares the clocks of all nodes first and gives them one common moment.");
        ToolTip.SetTip(_sharedTime, "Videos, shaders and generators of the cue keep the same position on all nodes. Leave this window open for it. Clips with Follow, Loop fade or Set tempo cannot take part.");
        ToolTip.SetTip(_releaseTime, "Every node goes on with its own clock. Playback continues.");
        _start.SelectionChanged += (_, _) => ShowCues();
        _sharedTime.IsCheckedChanged += (_, _) => ShowCues();
        var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { _prepareCues, _goCues, _cancelCues, Ui.Text("Start", 12, StudioColors.Muted), _start, _sharedTime, _releaseTime } };
        foreach (var control in row.Children) control.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Stack(row, _cueNotice);
    }

    private bool SameNodesAndCues() => _cueGroup is { } group &&
        _cards.Where(card => card.Selected.IsChecked == true).Select(card => (card.Client, card.CueId)).ToHashSet()
            .SetEquals(group.Participants.Select(node => (node.Client, (Guid?)node.Request.CueId)));

    /// <summary>One step of the cue group at a time. The state on the screen follows before and after it.</summary>
    private async Task CueStep(Func<Task> step)
    {
        if (_cueBusy || _closed) return;
        _cueBusy = true;
        ShowCues();
        try { await step(); }
        finally
        {
            _cueBusy = false;
            ShowCues();
        }
    }

    internal async Task PrepareNodeCues()
    {
        if (!ChoosesCues) return;
        var chosen = _cards.Where(card => card.Selected.IsChecked == true).Select(card => new NodeCueDestination(card.Client, card.CueId ?? Guid.Empty)).ToArray();
        _cueGroup = null;
        try { _cueGroup = new(chosen); }
        catch (ArgumentException)
        {
            ShowCues();
            _cueNotice.Text = "Tick the nodes that take part and choose a cue on each of them.";
            return;
        }
        await CueStep(() => _cueGroup.PrepareAsync(_stop.Token));
    }

    /// <summary>Starts the prepared group in the way that is chosen next to Go.</summary>
    internal Task StartNodeCues() => StartLead > 0 ? ScheduleNodeCues() : GoNodeCues();

    internal async Task GoNodeCues()
    {
        if (_cueGroup is not { Finished: false } group) return;
        await CueStep(() => SameNodesAndCues() ? group.GoAsync(_stop.Token) : group.CancelAsync());
    }

    internal async Task ScheduleNodeCues()
    {
        if (_cueGroup is not { Finished: false } group) return;
        await CueStep(async () =>
        {
            if (!SameNodesAndCues()) { await group.CancelAsync(); return; }
            await group.ScheduleAsync(StartLead > 0 ? StartLead : 3000, _stop.Token, _sharedTime.IsChecked == true);
            if (group.HasSharedMediaTime && !_sharedTimes.Contains(group)) _sharedTimes.Add(group);
        });
    }

    internal async Task CancelNodeCues()
    {
        if (_cueGroup is { } group) await CueStep(group.CancelAsync);
    }

    internal Task ReleaseNodeMediaTime() => CueStep(async () => { foreach (var group in _sharedTimes.ToArray()) await group.ReleaseMediaTimeAsync(); });

    private async Task PollCues()
    {
        if (_cueBusy || _closed) return;
        _cueBusy = true;
        try
        {
            if (_cueGroup is { Finished: false } group)
            {
                if (SameNodesAndCues()) await group.RefreshAsync(_stop.Token);
                else await group.CancelAsync();
            }
            foreach (var active in _sharedTimes.ToArray()) await active.MaintainMediaTimeAsync(_stop.Token);
            _sharedTimes.RemoveAll(shared => shared.Finished && !shared.HasSharedMediaTime);
        }
        finally { _cueBusy = false; }
        ShowCues();
    }

    private void ShowCues()
    {
        if (_closed) return;
        var pending = _cueGroup is { Finished: false };
        var together = StartLead > 0;
        var canStart = _cueGroup?.Ready == true && SameNodesAndCues();
        var missing = !together || _cueGroup is not { } prepared ? null
            : !prepared.TimingSupported ? "Not every node can start at a set time. Choose “At once” or update them."
            : _sharedTime.IsChecked == true && !prepared.MediaTimeSupported ? "Not every node can keep media in step. Update them or turn it off." : null;
        _prepareCues.IsEnabled = !_cueBusy && !pending;
        _goCues.IsEnabled = !_cueBusy && canStart && missing is null;
        _cancelCues.IsEnabled = !_cueBusy && pending;
        _start.IsEnabled = !_cueBusy && _cueGroup is not { Timed: true, Finished: false };
        _sharedTime.IsVisible = together;
        _sharedTime.IsEnabled = _start.IsEnabled;
        _releaseTime.IsVisible = _sharedTimes.Any(group => group.Participants.Any(node => node.Result == NodeCueResult.Started && !node.MediaTimeEnded));
        _releaseTime.IsEnabled = !_cueBusy;
        _cueNotice.Text = missing ?? CueNotice();
        foreach (var card in _cards) card.ShowCue();
    }

    private string CueNotice()
    {
        if (_cueGroup is not { } group) return "Choose a cue on each ticked node, then prepare. The outputs do not change until Go.";
        var (all, started) = (group.Participants.Count, group.Participants.Count(node => node.Result == NodeCueResult.Started));
        string Nodes(int count) => all == 1 ? group.Participants[0].Name : count == all ? $"All {all} nodes" : $"{count} of {all} nodes";
        if (!group.Finished)
        {
            if (group.Timed) return $"Starts together in {group.RemainingMs / 1000:0.0} s. Cancel still stops it.";
            var ready = group.Participants.Count(node => node.Result == NodeCueResult.Ready);
            return ready == all ? $"{Nodes(all)} ready. The preparation lasts two minutes." : all == 1 ? $"{Nodes(all)} is getting ready…" : $"{Nodes(ready)} ready…";
        }
        if (started == all) return $"{Nodes(all)} started." + (group.HasSharedMediaTime ? " Leave this window open: it keeps the media in step." : "");
        return started > 0 || group.Participants.Any(node => node.Result == NodeCueResult.Unconfirmed)
            ? $"Only {started} of {all} nodes are known to have started. Look at the others. Nothing is repeated by itself."
            : "Nothing started. The cards show why. Prepare again when the nodes are ready.";
    }

    /// <summary>Compares the clocks of the ticked nodes with this one. A common start does it by itself.</summary>
    internal Task MeasureNodeClocks() => CueStep(() => Task.WhenAll(Ticked().Select(async card =>
    {
        try { await card.Client.MeasureClockAsync(_stop.Token); }
        catch (Exception) { card.Client.Dispose(); }
    })));
}
