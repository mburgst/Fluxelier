using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private static readonly TimeSpan UnattendedRetry = TimeSpan.FromSeconds(5), UnattendedPatience = TimeSpan.FromMinutes(10);
    private UnattendedWindow? _unattendedWindow;
    private readonly List<OutputPlacement> _missingOutputs = [];
    private bool _runningUnattended;

    internal UnattendedSettings Unattended => _settings.Unattended;
    internal string? SavedSetPath => _projectPath;
    internal void SaveUnattended() => SaveSettings();

    private void OpenUnattendedStart()
    {
        if (_unattendedWindow is not null) { _unattendedWindow.Activate(); return; }
        var window = new UnattendedWindow(this, new StartupEntry());
        _unattendedWindow = window;
        AttachBlackoutShortcut(window);
        window.Closed += (_, _) => _unattendedWindow = null;
        window.ShowTool(this);
    }

    private static ScreenPlace PlaceOf(Screen screen) => new(screen.DisplayName, screen.Bounds.X, screen.Bounds.Y, screen.Bounds.Width, screen.Bounds.Height);

    /// <summary>The output windows that are open now, and the screens they are on.</summary>
    internal List<OutputPlacement> ReadOutputPlacements()
    {
        var screens = Screens.All;
        var placements = new List<OutputPlacement>();
        foreach (var (window, surface) in OpenOutputs())
        {
            var screen = Screens.ScreenFromWindow(window) ?? Screens.Primary ?? screens[0];
            placements.Add(new()
            {
                Profile = surface.OutputProfileId, Feed = IsPresentationSet && surface.OutputProfileId is null ? surface.ActivePlaylistFeed : null,
                Screen = PlaceOf(screen), Index = Math.Max(0, screens.ToList().FindIndex(candidate => PlaceOf(candidate) == PlaceOf(screen))),
                FullScreen = window.WindowState == WindowState.FullScreen
            });
        }
        return placements;
    }

    internal string DescribeOutput(OutputPlacement output)
    {
        var name = output.Profile is { } profile ? _engine.Project.Outputs.Profiles.FirstOrDefault(p => p.Id == profile)?.Name ?? "Output profile"
            : output.Feed is { } feed ? _engine.Find(feed)?.Name ?? "Feed" : "Program";
        return $"{name} → {(string.IsNullOrEmpty(output.Screen.Name) ? $"screen {output.Index + 1}" : output.Screen.Name)} · {output.Screen.Width} × {output.Screen.Height}" +
            (output.FullScreen ? " · full screen" : "");
    }

    /// <summary>False if the screen is not connected. Outputs that the set no longer contains are left out without a second attempt.</summary>
    private bool PlaceOutput(OutputPlacement output)
    {
        if (output.FindScreen(Screens.All.Select(PlaceOf).ToArray()) is not { } index) return false;
        Window? window;
        if (output.Profile is { } id)
        {
            if (!_engine.Project.Outputs.Enabled || _engine.Project.Outputs.Profiles.FirstOrDefault(p => p.Id == id) is not { } profile) return true;
            window = ProfileWindow(profile);
        }
        else if (output.Feed is { } feedId)
        {
            if (!IsPresentationSet || _engine.Find(feedId) is not { } feed) return true;
            window = FeedWindow(feed);
        }
        else
        {
            OpenOutput();
            window = _outputWindow;
        }
        if (window is null) return true;
        var area = Screens.All[index].WorkingArea;
        window.WindowState = WindowState.Normal;
        window.Position = new PixelPoint(area.X + 24, area.Y + 24);
        if (output.FullScreen) window.WindowState = WindowState.FullScreen;
        return true;
    }

    /// <summary>A television that is switched on later gets its picture then.</summary>
    private void PlaceMissingOutputs()
    {
        if (_missingOutputs.Count > 0 && _missingOutputs.RemoveAll(PlaceOutput) > 0) SetStatus("Screen connected · output opened");
    }

    private async Task BeginUnattendedStart()
    {
        var plan = _settings.Unattended;
        var countdown = new UnattendedCountdown(plan, SetName(plan.SetPath!));
        if (await countdown.ShowToolDialog<bool>(this)) await RunUnattended();
        else SetStatus("Unattended start cancelled · nothing was opened");
    }

    /// <summary>Everything an operator would do at the beginning of the evening. A second start waits for nothing and changes nothing.</summary>
    internal async Task<bool> RunUnattended()
    {
        var plan = _settings.Unattended;
        if (_runningUnattended || _closing || plan.SetPath is not { } path) return false;
        _runningUnattended = true;
        try
        {
            if (!await WaitForSet(path)) { SetStatus("Unattended start · not found · " + path); return false; }
            _engine.SetPerformanceLocked(false);
            if (!await OpenSessionPath(path, PackageCacheDirectory)) return false;
            _missingOutputs.Clear();
            _missingOutputs.AddRange(plan.Outputs.Where(output => !PlaceOutput(output)));
            await StartUnattendedPlayback(plan.Playback);
            if (plan.LockEdits) _engine.SetPerformanceLocked(true);
            SetStatus($"Unattended start · {SetName(path)} is running" + (_missingOutputs.Count switch
            {
                0 => "", 1 => " · 1 screen is not connected", var count => $" · {count} screens are not connected"
            }));
            if (plan.Remote) await StartRemoteWhenConnected();
            return true;
        }
        catch (Exception error)
        {
            ShowError(error);
            return false;
        }
        finally { _runningUnattended = false; }
    }

    /// <summary>A network drive is often connected only some time after the sign-in.</summary>
    private async Task<bool> WaitForSet(string path)
    {
        var end = _clock.Elapsed + UnattendedPatience;
        while (!await Task.Run(() => File.Exists(path)))
        {
            if (_closing || _clock.Elapsed > end) return false;
            SetStatus("Unattended start · waiting for " + path);
            await Task.Delay(UnattendedRetry);
        }
        return !_closing;
    }

    private async Task StartUnattendedPlayback(UnattendedPlayback playback)
    {
        switch (playback)
        {
            case UnattendedPlayback.Feeds when IsPresentationSet:
                foreach (var feed in _engine.Project.Layers.ToArray()) if (_engine.CanPlayPlaylist(feed.Id)) _engine.StartPlaylist(feed.Id);
                break;
            case UnattendedPlayback.Autopilot when !IsPresentationSet: _engine.SetAutopilotRunning(true); break;
            case UnattendedPlayback.FirstColumn when !IsPresentationSet: _engine.LaunchColumn(0); break;
            case UnattendedPlayback.FirstCue when !IsPresentationSet && _engine.Project.Show.Cues.FirstOrDefault() is { } cue:
                _engine.SelectCue(cue.Id);
                PrepareLiveCue();
                for (var end = _clock.Elapsed + TimeSpan.FromSeconds(30); _clock.Elapsed < end && !_closing; await Task.Delay(100))
                    if (CuePreparation.ReadyForSelection(_engine, _media, cue.Id) is not null) { GoLiveCue(); return; }
                SetStatus("Unattended start · the first cue could not be prepared");
                break;
        }
    }

    private async Task StartRemoteWhenConnected()
    {
        for (var end = _clock.Elapsed + UnattendedPatience; !_closing && _clock.Elapsed < end; await Task.Delay(UnattendedRetry))
            if (PreferredRemoteAddress(RemoteControlHost.LocalAddresses(), _settings.Remote.Address) is { } address)
            {
                if (StartRemote(address, _settings.Remote.Port) is { } error) SetStatus(error);
                return;
            }
    }
}

