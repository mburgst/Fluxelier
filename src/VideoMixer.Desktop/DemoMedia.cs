using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private Task ImportDemoMedia()
    {
        try
        {
            if (DemoLibrary.FindDirectory() is not { } path) throw new IOException("Demo media is missing. Run scripts/Generate-Demos.ps1.");
            var clips = DemoLibrary.Load(path);
            _learnTarget = null;
            var result = _engine.InsertMissingSources(_selectedLayer, _selectedSlot, clips);
            if (!result.Success) { SetStatus(result.Error!); return Task.CompletedTask; }
            if (result.ClipIds.Count == 0) { SetStatus("All demo media are already in the grid · no duplicates added"); return Task.CompletedTask; }
            SelectPlaced(_selectedLayer, _selectedSlot, result.ClipIds);
            SetStatus($"Added {result.ClipIds.Count} missing demo clips here · skipped {clips.Count-result.ClipIds.Count} already placed · MIT");
        }
        catch (Exception error) { ShowError(error); }
        return Task.CompletedTask;
    }
}
