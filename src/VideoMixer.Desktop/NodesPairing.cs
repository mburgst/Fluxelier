using Avalonia.Controls;
using Avalonia.Layout;
using System.Net;
using VideoMixer.Network;

namespace VideoMixer.Desktop;

internal sealed partial class NodesWindow
{
    private readonly TextBox _address = new() { Name = "NodeAddress", PlaceholderText = "IPv4 address or hostname", MaxLength = 253 };
    private readonly NumericUpDown _port = new() { Value = 45777, Minimum = 1, Maximum = 65535, FormatString = "0", Increment = 1 };
    private readonly ComboBox _discovered = new() { PlaceholderText = "Searching for nearby nodes…", HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 240 };
    private readonly CheckBox _autoDiscover = new() { Content = "Search LAN automatically", IsChecked = Program.SmokeReport is null };
    private readonly TextBlock _discoveryStatus = Ui.Help("Discovery lists names and addresses. Copy a pairing code from the node to connect.");
    private Button? _scanButton;
    private DateTime _nextScan;
    private bool _scanning, _changingDiscovery;
    private readonly Dictionary<(Guid, string, int), (DiscoveredNode Node, DateTime Seen)> _nearby = [];

    private Control BuildPairing()
    {
        _scanButton = Ui.Button("Refresh", () => _ = Scan());
        _discovered.SelectionChanged += (_,_) => {
            if (_changingDiscovery || _discovered.SelectedItem is not DiscoveredNode node) return;
            _changingDiscovery = true;
            try
            {
                if (_address.Text != node.Address || _port.Value != node.Port) _invitation.Text = "";
                _address.Text = node.Address; _port.Value = node.Port;
                ToolTip.SetTip(_discovered,node.ToString());
            }
            finally { _changingDiscovery = false; }
        };
        void ManualAddressChanged()
        {
            if (_changingDiscovery) return;
            if (_discovered.SelectedItem is DiscoveredNode node && _address.Text == node.Address && _port.Value == node.Port) return;
            _discovered.SelectedItem = null; ToolTip.SetTip(_discovered,null);
        }
        _address.PropertyChanged += (_,change) => { if (change.Property == TextBox.TextProperty) ManualAddressChanged(); };
        _port.ValueChanged += (_,_) => ManualAddressChanged();
        _autoDiscover.IsCheckedChanged += (_,_) => { if (_autoDiscover.IsChecked == true) _ = Scan(); };
        return Ui.Stack(Ui.Columns("*,Auto",_discovered,_scanButton),_autoDiscover,_discoveryStatus,
            Ui.Columns("*,140",Ui.Field("NODE ADDRESS · discovered or entered manually",_address),Ui.Field("TCP PORT",_port)),
            Ui.Field("PAIRING CODE · copied from Host & output on the node",_invitation),
            Ui.Columns("*,Auto",Ui.Help("You can also paste a full invitation; it includes the address and port."),_connect));
    }
    internal async Task Scan(IPEndPoint? endpoint = null)
    {
        if (_scanning || _closed) return;
        _scanning = true; _scanButton!.IsEnabled = false;
        try
        {
            var found = await NodeDiscovery.ScanAsync(_stop.Token,endpoint);
            if (_closed) return;
            var now = DateTime.UtcNow;
            foreach (var key in _nearby.Where(p => now - p.Value.Seen > TimeSpan.FromSeconds(15)).Select(p => p.Key).ToArray()) _nearby.Remove(key);
            foreach (var node in found)
            {
                var key = (node.Id,node.Address,node.Port);
                if (_nearby.Count < 64 || _nearby.ContainsKey(key)) _nearby[key] = (node,now);
            }
            var selected = _discovered.SelectedItem as DiscoveredNode;
            var nodes = _nearby.Values.Select(p => p.Node).OrderBy(n => n.Name).ThenBy(n => n.Address).ToArray();
            _changingDiscovery = true;
            try
            {
                _discovered.ItemsSource = nodes;
                _discovered.SelectedItem = nodes.FirstOrDefault(n => n.Id == selected?.Id && n.Address == selected.Address && n.Port == selected.Port);
            }
            finally { _changingDiscovery = false; }
            _discovered.PlaceholderText = nodes.Length == 0 ? "No nodes found · enter an address below" : "Choose a node to fill its address";
            _discoveryStatus.Text = nodes.Length == 0 ? "No reply yet. Check that hosting and LAN discovery are enabled, or enter the node IP manually." :
                $"{nodes.Length} address(es) found · pairing is required · entries expire after 15 seconds without a reply";
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or System.Net.Sockets.SocketException or System.Net.NetworkInformation.NetworkInformationException)
        { _discoveryStatus.Text = "Discovery unavailable. Enter an address manually. " + error.Message; }
        finally { _scanning = false; _nextScan = DateTime.UtcNow.AddSeconds(5); if (!_closed) _scanButton.IsEnabled = true; }
    }
}
