using Avalonia.Platform.Storage;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private static readonly FilePickerFileType LocalShaderFiles = new("ISF and GLSL shaders") { Patterns = ["*.fs", "*.isf", "*.frag", "*.glsl"] };

    /// <summary>A shader that draws becomes a clip, one that changes a picture becomes an adjustment clip.</summary>
    private async Task ImportIsf()
    {
        if (_fileDialogOpen || _importing || !CanEdit()) return;
        var revision = _engine.PerformanceLockRevision;
        _fileDialogOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Add shader clips · ISF or GLSL", AllowMultiple = true, FileTypeFilter = [LocalShaderFiles] });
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
                Title = "Add an effect · ISF or GLSL with main()", FileTypeFilter = [LocalShaderFiles]
            });
            if (files.Count == 0 || _closing || !ReferenceEquals(project, _engine.Project) || !CanEdit(revision)) return;
            if (files[0].TryGetLocalPath() is not { } path) { SetStatus("Choose a local ISF or GLSL shader."); return; }
            await PrepareMediaJob("Checking shader on the GPU", async token =>
            {
                var filter = await Task.Run(() => LocalShader.ReadEffect(path), token);
                await _preview.ValidateIsfAsync(filter, token);
                return filter;
            }, filter =>
            {
                if (!ReferenceEquals(chain, _engine.EffectsAt(address)) ||
                    _engine.AddEffect(address, EffectKind.IsfFilter, filter) is not { } added)
                    throw new InvalidOperationException("The selected effect chain changed or is full.");
                _effectRack.RememberAdded(added);
                SetStatus((filter.FromGlsl ? "GLSL" : "ISF") + " shader added · " + filter.Name);
            });
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }
}
