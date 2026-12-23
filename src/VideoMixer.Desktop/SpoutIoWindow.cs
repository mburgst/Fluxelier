using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private SpoutIoWindow? _spoutWindow;
    private Task? _stoppingSpoutOutput;

    private Button LiveInputsMenu()
    {
        var camera = new MenuItem { Header = "Windows video input…" };
        camera.Click += async (_, _) => await AddLiveInput();
        var spout = new MenuItem { Header = "Spout I/O…" };
        spout.Click += (_, _) => OpenSpoutIo();
        var virtualCamera = new MenuItem { Header = "Virtual camera output…" };
        virtualCamera.Click += (_, _) => OpenVirtualCamera();
        var menu = new MenuFlyout { Items = { camera, spout, virtualCamera } };
        menu.Opening += (_, _) => camera.IsEnabled = !_engine.PerformanceLocked;
        return new Button { Content = "Live inputs…", Flyout = menu };
    }

    private void OpenSpoutIo()
    {
        if (_spoutWindow is not null) { _spoutWindow.Activate(); return; }
        var window = new SpoutIoWindow(this);
        _spoutWindow = window;
        window.Closed += (_, _) => _spoutWindow = null;
        window.ShowTool(this);
    }

    internal bool SpoutCanPlace => !_closing && !_engine.PerformanceLocked && !IsPresentationSet && _engine.Find(_selectedLayer) is not null;
    internal string? SpoutOutputName => _preview.ProgramSpoutOutput?.Name;
    internal string SpoutOutputStatus => _preview.ProgramSpoutOutput?.Status ??
        (_stoppingSpoutOutput is not null ? "Stopping Spout output…" : "Spout output stopped.");
    internal bool SpoutCanSend => !_closing && SpoutNative.Available && _preview.ProgramSpoutOutput is null &&
        _stoppingSpoutOutput is null;

    internal string? PlaceSpoutClip(string sender)
    {
        if (!SpoutCanPlace || _engine.Find(_selectedLayer) is not { } layer)
            return "Unlock edits and select a slot in a VJ set.";
        if (!SpoutSenderName.IsValid(sender) || sender == SpoutOutputName)
            return "Choose an external Spout sender.";
        var slot = _selectedSlot;
        var result = _engine.InsertClips(layer.Id, slot, [new ClipDefinition
        {
            Kind = SourceKind.Spout, Name = sender, Source = sender, PadColor = 37
        }]);
        if (!result.Success) return result.Error;
        SelectPlaced(layer.Id, slot, result.ClipIds);
        SetStatus($"Placed {sender} · launch the clip to receive Spout.");
        return null;
    }

    internal string? StartSpoutOutput(string name, int height)
    {
        if (!SpoutCanSend || !SpoutSenderName.IsValid(name)) return "Enter an available Spout sender name.";
        if (_engine.Project.Layers.Any(layer => layer.ActiveClip is { Kind: SourceKind.Spout } clip && clip.Source == name))
            return "Choose a name different from any running Spout input.";
        var output = new SpoutOutput(name, height);
        output.SetBlackout(_engine.Project.Blackout);
        _media.SetSpoutOutputName(name);
        _preview.ProgramSpoutOutput = output;
        _preview.RequestLiveFrame();
        return null;
    }

    internal async Task StopSpoutOutputAsync()
    {
        if (_preview.ProgramSpoutOutput is { } output)
        {
            _preview.ProgramSpoutOutput = null;
            _stoppingSpoutOutput = output.StopAsync();
            try { await _stoppingSpoutOutput; }
            finally
            {
                _stoppingSpoutOutput = null;
                _media.SetSpoutOutputName(null);
                if (!_closing) _preview.RequestLiveFrame();
            }
        }
        else if (_stoppingSpoutOutput is { } stopping) await stopping;
    }

    private void CloseSpout()
    {
        _spoutWindow?.Close();
        var output = _preview.ProgramSpoutOutput;
        _preview.ProgramSpoutOutput = null;
        (output?.StopAsync() ?? _stoppingSpoutOutput)?.GetAwaiter().GetResult();
    }
}

