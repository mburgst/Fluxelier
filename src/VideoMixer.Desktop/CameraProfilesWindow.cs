using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using VideoMixer.Core;
using VideoMixer.Media;
using DeviceChoice = VideoMixer.Desktop.LiveInputWindow.DeviceChoice;

namespace VideoMixer.Desktop;

internal sealed class CameraProfilesWindow : Window
{
    private readonly CameraProfileStore _store;
    private readonly MediaPool _media;
    private readonly string _deviceId;
    private readonly string _cameraName;
    private readonly LiveInputCorrection _correction;
    private readonly bool _canLoad;
    private readonly CancellationTokenSource _stop = new();
    private readonly TextBlock _status = Ui.Help("");
    private readonly TextBlock _details = Ui.Help("");
    private readonly Button _reload;
    private readonly Button _packages;
    private readonly MenuItem _exportPackage;
    private Task _work = Task.CompletedTask;
    private bool _busy;
    private bool _closed;

    internal ListBox Profiles { get; } = new();
    internal CheckBox AllCameras { get; } = new() { Content = "All cameras", MinHeight = 40 };
    internal TextBox NameInput { get; } = new() { MaxLength = CameraProfileStore.MaxNameLength, MinHeight = 44 };
    internal Button SaveButton { get; }
    internal Button ImportButton { get; }
    internal Button ExportButton { get; }
    internal Button LoadButton { get; }
    internal Task Cleanup { get; private set; } = Task.CompletedTask;
    internal Window? PackageDialog { get; private set; }
    internal CameraProfile? SelectedProfile => (Profiles.SelectedItem as ListBoxItem)?.Tag as CameraProfile;

    public CameraProfilesWindow(CameraProfileStore store, MediaPool media, string deviceId, string cameraName,
        LiveInputCorrection correction, bool canLoad)
    {
        _store = store;
        _media = media;
        _deviceId = deviceId;
        _cameraName = cameraName;
        _correction = correction;
        _canLoad = canLoad;
        Title = "Fluxelier · Camera profiles";
        Width = 740;
        MinWidth = 540;
        Height = 455;
        MinHeight = 390;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        AutomationProperties.SetName(Profiles, "Saved camera profiles");
        AutomationProperties.SetName(NameInput, "Camera profile name");
        AllCameras.IsVisible = canLoad;
        _reload = Ui.Button("Reload", () => _ = Reload());
        ImportButton = Ui.Button("Import…", () => _ = ImportProfile());
        ExportButton = Ui.Button("Export…", () => _ = ExportProfile());
        _reload.MinWidth = ImportButton.MinWidth = ExportButton.MinWidth = 72;
        AutomationProperties.SetName(ImportButton, "Import camera profile");
        AutomationProperties.SetName(ExportButton, "Export selected camera profile");
        var importPackage = new MenuItem { Header = "Import package…" };
        _exportPackage = new MenuItem { Header = "Export package…" };
        importPackage.Click += (_, _) => _ = ImportPackage();
        _exportPackage.Click += (_, _) => _ = ExportPackage();
        _packages = new Button { Content = "Packages", MinHeight = 44,
            Flyout = new MenuFlyout { Items = { importPackage, _exportPackage } } };
        AutomationProperties.SetName(_packages, "Camera profile packages");
        SaveButton = Ui.Button("Save profile", () => _ = Save());
        SaveButton.MinHeight = 44;
        SaveButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        LoadButton = Ui.Button("Load into preview", Load, "primary");
        LoadButton.IsVisible = canLoad;
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        Content = BuildContent(close);

        Profiles.SelectionChanged += (_, _) => RefreshControls();
        AllCameras.IsCheckedChanged += (_, _) => RefreshList(SelectedProfile?.Id);
        NameInput.TextChanged += (_, _) => RefreshControls();
        Opened += (_, _) => _ = Reload();
        Closed += (_, _) =>
        {
            _closed = true;
            _stop.Cancel();
            if (PackageDialog is { IsVisible: true } dialog) dialog.Close();
            Cleanup = Finish();
        };
        RefreshControls();
    }

    private Grid BuildContent(Button close)
    {
        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(24) };
        Ui.Place(root, Ui.Columns("*,Auto", Ui.Stack(Ui.Text("Camera profiles", 24, bold: true), Ui.Help(_cameraName)), _packages), 0);

