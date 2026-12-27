using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private const int MaximumRemotePictures = 96, PicturesPerTurn = 2;
    private RemoteControlWindow? _remoteWindow;
    private RemoteControlHost? _remote;
    private RemoteSession? _remoteSession;
    private RemoteSet? _remoteSet;
    private IPAddress _remoteAddress = IPAddress.Loopback;
    private byte[] _remoteKey = [];
    private int _remotePhones;
    private long _nextRemoteState;
    // Read by the connections. The images themselves belong to the UI thread.
    private readonly ConcurrentDictionary<Guid, byte[]> _remotePictures = [];
    private readonly Dictionary<Guid, Bitmap> _remotePictureSources = [];

    internal bool RemoteRunning => _remote is not null;
    internal int RemotePhones => _remote?.PhoneCount ?? 0;
    internal IPAddress RemoteAddress => _remoteAddress;
    internal string? RemoteLink => _remote is { } host ? RemoteControlHost.Link(_remoteAddress, host.Port, _remoteKey) : null;
    internal RemoteSettings RemoteChoices => _settings.Remote;
    internal void SaveRemoteChoices() => SaveSettings();

    /// <summary>The network that was used last if it still exists, otherwise the one with a router.</summary>
    internal static IPAddress? PreferredRemoteAddress(IReadOnlyList<IPAddress> addresses, string? last) =>
        addresses.FirstOrDefault(address => address.ToString() == last) ?? addresses.FirstOrDefault();

    private void OpenRemoteControl()
    {
        if (_remoteWindow is not null) { _remoteWindow.Activate(); return; }
        var window = new RemoteControlWindow(this);
        _remoteWindow = window;
        AttachBlackoutShortcut(window);
        window.Closed += (_, _) => _remoteWindow = null;
        window.ShowTool(this);
    }

    /// <summary>Returns a readable reason if it could not start.</summary>
    internal string? StartRemote(IPAddress address, int port)
    {
        if (_remote is not null || _closing) return null;
        var key = _settings.Remote.Key is { } kept ? Convert.FromHexString(kept) : RemoteControlHost.CreateKey();
        byte[] icon;
        using (var file = AssetLoader.Open(new Uri("avares://Fluxelier/Assets/Branding/app-256.png")))
        using (var copy = new MemoryStream())
        {
            file.CopyTo(copy);
            icon = copy.ToArray();
        }
        try { _remote = new(address, port, key, icon) { Picture = id => _remotePictures.GetValueOrDefault(id) }; }
        catch (SocketException error) { return "Phones cannot connect · " + error.Message; }
        (_remoteAddress, _remoteKey, _remoteSet, _remotePhones) = (address, key, null, 0);
        _remoteSession = new(_engine)
        {
            CueReady = () => CuePreparation.ReadyForSelection(_engine, _media, _engine.SelectedCueId) is not null,
            PrepareCue = PrepareLiveCue, GoCue = GoLiveCue, MediaError = _media.ErrorFor
        };
        AppLog.Write("Phone remote control started");
        return null;
    }

    internal async Task StopRemote()
    {
        if (_remote is not { } host) return;
        _remote = null;
        _remoteSession = null;
        _remoteSet = null;
        _remotePictures.Clear();
        _remotePictureSources.Clear();
        await host.DisposeAsync();
        AppLog.Write("Phone remote control stopped");
    }

    /// <summary>Another code locks out every phone that has scanned the old one.</summary>
    internal async Task<string?> RenewRemoteKey()
    {
        var port = _remote?.Port ?? _settings.Remote.Port;
        await StopRemote();
        if (_settings.Remote.Key is not null) _settings.Remote.Key = Convert.ToHexStringLower(RemoteControlHost.CreateKey());
        SaveSettings();
        return StartRemote(_remoteAddress, port);
    }

    internal void KeepRemoteKey(bool keep)
    {
        _settings.Remote.Key = keep ? Convert.ToHexStringLower(_remoteKey.Length > 0 ? _remoteKey : RemoteControlHost.CreateKey()) : null;
        SaveSettings();
    }

    /// <summary>Commands on every tick of the transport timer, the state far less often and only while a phone is there.</summary>
    private void AdvanceRemote()
    {
        if (_remote is not { } host || _remoteSession is not { } session) return;
        for (var count = 0; count < 64 && host.TryRead(out var command); count++) session.Apply(command);
        var phones = host.PhoneCount;
        if (phones != _remotePhones)
        {
            _remotePhones = phones;
            SetStatus(phones == 0 ? "No phone connected" : phones == 1 ? "1 phone connected" : $"{phones} phones connected");
            RefreshVisibleThumbnails();
        }
        if (phones == 0 || _clock.ElapsedMilliseconds < _nextRemoteState) return;
        _nextRemoteState = _clock.ElapsedMilliseconds + 100;
        host.Publish(_remoteSet ??= session.DescribeSet(), session.DescribeLive());
        AddRemotePictures();
    }

    private IEnumerable<ClipDefinition> RemoteClips => _remotePhones == 0 ? []
        : _engine.Project.Layers.SelectMany(layer => layer.Clips).OfType<ClipDefinition>().Take(MaximumRemotePictures);

    private void AddRemotePictures()
    {
        var added = 0;
        foreach (var clip in RemoteClips)
        {
            if (_thumbnails.Get(clip.Id) is not { } poster || _remotePictureSources.GetValueOrDefault(clip.Id) == poster) continue;
            using var file = new MemoryStream();
            poster.Save(file, PngBitmapEncoderOptions.Default);
            _remotePictures[clip.Id] = file.ToArray();
            _remotePictureSources[clip.Id] = poster;
            // The rest follows on the next turns, so the picture on the screens never waits for them.
            if (++added == PicturesPerTurn) return;
        }
    }
}

