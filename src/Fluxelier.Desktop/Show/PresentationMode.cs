using Avalonia.Controls;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private readonly ComboBox _setMode = new() { Name = "SetMode", ItemsSource = new[] { "VJ", "Presentation" }, MinHeight = 40 };
    private Button _showOrPlaylists = null!;
    private Button _layerEffects = null!;
    private Button _renameLayer = null!;
    private TextBlock _matrixRowsHeading = null!;
    private PlaylistWindow? _playlistsWindow;
    internal bool IsPresentationSet => _engine.Project.Mode == SetMode.Presentation;

    private Control BuildSetMode()
    {
        Avalonia.Automation.AutomationProperties.SetName(_setMode, "Set mode");
        ToolTip.SetTip(_setMode, "Switching mode stops playback.");
        Avalonia.Automation.AutomationProperties.SetHelpText(_setMode, "Switching mode stops playback.");
        _setMode.SelectionChanged += (_, _) =>
        {
            if (_updating || _setMode.SelectedIndex < 0 || !CanEdit()) return;
            if (_engine.SetProjectMode((SetMode)_setMode.SelectedIndex))
                SetStatus(IsPresentationSet ? "Presentation · each row is a feed. Open Playlists to configure timing and transitions."
                    : "VJ · use the matrix to mix clips.");
        };
        return EditOnly(_setMode);
    }

    private void OpenShowOrPlaylists()
    {
        if (IsPresentationSet) OpenPlaylists();
        else OpenShow();
    }

    private void OpenPlaylists(Guid? clip = null)
    {
        if (!IsPresentationSet) return;
        var feed = _engine.AssignedPlaylistFeed ?? _selectedLayer;
        if (_playlistsWindow is null)
        {
            _playlistsWindow = new(_engine, ShowPlaylistOutput);
            _playlistsWindow.Closed += (_, _) => _playlistsWindow = null;
            AttachBlackoutShortcut(_playlistsWindow);
            _playlistsWindow.Select(feed, clip);
            _playlistsWindow.ShowTool(this);
        }
        else
        {
            _playlistsWindow.Select(feed, clip);
            _playlistsWindow.Activate();
        }
    }

    private void ShowPlaylistOutput(Guid feed)
    {
        if (!_engine.CanPlayPlaylist(feed) || _engine.Find(feed) is not { } layer) return;
        if (FeedWindow(layer) is not { } window) { SetStatus(TooManyOutputs); return; }
        window.Activate();
        SetStatus($"{layer.Name} · output open · F11 fullscreen");
    }

    private void RefreshPresentationMode(LayerState layer)
    {
        _setMode.SelectedIndex = (int)_engine.Project.Mode;
        _showOrPlaylists.Content = IsPresentationSet ? "Playlists" : "Show";
        _addLayer.Header = IsPresentationSet ? "Add feed" : "Add layer";
        _removeLayer.Header = IsPresentationSet ? "Remove feed" : "Remove layer";
        _removeLayer.IsEnabled = !_engine.PerformanceLocked && _engine.Project.Layers.Count > 1 && layer.Clips.All(clip => clip is null);
        _layerEffects.Content = IsPresentationSet ? "Feed effects" : "Layer effects";
        _renameLayer.Content = IsPresentationSet ? "Rename feed" : "Rename layer";
        ToolTip.SetTip(_matrixRowsHeading, IsPresentationSet ? "Independent playlists follow the matrix from left to right." : "Layer order from bottom to top in the mix.");
        _preview.PlaylistFeedId = layer.Id;
        if (IsPresentationSet)
        {
            _showWindow?.Close();
            var preview = _engine.AssignedPlaylistFeed ?? layer.Id;
            _programHeading.Text = (_engine.Find(preview) is { } feed ? _engine.Project.NameOf(feed) : "Feed missing") + (_engine.Project.Blackout ? " · Blackout" : "");
        }
    }
}
