using Avalonia.Platform.Storage;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task ChooseEffectLut(EffectAddress address, EffectDefinition effect)
    {
        if (_fileDialogOpen || _importing || !CanEdit()) return;
        var project = _engine.Project;
        var editRevision = _engine.PerformanceLockRevision;
        var previous = effect.Lut;
        _fileDialogOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose 3D LUT",
                FileTypeFilter = [new FilePickerFileType("3D cube LUT") { Patterns = ["*.cube"] }]
            });
            if (files.Count == 0 || _closing || !ReferenceEquals(_engine.Project, project) || !CanEdit(editRevision)) return;
            if (files[0].TryGetLocalPath() is not { } path)
            {
                SetStatus("Choose a local .cube file.");
                return;
            }
            await PrepareMediaJob("Reading 3D LUT", token => Task.Run(() => CubeLutData.Read(path, token), token), lut =>
            {
                if (!_engine.SetEffectLut(address, effect, previous, lut))
                    throw new InvalidOperationException("The selected 3D LUT effect changed. Choose the file again.");
                SetStatus($"3D LUT set · {lut.Name} · {lut.Size}³ · Undo available");
            });
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }
}