/// <summary>The time in which somebody at the computer can keep it for themselves.</summary>
internal sealed class UnattendedCountdown : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _left;

    internal UnattendedCountdown(UnattendedSettings plan, string set)
    {
        Title = Program.ProductName;
        Width = 480; SizeToContent = SizeToContent.Height; CanResize = false; Topmost = true;
        _left = plan.DelaySeconds;
        var time = Ui.Text("", 22, bold: true);
        void Show() => time.Text = $"Starting in {_left} s";
        Show();
        var start = Ui.Button("Start now", () => Close(true), "primary");
        start.IsDefault = true;
        var cancel = Ui.Button("Cancel", () => Close(false));
        cancel.IsCancel = true;
        AutomationProperties.SetLiveSetting(time, AutomationLiveSetting.Polite);
        Content = new Border
        {
            Padding = new Thickness(20, 16),
            Child = Ui.Stack(time, Ui.Help($"“{set}” opens and plays without an operator. Change this under Unattended start in the application menu."), Ui.DialogFooter(cancel, start))
        };
        _timer.Tick += (_, _) => { if (--_left <= 0) Close(true); else Show(); };
        Opened += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }
}

internal sealed class UnattendedWindow : Window
{
    private static readonly (string Name, UnattendedPlayback Value)[] Starts =
        [("Only open the set", UnattendedPlayback.None), ("Play all feeds", UnattendedPlayback.Feeds), ("Autopilot", UnattendedPlayback.Autopilot),
            ("Launch column 1", UnattendedPlayback.FirstColumn), ("Go to the first cue", UnattendedPlayback.FirstCue)];
    private readonly MainWindow _host;
    private readonly StartupEntry _entry;
    private readonly CheckBox _enabled = new() { Content = "Start this set by itself whenever Fluxelier starts", MinHeight = 36 };
    private readonly CheckBox _windows = new() { Content = "Start Fluxelier when I sign in to Windows", MinHeight = 36 };
    private readonly CheckBox _lock = new() { Content = "Lock edits", MinHeight = 36 };
    private readonly CheckBox _remote = new() { Content = "Turn on the phone remote control", MinHeight = 36 };
    private readonly ComboBox _start = new() { MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown _delay = new() { Minimum = UnattendedSettings.MinimumDelay, Maximum = UnattendedSettings.MaximumDelay, Increment = 5, FormatString = "0", MinHeight = 40 };
    private readonly TextBlock _set = Ui.Text("", 13), _outputs = Ui.Help(""), _notice = Ui.Help("");
    private readonly Button _run;
    private bool _refreshing;

    internal CheckBox EnabledBox => _enabled;
    internal ComboBox StartChoice => _start;
    internal Button RunButton => _run;
    internal string? Outputs => _outputs.Text;

    internal UnattendedWindow(MainWindow host, StartupEntry entry)
    {
        _host = host;
        _entry = entry;
        Title = $"{Program.ProductName} · Unattended start";
        Width = 640; SizeToContent = SizeToContent.Height; CanResize = false;
        AutomationProperties.SetName(_start, "What starts after opening the set");
        AutomationProperties.SetName(_delay, "Seconds to cancel the start");
        _start.ItemsSource = Starts.Select(start => start.Name).ToArray();
        var useSet = Ui.Button("Use the open set", UseSet);
        var useOutputs = Ui.Button("Remember open outputs", UseOutputs);
        var forget = Ui.Button("Forget", () => Change(plan => plan.Outputs = []));
        _run = Ui.Button("Try it now", () => _ = TryNow(), "primary");
        foreach (var button in new[] { useSet, useOutputs, forget, _run }) button.MinHeight = 40;
        ToolTip.SetTip(useOutputs, "Open the outputs, move them to their screens and make them full screen first.");
        _enabled.IsCheckedChanged += (_, _) => Change(plan => plan.Enabled = _enabled.IsChecked == true);
        _lock.IsCheckedChanged += (_, _) => Change(plan => plan.LockEdits = _lock.IsChecked == true);
        _remote.IsCheckedChanged += (_, _) => Change(plan => plan.Remote = _remote.IsChecked == true);
        _start.SelectionChanged += (_, _) => { if (_start.SelectedIndex >= 0) Change(plan => plan.Playback = Starts[_start.SelectedIndex].Value); };
        _delay.ValueChanged += (_, _) => { if (_delay.Value is { } seconds) Change(plan => plan.DelaySeconds = (int)seconds); };
        _windows.IsCheckedChanged += (_, _) => SetWindowsStart();
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        Content = new Border
        {
            Padding = new Thickness(20, 16),
            Child = Ui.Stack(Ui.Text("Unattended start", 22, bold: true),
                Ui.Help("For screens that run without an operator: Fluxelier opens a set, puts the outputs on their screens and plays."),
                Ui.Card(Ui.Stack(Ui.Text("1 · Set", 12, StudioColors.Muted, true), Ui.Columns("*,Auto", _set, useSet)), 12),
                Ui.Card(Ui.Stack(Ui.Text("2 · Outputs", 12, StudioColors.Muted, true), _outputs, Ui.Row(useOutputs, forget)), 12),
                Ui.Card(Ui.Stack(Ui.Text("3 · Then", 12, StudioColors.Muted, true), Ui.Columns("*,150", Ui.Field("Play", _start), Ui.Field("Time to cancel (s)", _delay)),
                    Ui.Row(_lock, _remote)), 12),
                _enabled, _windows, _notice, Ui.DialogFooter(_run, close))
        };
        Refresh();
    }

    private void Change(Action<UnattendedSettings> edit)
    {
        if (_refreshing) return;
        edit(_host.Unattended);
        _host.SaveUnattended();
        Refresh();
    }

    private void UseSet()
    {
        if (_host.SavedSetPath is not { } path) { _notice.Text = "Save the set first. It is opened from its file."; return; }
        Change(plan =>
        {
            plan.SetPath = path;
            plan.Playback = _host.IsPresentationSet ? UnattendedPlayback.Feeds : plan.Playback == UnattendedPlayback.Feeds ? UnattendedPlayback.Autopilot : plan.Playback;
        });
    }

    private void UseOutputs()
    {
        var outputs = _host.ReadOutputPlacements();
        if (outputs.Count == 0) { _notice.Text = "No output is open. Open it, move it to its screen and press F11 for full screen."; return; }
        Change(plan => plan.Outputs = outputs);
        _notice.Text = outputs.All(output => output.FullScreen) ? "" : "Not every output is full screen. Press F11 in its window and remember the outputs again.";
    }

    private void SetWindowsStart()
    {
        if (_refreshing) return;
        try { _entry.Set(_windows.IsChecked == true); }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or System.Security.SecurityException) { _notice.Text = "Windows refused the entry · " + error.Message; }
        Refresh();
    }

