using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

internal sealed partial class NodesWindow
{
    private const string InvitationScheme = "vmix://";
    private readonly Control _pairing;
    private readonly TextBox _invitation = new() { Name = "NodeInvitation", PlaceholderText = "Paste the invitation or the pairing code here", PasswordChar = '●', MaxLength = 1024 };
    private readonly TextBox _address = new() { Name = "NodeAddress", PlaceholderText = "Address or computer name", MaxLength = 253 };
    private readonly NumericUpDown _port = new() { Value = 45777, Minimum = 1, Maximum = 65535, FormatString = "0", Increment = 1 };
    private readonly ComboBox _found = new() { Name = "FoundNodes", PlaceholderText = "Searching…", MaxDropDownHeight = 240 };
    private readonly CheckBox _search = new() { Content = "Keep searching this network", IsChecked = Program.SmokeReport is null };
    private readonly Dictionary<(Guid, string, int), (DiscoveredNode Node, DateTime Seen)> _nearby = [];
    private Button _connect = null!;
    private DateTime _nextScan;
    private bool _scanning, _filling;

    private Control BuildPairing()
    {
        _connect = Ui.Button("Connect", () => _ = Connect(), "primary");
        _invitation.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || !_connect.IsEnabled) return;
            e.Handled = true;
            _ = Connect();
        };
        _found.SelectionChanged += (_, _) =>
        {
            if (_filling || _found.SelectedItem is not DiscoveredNode node) return;
            _filling = true;
            try
            {
                if (_address.Text != node.Address || _port.Value != node.Port) _invitation.Text = "";
                _address.Text = node.Address;
                _port.Value = node.Port;
            }
            finally { _filling = false; }
        };
        void AddressTyped()
        {
            if (_filling || _found.SelectedItem is DiscoveredNode node && _address.Text == node.Address && _port.Value == node.Port) return;
            _found.SelectedItem = null;
        }
        _address.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) AddressTyped(); };
        _port.ValueChanged += (_, _) => AddressTyped();
        _search.IsCheckedChanged += (_, _) => { if (_search.IsChecked == true) _ = Scan(); };

        var steps = Ui.Help("On the other computer, open Fluxelier → Nodes → This computer and choose Start. Copy the invitation there and paste it here. It holds the address and the key.");
        var code = Ui.Columns("*,Auto", Ui.Field("Invitation, or pairing code", _invitation), _connect);
        _connect.VerticalAlignment = VerticalAlignment.Bottom;
        var address = Ui.Columns("*,*,130", Ui.Field("Found in this network", _found), Ui.Field("Address", _address), Ui.Field("Port", _port));
        var body = Ui.Stack(Ui.Text("Add a node", 18, bold: true), steps, code,
            Ui.Help("A pairing code needs the address, too. Choose the computer or type it:"), address, _search);
        body.Spacing = 10;
        return Ui.Card(body);
    }

    private void ShowPairing(bool show)
    {
        _pairing.IsVisible = show || _cards.Count == 0;
        if (_pairing.IsVisible && _search.IsChecked == true && IsVisible) _ = Scan();
    }

    private async Task Connect()
    {
        _connect.IsEnabled = false;
        try
        {
            NodeInvitation invitation;
            try
            {
                var text = (_invitation.Text ?? "").Trim();
                invitation = text.StartsWith(InvitationScheme, StringComparison.OrdinalIgnoreCase) ? NodeInvitation.Parse(text)
                    : NodeInvitation.Pair(_address.Text ?? "", (int)(_port.Value ?? 45777), text);
            }
            catch (FormatException error) { Say(error.Message, problem: true); return; }
            if (await Open(invitation)) _invitation.Text = "";
        }
        finally { _connect.IsEnabled = true; }
    }

    /// <summary>Asks the network once which computers offer themselves. The answers hold a name and an address, never a key.</summary>
    internal async Task Scan(IPEndPoint? endpoint = null)
    {
        if (_scanning || _closed) return;
        _scanning = true;
        try
        {
            var answers = await NodeDiscovery.ScanAsync(_stop.Token, endpoint);
            if (_closed) return;
            var now = DateTime.UtcNow;
            foreach (var key in _nearby.Where(entry => now - entry.Value.Seen > TimeSpan.FromSeconds(15)).Select(entry => entry.Key).ToArray()) _nearby.Remove(key);
            foreach (var node in answers)
            {
                var key = (node.Id, node.Address, node.Port);
                if (_nearby.Count < 64 || _nearby.ContainsKey(key)) _nearby[key] = (node, now);
            }
            var selected = _found.SelectedItem as DiscoveredNode;
            var nodes = _nearby.Values.Select(entry => entry.Node).OrderBy(node => node.Name).ThenBy(node => node.Address).ToArray();
            _filling = true;
            try
            {
                _found.ItemsSource = nodes;
                _found.SelectedItem = nodes.FirstOrDefault(node => node.Id == selected?.Id && node.Address == selected.Address && node.Port == selected.Port);
            }
            finally { _filling = false; }
            _found.PlaceholderText = nodes.Length switch { 0 => "None found yet", 1 => "1 computer found", var count => $"{count} computers found" };
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or SocketException or NetworkInformationException)
        {
            _found.PlaceholderText = "The search does not work here";
            ToolTip.SetTip(_found, error.Message);
        }
        finally
        {
            _scanning = false;
            _nextScan = DateTime.UtcNow.AddSeconds(5);
        }
    }
}
