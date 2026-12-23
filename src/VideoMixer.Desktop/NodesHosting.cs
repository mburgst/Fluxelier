using Avalonia.Controls;
using Avalonia.Input.Platform;
using VideoMixer.Network;

namespace VideoMixer.Desktop;

internal sealed partial class NodesWindow
{
    private TextBox _hostName = null!;
    private NumericUpDown _hostPort = null!;
    private CheckBox _hostDiscoverable = null!;
    private readonly TextBlock _hostNotice = Ui.Help("");
    private void HostNotice(string text) { _hostNotice.Text = text; _hostNotice.IsVisible = text.Length > 0; }
    internal void ShowHost(NodeStartupOptions options,string? error = null)
    {
        _tabs.SelectedIndex = 1;
        _hostName.Text = _owner.NodeHostName ?? options.Name;
        _hostPort.Value = _owner.NodeHost?.Port ?? options.Port;
        _hostDiscoverable.IsChecked = _owner.NodeHost is null ? options.Discoverable : _owner.NodeDiscoverable;
        HostNotice(error ?? "");
    }
    private Control BuildHost()
    {
        _hostName = new TextBox { Name = "NodeInstanceName", Text = _owner.NodeHostName ?? Environment.MachineName, MaxLength = 96 };
        _hostPort = new NumericUpDown { Value = _owner.NodeHost?.Port ?? 45777, Minimum = 1024, Maximum = 65535, Increment = 1, FormatString = "0" };
        _hostDiscoverable = new CheckBox { Content = "Allow LAN discovery · name and address only", IsChecked = _owner.NodeHost is null || _owner.NodeDiscoverable };
        var addresses = new ComboBox { ItemsSource = NodeDiscovery.Addresses().Select(a => a.ToString()).ToArray(), SelectedIndex = 0, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        var endpoint = Ui.Text("",18,StudioColors.Accent,true);
        var secret = new TextBox { IsReadOnly = true, PasswordChar = '●', PlaceholderText = "Start hosting to create a pairing code" };
        var info = Ui.Help(""); var discovery = Ui.Help("");
        var start = Ui.Button("Start hosting",() => { },"primary"); var stop = Ui.Button("Stop hosting",() => { });
        var rename = Ui.Button("Apply name",() => { });
        var copyCode = Ui.Button("Copy pairing code",() => { }); var copyInvitation = Ui.Button("Copy invitation",() => { });
        void RefreshStatus()
        {
            var host = _owner.NodeHost;
            endpoint.Text = host is null ? "Hosting is off" : $"{addresses.SelectedItem}:{host.Port}";
            info.Text = host is null ? "Local playback works independently. Start hosting to accept a controller." :
                $"{_owner.NodeHostName} · TLS · " + (host.ControllerConnected ? "controller connected" : "waiting for a controller");
            discovery.Text = _owner.NodeDiscoveryError is { } error ? "Discovery unavailable · manual pairing works. " + error :
                _owner.NodeDiscoverable ? "Discoverable on this LAN · UDP 45778" : "LAN discovery is off · manual pairing is available";
        }
        void Refresh()
        {
            var host = _owner.NodeHost;
            start.IsEnabled = host is null; stop.IsEnabled = rename.IsEnabled = copyCode.IsEnabled = copyInvitation.IsEnabled = host is not null;
            _hostPort.IsEnabled = host is null;
            secret.Text = host?.Invitation(addresses.SelectedItem as string ?? "127.0.0.1").PairingCode;
            RefreshStatus();
        }
        start.Click += (_,_) => {
            try { _owner.StartNodeHost(_hostName.Text ?? "",(int)(_hostPort.Value ?? 45777),discoverable:_hostDiscoverable.IsChecked == true); HostNotice(""); Refresh(); }
            catch (Exception error) { HostNotice("Could not start hosting: " + error.Message); }
        };
        stop.Click += async (_,_) => { stop.IsEnabled = false; await _owner.StopNodeHost(); Refresh(); };
        rename.Click += (_,_) => {
            try { _owner.RenameNode(_hostName.Text ?? ""); HostNotice("Instance name updated"); Refresh(); }
            catch (ArgumentException error) { HostNotice(error.Message); }
        };
        _hostDiscoverable.IsCheckedChanged += async (_,_) => {
            if (_owner.NodeHost is null) return;
            _hostDiscoverable.IsEnabled = false;
            try { await _owner.SetNodeDiscovery(_hostDiscoverable.IsChecked == true); Refresh(); }
            finally { _hostDiscoverable.IsEnabled = true; }
        };
        async Task Copy(bool full)
        {
            try
            {
                if (_owner.NodeHost is not { } host || Clipboard is not { } clipboard) return;
                var invitation = host.Invitation(addresses.SelectedItem as string ?? "127.0.0.1");
                await clipboard.SetTextAsync(full ? invitation.ToString() : invitation.PairingCode);
                HostNotice("Pairing details copied · share only with your control laptop");
            }
            catch (Exception error) { HostNotice("Clipboard unavailable: " + error.Message); }
        }
        copyCode.Click += async (_,_) => await Copy(false); copyInvitation.Click += async (_,_) => await Copy(true);
        addresses.SelectionChanged += (_,_) => Refresh();
        _timer.Tick += (_,_) => RefreshStatus(); Refresh(); HostNotice("");
        var screens = new ComboBox { ItemsSource = _owner.OutputDisplays(), SelectedIndex = 0, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        var fullscreen = new CheckBox { Content = "Fullscreen", IsChecked = true };
        var allowDeployment=new CheckBox { Name="AllowNodeDeployment",Content="Allow session deployment from the paired controller",IsChecked=_owner.AllowNodeDeployment,MinHeight=40 };
        var allowMonitor=new CheckBox { Name="AllowNodeMonitor",Content="Allow output preview images for the paired controller",IsChecked=_owner.AllowNodeMonitor,MinHeight=40 };
        allowMonitor.IsCheckedChanged+=(_,_)=>_owner.AllowNodeMonitor=allowMonitor.IsChecked==true;
        _timer.Tick+=(_,_)=>allowMonitor.IsChecked=_owner.AllowNodeMonitor;
        allowDeployment.IsCheckedChanged+=(_,_)=>_owner.AllowNodeDeployment=allowDeployment.IsChecked==true;
        _timer.Tick+=(_,_)=>allowDeployment.IsChecked=_owner.AllowNodeDeployment;
        return Ui.Stack(Ui.Text("This render node",22,bold:true),
            Ui.Help("Load a session and its media on this computer. One controller can connect at a time."),
            Ui.Card(Ui.Stack(Ui.Columns("*,140",Ui.Field("INSTANCE NAME",_hostName),Ui.Field("TCP PORT",_hostPort)),
                Ui.Row(start,stop,rename),_hostDiscoverable,allowMonitor,
                Ui.Help("Preview: separate pinned read-only connection, one output at a time, up to 320 × 180 at 2 fps. Output/decoder status is included with control replies. Permission is runtime-only and resets when hosting stops."),allowDeployment,
                Ui.Help("Receive and validate while output continues. Explicit remote activation replaces this set and stops clips; a local backup keeps its previous settings. Media stays cached. Limit: 2 GiB per package."),
                Ui.Help("Cache and prior-set backups: "+_owner.NodeDeploymentCache),info,discovery,_hostNotice),12),
            Ui.Card(Ui.Stack(Ui.Text("CONNECT FROM YOUR CONTROL LAPTOP",11,StudioColors.Muted,true),endpoint,
                Ui.Field("NETWORK INTERFACE",Ui.Columns("*,Auto",addresses,Ui.Button("Refresh addresses",() => {
                    addresses.ItemsSource = NodeDiscovery.Addresses().Select(a => a.ToString()).ToArray(); addresses.SelectedIndex = 0; Refresh(); }))),
                secret,Ui.Row(copyCode,copyInvitation),
                Ui.Help("Choose the LAN address shared with your control laptop. The pairing code contains a private access key and certificate pin. Stopping hosting revokes it.")),12),
            Ui.Card(Ui.Stack(Ui.Text("LOCAL OUTPUT",11,StudioColors.Muted,true),Ui.Button("Output profiles & mapping…",_owner.OpenOutputMapping),screens,
                Ui.Columns("*,Auto,Auto",fullscreen,Ui.Button("Refresh displays",() => { screens.ItemsSource = _owner.OutputDisplays(); screens.SelectedIndex = 0; }),
                    Ui.Button("Show output",() => _owner.ShowOutputOn(screens.SelectedIndex,fullscreen.IsChecked == true))),
                Ui.Help("Output uses the display’s pixel size. Video decode quality is set separately in the Set tab.")),12));
    }
}
