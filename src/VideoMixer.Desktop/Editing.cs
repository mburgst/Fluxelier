using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private Button _undoButton = null!, _redoButton = null!, _copyButton = null!, _deleteButton = null!;
    private IReadOnlyList<ClipDefinition>? _copiedClips;

    private void RefreshHistory()
    {
        _undoButton.IsEnabled = !_engine.PerformanceLocked && _engine.UndoLabel is not null;
        _redoButton.IsEnabled = !_engine.PerformanceLocked && _engine.RedoLabel is not null;
        ToolTip.SetTip(_undoButton, "Ctrl+Z · "+(_engine.UndoLabel ?? "Nothing to undo"));
        ToolTip.SetTip(_redoButton, "Ctrl+Y / Ctrl+Shift+Z · "+(_engine.RedoLabel ?? "Nothing to redo"));
    }
    private void RestoreEdit(bool redo)
    {
        if (_dragInProgress || _importing || _fileDialogOpen || !CanEdit()) return;
        var label = redo ? _engine.RedoLabel : _engine.UndoLabel;
        if (label is null) return;
        _learnTarget = null; _cutClips = null;
        if (redo ? _engine.Redo() : _engine.Undo()) { SetStatus((redo ? "Redid: " : "Undid: ")+label); Refresh(); }
    }
    private void CopySelection()
    {
        if (_selection.LayerId is not { } layer) return;
        var clips = _engine.CopyClips(layer, _selection.Ids);
        if (clips.Count == 0) return;
        _copiedClips = clips; _cutClips = null; Refresh();
        SetStatus($"Copied {clips.Count} clip(s) · select a destination and Paste · independent effect chains");
    }
    private void DeleteSelection()
    {
        if (!CanEdit()) return;
        if (_selection.LayerId is not { } layer) return;
        var count = _selection.Ids.Count;
        _learnTarget = null;
        if (_engine.DeleteClips(layer, _selection.Ids.ToArray()))
        { _cutClips = null; Refresh(); SetStatus($"Removed {count} clip(s) from the matrix · Undo restores them · media files kept"); }
    }
    private void PasteCopies()
    {
        if (_copiedClips is null || !CanEdit()) return;
        _learnTarget = null;
        var result = _engine.InsertClips(_selectedLayer, _selectedSlot, _copiedClips.Select(MixerEngine.CopyClip).ToArray());
        if (!result.Success) { SetStatus(result.Error!); return; }
        SelectPlaced(_selectedLayer, _selectedSlot, result.ClipIds);
        SetStatus($"Pasted {result.ClipIds.Count} independent clip copies · existing clips moved right");
    }

    private async Task RenameSelection(bool layerName)
    {
        if (!CanEdit()) return;
        var editRevision = _engine.PerformanceLockRevision;
        var project = _engine.Project; var layer = _engine.Find(_selectedLayer);
        var clip = layer?.Clips.ElementAtOrDefault(_selectedSlot);
        if (layer is null || !layerName && clip is null) return;
        var input = new TextBox { Text = layerName ? layer.Name : clip!.Name, MaxLength = 128 };
        var dialog = new Window { Title = layerName ? "Rename layer" : "Rename clip", Width = 420,
            SizeToContent = SizeToContent.Height, CanResize = false, CanMinimize = false, CanMaximize = false };
        var validation = Ui.Help("");
        validation.Foreground = Ui.Brush(StudioColors.Danger);
        validation.IsVisible = false;
        var cancel = Ui.Button("Cancel", dialog.Close);
        cancel.IsCancel = true;
        var apply = Ui.Button("Apply", () =>
        {
            if (input.Text is not { } value || string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
            {
                validation.Text = "Enter a name on one line.";
                validation.IsVisible = true;
                input.Focus();
                return;
            }
            dialog.Close(value.Trim());
        }, "primary");
        apply.IsDefault = true;
        input.TextChanged += (_, _) => validation.IsVisible = false;
        dialog.Content = new Border { Padding = new Thickness(22), Child = Ui.Stack(
            Ui.Field(layerName ? "Layer name" : "Clip name", input), validation, Ui.DialogFooter(cancel, apply)) };
        dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        var name = await dialog.ShowToolDialog<string?>(this);
        if (name is null || !ReferenceEquals(project, _engine.Project) || !CanEdit(editRevision)) return;
        var renamed = layerName ? _engine.RenameLayer(layer.Id, name) : _engine.RenameClip(layer.Id, clip!.Id, name);
        SetStatus(renamed ? "Name updated" : "The original item could not be renamed.");
    }

    private async Task SaveEffectPreset(EffectAddress address)
    {
        if (_fileDialogOpen || _engine.EffectsAt(address) is not { } effects) return;
        var preset = EffectPreset.Capture("My effects", effects, _engine.ChainEnabled(address));
        _fileDialogOpen = true;
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save effect preset",
                SuggestedFileName = "My effects.vfx.json", DefaultExtension = "vfx.json",
                FileTypeChoices = [new FilePickerFileType($"{Program.ProductName} effects") { Patterns = ["*.vfx.json"] }] });
            if (file?.TryGetLocalPath() is not { } path) return;
            var name = Path.GetFileName(path).Replace(".vfx.json", "", StringComparison.OrdinalIgnoreCase);
            await EffectPresetStorage.SaveAsync(path, preset with { Name = name });
            SetStatus("Saved effect preset: "+name);
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }
    private async Task LoadEffectPreset(EffectAddress address)
    {
        if (_fileDialogOpen || !CanEdit()) return;
        var project = _engine.Project; var editRevision = _engine.PerformanceLockRevision; _fileDialogOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Load and replace effect chain",
                FileTypeFilter = [new FilePickerFileType($"{Program.ProductName} effects") { Patterns = ["*.vfx.json"] }] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            var preset = await EffectPresetStorage.LoadAsync(path);
            if (!CanEdit(editRevision)) return;
            if (!ReferenceEquals(project, _engine.Project)) { SetStatus("Session changed; preset was not applied."); return; }
            SetStatus(_engine.ApplyEffectPreset(address, preset) ? "Applied preset: "+preset.Name+" · Undo available" : "The original effect target no longer exists.");
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }
}
