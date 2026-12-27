using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private OutputMappingWindow? _outputEditor;
    private readonly Dictionary<Guid,(Window Window,MixerSurface Surface)> _additionalOutputs=[];
    private readonly D3d11MediaSharing _outputMediaSharing = new(backgroundStaging: true);
    private MixerProject? _outputProject;
    private SetMode _outputMode;
    private bool _outputMappingEnabled;

    private bool OutputNeedsRenderTime(long now)
    {
        if (_outputWindow is { IsVisible: true, WindowState: not WindowState.Minimized } &&
            _outputSurface?.HasOutputPressure(now) == true) return true;
        foreach (var (window, surface) in _additionalOutputs.Values)
            if (window.IsVisible && window.WindowState != WindowState.Minimized && surface.HasOutputPressure(now)) return true;
        return false;
    }

    private MixerSurface CreateOutputSurface(Guid? profileId = null) => new(_engine, _media, _clock)
    {
        FillsScreen = true,
        OutputProfileId = profileId,
        OutputOverride = _outputDraft,
        PlaylistFeedId = _engine.Find(_selectedLayer)?.Id,
        MediaSharing = _outputMediaSharing,
        PaceVjOutputHandoffs = true,
        ShareVjComposition = true,
        UseReadyVjHandoff = true,
        PreferDirectOutput = true,
        ShareIdenticalAvaloniaImages = true,
        PaceReadyOutputProduction = true
    };

    internal void OpenOutputMapping()
    {
        if (!CanEdit()) return;
        if(_outputEditor is null) {
            _outputEditor=new(_engine,_media,_clock,OutputDisplays,ShowProfileOutput,SetOutputPattern,ShowOutputDraft);
            _outputEditor.Closed+=(_,_)=>_outputEditor=null; _outputEditor.ShowTool(this);
        } else _outputEditor.Activate();
    }
    private void MaintainOutputWindows()
    {
        var mappingEnabled = _engine.Project.Outputs.Enabled;
        if (ReferenceEquals(_outputProject, _engine.Project) && _outputMode == _engine.Project.Mode)
        {
            foreach (var (id, output) in _additionalOutputs.ToArray())
                if (output.Surface.OutputProfileId is null && _engine.Find(id) is null) output.Window.Close();
            if (mappingEnabled == _outputMappingEnabled) return;
            _outputMappingEnabled = mappingEnabled;
            _outputSurface?.RefreshOutputHandoff();
            foreach (var output in _additionalOutputs.Values) output.Surface.RefreshOutputHandoff();
            return;
        }
        _outputProject = _engine.Project;
        _outputMode = _engine.Project.Mode;
        _outputMappingEnabled = mappingEnabled;
        foreach (var output in _additionalOutputs.Values.ToArray()) output.Window.Close();
        if (_outputSurface is not { } primary) return;
        primary.OutputProfileId = null;
        primary.PlaylistFeedId = _engine.Find(_selectedLayer)?.Id;
        primary.TestPattern = OutputTestPattern.Off;
        primary.RefreshOutputHandoff();
    }

    /// <summary>One window per output profile or feed. Closing it frees the place for another one.</summary>
    private Window? OpenAdditionalOutput(Guid key, double height, Guid? profile, Guid? feed)
    {
        if (_additionalOutputs.Count >= UnattendedSettings.MaximumOutputs - 1) return null;
        var surface = CreateOutputSurface(profile);
        if (feed is not null) surface.PlaylistFeedId = feed;
        var window = new Window { Width = 960, Height = height, Background = Brushes.Black, Content = surface };
        _additionalOutputs[key] = (window, surface);
        PrepareOutputWindow(window);
        window.Closed += (_, _) => { _additionalOutputs.Remove(key); RefreshOutputButton(); };
        window.Show();
        RefreshOutputButton();
        return window;
    }

    private void PrepareOutputWindow(Window window)
    {
        AttachBlackoutShortcut(window);
        window.KeyDown += (_, args) =>
        {
            if (args.Key is not (Key.F11 or Key.Escape)) return;
            window.WindowState = args.Key == Key.F11 && window.WindowState != WindowState.FullScreen ? WindowState.FullScreen : WindowState.Normal;
            args.Handled = true;
        };
    }

    private const string TooManyOutputs = "At most four local output windows. Close one before opening another.";

    private string ShowProfileOutput(Guid id, int display, bool fullscreen)
    {
        if (!_engine.Project.Outputs.Enabled) return "Apply with output mapping enabled before opening a profile.";
        if (_engine.Project.Outputs.Profiles.FirstOrDefault(p => p.Id == id) is not { } profile) return "Profile no longer exists.";
        if (display < 0 || display >= Screens.All.Count) return "Display is unavailable; refresh the list.";
        MaintainOutputWindows();
        if (ProfileWindow(profile) is not { } window) return TooManyOutputs;
        var screen = Screens.All[display];
        window.WindowState = WindowState.Normal;
        window.Position = new PixelPoint(screen.WorkingArea.X + 24, screen.WorkingArea.Y + 24);
        if (fullscreen) window.WindowState = WindowState.FullScreen;
        window.Activate();
        return $"{profile.Name} on display {display + 1} · actual display {screen.Bounds.Width} × {screen.Bounds.Height}. F11 / Esc changes fullscreen.";
    }

    private Window? ProfileWindow(OutputProfile profile)
    {
        Window? window;
        if (_outputSurface?.OutputProfileId == profile.Id) window = _outputWindow;
        else if (_additionalOutputs.TryGetValue(profile.Id, out var existing)) window = existing.Window;
        else if (_outputWindow is null || _outputSurface?.OutputProfileId is null)
        {
            OpenOutput();
            _outputSurface!.OutputProfileId = profile.Id;
            window = _outputWindow;
        }
        else window = OpenAdditionalOutput(profile.Id, Math.Clamp(960d * profile.Height / profile.Width, 240, 900), profile.Id, null);
        if (window is not null) window.Title = $"Fluxelier · {profile.Name} · {profile.Width} × {profile.Height} · F11 / Esc";
        return window;
    }

    /// <summary>The window of a feed. Every feed can have its own, so one computer can serve several screens.</summary>
    private Window? FeedWindow(LayerState feed)
    {
        Window? window;
        if (_outputWindow is not null && _outputSurface!.ActivePlaylistFeed == feed.Id) window = _outputWindow;
        else if (_additionalOutputs.TryGetValue(feed.Id, out var existing)) window = existing.Window;
        else if (_outputWindow is null)
        {
            OpenOutput();
            _outputSurface!.PlaylistFeedId = feed.Id;
            window = Shaped(_outputWindow);
        }
        else window = Shaped(OpenAdditionalOutput(feed.Id, 540, null, feed.Id));
        if (window is not null) window.Title = $"{Program.ProductName} · {feed.Name} · F11 fullscreen / Esc windowed";
        return window;

        // A window for an upright screen is upright, too.
        Window? Shaped(Window? opened)
        {
            if (opened is not null && _engine.Project.IsPortrait(feed) && feed.Playlist.Screen == FeedScreen.Portrait) (opened.Width, opened.Height) = (405, 720);
            return opened;
        }
    }

    private IEnumerable<(Window Window, MixerSurface Surface)> OpenOutputs()
    {
        if (_outputWindow is { } window && _outputSurface is { } surface) yield return (window, surface);
        foreach (var output in _additionalOutputs.Values) yield return output;
    }

    private void CloseOutputs()
    {
        foreach (var output in OpenOutputs().ToArray()) output.Window.Close();
        SetStatus("All output windows closed");
    }

    private Button BuildOutputMenu()
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var displays = new List<MenuItem>();
        var windowed = Ui.MenuAction("Program in a window", () =>
        {
            OpenOutput();
            if (_outputWindow is { } window) window.WindowState = WindowState.Normal;
        });
        menu.Items.Add(windowed);
        var feeds = new List<MenuItem>();
        for (var i = 0; i < _engine.Limits.MaxLayers; i++)
        {
            var row = i;
            var item = Ui.MenuAction("", () => { if (_engine.Project.Layers.ElementAtOrDefault(row) is { } feed) ShowPlaylistOutput(feed.Id); });
            item.ToggleType = MenuItemToggleType.CheckBox;
            feeds.Add(item);
            menu.Items.Add(item);
        }
        var close = Ui.MenuAction("Close all outputs", CloseOutputs);
        menu.Items.Add(close);
        menu.Items.Add(new Separator());
        menu.Items.Add(EditOnly(Ui.MenuAction("Output profiles & mapping…", OpenOutputMapping)));
        menu.Items.Add(Ui.MenuAction("Virtual camera output…", OpenVirtualCamera));
        menu.Items.Add(Ui.MenuAction("Spout I/O…", OpenSpoutIo));
        menu.Items.Add(Ui.MenuAction("LED lamps…", OpenLeds));
        void RefreshMenu()
        {
            windowed.IsVisible = !IsPresentationSet;
            foreach (var item in displays) menu.Items.Remove(item);
            displays.Clear();
            if (!IsPresentationSet)
                for (var i = 0; i < Screens.All.Count; i++)
                {
                    var screen = Screens.All[i];
                    var name = string.IsNullOrWhiteSpace(screen.DisplayName) ? $"display {i + 1}" : screen.DisplayName;
                    var item = Ui.MenuAction($"Full screen on {name} · {screen.Bounds.Width} × {screen.Bounds.Height}", () =>
                    {
                        OpenOutput();
                        if (_outputWindow is { } window) FillScreen(window, screen);
                    });
                    displays.Add(item);
                    menu.Items.Insert(i, item);
                }
            for (var i = 0; i < feeds.Count; i++)
            {
                var feed = IsPresentationSet ? _engine.Project.Layers.ElementAtOrDefault(i) : null;
                feeds[i].IsVisible = feed is not null && _engine.CanPlayPlaylist(feed.Id);
                if (feed is null) continue;
                // A string header would read an underscore in the name as an access key.
                feeds[i].Header = new TextBlock { Text = feed.Name, MaxWidth = 280, TextTrimming = TextTrimming.CharacterEllipsis };
                feeds[i].IsChecked = OpenOutputs().Any(output => output.Surface.ActivePlaylistFeed == feed.Id);
            }
            close.IsEnabled = OpenOutputs().Any();
        }
        RefreshMenu();
        menu.Opening += (_, _) => RefreshMenu();
        var button = Ui.WithIcon(new Button { Content = "Output menu", Flyout = menu, Width = 32, Padding = new Thickness(0),
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center }, IconKind.Chevron, IconRoom.IconOnly, 10);
        AutomationProperties.SetName(button, "Output menu");
        ToolTip.SetTip(button, "Outputs, mapping, virtual camera, Spout and LED lamps");
        return button;
    }

    private void SetOutputPattern(Guid id, OutputTestPattern pattern)
    {
        if (_outputSurface?.OutputProfileId == id) _outputSurface.TestPattern = pattern;
        if (_additionalOutputs.TryGetValue(id, out var output)) output.Surface.TestPattern = pattern;
    }

    // While the mapping editor shows its draft, every output draws it, also one that opens later.
    private OutputConfiguration? _outputDraft;
    private void ShowOutputDraft(OutputConfiguration? draft)
    {
        _outputDraft = draft;
        foreach (var output in OpenOutputs()) output.Surface.OutputOverride = draft;
    }

    private void CloseMappedOutputs()
    {
        _outputEditor?.Close();
        foreach (var output in _additionalOutputs.Values.ToArray()) output.Window.Close();
    }
}
