using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>What the window needs from the rest of the program.</summary>
internal sealed record PlaylistTools(ThumbnailCache Pictures, Action PicturesNeeded, Action<Guid> OpenOutput, Action<Guid> AddFiles);

/// <summary>
/// The feeds of a Presentation set: their slides in order, how long each one stays and when it may run. Every change counts at once.
/// A typed number waits for a short pause, so that half of it never reaches the screen.
/// </summary>
internal sealed class PlaylistWindow : Window
{
    private static readonly string[] TransitionNames = [.. TransitionCatalog.All.Select(entry => entry.Name)];
    private const int MostPictures = 64;

    private sealed record FeedChoice(LayerState Layer, string Name) { public override string ToString() => Name; }
    private sealed record SlideRow(int Slot, ClipDefinition Clip, ListBoxItem Item, Image Picture, TextBlock Name, TextBlock Timing, TextBlock When, TextBlock Mark);

    private readonly MixerEngine _engine;
    private readonly MixerProject _project;
    private readonly PlaylistTools _tools;
    private readonly ComboBox _feeds = new() { Name = "PlaylistFeed", Width = 230 };
    private readonly Border _dot = new() { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _state = Ui.Text("", 14), _screenHelp = Ui.Help(""), _slideName = Ui.Text("", 15, bold: true), _empty = Ui.Help("");
    private readonly ListBox _list = new() { Name = "PlaylistSlides", Background = Ui.Brush(StudioColors.Recessed), CornerRadius = new CornerRadius(6) };
    private readonly ComboBox _screen = new() { Name = "FeedScreen", ItemsSource = new[] { "Landscape", "Portrait", "Portrait · turned right", "Portrait · turned left" } };
    private readonly ComboBox _advance = new() { Name = "SlideAdvance" };
    private readonly ComboBox _fade = new() { Name = "FeedTransition", ItemsSource = TransitionNames, MaxDropDownHeight = 420 };
    private readonly ComboBox _slideFade = new() { Name = "SlideTransition", MaxDropDownHeight = 420 };
    private readonly NumericUpDown _stillSeconds = Seconds("FeedStillSeconds", fade: false), _slideSeconds = Seconds("SlideSeconds", fade: false);
    private readonly NumericUpDown _fadeSeconds = Seconds("FeedFadeSeconds", fade: true), _slideFadeSeconds = Seconds("SlideFadeSeconds", fade: true);
    private readonly ScheduleFields _feedSchedule = new("FeedSchedule"), _slideSchedule = new("SlideSchedule");
    private readonly Button _play, _playSlide, _stop, _pause, _output, _up, _down, _remove, _add;
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly Control _slideFields, _ownSeconds;
    private readonly List<SlideRow> _rows = [];
    private (Guid Feed, Guid? Slide)? _pending;
    private bool _refreshing, _applying;

    internal TabControl Pages { get; }
    internal SchedulePreviewWindow? SchedulePreview { get; private set; }
    internal IEnumerable<ClipDefinition> VisiblePosters => _rows.Take(MostPictures).Select(row => row.Clip);

    /// <summary>When a feed that waits for its schedule goes on.</summary>
    internal static string ScheduleNote(PlaylistStatus state) => state.Resumes is { } moment
        ? "Continues " + moment.ToString(moment.Date == DateTime.Today ? "HH:mm" : "ddd d MMM, HH:mm", CultureInfo.InvariantCulture)
        : "No slide is scheduled any more";

    public PlaylistWindow(MixerEngine engine, PlaylistTools tools)
    {
        (_engine, _project, _tools) = (engine, engine.Project, tools);
        Title = "Fluxelier · Playlists";
        (Width, Height, MinWidth, MinHeight) = (980, 720, 760, 520);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _play = Ui.WithIcon(Ui.Button("Play", () => Play(null), "primary"), IconKind.Play);
        _pause = Ui.WithIcon(Ui.Button("Pause", () => Control(ControlAction.PauseLayer)), IconKind.Pause);
        _stop = Ui.WithIcon(Ui.Button("Stop", () => Control(ControlAction.StopLayer)), IconKind.Stop);
        _output = Ui.WithIcon(Ui.Button("Open its screen", () => { if (Feed is { } feed) _tools.OpenOutput(feed.Id); }), IconKind.Monitor);
        ToolTip.SetTip(_play, "Plays the feed from its first slide");
        ToolTip.SetTip(_output, "Opens the output window of this feed");
        AutomationProperties.SetName(_feeds, "Feed");
        var header = Ui.Columns("Auto,*,Auto", Ui.Row(_feeds, _dot), _state, Ui.Row(_play, _pause, _stop, _output));
        header.ColumnSpacing = 10;

        _playSlide = Ui.WithIcon(Ui.Button("Play from here", () => { if (Slide is { } slide) Play(slide.Id); }), IconKind.Play);
        _up = Ui.Button("↑", () => Move(-1));
        _down = Ui.Button("↓", () => Move(1));
        _remove = Ui.Button("Remove", Remove);
        _add = Ui.WithIcon(Ui.Button("Add files…", () => { if (Feed is { } feed) _tools.AddFiles(feed.Id); }), IconKind.Add);
        ToolTip.SetTip(_up, "Show the slide earlier");
        ToolTip.SetTip(_down, "Show the slide later");
        ToolTip.SetTip(_remove, "Takes the slide out of the feed. The file stays where it is.");
        var slides = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 8 };
        Ui.Place(slides, new Panel { Children = { _list, _empty } }, 0);
        Ui.Place(slides, new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { _playSlide, _up, _down, _remove, _add } }, 0, 1);
        (_empty.Margin, _empty.VerticalAlignment, _empty.HorizontalAlignment, _empty.TextAlignment) = (new Thickness(24), VerticalAlignment.Center, HorizontalAlignment.Center, TextAlignment.Center);

