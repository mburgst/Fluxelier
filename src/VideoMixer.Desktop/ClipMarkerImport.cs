using Avalonia.Controls;
using Avalonia.Platform.Storage;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed partial class ClipPlaybackWindow
{
    private readonly Func<Task<string?>> _chooseMarkerFile;
    private bool _importingMarkers;
    private Task _markerTask = Task.CompletedTask;
    internal Button ImportMarkerButton { get; private set; } = null!;

    private async Task<string?> PickMarkerFile()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import CSV marker ranges",
            FileTypeFilter = [new FilePickerFileType("CSV files") { Patterns = ["*.csv"] }]
        });
        if (files.FirstOrDefault() is not { } file) return null;
        return file.TryGetLocalPath() ?? throw new IOException("Choose a local CSV file.");
    }

    private void StartMarkerImport()
    {
        if (_closed || IsExcerptBusy || PendingExcerpt || !ImportMarkerButton.IsEnabled || _duration is not { } duration) return;
        if (!CheckExcerptSourceVersion()) { RefreshExcerpts(); return; }
        _markerTask = ImportMarkerRanges(duration);
    }

    private async Task ImportMarkerRanges(double duration)
    {
        var token = _stop.Token;
        _importingMarkers = true;
        RefreshExcerpts();
        IReadOnlyList<ClipExcerpt>? markers = null;
        try
        {
            var path = await _chooseMarkerFile().WaitAsync(token);
            if (path is null || _closed || _excerpts?.IsCurrent != true) return;
            SceneStatus.Text = "Reading CSV marker ranges…";
            SceneStatus.IsVisible = true;
            markers = await Task.Run(() => ExcerptMarkerCsv.ReadAsync(path, duration, token), token);
            token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error) when (Expected(error))
        {
            if (!_closed)
            {
                SceneStatus.Text = "CSV import failed · " + error.Message;
                SceneStatus.IsVisible = true;
            }
        }
        finally
        {
            _importingMarkers = false;
            if (!_closed) RefreshExcerpts();
        }
        if (_closed || markers is null || _excerpts?.IsCurrent != true || PendingExcerpt) return;
        if (!CheckExcerptSourceVersion()) { RefreshExcerpts(); return; }
        if (markers.Count > ClipExcerptDraft.MaximumEntries - _queued.Count)
        {
            SceneStatus.Text = $"The draft fits {ClipExcerptDraft.MaximumEntries} ranges. Remove entries before importing this CSV.";
            return;
        }
        var include = AppendExcerptProposals(markers);
        SceneStatus.Text = $"{markers.Count} CSV ranges added. Select a row to preview and edit it.";
        if (!include) SceneStatus.Text += " Tick the ranges you want to insert.";
    }
}
