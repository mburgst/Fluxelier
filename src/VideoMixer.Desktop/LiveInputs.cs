using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private LiveInputWindow? _liveInputWindow;
    private string? _cameraProfileLibraryPath;

    private async Task AddLiveInput()
    {
        if (!CanEdit() || _engine.Find(_selectedLayer) is not { } layer) return;
        var editRevision = _engine.PerformanceLockRevision;
        var project = _engine.Project;
        var slot = _selectedSlot;
        var device = await ShowLiveInputWindow(this, $"Place in {layer.Name} · slot {slot + 1:00}");
        if (device is null || _closing || !CanEdit(editRevision)) return;
        if (!ReferenceEquals(project, _engine.Project) || !ReferenceEquals(layer, _engine.Find(layer.Id)))
        {
            SetStatus("The destination changed. Open Live inputs again to place a clip.");
            return;
        }
        var clip = new ClipDefinition
        {
            Kind = SourceKind.LiveCapture, Source = device.Id, Name = device.Name, PadColor = 29
        };
        var result = _engine.InsertClips(layer.Id, slot, [clip]);
        if (!result.Success)
        {
            SetStatus(result.Error!);
            return;
        }
        SelectPlaced(layer.Id, slot, result.ClipIds);
        SetStatus($"Placed {device.Name} · launch the clip to open the device.");
    }

    private Task<LiveCaptureDevice?> PreviewLiveInput(Window owner, string id, string name) =>
        ShowLiveInputWindow(owner, existing: new LiveCaptureDevice(id, name));

    private async Task<LiveCaptureDevice?> ShowLiveInputWindow(Window owner, string? destination = null, LiveCaptureDevice? existing = null)
    {
        if (_fileDialogOpen || _importing || _closing) return null;
        var profiles = new CameraProfileStore(_cameraProfileLibraryPath ?? CameraProfileStore.DefaultPath);
        var window = new LiveInputWindow(_media, _engine, profiles, destination, existing);
        _fileDialogOpen = true;
        _liveInputWindow = window;
        try { return await window.ShowToolDialog<LiveCaptureDevice?>(owner); }
        catch (Exception error) { ShowError(error); return null; }
        finally
        {
            try { await window.Cleanup; }
            finally { _liveInputWindow = null; _fileDialogOpen = false; }
        }
    }
}
