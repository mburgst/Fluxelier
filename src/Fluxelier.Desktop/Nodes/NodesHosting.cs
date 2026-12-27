using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

internal sealed partial class NodesWindow
{
    private readonly TextBox _hostName = new() { Name = "NodeInstanceName", MaxLength = 96 };
    private readonly NumericUpDown _hostPort = new() { Name = "NodePort", Minimum = 1024, Maximum = 65535, Increment = 1, FormatString = "0" };
    private readonly CheckBox _discoverable = new() { Name = "NodeDiscoverable", Content = "Find this computer in the network" };
    private readonly CheckBox _sharePicture = new() { Name = "AllowNodeMonitor", Content = "See a small picture of the output" };
    private readonly CheckBox _takeSets = new() { Name = "AllowNodeDeployment", Content = "Send a set and its media to this computer" };
    private readonly ComboBox _addresses = new() { Name = "NodeAddresses", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _hostState = Ui.Text("", 18, bold: true), _hostInfo = Ui.Help(""), _hostNotice = Ui.Help(""), _endpoint = Ui.Text("", 20, StudioColors.Accent, true), _discovery = Ui.Help("");
    private readonly Border _hostDot = new() { Width = 11, Height = 11, CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center };
    private Button _host = null!;
    private Control _connection = null!, _addressField = null!;
    private bool _showingHost;

    internal void ShowHost(NodeStartupOptions options, string? error = null)
    {
        _tabs.SelectedIndex = 1;
        if (_owner.NodeHost is null)
        {
            _showingHost = true;
            (_hostName.Text, _hostPort.Value, _discoverable.IsChecked) = (options.Name, options.Port, options.Discoverable);
            _showingHost = false;
        }
        ShowHosting();
        HostNotice(error ?? "", problem: true);
    }

    private void HostNotice(string text, bool problem = false)
    {
        _hostNotice.Text = text;
        _hostNotice.Foreground = Ui.Brush(problem ? StudioColors.Danger : StudioColors.Live);
        _hostNotice.IsVisible = text.Length > 0;
    }

    private Control BuildHost()
    {
        (_hostName.Text, _hostPort.Value) = (_owner.NodeHostName ?? Environment.MachineName, _owner.NodeHost?.Port ?? 45777);
        _discoverable.IsChecked = _owner.NodeHost is null || _owner.NodeDiscoverable;
        _host = Ui.Button("Start", () => _ = ToggleHosting(), "primary");
        _host.MinWidth = 110;
        _host.MinHeight = 44;
        _hostName.LostFocus += (_, _) => RenameHost();
        _hostName.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            RenameHost();
            e.Handled = true;
        };
        _discoverable.IsCheckedChanged += (_, _) => { if (!_showingHost) _ = ChangeDiscovery(); };
        _sharePicture.IsCheckedChanged += (_, _) => { if (!_showingHost) _owner.AllowNodeMonitor = _sharePicture.IsChecked == true; };
        _takeSets.IsCheckedChanged += (_, _) => { if (!_showingHost) _owner.AllowNodeDeployment = _takeSets.IsChecked == true; };
        ToolTip.SetTip(_discoverable, "Other copies of Fluxelier see the name and the address, never the key.");
        ToolTip.SetTip(_sharePicture, "At most 320 × 180 and two pictures a second. Turns itself off when hosting stops.");
        ToolTip.SetTip(_takeSets, "Up to 2 GB. The set only opens when the controller says so, and the old one is saved first. Turns itself off when hosting stops.");

        ReadAddresses();
        _addresses.SelectionChanged += (_, _) => ShowHosting();
        var status = Ui.Columns("Auto,*,Auto", _hostDot, Ui.Stack(_hostState, _hostInfo), _host);
        status.ColumnSpacing = 12;
        var self = Ui.Card(Ui.Stack(status, Ui.Columns("*,130", Ui.Field("Name of this computer", _hostName), Ui.Field("Port", _hostPort)), _hostNotice));

        _addressField = Ui.Field("This computer has several addresses. Choose the one in the network of the control laptop.",
            Ui.Columns("*,Auto", _addresses, Ui.Button("Read again", () => { ReadAddresses(); ShowHosting(); })));
        var copy = Ui.Row(Ui.WithIcon(Ui.Button("Copy invitation", () => _ = CopyInvitation(true), "primary"), IconKind.Copy), Ui.Button("Copy pairing code", () => _ = CopyInvitation(false)));
        _connection = Ui.Card(Ui.Stack(Ui.Text("Connect the control laptop", 15, bold: true), _endpoint, _addressField, copy,
            Ui.Help("On the laptop: Nodes → Add a node, and paste it there. The invitation is a key to this computer, so only give it to the person who controls the show. Stop makes it invalid.")));

        var rights = Ui.Card(Ui.Stack(Ui.Text("The controller may also", 15, bold: true), _discoverable, _discovery, _sharePicture, _takeSets));

        var screens = new ComboBox { ItemsSource = _owner.OutputDisplays(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(screens, "Screen");
        screens.DropDownOpened += (_, _) =>
        {
            var selected = screens.SelectedIndex;
            var displays = _owner.OutputDisplays();
            if (screens.ItemsSource is string[] known && known.SequenceEqual(displays)) return;
            screens.ItemsSource = displays;
            screens.SelectedIndex = Math.Clamp(selected, 0, displays.Length - 1);
        };
        var fullscreen = new CheckBox { Content = "Full screen", IsChecked = true };
        var output = Ui.Card(Ui.Stack(Ui.Text("Output of this computer", 15, bold: true),
            Ui.Columns("*,Auto,Auto", screens, fullscreen, Ui.Button("Show output", () => _owner.ShowOutputOn(screens.SelectedIndex, fullscreen.IsChecked == true))),
            Ui.Button("Outputs & mapping…", _owner.OpenOutputMapping)));

        _timer.Tick += (_, _) => { if (_tabs.SelectedIndex == 1) ShowHosting(); };
        var page = Ui.Stack(self, _connection, rights, output);
        (page.Spacing, page.Margin, page.MaxWidth, page.HorizontalAlignment) = (12, new Thickness(0, 12, 0, 0), 820, HorizontalAlignment.Left);
        page.SizeChanged += (_, _) => page.MinWidth = Math.Min(820, (page.Parent as Control)?.Bounds.Width ?? 0);
        ShowHosting();
        HostNotice("");
        return page;
    }

    private string HostAddress => _addresses.SelectedItem as string ?? "127.0.0.1";

    private void ReadAddresses()
    {
        var selected = _addresses.SelectedItem as string;
        var addresses = NodeDiscovery.Addresses().Select(address => address.ToString()).ToArray();
        _addresses.ItemsSource = addresses;
        _addresses.SelectedIndex = Math.Max(0, Array.IndexOf(addresses, selected));
    }

    private void ShowHosting()
    {
        var host = _owner.NodeHost;
        _host.Content = host is null ? "Start" : "Stop";
        _host.Classes.Set("primary", host is null);
        _hostPort.IsEnabled = host is null;
        _hostState.Text = host is null ? "Nobody can control this computer" : host.ControllerConnected ? "A controller is connected" : "Waiting for a controller";
        _hostInfo.Text = host is null ? "Start lets one control laptop play the set that is open here. This computer keeps working by itself, with or without it."
            : "Playback goes on when the controller leaves. Start clips here at any time.";
        _hostDot.Background = Ui.Brush(host is null ? StudioColors.ControlBorder : host.ControllerConnected ? StudioColors.Live : StudioColors.Pending);
        _connection.IsVisible = host is not null;
        _endpoint.Text = host is null ? "" : $"{HostAddress}:{host.Port}";
        // The list always ends with the address that only reaches this computer itself.
        _addressField.IsVisible = _addresses.ItemCount > 2;
        _discovery.Text = _owner.NodeDiscoveryError is { } error ? "The network does not allow the search. The invitation works without it. " + error : "";
        _discovery.IsVisible = !string.IsNullOrEmpty(_discovery.Text);
        _sharePicture.IsEnabled = _takeSets.IsEnabled = host is not null;
        _showingHost = true;
        _sharePicture.IsChecked = _owner.AllowNodeMonitor;
        _takeSets.IsChecked = _owner.AllowNodeDeployment;
        if (host is not null && _discoverable.IsEnabled) _discoverable.IsChecked = _owner.NodeDiscoverable;
        _showingHost = false;
    }

    private async Task ToggleHosting()
    {
        HostNotice("");
        if (_owner.NodeHost is null)
        {
            try { _owner.StartNodeHost(_hostName.Text ?? "", (int)(_hostPort.Value ?? 45777), discoverable: _discoverable.IsChecked == true); }
            catch (Exception error) { HostNotice("It did not start: " + error.Message, problem: true); }
        }
        else
        {
            _host.IsEnabled = false;
            await _owner.StopNodeHost();
            _host.IsEnabled = true;
        }
        if (!_closed) ShowHosting();
    }

    private void RenameHost()
    {
        if (_owner.NodeHost is null || _hostName.Text == _owner.NodeHostName) return;
        try
        {
            _owner.RenameNode(_hostName.Text ?? "");
            HostNotice("");
        }
        catch (ArgumentException error) { HostNotice(error.Message, problem: true); }
    }

    private async Task ChangeDiscovery()
    {
        if (_owner.NodeHost is null) return;
        _discoverable.IsEnabled = false;
        try { await _owner.SetNodeDiscovery(_discoverable.IsChecked == true); }
        finally
        {
            _discoverable.IsEnabled = true;
            if (!_closed) ShowHosting();
        }
    }

    private async Task CopyInvitation(bool complete)
    {
        if (_owner.NodeHost is not { } host || Clipboard is not { } clipboard) return;
        try
        {
            var invitation = host.Invitation(HostAddress);
            await clipboard.SetTextAsync(complete ? invitation.ToString() : invitation.PairingCode);
            HostNotice(complete ? "The invitation is in the clipboard." : "The pairing code is in the clipboard.");
        }
        catch (Exception error) { HostNotice("The clipboard is not available: " + error.Message, problem: true); }
    }
}
