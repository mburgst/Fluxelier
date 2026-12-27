using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

internal enum NodesPage { Play, Cues, SendSet }

/// <summary>
/// Other computers of the show. Every node has a card with its picture; the bar above them speaks for all ticked nodes. The second
/// tab offers this computer to a controller.
/// </summary>
internal sealed partial class NodesWindow : Window
{
    private const int MostNodes = 8, ColumnsPerBank = 8;
    private const double CardWidth = 430, Gap = 12;

    private readonly MainWindow _owner;
    private readonly List<NodeCard> _cards = [];
    private readonly WrapPanel _list = new() { ItemSpacing = Gap, LineSpacing = Gap };
    private readonly SegmentBar _pages = new("Play", "Cues", "Send set");
    private readonly TextBlock _status = Ui.Help("");
    private readonly CancellationTokenSource _stop = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) }, _pictures = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly ValueBar _master = new("Master") { DefaultValue = 1, Width = 210 };
    private readonly LatestValue _masterSender;
    private readonly ComboBox _bank = new()
    {
        ItemsSource = Enumerable.Range(0, 8).Select(bank => $"{bank * ColumnsPerBank + 1:00}–{(bank + 1) * ColumnsPerBank:00}").ToArray(),
        SelectedIndex = 0, Width = 100
    };
    private readonly WrapPanel _launchers = new() { ItemSpacing = 6, LineSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _add, _stopAll, _blackout, _cancelQueued;
    private readonly Control _bar;
    private readonly Control[] _bars;
    private readonly TabControl _tabs;
    private bool _closed, _showing;

    internal CancellationToken Stopping => _stop.Token;
    internal NodesPage Page => (NodesPage)_pages.SelectedIndex;
    internal IReadOnlyList<NodeCard> Cards => _cards;
    /// <summary>Pictures are only worth their traffic while somebody can see them.</summary>
    internal bool ShowsCards => !_closed && _tabs.SelectedIndex == 0 && WindowState != WindowState.Minimized;

    public NodesWindow(MainWindow owner)
    {
        _owner = owner;
        Title = $"{Program.ProductName} · Nodes";
        (Width, Height, MinWidth, MinHeight) = (1100, 780, 820, 600);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _masterSender = new(value => SendGroup(NodeAction.Master, "", value: value));
        _pairing = BuildPairing();

        _add = Ui.WithIcon(Ui.Button("Add a node", () => ShowPairing(!_pairing.IsVisible)), IconKind.Add);
        _stopAll = Ui.WithIcon(Ui.Button("Stop all", () => _ = SendGroup(NodeAction.StopAll, "Everything is stopped on {0}.")), IconKind.Stop);
        _blackout = Ui.Button("Blackout", () => _ = ToggleBlackout(), "blackout");
        ToolTip.SetTip(_stopAll, "Stops all clips on the ticked nodes");
        ToolTip.SetTip(_blackout, "Turns the ticked nodes black, or shows them again");
        _cancelQueued = Ui.Button("Cancel queued", () => _ = SendGroup(NodeAction.CancelQueued, "Queued starts are cancelled on {0}."));
        ToolTip.SetTip(_cancelQueued, "Drops the starts that wait for the beat, and a prepared cue");
        _pages.Chosen += _ => ShowPage();

        _bars = [BuildPlayBar(), BuildCueBar(), BuildSetBar()];
        var bars = new Panel();
        foreach (var bar in _bars) bars.Children.Add(bar);
        _bar = Ui.Card(bars, 10);
        _list.SizeChanged += (_, _) => Arrange();

        var header = Ui.Columns("Auto,*,Auto", _pages, new Panel(), Ui.Row(_add, _stopAll, _blackout));
        header.MinHeight = 40;
        var control = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 10, Margin = new Thickness(0, 12, 0, 0) };
        Ui.Place(control, header, 0);
        Ui.Place(control, _bar, 0, 1);
        var cards = Ui.Stack(_pairing, _list);
        cards.Spacing = Gap;
        Ui.Place(control, Scroll(cards), 0, 2);
        Ui.Place(control, _status, 0, 3);
        _tabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = "Control nodes", Content = control },
                new TabItem { Header = "This computer", Content = Scroll(BuildHost()) }
            }
        };
        Content = new Border { Padding = new Thickness(20, 12, 20, 14), Child = _tabs };

        _timer.Tick += (_, _) =>
        {
            _ = Poll();
            if (_tabs.SelectedIndex == 0 && _pairing.IsVisible && _search.IsChecked == true && DateTime.UtcNow >= _nextScan) _ = Scan();
        };
        _pictures.Tick += (_, _) => { foreach (var card in _cards.ToArray()) card.Refresh(); };
        _timer.Start();
        _pictures.Start();
        Opened += (_, _) => { if (Program.SmokeReport is null && Program.NodeOptions is null) _ = Scan(); };
        Closed += (_, _) =>
        {
            _closed = true;
            _timer.Stop();
            _pictures.Stop();
            _stop.Cancel();
            _transfer?.Cancel();
            foreach (var card in _cards) card.Release();
        };
        ShowPairing(true);
        ShowPage();
    }

    private static ScrollViewer Scroll(Control content) => new()
    {
        Content = content, AllowAutoHide = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 12, 0)
    };

    private Control BuildPlayBar()
    {
        _launchers.Children.Add(_bank);
        for (var index = 0; index < ColumnsPerBank; index++)
        {
            var column = index;
            var launch = Ui.Button("", () => _ = LaunchColumn(_bank.SelectedIndex * ColumnsPerBank + column), "small");
            launch.MinHeight = 36;
            void Label() => launch.Content = $"▶ {_bank.SelectedIndex * ColumnsPerBank + column + 1:00}";
            Label();
            ToolTip.SetTip(launch, "Starts this column on every ticked node. Each node follows its own launch grid.");
            _bank.SelectionChanged += (_, _) => Label();
            _launchers.Children.Add(launch);
        }
        _launchers.Children.Add(_cancelQueued);
        Avalonia.Automation.AutomationProperties.SetName(_bank, "Columns");
        Avalonia.Automation.AutomationProperties.SetName(_master, "Master of the ticked nodes");
        _master.PropertyChanged += (_, change) => { if (change.Property == RangeBase.ValueProperty && !_showing) _masterSender.Set(_master.Value); };
        return Ui.Columns("*,Auto", _launchers, _master);
    }

    /// <summary>The cards share the width evenly, and a single card does not grow over the whole window.</summary>
    private void Arrange()
    {
        var width = _list.Bounds.Width;
        if (width <= 0) return;
        var columns = Math.Clamp((int)((width + Gap) / (CardWidth + Gap)), 1, 3);
        _list.ItemWidth = Math.Floor((width - Gap * (columns - 1)) / columns);
    }

    internal void Open(NodesPage page)
    {
        _tabs.SelectedIndex = 0;
        _pages.SelectedIndex = (int)page;
        ShowPage();
    }

    private void ShowPage()
    {
        for (var index = 0; index < _bars.Length; index++) _bars[index].IsVisible = index == _pages.SelectedIndex;
        foreach (var card in _cards) card.ShowPage(Page);
        ShowGroup();
    }

    internal NodeCard[] Ticked() => [.. _cards.Where(card => card.Selected.IsChecked == true && card.Client.Connected)];

    internal void Say(string text, bool problem = false)
    {
        _status.Text = text;
        _status.Foreground = Ui.Brush(problem ? StudioColors.Danger : StudioColors.Muted);
        _status.IsVisible = text.Length > 0;
    }

    /// <summary>Brings the bar at the top in line with the nodes that it speaks for.</summary>
    internal void ShowGroup()
    {
        if (_closed) return;
        var ticked = Ticked();
        _pages.IsVisible = _add.IsVisible = _stopAll.IsVisible = _blackout.IsVisible = _bar.IsVisible = _cards.Count > 0;
        _stopAll.IsEnabled = _blackout.IsEnabled = _master.IsEnabled = ticked.Length > 0;
        _launchers.IsEnabled = ticked.Any(card => !card.IsPresentation);
        _blackout.Classes.Set("active", ticked.Length > 0 && ticked.All(card => card.Client.State.Blackout));
        _cancelQueued.IsVisible = ticked.Any(card => card.Client.State.Queued > 0);
        if (ticked.Length == 0 || _masterSender.Busy) return;
        var master = ticked[0].Client.State.Master;
        _showing = true;
        _master.Value = master;
        _showing = false;
        _master.Label = ticked.Any(card => Math.Abs(card.Client.State.Master - master) > .005) ? "Master · they differ" : "Master";
    }

    private Task ToggleBlackout()
    {
        var on = !Ticked().All(card => card.Client.State.Blackout);
        return SendGroup(NodeAction.Blackout, on ? "Blackout on {0}." : "{0} back on.", value: on ? 1 : 0);
    }

    private Task LaunchColumn(int column) => SendGroup(NodeAction.LaunchColumn, $"Column {column + 1} started on {{0}}.", slot: column, only: card => !card.IsPresentation);

    /// <summary>Sends one command to every ticked node at the same time. A node that does not answer never holds up the others.</summary>
    internal async Task SendGroup(NodeAction action, string done, int slot = 0, double value = 0, Func<NodeCard, bool>? only = null)
    {
        var nodes = Ticked().Where(only ?? (_ => true)).ToArray();
        if (nodes.Length == 0) { Say("Tick at least one connected node."); return; }
        var results = await Task.WhenAll(nodes.Select(node => node.Send(action, slot: slot, value: value)));
        if (_closed) return;
        ShowGroup();
        var failed = nodes.Where((_, index) => !results[index]).Select(node => node.Client.State.Name).ToArray();
        if (failed.Length > 0) Say("Not done on " + string.Join(", ", failed) + ". See the card for the reason.", problem: true);
        else Say(string.Format(done, nodes.Length == 1 ? nodes[0].Client.State.Name : $"{nodes.Length} nodes"));
    }

    private async Task Poll()
    {
        if (_closed) return;
        foreach (var card in _cards.ToArray()) _ = card.Poll();
        ShowGroup();
        await PollCues();
    }

    internal async Task<bool> Open(NodeInvitation invitation, NodeCard? replaces = null)
    {
        if (replaces is null && _cards.Count >= MostNodes) { Say("One window controls up to eight nodes.", problem: true); return false; }
        Say("Connecting…");
        try
        {
            var client = await NodeClient.ConnectAsync(invitation, _stop.Token);
            if (_closed) { client.Dispose(); return false; }
            var card = new NodeCard(this, client, invitation);
            var index = replaces is null ? -1 : _cards.IndexOf(replaces);
            if (index < 0) { _cards.Add(card); _list.Children.Add(card); }
            else
            {
                replaces!.Release();
                _cards[index] = card;
                _list.Children[index] = card;
            }
            card.ShowPage(Page);
            ShowPairing(false);
            ShowGroup();
            Say(client.State.Name + " is connected. What it plays has not changed.");
            return true;
        }
        catch (Exception error)
        {
            if (!_closed) Say(error is OperationCanceledException ? "The node did not answer in time." : error.Message, problem: true);
            return false;
        }
    }

    internal void Remove(NodeCard card)
    {
        card.Release();
        _cards.Remove(card);
        _list.Children.Remove(card);
        if (_cards.Count == 0) ShowPairing(true);
        ShowGroup();
        Say(card.Client.State.Name + " is no longer controlled from here. It keeps playing.");
    }
}

/// <summary>Sends the newest value of a control that moves faster than the network answers. Values in between are left out.</summary>
internal sealed class LatestValue(Func<double, Task> send)
{
    private double? _next;

    internal bool Busy { get; private set; }

    internal async void Set(double value)
    {
        _next = value;
        if (Busy) return;
        Busy = true;
        try
        {
            while (_next is { } next)
            {
                _next = null;
                await send(next);
            }
        }
        finally { Busy = false; }
    }
}
