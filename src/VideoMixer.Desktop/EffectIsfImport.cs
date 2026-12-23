using Avalonia.Platform.Storage;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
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
                Title = "Choose a single-pass ISF image filter",
                FileTypeFilter = [new FilePickerFileType("ISF image filter") { Patterns = ["*.fs", "*.isf", "*.frag"] }]
            });
            if (files.Count == 0 || _closing || !ReferenceEquals(project, _engine.Project) || !CanEdit(revision)) return;
            if (files[0].TryGetLocalPath() is not { } path) { SetStatus("Choose a local ISF filter."); return; }
            await PrepareMediaJob("Checking ISF filter on the GPU", async token =>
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
                SetStatus("ISF filter added · " + filter.Name);
            });
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }
}