internal sealed class RemoteControlWindow : Window
{
    private readonly MainWindow _host;
    private readonly ComboBox _address = new() { MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown _port = new() { Minimum = 1024, Maximum = 65535, FormatString = "0", MinHeight = 40 };
    private readonly CheckBox _keep = new() { Content = "Keep this code after a restart", MinHeight = 36 };
    private readonly QrView _qr = new() { Width = 264, Height = 264 };
    private readonly SelectableTextBlock _link = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock _status = Ui.Text("", 13, bold: true), _hint = Ui.Help("");
    private readonly Button _toggle, _copy, _renew;
    private readonly Control _access;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _busy, _refreshing;

    internal Button Toggle => _toggle;
    internal QrView Qr => _qr;
    internal string? Status => _status.Text;

    internal RemoteControlWindow(MainWindow host)
    {
        _host = host;
        Title = $"{Program.ProductName} · Phone remote control";
        Width = 660; SizeToContent = SizeToContent.Height; CanResize = false;
        AutomationProperties.SetName(_qr, "QR code with the link for phones");
        AutomationProperties.SetName(_link, "Link for phones");
        _toggle = Ui.Button("Start", () => _ = ToggleHost(), "primary");
        _copy = Ui.Button("Copy link", () => _ = CopyLink());
        _renew = Ui.Button("New code", () => _ = Renew());
        ToolTip.SetTip(_renew, "Locks out every phone that has scanned the present code");
        ToolTip.SetTip(_keep, "Phones connect again by themselves after a restart. The code is stored in your Windows profile. Otherwise every start has a new one.");
        foreach (var button in new[] { _toggle, _copy, _renew }) button.MinHeight = 40;
        _toggle.MinWidth = 84;
        _keep.IsCheckedChanged += (_, _) => { if (!_refreshing) _host.KeepRemoteKey(_keep.IsChecked == true); };
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        var connection = Ui.Columns("*,130,Auto", Ui.Field("Network", _address), Ui.Field("Port", _port), _toggle);
        _toggle.VerticalAlignment = VerticalAlignment.Bottom;
        var details = Ui.Stack(_status, Ui.Help("1. Connect the phone to the same network.\n2. Scan the code with its camera and open the page."), _link,
            Ui.Row(_copy, _renew), _keep);
        details.Spacing = 10;
        var access = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 16 };
        Ui.Place(access, _qr, 0);
        Ui.Place(access, details, 1);
        _access = access;
        Content = new Border
        {
            Padding = new Thickness(20, 16),
            Child = Ui.Stack(Ui.Text("Phone remote control", 22, bold: true),
                Ui.Help("Clips, faders, cues and feeds in the browser of a phone or tablet. Nothing is installed and nothing leaves your network."),
                connection, _access, _hint, Ui.DialogFooter(close))
        };
        var addresses = RemoteControlHost.LocalAddresses();
        if (Program.SmokeReport is not null) addresses = [IPAddress.Loopback];
        _address.ItemsSource = addresses;
        _address.SelectedItem = _host.RemoteRunning ? addresses.FirstOrDefault(address => address.Equals(_host.RemoteAddress))
            : MainWindow.PreferredRemoteAddress(addresses, _host.RemoteChoices.Address);
        _port.Value = _host.RemoteChoices.Port;
        _timer.Tick += (_, _) => RefreshPhones();
        Opened += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
        Refresh();
    }