        var library = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 6 };
        Ui.Place(library, Ui.Columns("*,Auto", Ui.Text("Saved profiles", 14, bold: true), AllCameras), 0);
        Ui.Place(library, Profiles, 0, 1);
        Ui.Place(library, _details, 0, 2);

        var save = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 8 };
        var fields = Ui.Stack(Ui.Text(_canLoad ? "Save current correction" : "Save matched correction", 14, bold: true),
            Ui.Help(Describe(_correction)), Ui.Field("Profile name", NameInput));
        Ui.Place(save, Ui.InspectorScroll(fields), 0);
        Ui.Place(save, SaveButton, 0, 1);
        var body = new Grid { ColumnDefinitions = new("1.15*,*"), ColumnSpacing = 12 };
        Ui.Place(body, Ui.Card(library, 12), 0);
        Ui.Place(body, Ui.Card(save, 12), 1);
        Ui.Place(root, body, 0, 1);
        Ui.Place(root, Ui.Stack(_status, Ui.DialogFooter(_reload, ImportButton, ExportButton, LoadButton, close)), 0, 2);
        return root;
    }

    private Task Reload() => Run(async cancellation =>
    {
        var selected = SelectedProfile?.Id;
        _status.Text = "Loading camera profiles…";
        try
        {
            await _store.LoadAsync(cancellation);
            if (!_closed) _status.Text = "";
        }
        finally
        {
            if (!_closed) RefreshList(selected);
        }
    });

    private Task Save()
    {
        var name = NameInput.Text;
        if (!_store.Loaded || string.IsNullOrWhiteSpace(name)) return Task.CompletedTask;
        return Run(async cancellation =>
        {
            _status.Text = "Saving camera profile…";
            var profile = await _store.SaveAsync(name, _deviceId, _cameraName, _correction, cancellation);
            if (_closed) return;
            NameInput.Text = "";
            _status.Text = "Saved to camera profiles.";
            RefreshList(profile.Id);
        });
    }

    private static FilePickerFileType ProfileFileType => new("Fluxelier camera profile")
        { Patterns = ["*" + CameraProfileStore.FileExtension] };
    private static FilePickerFileType PackageFileType => new("Fluxelier camera profile package")
        { Patterns = ["*" + CameraProfileStore.PackageExtension] };

    internal Task ImportProfile(string? path = null)
    {
        if (!_store.Loaded) return Task.CompletedTask;
        return Run(async cancellation =>
        {
            if (path is null)
            {
                var files = await StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = "Import camera profile for this input",
                    FileTypeFilter = [ProfileFileType]
                });
                if (_closed || files.Count == 0) return;
                path = files[0].TryGetLocalPath() ?? throw new IOException("Choose a local camera profile file.");
            }
            _status.Text = "Importing camera profile…";
            var profile = await _store.ImportAsync(path, _deviceId, _cameraName, cancellation);
            if (_closed) return;
            _status.Text = $"Imported “{profile.Name}” for this input.";
            RefreshList(profile.Id);
        });
    }

    internal Task ExportProfile(string? path = null)
    {
        if (!_store.Loaded || SelectedProfile is not { } profile) return Task.CompletedTask;
        return Run(async cancellation =>
        {
            if (path is null)
            {
                var file = await StorageProvider.SaveFilePickerAsync(new()
                {
                    Title = "Export selected camera profile",
                    SuggestedFileName = "Camera profile" + CameraProfileStore.FileExtension,
                    DefaultExtension = CameraProfileStore.FileExtension.TrimStart('.'),
                    FileTypeChoices = [ProfileFileType],
                    ShowOverwritePrompt = true
                });
                if (_closed || file is null) return;
                path = file.TryGetLocalPath() ?? throw new IOException("Choose a local file for the exported profile.");
            }
            _status.Text = "Exporting camera profile…";
            await _store.ExportAsync(path, profile, cancellation);
            if (!_closed) _status.Text = "Camera profile exported.";
        });
    }

    internal Task ExportPackage(string? path = null)
    {
        if (!_store.Loaded || _store.Profiles.IsEmpty) return Task.CompletedTask;
        return Run(async cancellation =>
        {
            var selection = new CameraProfilePackageExportWindow(_store.Profiles, SelectedProfile?.Id);
            var profiles = await ShowPackageDialog<CameraProfile[]>(selection);
            if (_closed || profiles is null) return;
            if (path is null)
            {
                var file = await StorageProvider.SaveFilePickerAsync(new()
                {
                    Title = "Export camera profile package",
                    SuggestedFileName = "Camera profiles" + CameraProfileStore.PackageExtension,
                    DefaultExtension = CameraProfileStore.PackageExtension.TrimStart('.'),
                    FileTypeChoices = [PackageFileType],
                    ShowOverwritePrompt = true
                });
                if (_closed || file is null) return;
                path = file.TryGetLocalPath() ?? throw new IOException("Choose a local file for the exported package.");
            }
            _status.Text = "Exporting camera profile package…";
            await _store.ExportPackageAsync(path, profiles, cancellation);
            if (!_closed) _status.Text = $"Exported {profiles.Length} camera profiles in one package.";
        });
    }

    internal Task ImportPackage(string? path = null)
    {
        if (!_store.Loaded) return Task.CompletedTask;
        return Run(async cancellation =>
        {
            if (path is null)
            {
                var files = await StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = "Import camera profile package",
                    FileTypeFilter = [PackageFileType]
                });
                if (_closed || files.Count == 0) return;
                path = files[0].TryGetLocalPath() ?? throw new IOException("Choose a local camera profile package.");
            }
            _status.Text = "Reading camera profile package…";
            var package = await CameraProfileStore.ReadPackageAsync(path, cancellation);
            var (inputs, discoveryError) = await PackageInputs(cancellation);
            if (_closed) return;
            var mapping = new CameraProfilePackageImportWindow(package, inputs,
                CameraProfileStore.MaxProfiles - _store.Profiles.Length, _store.FindRememberedAssignments(package), discoveryError);
            var selection = await ShowPackageDialog<CameraProfilePackageImportSelection>(mapping);
            if (_closed) return;
            if (selection is null)
            {
                _status.Text = "Package import cancelled.";
                return;
            }
            _status.Text = "Importing camera profiles…";
            var imported = await _store.ImportPackageAsync(package, selection.Assignments, selection.RememberAssignments, cancellation);
            if (_closed) return;
            var current = imported.FirstOrDefault(profile => profile.DeviceId == _deviceId);
            if (current is null && _canLoad) AllCameras.IsChecked = true;
            RefreshList((current ?? imported[0]).Id);
            _status.Text = selection.RememberAssignments ? $"Imported {imported.Length} camera profiles and saved assignments." :
                $"Imported {imported.Length} camera profiles into the library.";
        });
    }

    private async Task<(DeviceChoice[] Inputs, string? DiscoveryError)> PackageInputs(CancellationToken cancellation)
    {
        IReadOnlyList<LiveCaptureDevice> devices = [];
        string? discoveryError = null;
        try { devices = await _media.ListLiveDevicesAsync(cancellation); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            discoveryError = $"Camera discovery failed · {error.Message}";
        }
        if (!devices.Any(device => device.Id == _deviceId)) devices = [.. devices, new LiveCaptureDevice(_deviceId, _cameraName)];
        return (DeviceChoice.FromDevices(devices), discoveryError);
    }

    private async Task<T?> ShowPackageDialog<T>(Window dialog) where T : class
    {
        PackageDialog = dialog;
        try { return await dialog.ShowToolDialog<T?>(this); }
        finally { PackageDialog = null; }
    }

    private Task Run(Func<CancellationToken, Task> operation)
    {
        if (_closed || _busy) return Task.CompletedTask;
        _busy = true;
        RefreshControls();
        return _work = RunOperation(operation);
    }

    private async Task RunOperation(Func<CancellationToken, Task> operation)
    {
        try { await operation(_stop.Token); }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception error) { if (!_closed) _status.Text = error.Message; }
        finally
        {
            _busy = false;
            if (!_closed) RefreshControls();
        }
    }

    private void RefreshList(Guid? selected)
    {
        var all = AllCameras.IsChecked == true;
        var rows = _store.Loaded ? _store.Profiles.Where(profile => all || profile.DeviceId == _deviceId)
            .OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(profile => profile.CameraName, StringComparer.CurrentCultureIgnoreCase)
            .Select(profile => new ListBoxItem
            {
                Tag = profile, MinHeight = 44,
                Content = Ui.Text(all ? $"{profile.Name} · {profile.CameraName}" : profile.Name)
            }).ToArray() : [];
        Profiles.ItemsSource = rows;
        Profiles.SelectedItem = rows.FirstOrDefault(row => ((CameraProfile)row.Tag!).Id == selected) ?? rows.FirstOrDefault();
        if (Profiles.SelectedIndex >= 0) Profiles.ScrollIntoView(Profiles.SelectedIndex);
        RefreshControls();
    }

    private void RefreshControls()
    {
        var ready = !_closed && !_busy && _store.Loaded;
        _reload.IsEnabled = !_closed && !_busy;
        AllCameras.IsEnabled = Profiles.IsEnabled = NameInput.IsEnabled = ready;
        SaveButton.IsEnabled = ready && !string.IsNullOrWhiteSpace(NameInput.Text);
        ImportButton.IsEnabled = ready;
        ExportButton.IsEnabled = ready && SelectedProfile is not null;
        _packages.IsEnabled = ready;
        _exportPackage.IsEnabled = ready && !_store.Profiles.IsEmpty;
        LoadButton.IsEnabled = ready && _canLoad && SelectedProfile is not null;
        _details.Text = SelectedProfile is { } profile ? Describe(profile.Correction) :
            _store.Loaded ? "No saved profiles in this view." : "";
    }

    private void Load()
    {
        if (!_closed && !_busy && _canLoad && _store.Loaded && SelectedProfile is { } profile) Close(profile);
    }

    private static string Describe(LiveInputCorrection correction) =>
        $"Temperature {correction.Temperature:0.##}% · Tint {correction.Tint:0.##}%\n" +
        $"Exposure {correction.ExposureEv:0.##} EV · Black point {correction.BlackPoint:0.##}%";

    private async Task Finish()
    {
        try { await _work; }
        finally { _stop.Dispose(); }
    }
}
