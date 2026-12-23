using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed partial class LiveInputWindow : Window
{
    internal sealed record DeviceChoice(LiveCaptureDevice Device, string Label)
    {
        public override string ToString() => Label;

        public static DeviceChoice[] FromDevices(IReadOnlyList<LiveCaptureDevice> devices) =>
            devices.GroupBy(device => device.Name, StringComparer.OrdinalIgnoreCase)
                .SelectMany(group => group.Select((device, index) => new DeviceChoice(device,
                    group.Count() > 1 ? $"{device.Name} · {index + 1}" : device.Name)))
                .ToArray();
    }

    private readonly MediaPool _media;
    private readonly CameraProfileStore _profileStore;
    private readonly LiveCaptureDevice? _existing;
    private readonly CancellationTokenSource _stop = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Button _refresh;
    private readonly Button _autoMatch;
    private readonly TextBlock _status = Ui.Help("");
    private LiveCaptureLease? _lease;
    private WriteableBitmap? _bitmap;
    private VideoFrame? _shownFrame;
    private long _shownVersion;
    private LiveInputCorrection _shownCorrection;
    private bool _closed;
    private bool _scanning;
    private Task _scan = Task.CompletedTask;
    private Task _retire = Task.CompletedTask;
    private Task _automatic = Task.CompletedTask;
    private Task _profiles = Task.CompletedTask;
    private Task _assignments = Task.CompletedTask;
    internal Task Cleanup { get; private set; } = Task.CompletedTask;
    internal AutoCameraMatchWindow? AutomaticMatchingWindow { get; private set; }
    internal CameraProfilesWindow? ProfilesWindow { get; private set; }
    internal CameraAssignmentsWindow? AssignmentsWindow { get; private set; }
    internal Button AutoMatchButton => _autoMatch;
    internal Button ProfilesButton { get; }
    internal Button AssignmentsButton { get; }
    internal ComboBox DevicePicker { get; } = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 44 };
    internal Image PreviewImage { get; } = new() { Stretch = Stretch.Uniform, MinHeight = 200 };
    internal Button PreviewButton { get; }
    internal Button PlaceButton { get; }
    internal string PreviewStatus => _status.Text ?? "";

    public LiveInputWindow(MediaPool media, MixerEngine engine, CameraProfileStore profileStore,
        string? destination = null, LiveCaptureDevice? existing = null)
    {
        _media = media;
        _profileStore = profileStore;
        _engine = engine;
        _matchingProject = engine.Project;
        _matchingLockRevision = engine.PerformanceLockRevision;
        _existing = existing;
        Title = existing is null ? "Fluxelier · Add live input" : "Fluxelier · Live input preview";
        Width = 880; Height = 615; MinWidth = 530; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetName(DevicePicker, "Live video device");
        AutomationProperties.SetName(PreviewImage, "Live input preview image");
        DevicePicker.SelectionChanged += (_, _) =>
        {
            if (_lease is null && !_closed)
                _status.Text = DevicePicker.SelectedItem is DeviceChoice
                    ? "Ready to preview."
                    : "Choose a video device.";
            if (!_closed) LoadMatching();
        };
        _refresh = Ui.Button("Refresh devices", () => _scan = ScanDevices());
        _autoMatch = Ui.Button("Auto match…", () => _automatic = OpenAutomaticMatching());
        _autoMatch.MinHeight = 44;
        AutomationProperties.SetName(_autoMatch, "Automatic camera matching");
        ProfilesButton = Ui.Button("Profiles…", () => _profiles = OpenProfiles());
        ProfilesButton.MinHeight = 44;
        AutomationProperties.SetName(ProfilesButton, "Camera profiles");
        AssignmentsButton = Ui.Button("Assignments…", () => _assignments = OpenAssignments());
        AutomationProperties.SetName(AssignmentsButton, "Manage saved camera assignments");
        PreviewButton = Ui.Button("Start preview", TogglePreview);
        PlaceButton = Ui.Button("Place clip", Place, "primary");
        var close = Ui.Button("Close", () => Close());
        close.IsCancel = true;
        _refresh.MinHeight = 44;
        PlaceButton.IsVisible = existing is null;
        _refresh.IsVisible = DevicePicker.IsVisible = existing is null;
        var heading = Ui.Stack(Ui.Columns("*,Auto", Ui.Stack(Ui.Text(existing?.Name ?? "Live video input", 24, bold: true),
            Ui.Help(destination ?? "Preview and match this input.")), Ui.Row(_autoMatch, ProfilesButton)));
        if (existing is null) heading.Children.Add(Ui.Columns("*,Auto", DevicePicker, _refresh));

        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(24) };
        Ui.Place(root, heading, 0);
        var body = new Grid { ColumnDefinitions = new("*,244"), ColumnSpacing = 14 };
        Ui.Place(body, new Border { Background = Brushes.Black, BorderBrush = Ui.Brush(StudioColors.Border),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), ClipToBounds = true, Child = PreviewImage }, 0);
        ApplyMatchingButton = Ui.Button("Apply", ApplyMatching, "primary");
        _resetMatching = Ui.Button("Reset", () => SetMatchingSliders(default));
        Ui.Place(body, BuildMatchingPanel(), 1);
        Ui.Place(root, body, 0, 1);
        Ui.Place(root, Ui.Stack(_status, Ui.DialogFooter(AssignmentsButton, PreviewButton, close, PlaceButton)), 0, 2);
        Content = root;
        _timer.Tick += (_, _) => RefreshFrame();
        Opened += (_, _) =>
        {
            _engine.PerformanceLockChanged += RefreshControls;
            if (existing is null) _scan = ScanDevices();
            else _status.Text = "Start the source preview when ready.";
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _engine.PerformanceLockChanged -= RefreshControls;
            _stop.Cancel();
            if (AutomaticMatchingWindow is { IsVisible: true } automatic) automatic.Close();
            if (ProfilesWindow is { IsVisible: true } profiles) profiles.Close();
            if (AssignmentsWindow is { IsVisible: true } assignments) assignments.Close();
            StopPreview();
            Cleanup = Finish();
        };
        LoadMatching();
    }

    private LiveCaptureDevice? SelectedDevice => _existing ?? (DevicePicker.SelectedItem as DeviceChoice)?.Device;

    private async Task ScanDevices()
    {
        if (_scanning || _closed || _lease is not null || !_retire.IsCompleted) return;
        _scanning = true;
        var previous = SelectedDevice?.Id;
        DevicePicker.ItemsSource = null;
        _status.Text = "Looking for Windows video devices…";
        RefreshControls();
        try
        {
            var devices = await _media.ListLiveDevicesAsync(_stop.Token);
            if (_closed) return;
            var choices = DeviceChoice.FromDevices(devices);
            DevicePicker.ItemsSource = choices;
            DevicePicker.SelectedItem = choices.FirstOrDefault(choice => choice.Device.Id == previous) ?? choices.FirstOrDefault();
            if (choices.Length == 0) _status.Text = "No video device found. Connect a camera or capture device and refresh.";
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!_closed) _status.Text = error.Message;
        }
        finally
        {
            _scanning = false;
            if (!_closed) RefreshControls();
        }
    }

    private async void TogglePreview()
    {
        if (_closed || !_retire.IsCompleted) return;
        if (_lease is not null)
        {
            StopPreview();
            _status.Text = "Releasing the preview…";
            RefreshControls();
            await _retire;
            if (_closed) return;
            _status.Text = "Preview stopped.";
            RefreshControls();
            return;
        }
        if (SelectedDevice is not { } device) return;
        try
        {
            _lease = _media.PreviewLiveCapture(device.Id);
            RefreshFrame();
            _timer.Start();
        }
        catch (Exception error) { _status.Text = error.Message; }
        RefreshControls();
    }

    private void Place()
    {
        if (!_closed && PlaceButton.IsEnabled && SelectedDevice is { } device) Close(device);
    }

    private void RefreshControls()
    {
        var previewing = _lease is not null;
        var idle = !previewing && !_scanning && _retire.IsCompleted && !_closed;
        DevicePicker.IsEnabled = idle;
        _refresh.IsEnabled = idle;
        PreviewButton.IsEnabled = !_closed && !_scanning && _retire.IsCompleted && SelectedDevice is not null;
        PreviewButton.Content = previewing ? "Stop preview" : "Start preview";
        PlaceButton.IsEnabled = !_closed && _retire.IsCompleted && SelectedDevice is not null;
        _autoMatch.IsEnabled = ProfilesButton.IsEnabled = CanEditMatching && CanOpenLibraryWindow;
        AssignmentsButton.IsEnabled = CanOpenLibraryWindow;
        RefreshMatchingControls();
    }

    private void RefreshFrame()
    {
        if (_lease is not { } lease) return;
        var status = lease.Error ?? lease.Status;
        if (_status.Text != status) _status.Text = status;
        if (lease.Frame is not { } frame)
        {
            ClearImage();
            return;
        }
        lock (frame.SyncRoot)
        {
            if (ReferenceEquals(_shownFrame, frame) && _shownVersion == frame.Version && _shownCorrection == _matchingDraft) return;
            if (_bitmap is null)
            {
                _bitmap = new WriteableBitmap(new PixelSize(frame.Width, frame.Height), new Vector(96, 96),
                    PixelFormat.Rgba8888, AlphaFormat.Opaque);
                PreviewImage.Source = _bitmap;
            }
            using var buffer = _bitmap.Lock();
            CopyMatchingPreview(frame, buffer);
            _shownFrame = frame;
            _shownVersion = frame.Version;
            _shownCorrection = _matchingDraft;
        }
        PreviewImage.InvalidateVisual();
    }

    private void ClearImage()
    {
        if (_bitmap is null) return;
        PreviewImage.Source = null;
        _bitmap.Dispose();
        _bitmap = null;
        _shownFrame = null;
    }

    private void StopPreview()
    {
        _timer.Stop();
        ClearImage();
        if (_lease is not { } lease) return;
        _lease = null;
        _retire = Release(lease);
    }

    private async Task Release(LiveCaptureLease lease)
    {
        try { await lease.DisposeAsync(); }
        catch (Exception error) { AppLog.Write("Live preview cleanup: " + error.Message); }
    }

    private async Task Finish()
    {
        try { await Task.WhenAll(_scan, _retire, _automatic, _profiles, _assignments); }
        finally { _stop.Dispose(); }
    }

    private bool CanOpenLibraryWindow => !_closed && !_scanning && AutomaticMatchingWindow is null &&
        ProfilesWindow is null && AssignmentsWindow is null;

    private async Task OpenAssignments()
    {
        if (!CanOpenLibraryWindow) return;
        var window = new CameraAssignmentsWindow(_profileStore, _media);
        AssignmentsWindow = window;
        RefreshControls();
        try { await window.ShowToolDialog(this); }
        catch (Exception error) { if (!_closed) _matchingStatus.Text = error.Message; }
        finally
        {
            try { await window.Cleanup; }
            finally
            {
                AssignmentsWindow = null;
                if (!_closed) RefreshControls();
            }
        }
    }

    private async Task OpenAutomaticMatching()
    {
        if (!CanEditMatching || !CanOpenLibraryWindow || SelectedDevice is not { } device) return;
        var window = new AutoCameraMatchWindow(_media, _engine, _profileStore, device.Id);
        AutomaticMatchingWindow = window;
        RefreshControls();
        try { await window.ShowToolDialog(this); }
        catch (Exception error) { if (!_closed) _matchingStatus.Text = error.Message; }
        finally
        {
            try { await window.Cleanup; }
            finally
            {
                AutomaticMatchingWindow = null;
                if (!_closed)
                {
                    if (_matchingProject.LiveInputCorrections.GetValueOrDefault(device.Id) != _matchingSaved) LoadMatching();
                    else RefreshControls();
                }
            }
        }
    }

    private async Task OpenProfiles()
    {
        if (!CanEditMatching || !CanOpenLibraryWindow || SelectedDevice is not { } device) return;
        var saved = _matchingSaved;
        var label = (DevicePicker.SelectedItem as DeviceChoice)?.Label ?? device.Name;
        var window = new CameraProfilesWindow(_profileStore, _media, device.Id, label, _matchingDraft, canLoad: true);
        ProfilesWindow = window;
        RefreshControls();
        try
        {
            var profile = await window.ShowToolDialog<CameraProfile?>(this);
            if (profile is null || _closed) return;
            if (!CanEditMatching || SelectedDevice?.Id != device.Id || _matchingSaved != saved ||
                _matchingProject.LiveInputCorrections.GetValueOrDefault(device.Id) != saved)
            {
                _matchingStatus.Text = "The camera settings changed. Reopen this input to load a profile.";
                return;
            }
            SetMatchingSliders(profile.Correction);
            _matchingStatus.Text = profile.Correction == saved ? "Profile matches this input" : "Profile loaded into preview";
        }
        catch (Exception error) { if (!_closed) _matchingStatus.Text = error.Message; }
        finally
        {
            try { await window.Cleanup; }
            finally
            {
                ProfilesWindow = null;
                if (!_closed) RefreshControls();
            }
        }
    }
}
