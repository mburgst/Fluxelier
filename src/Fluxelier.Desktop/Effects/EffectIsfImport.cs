using Avalonia.Platform.Storage;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private static readonly FilePickerFileType IsfFiles = new("ISF shaders") { Patterns = ["*.fs", "*.isf", "*.frag"] };

    /// <summary>A shader that draws becomes a clip, one that changes a picture becomes an adjustment clip.</summary>
    private async Task ImportIsf()
    {
        if (_fileDialogOpen || _importing || !CanEdit()) return;
        var revision = _engine.PerformanceLockRevision;
        _fileDialogOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose ISF shaders", AllowMultiple = true, FileTypeFilter = [IsfFiles] });
            var paths = files.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
            if (paths.Length > 0 && CanEdit(revision)) await ImportPaths(paths, _selectedLayer, FreeSlot(paths.Length));
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private async Task ChooseEffectIsf(EffectAddress address)
    {
        if (_fileDialogOpen || _importing || !CanEdit() || _engine.EffectsAt(address) is not { } chain) return;
        var project = _engine.Project;
        var revision = _engine.PerformanceLockRevision;
        _fileDialogOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose an ISF shader", FileTypeFilter = [IsfFiles]
            });
            if (files.Count == 0 || _closing || !ReferenceEquals(project, _engine.Project) || !CanEdit(revision)) return;
            if (files[0].TryGetLocalPath() is not { } path) { SetStatus("Choose a local ISF shader."); return; }
            await PrepareMediaJob("Checking ISF shader on the GPU", async token =>
            {
                var filter = await Task.Run(() => IsfFilter.Read(path), token);
                await _preview.ValidateIsfAsync(filter, token);
                return filter;
            }, filter =>
            {
                if (!ReferenceEquals(chain, _engine.EffectsAt(address)) ||
                    _engine.AddEffect(address, EffectKind.IsfFilter, filter) is not { } added)
                    throw new InvalidOperationException("The selected effect chain changed or is full.");
                _effectRack.RememberAdded(added);
                SetStatus("ISF shader added · " + filter.Name);
            });
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }
}