internal sealed class SpoutIoWindow : Window
{
    private readonly MainWindow _host;
    private readonly ComboBox _senders = new() { MinHeight = 38, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _input = new() { PlaceholderText = "Exact sender name", MaxLength = 255, MinHeight = 38 };
    private readonly TextBox _output = new() { Text = "Fluxelier Program", MaxLength = 255, MinHeight = 38 };
    private readonly ComboBox _size = new() { ItemsSource = new[] { "720p", "1080p" }, SelectedIndex = 0, MinHeight = 38 };
    private readonly TextBlock _inputStatus = Ui.Text("Launch a placed clip to receive its signal.", 12, StudioColors.Muted);
    private readonly TextBlock _outputStatus = Ui.Text("", 12, StudioColors.Muted);
    private readonly TextBlock _outputFeedback = Ui.Text("", 12, StudioColors.Pending);
    private readonly Button _add, _start, _stop, _refresh;
    private bool _refreshing, _closed;

    internal SpoutIoWindow(MainWindow host)
    {
        _host = host;
        Title = "Fluxelier · Spout I/O";
        Width = 560; Height = 485; MinWidth = 480; MinHeight = 435;
        Background = Ui.Brush(StudioColors.Background);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _inputStatus.TextWrapping = _outputStatus.TextWrapping = _outputFeedback.TextWrapping = TextWrapping.Wrap;
        _senders.SelectionChanged += (_, _) => { if (_senders.SelectedItem is string name) _input.Text = name; };
        _input.TextChanged += (_, _) => RefreshActions();
        _output.TextChanged += (_, _) => { _outputFeedback.Text = ""; RefreshActions(); };
        _refresh = Ui.Button("Refresh", () => _ = RefreshSendersAsync());
        _add = Ui.Button("Place clip", PlaceClip, "primary");
        _start = Ui.Button("Start sending", StartOutput, "primary");
        _stop = Ui.Button("Stop", () => _ = StopOutputAsync());
        var input = Ui.Card(Ui.Stack(Ui.Text("Spout input", 17, StudioColors.Text, true),
            Ui.Columns("*,Auto", _senders, _refresh), Ui.Columns("*,Auto", _input, _add), _inputStatus), 12);
        var output = Ui.Card(Ui.Stack(Ui.Text("Program output", 17, StudioColors.Text, true),
            Ui.Columns("*,Auto", _output, _size), Ui.Row(_start, _stop), _outputStatus, _outputFeedback), 12);
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        var panels = Ui.Stack(input, output);
        panels.Spacing = 12;
        var layout = new Grid { Margin = new Thickness(16), RowDefinitions = new("*,Auto"), RowSpacing = 8 };
        Ui.Place(layout, Ui.InspectorScroll(panels), 0);
        Ui.Place(layout, Ui.DialogFooter(close), 0, 1);
        Content = layout;
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        poll.Tick += (_, _) => RefreshActions();
        Opened += (_, _) => { _input.Focus(); RefreshActions(); poll.Start(); _ = RefreshSendersAsync(); };
        Closed += (_, _) => { _closed = true; poll.Stop(); };
    }

    private async Task RefreshSendersAsync()
    {
        if (_refreshing || !SpoutNative.Available) return;
        _refreshing = true;
        RefreshActions();
        try
        {
            var names = await Task.Run(SpoutNative.ListSenders);
            if (_closed) return;
            var selection = _input.Text;
            var external = names.Where(name => name != _host.SpoutOutputName).ToArray();
            _senders.ItemsSource = external;
            _senders.SelectedItem = external.Contains(selection, StringComparer.Ordinal) ? selection : null;
            _inputStatus.Text = external.Length > 0 ? "Select a sender, place a clip, then launch it from the matrix."
                : "No external sender listed. Enter an exact name to prepare a clip for later.";
        }
        catch (Exception error) when (error is InvalidOperationException or DllNotFoundException or
            BadImageFormatException or EntryPointNotFoundException)
        {
            if (!_closed) _inputStatus.Text = error.Message;
        }
        finally { _refreshing = false; if (!_closed) RefreshActions(); }
    }

    private void PlaceClip()
    {
        var error = _host.PlaceSpoutClip(_input.Text ?? "");
        _inputStatus.Text = error ?? "Clip placed. Launch it from the matrix to receive the sender.";
    }

    private void StartOutput()
    {
        _outputFeedback.Text = _host.StartSpoutOutput(_output.Text ?? "", _size.SelectedIndex == 1 ? 1080 : 720) ?? "";
        RefreshActions();
    }

    private async Task StopOutputAsync()
    {
        await _host.StopSpoutOutputAsync();
        if (!_closed) RefreshActions();
    }

    private void RefreshActions()
    {
        var available = SpoutNative.Available;
        _refresh.IsEnabled = available && !_refreshing;
        _add.IsEnabled = available && _host.SpoutCanPlace && SpoutSenderName.IsValid(_input.Text) && _input.Text != _host.SpoutOutputName;
        _start.IsEnabled = _host.SpoutCanSend && SpoutSenderName.IsValid(_output.Text);
        _stop.IsEnabled = _host.SpoutOutputName is not null;
        _output.IsEnabled = _size.IsEnabled = !_stop.IsEnabled;
        _outputFeedback.IsVisible = !string.IsNullOrEmpty(_outputFeedback.Text);
        _outputStatus.Text = available ? _host.SpoutOutputStatus : "Spout requires Windows x64, SSSE3 and the Spout bridge.";
    }
}
