using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using VideoMixer.Core;
using VideoMixer.Network;

namespace VideoMixer.Desktop;

internal sealed partial class NodesWindow : Window
{
    private readonly MainWindow _owner;
    private readonly List<NodeView> _nodes = [];
    private readonly StackPanel _list = new() { Spacing = 10 };
    private readonly TextBox _invitation = new() { PlaceholderText = "Paste a vmix:// invitation or the node’s pairing code", PasswordChar = '●', MaxLength = 1024 };
    private readonly TextBlock _status = Ui.Text("Connect nodes, then select the destinations for group commands.",12,StudioColors.Muted);
    private readonly CancellationTokenSource _stop = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Slider _groupMaster = new() { Minimum = 0, Maximum = 1, Value = 1, MinWidth = 160 };
    private readonly ComboBox _bank = new() { ItemsSource = Enumerable.Range(0,8).Select(i => $"{i*8+1:00}–{i*8+8:00}").ToArray(), SelectedIndex = 0, Width = 100 };
    private readonly Button _connect;
    private readonly TabControl _tabs;
    private readonly Expander _pairPanel;
    private bool _polling, _sending, _closed;
    public NodesWindow(MainWindow owner)
    {
        _owner = owner; Title = $"{Program.ProductName} · Nodes"; Width = 980; Height = 780; MinWidth = 820; MinHeight = 600;
        Ui.ConfigureFader(_groupMaster,"Selected nodes master");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _status.TextWrapping = Avalonia.Media.TextWrapping.Wrap; _status.TextTrimming = Avalonia.Media.TextTrimming.None;
        _connect = Ui.Button("Connect",() => _ = Connect(),"primary");
        _pairPanel = new Expander { Header = "Find & pair a node", IsExpanded = true, HorizontalAlignment = HorizontalAlignment.Stretch, Content = BuildPairing() };
        var columnButtons = Ui.Row(_bank);
        for (var i = 0; i < 8; i++)
        {
            var column = i; var launch = Ui.Button($"▶ {i+1:00}",() => _ = SendGroup(NodeAction.LaunchColumn,_bank.SelectedIndex*8+column),"small");
            launch.MinHeight = 36; columnButtons.Children.Add(launch);
            _bank.SelectionChanged += (_,_) => launch.Content = $"▶ {_bank.SelectedIndex*8+column+1:00}";
        }
        var group = Ui.Card(Ui.Stack(Ui.Text("SELECTED NODES",11,StudioColors.Muted,true),columnButtons,
            Ui.Row(Ui.Button("Stop all",() => _ = SendGroup(NodeAction.StopAll)),
                Ui.Button("Blackout",() => _ = SendGroup(NodeAction.Blackout,value:1)),Ui.Button("Show",() => _ = SendGroup(NodeAction.Blackout,value:0)),
                Ui.Button("Cancel queued",() => _ = SendGroup(NodeAction.CancelQueued))),
            Ui.Row(Ui.Text("Master",12),Ui.Fader(_groupMaster,"Selected nodes master",true),Ui.Button("Apply master",() => _ = SendGroup(NodeAction.Master,value:_groupMaster.Value))),
            Ui.Text("Group starts follow each node’s local launch grid; they are not frame-synchronized.",11,StudioColors.Muted)),12);
        var control = Ui.Stack(_pairPanel,_status,BuildCues(),group,BuildDeployment(),_list); control.Spacing = 12;
        _tabs = new TabControl { ItemsSource = new[] {
            new TabItem { Header = "Control nodes", Content = new ScrollViewer { Content = control,AllowAutoHide=false,Padding=new Thickness(0,0,12,0) } },
            new TabItem { Header = "Host & output", Content = new ScrollViewer { Content = BuildHost(),AllowAutoHide=false,Padding=new Thickness(0,0,12,0) } }
        }};
        Content = new Border { Padding = new Thickness(20), Child = _tabs };
        _timer.Tick += async (_,_) => { await Poll(); if (_tabs.SelectedIndex == 0 && _autoDiscover.IsChecked == true && DateTime.UtcNow >= _nextScan) _ = Scan(); }; _timer.Start();
        StartMonitoring();
        Opened += (_,_) => { if (Program.SmokeReport is null && Program.NodeOptions is null) _ = Scan(); };
        Closed += (_,_) => { _closed = true; _timer.Stop(); _monitorTimer.Stop(); _stop.Cancel(); _deploymentJob?.Cancel(); foreach (var node in _nodes) { node.DisposeMonitoring(); node.Client.Dispose(); } };
    }
    private async Task Connect()
    {
        if (_nodes.Count >= 8) { _status.Text = "Up to eight nodes per control window."; return; }
        _connect.IsEnabled = false; _status.Text = "Connecting…";
        try
        {
            var text = (_invitation.Text ?? "").Trim();
            var invitation = text.StartsWith("vmix://",StringComparison.OrdinalIgnoreCase) ? NodeInvitation.Parse(text) :
                NodeInvitation.Pair(_address.Text ?? "",(int)(_port.Value ?? 45777),text);
            var client = await NodeClient.ConnectAsync(invitation,_stop.Token);
            if (_closed) { client.Dispose(); return; }
            var view = new NodeView(this,client); _nodes.Add(view); _list.Children.Add(view.Card); _invitation.Text = "";
            _pairPanel.IsExpanded = false;
            _status.Text = "Connected to "+client.State.Name+" · local playback is unchanged";
        }
        catch (Exception e) { _status.Text = e is OperationCanceledException ? "Connection timed out or cancelled." : e.Message; }
        finally { _connect.IsEnabled = true; }
    }
    private async Task Poll()
    {
        if (_polling || _sending || _closed) return; _polling = true;
        try { await Task.WhenAll(_nodes.Where(n => n.Client.Connected).Select(n => n.Send(NodeAction.Status))); await PollCues(); }
        finally { _polling = false; }
    }
    private async Task SendGroup(NodeAction action,int slot = 0,double value = 0)
    {
        if (_sending) return;
        var nodes = _nodes.Where(n => n.Selected.IsChecked == true && n.Client.Connected).ToArray();
        if (nodes.Length == 0) { _status.Text = "Select at least one connected destination."; return; }
        _sending = true;
        try
        {
            var results = await Task.WhenAll(nodes.Select(n => n.Send(action,slot:slot,value:value)));
            _status.Text = $"{results.Count(r => r)} / {nodes.Length} nodes acknowledged {action}.";
        }
        finally { _sending = false; }
    }
    private sealed partial class NodeView
    {
        private readonly NodesWindow _window;
        public NodeClient Client { get; }
        public CheckBox Selected { get; } = new() { IsChecked = true };
        public Border Card { get; }
        private readonly TextBlock _state = Ui.Text("",12,StudioColors.Muted), _result = Ui.Text("",11,StudioColors.Accent);
        private readonly TextBlock _live = Ui.Text("",12,StudioColors.Text);
        private readonly TextBlock _playbackError = Ui.Text("",11,StudioColors.Danger);
        private readonly ComboBox _layers = new() { Width = 160 }, _clips = new() { Width = 230 };
        private readonly Slider _opacity = new() { Minimum = 0, Maximum = 1, Value = 1, Width = 140 };
        private readonly Button _launch, _stopLayer;
        private readonly Control _cueControls;
        private Guid _layout;
        private bool _refreshing;
        public NodeView(NodesWindow window,NodeClient client)
        {
            _window = window; Client = client;
            Ui.ConfigureFader(_opacity,"Remote layer opacity");
            var remove = Ui.Button("Disconnect",() => { DisposeMonitoring(); client.Dispose(); window._nodes.Remove(this); window._list.Children.Remove(Card!); },"small");
            var header = new Grid { ColumnDefinitions = new("*,Auto") }; Ui.Place(header,Selected,0); Ui.Place(header,remove,1);
            _layers.SelectionChanged += (_,_) => { if (!_refreshing) RefreshClips(); };
            _launch = Ui.Button("Launch clip",() => _ = Launch());
            _stopLayer = Ui.Button("Stop layer",() => _ = Send(NodeAction.StopLayer,LayerId()));
            _cueControls = BuildCueControls();
            Card = Ui.Card(Ui.Stack(header,BuildMonitoring(),_state,_live,_playbackError,_result,Ui.Row(_layers,_clips,_launch,_stopLayer),
                Ui.Row(Ui.Text("Layer opacity",12),Ui.Fader(_opacity,"Remote layer opacity",true),Ui.Button("Apply",() => _ = Send(NodeAction.LayerOpacity,LayerId(),value:_opacity.Value),"small")),_cueControls,BuildDeploymentControls()),12);
            Refresh();
        }
        private sealed record LayerChoice(NodeLayer Layer) { public override string ToString() => Layer.Name; }
        private Guid? LayerId() => (_layers.SelectedItem as LayerChoice)?.Layer.Id;
        private Task<bool> Launch()
        {
            var clip = (_clips.SelectedItem as ClipChoice)?.Clip;
            return clip is null ? Task.FromResult(false) : Send(NodeAction.LaunchClip,LayerId(),clip.Id);
        }
        private sealed record ClipChoice(int Slot,NodeClip Clip) { public override string ToString() => $"{Slot+1:00} · {Clip.Name}"; }
        private void RefreshClips()
        {
            var selected = (_clips.SelectedItem as ClipChoice)?.Clip.Id;
            var layer = Client.State.Layers.FirstOrDefault(l => l.Id == LayerId());
            var clips = layer?.Clips.Select((c,i) => c is null ? null : new ClipChoice(i,c)).OfType<ClipChoice>().ToArray() ?? [];
            _clips.ItemsSource = clips;
            _clips.SelectedIndex = Math.Max(0,Array.FindIndex(clips,c => c.Clip.Id == selected)); _opacity.Value = layer?.Opacity ?? 1;
        }
        private void Refresh()
        {
            var s = Client.State; Selected.Content = s.Name+" · "+s.Project;
            var presentation = s.Playlist is { Version:1, Mode:SetMode.Presentation };
            _state.Text = (s.Output.Open ? $"{s.Output.Width} × {s.Output.Height} · {s.Output.Fps:0} FPS" : "Output closed")+
                $" · master {s.Master:P0}"+(s.Blackout ? " · BLACKOUT" : "")+
                (presentation ? " · Presentation" : $" · {s.Quantization} · {s.Queued} queued")+$" · decode {s.MediaQuality}";
            ToolTip.SetTip(_state,_state.Text);
            _live.Text = "Live: "+string.Join(" · ",s.Layers.Where(l => l.Active is not null).Select(l =>
                l.Name+": "+l.Clips.FirstOrDefault(c => c?.Id == l.Active)?.Name+(l.Paused ? " (paused)" : "")+(l.Muted ? " (muted)" : "")));
            if (presentation)
            {
                var rows = s.Layers.Select(l =>
                {
                    var run = s.Playlist!.Runs.FirstOrDefault(r => r.Feed == l.Id);
                    var now = l.Clips.FirstOrDefault(c => c?.Id == l.Active)?.Name ?? "—";
                    var next = l.Clips.FirstOrDefault(c => c?.Id == run?.Next)?.Name ?? "—";
                    return $"{l.Name} · {run?.Phase ?? PlaylistPhase.Stopped} · Now {now} · Next {next}";
                });
                _live.Text = s.Layers.Length == 0 ? "Assigned feed is unavailable." : string.Join("  |  ", rows);
            }
            _launch.Content = presentation ? "Play from slide" : "Launch clip";
            _stopLayer.Content = presentation ? "Stop feed" : "Stop layer";
            _cueControls.IsVisible = !presentation;
            ToolTip.SetTip(_live,_live.Text);
            if (_layout != s.Layout)
            {
                _refreshing = true; _layout = s.Layout; var selected = LayerId();
                var choices = s.Layers.Select(l => new LayerChoice(l)).ToArray(); _layers.ItemsSource = choices;
                _layers.SelectedIndex = Math.Max(0,Array.FindIndex(choices,l => l.Layer.Id == selected));
                _refreshing = false; RefreshClips();
            }
            _playbackError.Text = s.Output.Error is { } error ? "Playback: "+error : "";
            _playbackError.IsVisible = s.Output.Error is not null; ToolTip.SetTip(_playbackError,_playbackError.Text);
            RefreshDeployment();
            RefreshCueControls();
        }
        public async Task<bool> Send(NodeAction action,Guid? layer = null,Guid? clip = null,int slot = 0,double value = 0)
        {
            try
            {
                var reply = await Client.SendAsync(action,layer,clip,slot,value,_window._stop.Token,expectedLayout:_layout); Refresh();
                if (!reply.Accepted) _result.Text = reply.Error;
                else if (action != NodeAction.Status) _result.Text = action+" acknowledged";
                return reply.Accepted;
            }
            catch (Exception)
            {
                Client.Dispose(); Selected.IsChecked = false;
                _result.Text = "Disconnected · last action may be unconfirmed · playback continues on node";
                _state.Text = "Offline · displayed state is stale · disconnect and pair again"; return false;
            }
        }
    }
}
