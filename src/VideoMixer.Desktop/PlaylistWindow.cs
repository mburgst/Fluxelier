using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed class PlaylistWindow : Window
{
    private static readonly string[] TransitionNames = ["Cut", "Dissolve", "Soft wipe", "Push"];
    private readonly MixerEngine _engine;
    private readonly MixerProject _project;
    private readonly ComboBox _feeds = new() { Name = "PlaylistFeed", MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox _slides = new() { Name = "PlaylistSlides", MinHeight = 96, MaxHeight = 270 };
    private readonly ComboBox _advance = new() { Name = "SlideAdvance", MinHeight = 40 };
    private readonly ComboBox _fade = new() { Name = "FeedTransition", ItemsSource = TransitionNames, MinHeight = 40 };
    private readonly ComboBox _slideFade = new() { Name = "SlideTransition", ItemsSource = new[] { "Feed default" }.Concat(TransitionNames).ToArray(), MinHeight = 40 };
    private readonly CheckBox _overrideFadeLength = new() { Content = "Set a duration for this transition", MinHeight = 36 };
    private readonly NumericUpDown _stillSeconds = Seconds("FeedStillSeconds", false), _slideSeconds = Seconds("SlideSeconds", false);
    private readonly NumericUpDown _fadeSeconds = Seconds("FeedFadeSeconds", true), _slideFadeSeconds = Seconds("SlideFadeSeconds", true);
    private readonly TextBlock _runtime = Ui.Help(""), _notice = Ui.Help("");
    private readonly Button _play, _playSlide, _stop, _pause, _output, _applyFeed, _applySlide;
    private bool _refreshing;
    private sealed record FeedChoice(LayerState Layer)
    {
        public override string ToString() => Layer.Name;
    }
    private sealed record SlideChoice(int Slot, ClipDefinition Clip)
    {
        public override string ToString() => $"{Slot + 1:00}   {Clip.Name}";
    }

    public PlaylistWindow(MixerEngine engine, Action<Guid> openOutput)
    {
        _engine = engine;
        _project = engine.Project;
        Title = "Fluxelier · Playlists";
        Width = 790; Height = 700; MinWidth = 640; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _play = Ui.Button("Play from start", () => Play(null), "primary");
        _playSlide = Ui.Button("Play from slide", () => { if (Slide is { } slide) Play(slide.Id); });
        _stop = Ui.Button("Stop feed", () => ControlFeed(ControlAction.StopLayer));
        _pause = Ui.Button("Pause", () => ControlFeed(ControlAction.PauseLayer));
        _output = Ui.Button("Open feed output", () => { if (Feed is { } feed) openOutput(feed.Id); });
        _applyFeed = Ui.Button("Apply feed defaults", ApplyFeed);
        _applySlide = Ui.Button("Apply slide settings", ApplySlide);
        var feedColumn = Ui.Stack(
            Ui.Card(Ui.Stack(Field("Feed", _feeds), _runtime, Buttons(_play, _pause, _stop), Buttons(_output)), 12),
            Ui.Card(Ui.Stack(Ui.Text("Playlist order", 15, bold:true), Ui.Help("Arrange slides in the matrix from left to right."), _slides, Buttons(_playSlide)), 12));
        var settingsColumn = Ui.Stack(
            Ui.Card(Ui.Stack(Ui.Text("Feed defaults", 15, bold:true), Field("Still duration (s)", _stillSeconds),
                Field("Transition", _fade), Field("Transition duration (s)", _fadeSeconds), Buttons(_applyFeed)), 12),
            Ui.Card(Ui.Stack(Ui.Text("Selected slide", 15, bold:true), Field("Advance", _advance), Field("Duration (s)", _slideSeconds),
                Field("Transition into this slide", _slideFade), _overrideFadeLength, _slideFadeSeconds, Buttons(_applySlide)), 12));
        var columns = Ui.Columns("*,*", feedColumn, settingsColumn);
        columns.ColumnSpacing = 12;
        columns.VerticalAlignment = feedColumn.VerticalAlignment = settingsColumn.VerticalAlignment = VerticalAlignment.Top;
        var content = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 8, Margin = new Thickness(14) };
        Ui.Place(content, new ScrollViewer { Content = columns, AllowAutoHide = false, Padding = new Thickness(0, 0, 8, 0) }, 0);
        Ui.Place(content, _notice, 0, 1);
        Content = content;

        _feeds.SelectionChanged += (_, _) => { if (!_refreshing) RefreshSlides(); };
        _slides.SelectionChanged += (_, _) => { if (!_refreshing) ReadSlideFields(); };
        _advance.SelectionChanged += (_, _) => RefreshButtons();
        _overrideFadeLength.IsCheckedChanged += (_, _) => RefreshButtons();
        _engine.Changed += OnEngineChanged;
        _engine.PerformanceLockChanged += RefreshButtons;
        Closed += (_, _) =>
        {
            _engine.Changed -= OnEngineChanged;
            _engine.PerformanceLockChanged -= RefreshButtons;
        };
    }

    private LayerState? Feed => (_feeds.SelectedItem as FeedChoice)?.Layer;
    private ClipDefinition? Slide => (_slides.SelectedItem as SlideChoice)?.Clip;

    private static NumericUpDown Seconds(string name, bool fade) => new()
    {
        Name = name, Minimum = fade ? 0 : (decimal)PlaylistSettings.MinimumSeconds,
        Maximum = fade ? (decimal)PlaylistSettings.MaximumTransitionSeconds : (decimal)ClipPlayback.MaximumSeconds,
        Increment = .1m, FormatString = "0.##", MinHeight = 36
    };

    private static Control Field(string name, Control control)
    {
        Avalonia.Automation.AutomationProperties.SetName(control, name);
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        var grid = Ui.Columns("*,*", Ui.Text(name, 12), control);
        grid.ColumnSpacing = 6;
        return grid;
    }

    private static WrapPanel Buttons(params Button[] buttons)
    {
        var panel = new WrapPanel();
        foreach (var button in buttons)
        {
            button.MinHeight = 40;
            button.Margin = new Thickness(0, 2, 6, 2);
            panel.Children.Add(button);
        }
        return panel;
    }

    public void Select(Guid feed, Guid? slide)
    {
        var rows = _project.Layers.Where(l => _engine.CanPlayPlaylist(l.Id)).Select(l => new FeedChoice(l)).ToArray();
        _refreshing = true;
        _feeds.ItemsSource = rows;
        _feeds.SelectedIndex = rows.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(rows, r => r.Layer.Id == feed));
        _refreshing = false;
        RefreshSlides(slide);
    }

    private void RefreshSlides(Guid? selected = null)
    {
        _refreshing = true;
        var feed = Feed;
        var clips = feed?.Clips.Select((clip, slot) => clip is not null && PlaylistSettings.Supports(clip.Kind) ? new SlideChoice(slot, clip) : null)
            .OfType<SlideChoice>().ToArray() ?? [];
        _slides.ItemsSource = clips;
        _slides.SelectedIndex = clips.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(clips, c => c.Clip.Id == selected));
        var defaults = feed?.Playlist ?? PlaylistSettings.Default;
        _stillSeconds.Value = (decimal)defaults.StillSeconds;
        _fade.SelectedIndex = (int)defaults.Transition;
        _fadeSeconds.Value = (decimal)defaults.TransitionSeconds;
        _refreshing = false;
        ReadSlideFields();
        RefreshRuntime();
    }

    private void ReadSlideFields()
    {
        var slide = Slide?.Slide ?? new();
        var defaults = Feed?.Playlist ?? PlaylistSettings.Default;
        var temporal = Slide is { } clip && ClipPlayback.Supports(clip.Kind);
        _advance.ItemsSource = temporal ? new[] { "Default · clip end", "After duration", "Clip end" }
            : new[] { "Feed duration", "After duration" };
        _advance.SelectedIndex = (int)slide.Advance;
        _slideSeconds.Value = (decimal)(slide.Seconds ?? defaults.StillSeconds);
        _slideFade.SelectedIndex = slide.Transition is { } style ? (int)style + 1 : 0;
        _overrideFadeLength.IsChecked = slide.TransitionSeconds is not null;
        _slideFadeSeconds.Value = (decimal)(slide.TransitionSeconds ?? defaults.TransitionSeconds);
        RefreshButtons();
    }

    private void RefreshRuntime()
    {
        var state = Feed is { } feed ? _engine.ReadPlaylist(feed.Id) : default;
        _runtime.Text = $"{state.Phase}\nNow  {state.Current?.Name ?? "—"}\nNext  {state.Next?.Name ?? "—"}";
        if (state.Error is { } error) _runtime.Text += "\n" + error;
        RefreshButtons();
    }

    private void RefreshButtons()
    {
        var state = Feed is { } feed ? _engine.ReadPlaylist(feed.Id) : default;
        var editable = !_engine.PerformanceLocked && Feed is not null;
        var slideEditable = editable && Slide is not null;
        _play.IsEnabled = _playSlide.IsEnabled = Slide is not null;
        _output.IsEnabled = Feed is not null;
        _pause.IsEnabled = state.Current is not null;
        _pause.Content = Feed?.Paused == true ? "Resume" : "Pause";
        _stop.IsEnabled = state.Phase != PlaylistPhase.Stopped;
        _applyFeed.IsEnabled = _stillSeconds.IsEnabled = _fade.IsEnabled = _fadeSeconds.IsEnabled = editable;
        _applySlide.IsEnabled = _advance.IsEnabled = _slideFade.IsEnabled = _overrideFadeLength.IsEnabled = slideEditable;
        _slideSeconds.IsEnabled = slideEditable && _advance.SelectedIndex == (int)PlaylistAdvance.Timed;
        _slideFadeSeconds.IsEnabled = slideEditable && _overrideFadeLength.IsChecked == true;
    }

    private void Play(Guid? clip)
    {
        if (Feed is { } feed && _engine.StartPlaylist(feed.Id, clip)) _notice.Text = "";
    }

    private void ControlFeed(ControlAction action)
    {
        if (Feed is { } feed) _engine.Execute(new(action, feed.Id));
    }

    private void ApplyFeed()
    {
        if (Feed is not { } feed || _stillSeconds.Value is not { } duration || _fadeSeconds.Value is not { } length ||
            !_engine.SetPlaylistDefaults(feed.Id, new((double)duration, (PlaylistTransition)_fade.SelectedIndex, (double)length)))
            _notice.Text = "Enter valid feed defaults.";
        else _notice.Text = "Feed defaults applied.";
    }

    private void ApplySlide()
    {
        if (Feed is not { } feed || Slide is not { } clip) return;
        var advance = (PlaylistAdvance)_advance.SelectedIndex;
        var timing = advance == PlaylistAdvance.Timed ? (double?)_slideSeconds.Value : null;
        var length = _overrideFadeLength.IsChecked == true ? (double?)_slideFadeSeconds.Value : null;
        if (advance == PlaylistAdvance.Timed && timing is null || _overrideFadeLength.IsChecked == true && length is null)
        {
            _notice.Text = "Enter a duration.";
            return;
        }
        var transition = _slideFade.SelectedIndex > 0 ? (PlaylistTransition?)(_slideFade.SelectedIndex - 1) : null;
        var edit = new PlaylistItemSettings(advance, timing, transition, length);
        _notice.Text = _engine.SetPlaylistItem(feed.Id, clip.Id, edit == new PlaylistItemSettings() ? null : edit)
            ? "Slide settings applied." : "The selected slide is unavailable.";
    }

    private void OnEngineChanged(ChangeKind kind)
    {
        if (!ReferenceEquals(_engine.Project, _project) || _project.Mode != SetMode.Presentation) { Close(); return; }
        if (kind is ChangeKind.Structure) Select(Feed?.Id ?? Guid.Empty, Slide?.Id);
        else if (kind is ChangeKind.PlaylistConfiguration) RefreshSlides(Slide?.Id);
        else if (kind is ChangeKind.PlaylistStatus or ChangeKind.PlaybackCompleted or ChangeKind.Playback) RefreshRuntime();
    }
}
