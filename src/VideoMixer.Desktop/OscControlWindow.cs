using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using VideoMixer.Core;
using VideoMixer.Network;

namespace VideoMixer.Desktop;

internal sealed class OscControlWindow : Window
{
    private readonly NumericUpDown _port = new() { Minimum = 1024, Maximum = 65535, Value = 9000, FormatString = "0", MinHeight = 40 };
    private readonly TextBlock _status = Ui.Help("Stopped");
    private readonly Button _toggle;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(20) };
    private LocalOscHost? _host;

    internal OscControlWindow(Action<OscControl> apply)
    {
        Title = "Local OSC control";
        Width = 480; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _toggle = Ui.Button("Start OSC", () => _ = Toggle(), "primary");
        _toggle.MinHeight = 40;
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Stack(Ui.Help("Send OSC from other software on this computer. Closing this window stops the listener."),
                Ui.Columns("*,Auto", Ui.Field("Port", _port), _toggle), _status, Ui.DialogFooter(close))
        };
        _timer.Tick += (_, _) =>
        {
            if (_host is not { } host) return;
            for (var index = 0; index < 32 && host.TryRead(out var command); index++) apply(command);
        };
        Closed += (_, _) => _ = Stop();
    }

    private async Task Toggle()
    {
        if (_host is not null) { await Stop(); return; }
        if (_port.Value is not { } port || port < _port.Minimum || port > _port.Maximum || decimal.Truncate(port) != port)
        {
            _status.Text = "Choose a whole port number from 1024 to 65535.";
            return;
        }
        try
        {
            _host = new((int)port);
            _port.IsEnabled = false;
            _toggle.Content = "Stop OSC";
            _status.Text = $"OSC UDP · 127.0.0.1:{_host.Port}\nOSCQuery · http://127.0.0.1:{_host.Port}/";
            _timer.Start();
        }
        catch (SocketException error) { _status.Text = "Could not listen on this port · " + error.Message; }
    }

    private async Task Stop()
    {
        _timer.Stop();
        var host = _host;
        _host = null;
        if (host is null) return;
        _toggle.IsEnabled = false;
        try { await host.DisposeAsync(); _status.Text = "Stopped"; }
        catch (Exception error) { _status.Text = "OSC ended · " + error.Message; }
        finally
        {
            _port.IsEnabled = _toggle.IsEnabled = true;
            _toggle.Content = "Start OSC";
        }
    }
}

public sealed partial class MainWindow
{
    private OscControlWindow? _oscWindow;

    private void OpenOscControl()
    {
        if (_oscWindow is { } current) { current.Activate(); return; }
        var project = _engine.Project;
        var window = new OscControlWindow(command =>
        {
            if (ReferenceEquals(project, _engine.Project)) ApplyOsc(command);
        });
        void CheckProject(ChangeKind kind)
        {
            if (kind == ChangeKind.Structure && !ReferenceEquals(project, _engine.Project)) window.Close();
        }
        AttachBlackoutShortcut(window);
        _engine.Changed += CheckProject;
        window.Closed += (_, _) => { _engine.Changed -= CheckProject; _oscWindow = null; };
        _oscWindow = window;
        window.ShowTool(this);
    }

    private void ApplyOsc(OscControl command)
    {
        switch (command.Address)
        {
            case "/fluxelier/master":
                _engine.Execute(new(ControlAction.MasterOpacity), command.Value); return;
            case "/fluxelier/blackout":
                if (_engine.Project.Blackout != (command.Value == 1)) _engine.Execute(new(ControlAction.Blackout));
                return;
        }
        if (IsPresentationSet) return;
        switch (command.Address)
        {
            case "/fluxelier/cue/go":
                if (command.Value == 1) GoLiveCue();
                return;
            case "/fluxelier/cue/cancel":
                if (command.Value == 1 && CanCancelLiveCue) _engine.CancelCue();
                return;
            case "/fluxelier/clip/beats":
                TryApplyMidiClipBeatLength((int)command.Value);
                return;
        }
        var parts = command.Address.Split('/');
        if (parts.Length < 4 || !int.TryParse(parts[3],out var index) || index < 1) return;
        if (parts[2] == "macro" && _engine.Project.Performance.Macros.ElementAtOrDefault(index-1) is { } macro)
            _engine.Execute(new(ControlAction.MacroValue, MacroId: macro.Id), command.Value);
        if (parts[2] == "layer" && _engine.Project.Layers.ElementAtOrDefault(index-1) is { } layer)
            _engine.Execute(new(ControlAction.LayerOpacity, layer.Id), command.Value);
    }
}