    private void Refresh(string? error = null)
    {
        _refreshing = true;
        var running = _host.RemoteRunning;
        _toggle.Content = running ? "Stop" : "Start";
        _toggle.IsEnabled = !_busy && (running || _address.SelectedItem is not null);
        _address.IsEnabled = _port.IsEnabled = !running;
        _access.IsVisible = running;
        _keep.IsChecked = _host.RemoteChoices.Key is not null;
        _link.Text = _host.RemoteLink ?? "";
        _qr.Code = _host.RemoteLink is { } link ? QrCode.Encode(link) : null;
        _hint.Text = error ?? (_address.ItemCount == 0 ? "This computer is not connected to a network."
            : running ? "Whoever has this link can control the show. Use a private network: commands are signed, but the connection is not encrypted. If the page does not open, allow Fluxelier in the Windows firewall for private networks."
            : "Closing this window keeps the remote control running. It ends with Fluxelier.");
        _hint.Foreground = Ui.Brush(error is null ? StudioColors.Muted : StudioColors.Danger);
        _refreshing = false;
        RefreshPhones();
    }

    private void RefreshPhones()
    {
        var phones = _host.RemotePhones;
        _status.Text = phones == 0 ? "Waiting for a phone" : phones == 1 ? "1 phone connected" : $"{phones} phones connected";
        _status.Foreground = Ui.Brush(phones == 0 ? StudioColors.Muted : StudioColors.Live);
    }

    private async Task ToggleHost()
    {
        if (_busy) return;
        _busy = true;
        string? error = null;
        try
        {
            if (_host.RemoteRunning) await _host.StopRemote();
            else if (_address.SelectedItem is IPAddress address && _port.Value is { } port)
            {
                error = _host.StartRemote(address, (int)port);
                if (error is null)
                {
                    (_host.RemoteChoices.Address, _host.RemoteChoices.Port) = (address.ToString(), (int)port);
                    _host.SaveRemoteChoices();
                }
            }
        }
        catch (Exception exception) { error = exception.Message; }
        finally { _busy = false; }
        Refresh(error);
    }

    private async Task Renew()
    {
        if (_busy) return;
        _busy = true;
        string? error;
        try { error = await _host.RenewRemoteKey(); }
        catch (Exception exception) { error = exception.Message; }
        finally { _busy = false; }
        Refresh(error);
    }

    private async Task CopyLink()
    {
        if (_host.RemoteLink is not { } link || Clipboard is null) return;
        await Clipboard.SetTextAsync(link);
        _hint.Text = "Link copied. Send it only to people who may control the show.";
    }
}