    private async Task TryNow()
    {
        _run.IsEnabled = false;
        try { _notice.Text = await _host.RunUnattended() ? "Running. From now on this happens by itself if the box above is checked." : "The set was not opened. The status line of the main window tells why."; }
        finally { Refresh(); }
    }

    private void Refresh()
    {
        _refreshing = true;
        var plan = _host.Unattended;
        _set.Text = plan.SetPath is { } path ? Path.GetFileName(path) : "No set chosen";
        ToolTip.SetTip(_set, plan.SetPath);
        _outputs.Text = plan.Outputs.Count == 0 ? "None. The outputs stay closed." : string.Join("\n", plan.Outputs.Select(_host.DescribeOutput));
        _start.SelectedIndex = Array.FindIndex(Starts, start => start.Value == plan.Playback);
        _delay.Value = plan.DelaySeconds;
        _lock.IsChecked = plan.LockEdits;
        _remote.IsChecked = plan.Remote;
        _enabled.IsChecked = plan.Enabled;
        _enabled.IsEnabled = _run.IsEnabled = plan.SetPath is not null;
        _windows.IsChecked = _entry.Enabled;
        if (plan.Remote && _host.RemoteChoices.Key is null) _notice.Text = "Phones need a new code after every start. To avoid that, choose “Keep this code” in the remote control window.";
        _refreshing = false;
    }
}
