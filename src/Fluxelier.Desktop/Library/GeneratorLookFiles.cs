using Avalonia.Platform.Storage;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private static readonly FilePickerFileType VisualType = new("Fluxelier generator look") { Patterns = ["*" + GeneratorLook.Extension] };
    private CancellationTokenSource? _visualFile;
    private GeneratorLookWindow? _visualReview;

    // Freeze the destination before a file picker, a network read or a private preview.
    private sealed record VisualTarget(string Name, int Single, int Pair, int Capacity, bool Locked,
        Func<ClipDefinition[], string?> Place);

    private VisualTarget? VisualDestination()
    {
        var project = _engine.Project;
        if (project.Mode != SetMode.Vj || _engine.Find(_selectedLayer) is not { } layer) return null;
        var revision = _engine.PerformanceLockRevision;
        var locked = _engine.PerformanceLocked;
        var original = layer.Clips.ToArray();
        var single = FreeSlot();
        var pair = FreeSlot(2);
        var capacity = _engine.Limits.MaxSlotsPerLayer;
        string? Insert(ClipDefinition[] clips)
        {
            if (_closing || locked || !CanEdit(revision) || !ReferenceEquals(_engine.Project, project) ||
                project.Mode != SetMode.Vj || !ReferenceEquals(layer, _engine.Find(layer.Id)) ||
                !layer.Clips.SequenceEqual(original, ReferenceEqualityComparer.Instance))
                return "Destination or edit lock changed. Reopen the preview.";
            var slot = clips.Length == 1 ? single : pair;
            if (clips.Length is < 1 or > 2 || slot + clips.Length > capacity) return "No room for this selection.";
            var result = _engine.InsertClips(layer.Id, slot, clips);
            if (!result.Success) return result.Error ?? "Could not add these generators.";
            SelectPlaced(layer.Id, slot, result.ClipIds);
            SetStatus($"Added {string.Join(" and ", clips.Select(c => c.Name))} to {layer.Name} · Undo available");
            return null;
        }
        return new(layer.Name, single, pair, capacity, locked, Insert);
    }

    private Task SaveVisualLook(ClipDefinition clip) => VisualFile(clip);
    private Task OpenVisualLook() => VisualFile(null);

    private async Task VisualFile(ClipDefinition? clip, string? path = null)
    {
        if (_visualReview is { } existing) { existing.Activate(); return; }
        if (_closing || _visualFile is not null || IsPresentationSet) return;
        using var edit = _visualFile = new CancellationTokenSource();
        try
        {
            if (clip is not null)
            {
                var look = GeneratorLook.Capture(clip);
                if (path is null)
                {
                    var name = string.Join("_", look.Name.Split(Path.GetInvalidFileNameChars()));
                    var file = await StorageProvider.SaveFilePickerAsync(new()
                    {
                        Title = "Save generator look", SuggestedFileName = name + GeneratorLook.Extension,
                        DefaultExtension = GeneratorLook.Extension.TrimStart('.'), FileTypeChoices = [VisualType],
                        ShowOverwritePrompt = true
                    });
                    if (file is null) return;
                    path = file.TryGetLocalPath() ?? throw new IOException("Choose a local file or a shared folder.");
                }
                SetStatus($"Saving {look.Name}…");
                await look.SaveAsync(path, edit.Token);
                if (!_closing) SetStatus($"Saved {look.Name} · Generator and clip effects only");
            }
            else if (VisualDestination() is { } target)
            {
                if (path is null)
                {
                    var files = await StorageProvider.OpenFilePickerAsync(new()
                    {
                        Title = "Open generator look", FileTypeFilter = [VisualType], AllowMultiple = false
                    });
                    if (files.FirstOrDefault() is not { } file) return;
                    path = file.TryGetLocalPath() ?? throw new IOException("Choose a local file or a shared folder.");
                }
                SetStatus("Reading generator look…");
                var look = await GeneratorLook.LoadAsync(path, edit.Token);
                if (_closing || edit.IsCancellationRequested) return;
                SetStatus($"Opened {look.Name} · Private preview");
                var window = _visualReview = new GeneratorLookWindow(look, target.Name, target.Single,
                    target.Capacity, target.Locked, () => target.Place([look.CreateClip()]));
                try { await window.ShowToolDialog(this); }
                finally { _visualReview = null; }
            }
        }
        catch (OperationCanceledException) when (edit.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            if (!_closing) SetStatus("Generator look · " + error.Message);
        }
        finally { _visualFile = null; }
    }
}