        _slideFadeSeconds.PlaceholderText = "as the feed";
        ToolTip.SetTip(_slideFadeSeconds, "Empty takes the length of the feed");
        _ownSeconds = Field("Seconds", _slideSeconds);
        _slideFields = Ui.Stack(_slideName, Field("Stays", _advance), _ownSeconds, Field("Comes in with", _slideFade), Field("Transition length · s", _slideFadeSeconds), _slideSchedule);
        var feedFields = Ui.Stack(Field("Screen", _screen), _screenHelp, Field("Pictures stay · s", _stillSeconds), Field("Transition", _fade), Field("Transition length · s", _fadeSeconds), _feedSchedule);
        Pages = new TabControl
        {
            ItemsSource = new[] { new TabItem { Header = "This slide", Content = Page(_slideFields) }, new TabItem { Header = "Whole feed", Content = Page(feedFields) } }
        };
        var columns = new Grid { ColumnDefinitions = new("6*,5*"), ColumnSpacing = 20 };
        Ui.Place(columns, slides, 0);
        var check = Ui.Button("Check time…", OpenSchedulePreview);
        ToolTip.SetTip(check, "See which slides each feed allows at a local date and time. Playback continues.");
        var settings = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 8 };
        Ui.Place(settings, Pages, 0);
        Ui.Place(settings, check, 0, 1);
        Ui.Place(columns, settings, 1);
        var content = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 14, Margin = new Thickness(20, 16, 20, 16) };
        Ui.Place(content, header, 0);
        Ui.Place(content, columns, 0, 1);
        Content = content;

        _feeds.SelectionChanged += (_, _) => { if (_refreshing) return; Flush(); ShowFeed(null); };
        _list.SelectionChanged += (_, _) => { if (_refreshing) return; Flush(); ShowSlide(); };
        _list.DoubleTapped += (_, _) => { if (Slide is { } slide) Play(slide.Id); };
        // The list would take Enter for itself.
        _list.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && Slide is { } slide) Play(slide.Id);
            else if (e.Key == Key.Delete && _remove.IsEnabled) Remove();
            else if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Up or Key.Down) Move(e.Key == Key.Up ? -1 : 1);
            else return;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        _screen.SelectionChanged += (_, _) => { ShowScreenHelp(); Edited(slide: false, atOnce: true); };
        _fade.SelectionChanged += (_, _) => Edited(slide: false, atOnce: true);
        foreach (var number in new[] { _stillSeconds, _fadeSeconds }) number.ValueChanged += (_, _) => Edited(slide: false, atOnce: false);
        _feedSchedule.Edited += () => Edited(slide: false, atOnce: true);
        foreach (var choice in new[] { _advance, _slideFade }) choice.SelectionChanged += (_, _) => { ShowSlideState(); Edited(slide: true, atOnce: true); };
        foreach (var number in new[] { _slideSeconds, _slideFadeSeconds }) number.ValueChanged += (_, _) => Edited(slide: true, atOnce: false);
        _slideSchedule.Edited += () => Edited(slide: true, atOnce: true);
        foreach (var number in new[] { _stillSeconds, _fadeSeconds, _slideSeconds, _slideFadeSeconds }) number.LostFocus += (_, _) => Flush();
        _delay.Tick += (_, _) => Flush();
        _engine.Changed += OnEngineChanged;
        _engine.PerformanceLockChanged += ShowSlideState;
        Closed += (_, _) =>
        {
            Flush();
            _engine.Changed -= OnEngineChanged;
            _engine.PerformanceLockChanged -= ShowSlideState;
        };
    }

    private LayerState? Feed => (_feeds.SelectedItem as FeedChoice)?.Layer;
    private SlideRow? Row => _rows.FirstOrDefault(row => ReferenceEquals(row.Item, _list.SelectedItem));
    private ClipDefinition? Slide => Row?.Clip;

    private void OpenSchedulePreview()
    {
        if (SchedulePreview is { } open) { open.Activate(); return; }
        var preview = SchedulePreview = new SchedulePreviewWindow(_engine);
        preview.Closed += (_, _) => SchedulePreview = null;
        preview.ShowTool(this);
    }

    private static NumericUpDown Seconds(string name, bool fade) => new()
    {
        Name = name, Minimum = fade ? 0 : (decimal)PlaylistSettings.MinimumSeconds,
        Maximum = fade ? (decimal)PlaylistSettings.MaximumTransitionSeconds : (decimal)ClipPlayback.MaximumSeconds, Increment = fade ? .1m : 1, FormatString = "0.##"
    };

    private static ScrollViewer Page(Control fields) => new()
    {
        Content = fields, Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(0, 0, 12, 0), AllowAutoHide = false,
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
    };

    private static Grid Field(string name, Control control)
    {
        AutomationProperties.SetName(control, name);
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        return Ui.Columns("2*,3*", Ui.Text(name, 13, StudioColors.Muted), control);
    }

    public void Select(Guid feed, Guid? slide)
    {
        Flush();
        var feeds = _project.Layers.Where(layer => _engine.CanPlayPlaylist(layer.Id)).Select(layer => new FeedChoice(layer, _project.NameOf(layer))).ToArray();
        _refreshing = true;
        _feeds.ItemsSource = feeds;
        _feeds.SelectedIndex = feeds.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(feeds, choice => choice.Layer.Id == feed));
        _refreshing = false;
        if (slide is not null) Pages.SelectedIndex = 0;
        ShowFeed(slide);
    }

    private void ShowFeed(Guid? slide)
    {
        _refreshing = true;
        var feed = Feed;
        _rows.Clear();
        foreach (var (clip, slot) in (feed?.Clips ?? []).Select((clip, slot) => (clip, slot)))
            if (clip is not null && PlaylistSettings.Supports(clip.Kind)) _rows.Add(CreateRow(clip, slot));
        _list.ItemsSource = _rows.Select(row => row.Item).ToArray();
        _list.SelectedItem = (_rows.FirstOrDefault(row => row.Clip.Id == slide) ?? _rows.FirstOrDefault())?.Item;
        _empty.IsVisible = _rows.Count == 0;
        _empty.Text = feed is null ? "This set has no feed." : "This feed has no slides yet. Add files here, or drag pictures and videos into its row of the matrix.";
        var defaults = feed?.Playlist ?? PlaylistSettings.Default;
        _screen.SelectedIndex = (int)defaults.Screen;
        _stillSeconds.Value = (decimal)defaults.StillSeconds;
        _fade.SelectedIndex = StyleIndex(defaults.Transition);
        _fadeSeconds.Value = (decimal)defaults.TransitionSeconds;
        _feedSchedule.Show(defaults.Schedule);
        _refreshing = false;
        ShowScreenHelp();
        ShowSlide();
        _tools.PicturesNeeded();
        RefreshPosters();
    }

    private static SlideRow CreateRow(ClipDefinition clip, int slot)
    {
        var picture = new Image { Stretch = Stretch.Uniform };
        var frame = new Border { Width = 96, Height = 54, Background = Brushes.Black, CornerRadius = new CornerRadius(3), ClipToBounds = true, Child = picture };
        var (name, timing, when, mark) = (Ui.Text("", 14, bold: true), Ui.Text("", 12, StudioColors.Muted), Ui.Text("", 12, StudioColors.Pending), Ui.Text("", 11, StudioColors.Live, bold: true));
        var text = Ui.Stack(name, timing, when);
        (text.Spacing, text.VerticalAlignment) = (2, VerticalAlignment.Center);
        var item = new ListBoxItem { Padding = new Thickness(8, 6), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = Ui.Columns("Auto,*,Auto", frame, text, mark) };
        return new(slot, clip, item, picture, name, timing, when, mark);
    }

    private void ShowSlide()
    {
        var clip = Slide;
        var slide = clip?.Slide ?? new();
        var defaults = Feed?.Playlist ?? PlaylistSettings.Default;
        _refreshing = true;
        _slideName.Text = clip?.Name ?? "No slide selected";
        _advance.ItemsSource = clip is not null && ClipPlayback.Supports(clip.Kind) ? new[] { "Until it ends", "For a set time" } : new[] { $"As the feed says · {Number(defaults.StillSeconds)} s", "For a set time" };
        _advance.SelectedIndex = slide.Advance == PlaylistAdvance.Timed ? 1 : 0;
        _slideSeconds.Value = (decimal)(slide.Seconds ?? defaults.StillSeconds);
        _slideFade.ItemsSource = TransitionNames.Prepend("As the feed says · " + TransitionNames[StyleIndex(defaults.Transition)]).ToArray();
        _slideFade.SelectedIndex = slide.Transition is { } style ? StyleIndex(style) + 1 : 0;
        _slideFadeSeconds.Value = (decimal?)slide.TransitionSeconds;
        _slideSchedule.Show(slide.Schedule);
        _refreshing = false;
        ShowSlideState();
    }

    private static int StyleIndex(TransitionStyle style) => Math.Max(0, TransitionCatalog.All.ToList().FindIndex(entry => entry.Style == style));
    private static string Number(double seconds) => seconds.ToString("0.##", CultureInfo.CurrentCulture);

    /// <summary>Everything that follows playback, the lock or a setting: the state at the top, the marks and what can be used.</summary>
    private void ShowSlideState()
    {
        if (_refreshing) return;
        var state = Feed is { } feed ? _engine.ReadPlaylist(feed.Id) : default;
        var paused = Feed?.Paused == true && state.Current is not null;
        var unlocked = !_engine.PerformanceLocked && Feed is not null;
        _state.Text = state.Error is { } error ? $"{state.Phase} · {error}" : state.Phase switch
        {
            PlaylistPhase.Stopped => "Stopped",
            PlaylistPhase.Scheduled => ScheduleNote(state),
            _ => (paused ? "Paused" : state.Phase.ToString()) + (state.Current is { } current ? " · " + current.Name : "") + (state.Next is { } next ? " · then " + next.Name : "")
        };
        ToolTip.SetTip(_state, _state.Text);
        _dot.Background = Ui.Brush(state.Phase switch
        {
            PlaylistPhase.Stopped => StudioColors.ControlBorder, PlaylistPhase.Blocked => StudioColors.Danger, PlaylistPhase.Playing when !paused => StudioColors.Live, _ => StudioColors.Pending
        });
        var defaults = Feed?.Playlist ?? PlaylistSettings.Default;
        foreach (var (row, index) in _rows.Select((row, index) => (row, index)))
        {
            var slide = row.Clip.Slide ?? new();
            row.Name.Text = $"{index + 1:00}  {row.Clip.Name}";
            row.Timing.Text = (slide.Advance == PlaylistAdvance.Timed ? Number(slide.Seconds ?? defaults.StillSeconds) + " s" : ClipPlayback.Supports(row.Clip.Kind) ? "Until it ends" : Number(defaults.StillSeconds) + " s") +
                (slide.Transition is { } own ? " · " + TransitionNames[StyleIndex(own)] : "");
            row.When.Text = slide.Schedule?.Summary;
            row.When.IsVisible = slide.Schedule is not null;
            row.Mark.Text = row.Clip.Id == state.Current?.Id ? "NOW" : row.Clip.Id == state.Next?.Id ? "NEXT" : "";
            row.Mark.Foreground = Ui.Brush(row.Mark.Text == "NOW" ? StudioColors.Live : StudioColors.Pending);
        }
        var place = Row is { } selected ? _rows.IndexOf(selected) : -1;
        _play.IsEnabled = _rows.Count > 0;
        _playSlide.IsEnabled = place >= 0;
        _output.IsEnabled = Feed is not null;
        _pause.IsEnabled = state.Current is not null;
        _pause.Content = paused ? "Resume" : "Pause";
        _stop.IsEnabled = state.Phase != PlaylistPhase.Stopped;
        _up.IsEnabled = unlocked && place > 0;
        _down.IsEnabled = unlocked && place >= 0 && place < _rows.Count - 1;
        _remove.IsEnabled = _slideFields.IsEnabled = unlocked && place >= 0;
        _add.IsEnabled = _stillSeconds.IsEnabled = _fade.IsEnabled = _fadeSeconds.IsEnabled = _feedSchedule.IsEnabled = unlocked;
        _screen.IsEnabled = unlocked && !_project.Outputs.Enabled;
        _ownSeconds.IsVisible = _advance.SelectedIndex == 1;
    }

    private void ShowScreenHelp()
    {
        _screenHelp.Text = _project.Outputs.Enabled ? "Output mapping is on. Its canvas and profiles decide the format." : (FeedScreen)_screen.SelectedIndex switch
        {
            FeedScreen.Portrait => "For a screen that Windows shows upright.",
            FeedScreen.PortraitTurnedRight => "The screen hangs upright, turned clockwise. Windows still shows it as landscape.",
            FeedScreen.PortraitTurnedLeft => "The screen hangs upright, turned counterclockwise. Windows still shows it as landscape.",
            _ => ""
        };
        _screenHelp.IsVisible = _screenHelp.Text.Length > 0;
    }

    internal void RefreshPosters() { foreach (var row in _rows) row.Picture.Source = _tools.Pictures.Get(row.Clip.Id); }

    private void Play(Guid? clip)
    {
        Flush();
        if (Feed is { } feed) _engine.StartPlaylist(feed.Id, clip);
    }

    private void Control(ControlAction action) { if (Feed is { } feed) _engine.Execute(new(action, feed.Id)); }

    private void Move(int direction)
    {
        if (Feed is not { } feed || Row is not { } row || _rows.ElementAtOrDefault(_rows.IndexOf(row) + direction) is not { } other) return;
        // The later one of the two goes in front of the earlier one. Everything else stays in its slot.
        var (first, second) = direction < 0 ? (other, row) : (row, other);
        _engine.MoveClips(feed.Id, [second.Clip.Id], feed.Id, first.Slot);
        _list.Focus();
    }

    private void Remove()
    {
        if (Feed is { } feed && Slide is { } slide) _engine.DeleteClips(feed.Id, [slide.Id]);
    }

    /// <summary>Somebody changed a field. A choice counts at once, a number after a short pause.</summary>
    private void Edited(bool slide, bool atOnce)
    {
        if (_refreshing || Feed is not { } feed || slide && Slide is null) return;
        var target = (feed.Id, slide ? Slide!.Id : (Guid?)null);
        if (_pending is { } other && other != target) Flush();
        _pending = target;
        _delay.Stop();
        if (atOnce) Flush(); else _delay.Start();
    }

    /// <summary>Applies what is still waiting, always to the feed or slide that it was typed for.</summary>
    internal void Flush()
    {
        _delay.Stop();
        if (_pending is not { } target) return;
        _pending = null;
        _applying = true;
        try { if (target.Slide is { } slide) ApplySlide(target.Feed, slide); else ApplyFeed(target.Feed); }
        finally { _applying = false; }
        ShowSlideState();
    }

    private void ApplyFeed(Guid feed)
    {
        // An empty number or a time that does not exist waits until it is complete. The schedule says so itself.
        if (_feedSchedule.TryRead(out var schedule) && _stillSeconds.Value is { } still && _fadeSeconds.Value is { } fade)
            _engine.SetPlaylistDefaults(feed, new((double)still, TransitionCatalog.All[_fade.SelectedIndex].Style, (double)fade, schedule, (FeedScreen)_screen.SelectedIndex));
        ShowInherited();
    }

    private void ApplySlide(Guid feed, Guid slide)
    {
        var timed = _advance.SelectedIndex == 1;
        if (!_slideSchedule.TryRead(out var schedule) || timed && _slideSeconds.Value is null) return;
        var settings = new PlaylistItemSettings(timed ? PlaylistAdvance.Timed : PlaylistAdvance.Default, timed ? (double)_slideSeconds.Value! : null,
            _slideFade.SelectedIndex > 0 ? TransitionCatalog.All[_slideFade.SelectedIndex - 1].Style : null, (double?)_slideFadeSeconds.Value, schedule);
        _engine.SetPlaylistItem(feed, slide, settings == new PlaylistItemSettings() ? null : settings);
    }

    /// <summary>The first entries on the slide page name what the feed says, so they follow it.</summary>
    private void ShowInherited() { if (Slide is not null && _pending is null) ShowSlide(); }

    private void OnEngineChanged(ChangeKind kind)
    {
        if (!ReferenceEquals(_engine.Project, _project) || _project.Mode != SetMode.Presentation) { _pending = null; Close(); return; }
        if (kind is ChangeKind.Structure or ChangeKind.PlaylistConfiguration) SchedulePreview?.RefreshSchedule();
        if (kind is ChangeKind.Structure) Select(Feed?.Id ?? Guid.Empty, Slide?.Id);
        else if (kind is ChangeKind.PlaylistConfiguration or ChangeKind.OutputConfiguration) { if (!_applying) ShowFeed(Slide?.Id); }
        else if (kind is ChangeKind.PlaylistStatus or ChangeKind.PlaybackCompleted or ChangeKind.Playback) ShowSlideState();
    }
}
