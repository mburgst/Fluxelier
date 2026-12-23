using System.ComponentModel;
using System.Security.Principal;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private Window? _virtualCameraWindow;
    private bool _changingVirtualCamera;
    private string? _virtualCameraMessage;

    private void OpenVirtualCamera()
    {
        if (_virtualCameraWindow is not null) { _virtualCameraWindow.Activate(); return; }
        SecurityIdentifier? sid = null;
        if (VirtualCameraRegistration.Supported && File.Exists(VirtualCameraRegistration.BundledComponent))
        {
            using var identity = WindowsIdentity.GetCurrent();
            sid = identity.User;
        }
        var status = Ui.Text("", 13, StudioColors.Text);
        status.TextWrapping = TextWrapping.Wrap;
        var details = Ui.Text("Shares Program at 720p · 30 fps. In Teams, select the Fluxelier camera and choose your microphone separately.",
            12, StudioColors.Muted);
        details.TextWrapping = TextWrapping.Wrap;
        var start = Ui.Button("Start camera", () => _ = ChangeVirtualCameraAsync(sid!, start: true), "primary");
        var stop = Ui.Button("Stop camera", () => _ = ChangeVirtualCameraAsync(sid!, stop: true));
        var remove = Ui.Button("Remove registration", () => _ = ChangeVirtualCameraAsync(sid!));
        var installed = false;
        var current = false;
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { start, stop, remove } };
        poll.Tick += (_, _) => Refresh();
        var window = new Window
        {
            Title = "Fluxelier · Virtual camera", Width = 530, MinWidth = 480, SizeToContent = SizeToContent.Height,
            Background = Ui.Brush(StudioColors.Background), WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var close = Ui.Button("Close", window.Close);
        close.IsCancel = true;
        window.Content = new Border { Padding = new Thickness(16), Child = Ui.Stack(
            Ui.Card(Ui.Stack(details, status, actions), 12), Ui.DialogFooter(close)) };
        window.Opened += (_, _) => { Refresh(); poll.Start(); };
        window.Closed += (_, _) => { poll.Stop(); _virtualCameraWindow = null; };
        _virtualCameraWindow = window;
        window.ShowTool(this);

        void Refresh()
        {
            if (VirtualCameraRegistration.Supported && sid is not null && !_changingVirtualCamera)
            {
                installed = VirtualCameraRegistration.IsRegistered(sid);
                current = installed && VirtualCameraRegistration.IsRegistered(sid, currentComponent: true);
            }
            var output = _preview.ProgramVirtualCamera;
            var running = output is { Completion.IsCompleted: false };
            start.IsEnabled = sid is not null && !_changingVirtualCamera && !running;
            start.Content = current ? "Start camera" : "Set up and start…";
            stop.IsEnabled = !_changingVirtualCamera && running;
            remove.IsEnabled = !_changingVirtualCamera && installed && !running;
            status.Text = !VirtualCameraRegistration.Supported ? "Requires Windows 11 x64."
                : sid is null ? "The Fluxelier camera component is missing."
                : _virtualCameraMessage ?? output?.Status ?? (current ? "Camera stopped."
                    : "Windows asks for administrator approval to register or update the bundled camera component.");
        }
    }

    private async Task ChangeVirtualCameraAsync(SecurityIdentifier sid, bool start = false, bool stop = false)
    {
        if (!VirtualCameraRegistration.Supported || _changingVirtualCamera || _closing) return;
        _changingVirtualCamera = true;
        _virtualCameraMessage = null;
        try
        {
            if (start)
            {
                if (_preview.ProgramVirtualCamera is { Completion.IsCompleted: false }) return;
                if (!VirtualCameraRegistration.IsRegistered(sid, currentComponent: true))
                {
                    _virtualCameraMessage = "Waiting for Windows camera setup…";
                    await VirtualCameraRegistration.ConfigureAsync(sid, install: true);
                    if (!VirtualCameraRegistration.IsRegistered(sid, currentComponent: true))
                        throw new InvalidOperationException("Windows camera registration was not found after setup.");
                }
                if (_closing) return;
                var output = new VirtualCameraOutput(sid, _engine.Project.Blackout);
                _preview.ProgramVirtualCamera = output;
                _preview.RequestLiveFrame();
                _virtualCameraMessage = null;
                await output.Ready;
                if (!_closing) SetStatus(output.Status);
            }
            else if (stop && _preview.ProgramVirtualCamera is { } output)
            {
                _virtualCameraMessage = "Stopping camera…";
                await output.StopAsync();
                _preview.ProgramVirtualCamera = null;
                if (!_closing) _preview.RequestLiveFrame();
                _virtualCameraMessage = "Camera stopped.";
            }
            else if (!stop && _preview.ProgramVirtualCamera is not { Completion.IsCompleted: false })
            {
                using var reservation = VirtualCameraOutput.ReservePublisher(VirtualCameraRegistration.ClassId(sid));
                _virtualCameraMessage = "Waiting for Windows to remove the registration…";
                await VirtualCameraRegistration.ConfigureAsync(sid, install: false);
                _preview.ProgramVirtualCamera = null;
                _virtualCameraMessage = "Camera registration removed.";
            }
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or IOException or UnauthorizedAccessException)
        {
            _virtualCameraMessage = error.Message;
            if (!_closing) SetStatus(error.Message);
        }
        finally { _changingVirtualCamera = false; }
    }

    private void CloseVirtualCamera()
    {
        _virtualCameraWindow?.Close();
        var output = _preview.ProgramVirtualCamera;
        _preview.ProgramVirtualCamera = null;
        output?.StopAsync().GetAwaiter().GetResult();
    }
}
