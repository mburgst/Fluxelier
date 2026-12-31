using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

/// <summary>
/// Everything that can become a clip, beside the matrix: the folders of this computer, the built-in generators and the sources that
/// the set already has. A picture goes into a slot with a double click or by dragging it there.
/// </summary>
internal sealed class MediaPanel : Grid
{
    internal enum Place { Files, Generators, Set }
    internal enum SourceFilter { All, Missing, Unused, Copies }

    private readonly MixerEngine _engine;
    private readonly ThumbnailCache _posters;
    private readonly FilmStrips _strips;
    private readonly UserSettings _settings;
    private readonly SegmentBar _places = new("Files", "Generators", "This set");
    private readonly Button _up, _folders, _add, _manage, _retry, _findMissing;
    private readonly ToggleButton _pin = new();
    private readonly Grid _path;
    private readonly TextBox _search = new() { PlaceholderText = "Search here and in the folders below…", MinHeight = 34 };
    private readonly ComboBox _filter = new()
    {
        ItemsSource = new[] { "All", "Missing", "Unused", "Copies" }, SelectedIndex = 0,
        Width = 108, MinHeight = 34, IsVisible = false
    };
    private readonly MediaTile[] _generatorTiles = [.. Generators()];
    internal ComboBox GeneratorFilter { get; } = new()
    {
        ItemsSource = new[] { "All types", "Animated", "Overlays", "Gallery", "Titles", "Tools", "Stage", "Favorites", "New visuals", "Backgrounds" },
        SelectedIndex = 0, Width = 120, MinHeight = 34, Margin = new Thickness(6, 0, 0, 0), IsVisible = false
    };
    internal Button Compare { get; }
    internal Button Favorite { get; }
    internal Button OpenLook { get; }
    internal event Action? OpenLookRequested;
    internal string[] VisibleVisuals() => Current == Place.Generators
        ? [.. _grid.Tiles.Select(tile => tile.Name).Where(GeneratorBrowser.Visuals.Contains)] : [];

    internal string[] ComparisonSources()
    {
        if (Current != Place.Generators) return [];
        var selected = _grid.Selection.Select(tile => tile.Name).Where(GeneratorBrowser.Visuals.Contains);
        return [.. selected.Concat(VisibleVisuals()).Distinct().Take(2)];
    }
    internal event Action? CompareRequested;
    private readonly MediaGrid _grid;
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _notice;
    private readonly Grid _missingNotice;
    private readonly TextBlock _message = Ui.Help(""), _count = Ui.Text("", 12, StudioColors.Muted), _missingCount = Ui.Text("", 12, StudioColors.Danger);
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private HashSet<string> _known = [], _missing = [];
    private MixerProject? _project;
    private MediaFolderPage? _page;
    private CancellationTokenSource? _reading;
    private IDisposable? _posterWish;
    private string? _folder;
    private bool _filling, _retryChooses;
    private MixerProject? _checkedProject;
    private string[] _paths = [];
    private CancellationTokenSource? _checking;
    private bool _checkPending;

    /// <summary>The chosen sources shall become clips.</summary>
    internal event Action<IReadOnlyList<MediaTile>>? Added;
    internal event Action<PointerPressedEventArgs, IReadOnlyList<MediaTile>>? Dragged;
    internal event Action<MediaTile>? Previewed;
    internal event Action? PostersNeeded, FindMissingRequested, SettingsChanged;
    /// <summary>Further commands for sources of the set.</summary>
    internal required Func<IReadOnlyList<MediaTile>, IEnumerable<Control>> Commands { get; init; }
    /// <summary>What can be done with all sources of the set.</summary>
    internal required Func<IEnumerable<Control>> SetCommands { get; init; }

    public MediaPanel(MixerEngine engine, ThumbnailCache posters, FilmStrips strips, UserSettings settings)
    {
        (_engine, _posters, _strips, _settings) = (engine, posters, strips, settings);
        RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto");
        RowSpacing = 6;

        _manage = Ui.Button("Manage ▾", OpenSetMenu, "small");
        ToolTip.SetTip(_manage, "Add sources, find missing files, clean up and make playback copies");
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Ui.Place(head, _places, 0);
        Ui.Place(head, _manage, 2);
        OpenLook = Ui.Button("Open look…", () => OpenLookRequested?.Invoke(), "small");
        OpenLook.IsVisible = false;
        OpenLook.MinHeight = 34;
        ToolTip.SetTip(OpenLook, "Review a saved generator and its clip effects. Right-click a generator in the matrix to save a look.");
        Ui.Place(head, OpenLook, 2);
        Ui.Place(this, head, 0);

        _up = Ui.BarButton("Up", IconKind.Up, OpenParent, IconRoom.IconOnly, "Folder above · Backspace");
        _folders = new Button { Content = "Choose a folder ▾", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 34 };
        Ui.WithIcon(_folders, IconKind.Folder);
        AutomationProperties.SetName(_folders, "Folder");
        _folders.Click += (_, _) => OpenFolderMenu();
        Ui.BarToggle(_pin, IconKind.Star, IconRoom.IconOnly);
        _pin.Content = "Keep this folder";
        AutomationProperties.SetName(_pin, "Keep this folder in the list");
        _pin.Click += (_, _) => PinFolder(_pin.IsChecked == true);
        _path = Ui.Columns("Auto,*,Auto", _up, _folders, _pin);
        _path.ColumnSpacing = 4;
        Ui.Place(this, _path, 0, 1);

        AutomationProperties.SetName(_search, "Search sources");
        AutomationProperties.SetName(_filter, "Filter set sources");
        ToolTip.SetTip(_filter, "Filter by missing original, unused source or assigned playback copy · F5 checks files again");
        _filter.Margin = new Thickness(6, 0, 0, 0);
        _filter.SelectionChanged += (_, _) => { if (!_filling && Current == Place.Set) ShowSources(); };
        AutomationProperties.SetName(GeneratorFilter, "Filter generators");
        GeneratorFilter.SelectionChanged += (_, _) => { if (!_filling && Current == Place.Generators) ShowSources(); };
        Ui.Place(this, Ui.Columns("*,Auto", _search, new Grid { Children = { _filter, GeneratorFilter } }), 0, 2);

        _grid = new MediaGrid
        {
            Poster = tile => tile.Clip is { } clip ? _posters.Get(clip.Id) : null,
            Length = tile => tile.Clip is { } clip ? _posters.LengthOf(clip.Id) : null,
            Moments = tile => tile.Clip is { Kind: SourceKind.Video } clip ? _strips.Get(clip.Source) : null,
            Describe = Describe, Badge = BadgeOf,
            InSet = tile => tile.Resource is null && tile.Clip is { } clip && clip.Kind != SourceKind.Generator && _known.Contains(clip.Source)
        };
        AutomationProperties.SetName(_grid, "Sources");
        _scroll = new ScrollViewer { Content = _grid, AllowAutoHide = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 6, 0) };
        _retry = Ui.Button("Try again", () => _ = _retryChooses ? ChooseFolder() : Read());
        _retry.HorizontalAlignment = HorizontalAlignment.Left;
        _notice = Ui.Stack(_message, _retry);
        _notice.VerticalAlignment = VerticalAlignment.Top;
        _notice.Margin = new Thickness(4, 10, 4, 0);
        _notice.IsVisible = false;
        _findMissing = Ui.Button("Find them…", () => FindMissingRequested?.Invoke(), "small");
        ToolTip.SetTip(_findMissing, "Search a folder for these files. You see what was found before anything changes.");
        _missingCount.VerticalAlignment = VerticalAlignment.Center;
        _missingNotice = Ui.Columns("*,Auto", _missingCount, _findMissing);
        _missingNotice.Margin = new Thickness(2, 0, 0, 0);
        _missingNotice.IsVisible = false;
        var sources = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        Ui.Place(sources, _missingNotice, 0);
        Ui.Place(sources, _scroll, 0, 1);
        Ui.Place(sources, _notice, 0, 1);
        Ui.Place(this, sources, 0, 3);

        _add = Ui.WithIcon(Ui.Button("Add", AddSelection, "primary"), IconKind.Add);
        _add.MinHeight = 36;
        Compare = Ui.Button("Compare…", () => CompareRequested?.Invoke(), "small");
        Compare.MinHeight = 36;
        Compare.IsVisible = false;
        AutomationProperties.SetName(Compare, "Compare generators");
        ToolTip.SetTip(Compare, "Preview two animated generators side by side. Select one or two to start with those visuals.");
        Favorite = Ui.BarButton("Favorite", IconKind.Star, ToggleFavorites, IconRoom.IconOnly);
        Favorite.Width = Favorite.MinHeight = 36;
        Favorite.IsVisible = false;
        var foot = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 5 };
        Ui.Place(foot, _count, 0);
        Ui.Place(foot, Favorite, 1);
        Ui.Place(foot, Compare, 2);
        Ui.Place(foot, _add, 3);
        Ui.Place(this, foot, 0, 4);

        _places.Chosen += _ => ShowPlace();
        _typing.Tick += (_, _) => { _typing.Stop(); _ = Read(checkFiles: false); };
        _search.TextChanged += (_, _) => { if (_filling) return; _typing.Stop(); _typing.Start(); };
        _search.KeyDown += (_, args) =>
        {
            if (args.Key == Key.F5) _ = Read(refresh: true);
            else if (args.Key == Key.Escape && _search.Text is { Length: > 0 }) _search.Text = "";
            else if (args.Key == Key.Down)
            {
                // Enter must act on the current query even when Down beats the typing timer.
                if (Current != Place.Files) _ = Read(checkFiles: false);
                if (!IsReading && _grid.IsVisible) _grid.Focus(NavigationMethod.Directional);
            }
            else return;
            args.Handled = true;
        };
        _grid.SelectionChanged += RefreshFooter;
        _grid.ViewChanged += AskForPosters;
        _grid.Opened += tile => { if (tile.Folder is { } folder) Open(folder); else Added?.Invoke([tile]); };
        _grid.AddRequested += AddSelection;
        _grid.Dragged += press => { if (_grid.Selection is { Count: > 0 } tiles) Dragged?.Invoke(press, tiles); };
        _grid.Rested += tile => { if (tile.Clip is { } clip && _posters.LengthOf(clip.Id) is > 0 and { } seconds) _ = _strips.Read(clip.Source, seconds); };
        _grid.KeyDown += (_, args) =>
        {
            if (args.KeyModifiers != KeyModifiers.None) return;
            if (args.Key == Key.Back) OpenParent();
            else if (args.Key == Key.Space && _grid.Selection is [{ Folder: null } tile]) Previewed?.Invoke(tile);
            else if (args.Key == Key.F5) _ = Read(refresh: true);
            else return;
            args.Handled = true;
        };
        _grid.ContextRequested += (_, args) => { if (OpenTileMenu()) args.Handled = true; };
        _strips.Changed += _grid.InvalidateVisual;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, args) =>
        {
            // The main window takes what is dropped onto the sources of the set.
            if (Current == Place.Set) return;
            // Only a folder from outside makes sense here. What comes from the list itself belongs into the matrix.
            args.DragEffects = args.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Link : DragDropEffects.None;
            args.Handled = true;
        });
        AddHandler(DragDrop.DropEvent, (_, args) =>
        {
            if (Current == Place.Set) return;
            args.Handled = true;
            if (args.DataTransfer.TryGetFiles()?.Select(item => item.TryGetLocalPath()).OfType<string>().FirstOrDefault() is { } path) _ = OpenPlaceOf(path);
        });
        RefreshPath();
        RefreshFooter();
    }

    internal MediaGrid Sources => _grid;
    internal TextBox SearchBox => _search;
    internal SourceFilter Filter
    {
        get => (SourceFilter)_filter.SelectedIndex;
        set => _filter.SelectedIndex = (int)value;
    }
    internal Button AddButton => _add;
    internal Button ManageButton => _manage;
    internal string? MissingNotice => _missingNotice.IsVisible ? _missingCount.Text : null;
    internal string? Folder => _folder;
    internal bool IsReading => _reading is not null || _typing.IsEnabled;
    internal string? Notice => _notice.IsVisible ? _message.Text : null;
    internal IReadOnlyList<MediaTile> Selection => [.. _grid.Selection.Where(tile => tile.Clip is not null)];
    internal IEnumerable<ClipDefinition> VisiblePosters => IsEffectivelyVisible ? _grid.InView.Select(tile => tile.Clip).OfType<ClipDefinition>() : [];

    internal Place Current => (Place)_places.SelectedIndex;

    internal void ShowPlace(Place? place = null)
    {
        if (place is { } wanted) _places.SelectedIndex = (int)wanted;
        var generators = _engine.Project.Mode == SetMode.Vj;
        _places[(int)Place.Generators].IsEnabled = generators;
        if (!generators && Current == Place.Generators) _places.SelectedIndex = (int)Place.Files;
        _filling = true;
        _search.Text = "";
        Filter = SourceFilter.All;
        GeneratorFilter.SelectedIndex = 0;
        _filling = false;
        _search.PlaceholderText = Current switch { Place.Files => "Search here and in the folders below…", Place.Generators => "Name or style…", _ => "Name or path…" };
        _path.IsVisible = Current == Place.Files;
        _filter.IsVisible = Current == Place.Set;
        _manage.IsVisible = Current == Place.Set;
        OpenLook.IsVisible = Favorite.IsVisible = Compare.IsVisible = GeneratorFilter.IsVisible = Current == Place.Generators;
        _missingNotice.IsVisible = false;
        _grid.ClearSelection();
        _ = Read(refresh: true);
    }

    /// <summary>The tab came into view. Nothing touches a drive before that.</summary>
    internal void Open()
    {
        if (!ReferenceEquals(_project, _engine.Project))
        {
            _folder ??= _settings.MediaFolder ?? StartFolder;
            ShowPlace();
        }
        else if (Current == Place.Generators && _engine.Project.Mode != SetMode.Vj) ShowPlace(Place.Files);
        else if (Current != Place.Files || _page is null) _ = Read(refresh: true);
        else RefreshSet();
        AskForPosters();
    }

    private static string StartFolder => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) is { Length: > 0 } videos
        ? videos : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    internal void Open(string folder)
    {
        _folder = folder;
        if (_settings.MediaFolder != folder) { _settings.MediaFolder = folder; SettingsChanged?.Invoke(); }
        _scroll.Offset = default;
        ShowPlace(Place.Files);
        RefreshPath();
    }

    private void OpenParent() { if (Current == Place.Files && _page?.Parent is { } parent) Open(parent); }

    private async Task OpenPlaceOf(string path) => Open(await Task.Run(() => Directory.Exists(path) ? path : Path.GetDirectoryName(path)) ?? path);

    private async Task Read(bool checkFiles = true, bool refresh = false)
    {
        _typing.Stop();
        _reading?.Cancel();
        _reading = null;
        var words = _search.Text?.Trim() ?? "";
        if (Current != Place.Files)
        {
            _page = null;
            if (Current == Place.Set && checkFiles) RequestFileCheck(refresh);
            ShowSources();
            return;
        }
        if (_folder is not { } folder) return;
        using var reading = new CancellationTokenSource();
        _reading = reading;
        // A drive that answers slowly gets a word, a fast one does not flicker.
        using var slow = DispatcherTimer.RunOnce(() => { if (_reading == reading) Tell("Reading…"); }, TimeSpan.FromMilliseconds(400));
        try
        {
            var page = await Task.Run(() => words.Length == 0 ? MediaFolder.Read(folder, reading.Token) : MediaFolder.Search(folder, words, reading.Token), reading.Token);
            if (_reading != reading) return;
            _page = page;
            Show([.. page.Entries.Select(entry => entry.Kind is { } kind
                ? new MediaTile { Name = entry.Name, Clip = new() { Name = entry.Name, Kind = kind, Source = entry.Path } }
                : new MediaTile { Name = entry.Name, Folder = entry.Path })]);
            Tell(page.Entries.Count > 0 ? null : words.Length > 0 ? "Nothing found." : "No folders, videos, images, GIFs, APNGs or shaders here.", page.Entries.Count == 0 && words.Length == 0 ? "Choose a folder…" : null);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            if (_reading != reading) return;
            _page = new(folder, Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)), [], true);
            Show([]);
            Tell("This folder cannot be read. " + error.Message, "Try again");
        }
        finally { if (_reading == reading) _reading = null; }
        RefreshPath();
    }

    private void Show(IReadOnlyList<MediaTile> tiles)
    {
        RememberSet();
        _grid.Show(tiles);
        RefreshFooter();
    }

    private void Tell(string? message, string? action = null)
    {
        _notice.IsVisible = message is not null;
        _message.Text = message ?? "";
        _retry.IsVisible = action is not null;
        _retry.Content = action ?? "";
        _retryChooses = action == "Choose a folder…";
        _grid.IsVisible = message is null;
    }

    private static IEnumerable<MediaTile> Generators() => GeneratorCatalog.Names.Select(name => new MediaTile
    {
        Name = name, Clip = new() { Name = name, Source = name, Kind = SourceKind.Generator, PadColor = 49 }
    });

    private void ShowSources()
    {
        var words = (_search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Fits(string name, string? path = null) => words.All(word =>
            name.Contains(word, StringComparison.CurrentCultureIgnoreCase) || path?.Contains(word, StringComparison.OrdinalIgnoreCase) == true);
        if (Current == Place.Generators)
        {
            var filter = (GeneratorBrowser.Filter)GeneratorFilter.SelectedIndex;
            Show([.. _generatorTiles.Where(tile => GeneratorBrowser.Matches(tile.Name, filter, _settings.FavoriteGenerators) &&
                Fits(tile.Name, GeneratorBrowser.Keywords(tile.Name)))]);
            Tell(_grid.Tiles.Count > 0 ? null : filter == GeneratorBrowser.Filter.Favorites && _settings.FavoriteGenerators.Count == 0
                ? "No favorites yet. Choose All types, select one or more generators and press the star."
                : "No matches. Try fewer words or choose All types.");
            return;
        }
        var project = _engine.Project;
        var resources = Filter switch
        {
            SourceFilter.Missing => project.Resources.Where(IsMissing),
            SourceFilter.Unused => Unused(project),
            SourceFilter.Copies => project.Resources.Where(resource => resource.Proxy is not null),
            _ => project.Resources.AsEnumerable()
        };
        Show([.. resources.Where(resource => Fits(resource.Name, resource.Kind.IsFileBacked() ? resource.Source : null))
            .OrderByDescending(IsMissing).Select(Tile)]);
        ShowMissing();
        Tell(_grid.Tiles.Count > 0 ? null : words.Length > 0 ? "Nothing found." : Filter switch
        {
            SourceFilter.Missing => _checking is null ? "No missing files." : "Checking files…",
            SourceFilter.Unused => "All sources are in use.",
            SourceFilter.Copies => "No playback copies assigned.",
            _ => "This set has no sources yet. Drag files here to collect them, or into the matrix to use them at once."
        });

        static IEnumerable<MediaResource> Unused(MixerProject project)
        {
            var used = ResourceCatalog.EnumerateUses(project).Select(use => use.ResourceId).ToHashSet();
            return project.Resources.Where(resource => !used.Contains(resource.Id));
        }
    }

    private static MediaTile Tile(MediaResource resource) => new()
    {
        Name = resource.Name, Resource = resource.Id, Clip = resource.CreateClip() with { Id = resource.Id }
    };

    private bool IsMissing(MediaResource resource) => resource.Kind.IsFileBacked() && _missing.Contains(resource.Source);
    private MediaResource? ResourceOf(MediaTile tile) => tile.Resource is { } id ? _engine.Project.Resources.FirstOrDefault(resource => resource.Id == id) : null;

    private (string, bool)? BadgeOf(MediaTile tile) => tile.Clip is not { } clip ? null
        : clip.Kind == SourceKind.Generator && Current == Place.Generators && _settings.FavoriteGenerators.Contains(clip.Source)
            ? (GeneratorBrowser.IsOverlay(clip.Source) ? "★ Alpha" : "★", false)
        : clip.Kind == SourceKind.Generator && GeneratorBrowser.IsOverlay(clip.Source) ? ("Alpha", false)
        : ResourceOf(tile) is { } resource && IsMissing(resource) ? ("Missing", true)
        : _posters.IsHap(clip.Id) ? ("Hap", false)
        : ResourceOf(tile)?.Proxy is { } copy ? (copy.FullSize ? "Hap copy" : "Small copy", false) : null;

    private string? Describe(MediaTile tile)
    {
        if (tile.Folder is { } folder) return folder;
        if (tile.Clip is not { } clip) return null;
        if (clip.Kind == SourceKind.Generator)
            return clip.Source + "\n" + GeneratorBrowser.Description(clip.Source);
        var lines = new List<string?> { clip.Kind == SourceKind.LiveCapture ? "Windows video device" : clip.Source, _posters.DetailsOf(clip.Id) };
        if (ResourceOf(tile) is { } resource)
        {
            var uses = ResourceCatalog.EnumerateUses(_engine.Project).Where(use => use.ResourceId == resource.Id).ToArray();
            lines.Add("In this set: " + ClipPresentation.ResourceUsage(uses.Count(use => use.Clip.Patch is null), uses.Count(use => use.Clip.Patch is not null)));
            lines.Add(resource.Attribution);
        }
        return string.Join('\n', lines.Where(line => !string.IsNullOrEmpty(line)));
    }

    // Keep at most one blocked network read and the latest request. Searching and filtering never touch the drives.
    private void RequestFileCheck(bool refresh)
    {
        var project = _engine.Project;
        var paths = project.Resources.Where(resource => resource.Kind.IsFileBacked()).Select(resource => resource.Source).Distinct().ToArray();
        var changed = !ReferenceEquals(_checkedProject, project) || !_paths.SequenceEqual(paths);
        if (!changed && !refresh) return;
        if (!ReferenceEquals(_checkedProject, project)) _missing.Clear();
        else if (changed) _missing.IntersectWith(paths);
        (_checkedProject, _paths) = (project, paths);
        if (_checking is null) _ = CheckFiles();
        else
        {
            // Coalesce F5 presses into one follow-up, even if the same share is still responding.
            _checkPending = true;
            if (changed) _checking.Cancel();
        }
    }

    private async Task CheckFiles()
    {
        do
        {
            _checkPending = false;
            var project = _checkedProject;
            var paths = _paths;
            using var check = new CancellationTokenSource();
            _checking = check;
            try
            {
                var missing = await MissingFiles.FindAsync(paths, check.Token);
                if (!check.IsCancellationRequested && ReferenceEquals(project, _engine.Project)) _missing = missing;
            }
            catch (OperationCanceledException) when (check.IsCancellationRequested) { }
            finally { _checking = null; }
        } while (_checkPending);
        if (Current == Place.Set && ReferenceEquals(_checkedProject, _engine.Project) && ReferenceEquals(_project, _engine.Project))
            ShowSources();
    }

    internal void UpdateMissing(MixerProject project, string[] paths, HashSet<string> missing)
    {
        if (!ReferenceEquals(project, _engine.Project) || !ReferenceEquals(project, _checkedProject)) return;
        // A manual check may cover only the selection. Keep the other badges intact.
        _missing.ExceptWith(paths);
        _missing.UnionWith(missing);
        if (_checking is not null)
        {
            // An older scan could otherwise overwrite the manual result.
            _checkPending = true;
            _checking.Cancel();
        }
        if (Current == Place.Set && ReferenceEquals(project, _project)) ShowSources();
    }

    private void ShowMissing()
    {
        var count = _engine.Project.Resources.Count(IsMissing);
        _missingCount.Text = count == 1 ? "1 file is missing." : $"{count} files are missing.";
        _missingNotice.IsVisible = count > 0;
        _findMissing.IsEnabled = !_engine.PerformanceLocked;
    }

    /// <summary>Shows these sources of the set and selects them.</summary>
    internal void Select(IEnumerable<Guid> resources)
    {
        ShowPlace(Place.Set);
        _grid.Select(resources.Select(id => id.ToString()));
    }

    private void RememberSet()
    {
        _project = _engine.Project;
        _known = _project.Resources.Select(resource => resource.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The set changed, for example because a clip was added.</summary>
    internal void RefreshSet()
    {
        if (_checkedProject is not null && !ReferenceEquals(_checkedProject, _engine.Project))
        {
            _checkPending = false;
            _checking?.Cancel();
            _checkedProject = null;
            _paths = [];
            _missing.Clear();
        }
        if (_project is null || !IsEffectivelyVisible) return;
        // Another set may hold the same sources. What was selected before has no meaning in it.
        if (!ReferenceEquals(_project, _engine.Project)) { ShowPlace(); return; }
        _places[(int)Place.Generators].IsEnabled = _engine.Project.Mode == SetMode.Vj;
        if (Current == Place.Set) { _ = Read(); return; }
        if (Current == Place.Generators && _engine.Project.Mode != SetMode.Vj) { ShowPlace(Place.Files); return; }
        RememberSet();
        _grid.InvalidateVisual();
        RefreshFooter();
    }

    internal void RefreshPosters() { if (IsEffectivelyVisible) _grid.InvalidateVisual(); }

    // Scrolling brings many rows into view, so the wish waits until it slows down.
    private void AskForPosters() => _posterWish ??= DispatcherTimer.RunOnce(() => { _posterWish = null; PostersNeeded?.Invoke(); }, TimeSpan.FromMilliseconds(90));

    private void RefreshPath()
    {
        var name = _folder is null ? "Choose a folder" : Path.GetFileName(Path.TrimEndingDirectorySeparator(_folder)) is { Length: > 0 } last ? last : _folder;
        _folders.Content = name + " ▾";
        ToolTip.SetTip(_folders, _folder);
        _up.IsEnabled = _page?.Parent is not null;
        _pin.IsChecked = _folder is not null && _settings.MediaFolders.Contains(_folder, StringComparer.OrdinalIgnoreCase);
        _pin.IsEnabled = _folder is not null;
        Ui.WithIcon(_pin, _pin.IsChecked == true ? IconKind.StarFilled : IconKind.Star, IconRoom.IconOnly);
        ToolTip.SetTip(_pin, _pin.IsChecked == true ? "Take this folder out of the list" : "Keep this folder in the list");
    }

    private void RefreshFooter()
    {
        var tiles = Selection;
        var selected = tiles.Count;
        if (Current == Place.Generators)
        {
            Favorite.IsEnabled = selected > 0;
            var marked = selected > 0 && tiles.All(tile => _settings.FavoriteGenerators.Contains(tile.Name));
            Ui.WithIcon(Favorite, marked ? IconKind.StarFilled : IconKind.Star, IconRoom.IconOnly);
            var label = marked ? "Remove from favorites" : "Add to favorites";
            AutomationProperties.SetName(Favorite, label);
            ToolTip.SetTip(Favorite, selected == 0 ? "Select generators to mark as favorites" : label + " on this computer");
        }
        var files = _grid.Tiles.Count(tile => tile.Folder is null);
        _count.Text = selected > 0 ? $"{selected} selected" : files == 0 ? "" : (files == 1 ? "1 source" : $"{files} sources") + (_page is { Complete: false } ? " · more than shown" : "");
        _add.IsEnabled = selected > 0 && !_engine.PerformanceLocked;
        Compare.IsEnabled = Current == Place.Generators && _grid.Tiles.Any(tile => GeneratorBrowser.Visuals.Contains(tile.Name));
    }

    internal void SetDestination(string name) => ToolTip.SetTip(_add, $"Puts the selected sources into the next free slots of {name} · Enter or double click");

    private void AddSelection() { if (Selection is { Count: > 0 } tiles) Added?.Invoke(tiles); }

    private void ToggleFavorites()
    {
        if (Current != Place.Generators || Selection is not { Count: > 0 } tiles) return;
        var favorites = _settings.FavoriteGenerators;
        if (tiles.All(tile => favorites.Contains(tile.Name)))
            favorites.RemoveAll(name => tiles.Any(tile => tile.Name == name));
        else
            foreach (var tile in tiles)
                if (!favorites.Contains(tile.Name)) favorites.Add(tile.Name);
        SettingsChanged?.Invoke();
        if (GeneratorFilter.SelectedIndex == (int)GeneratorBrowser.Filter.Favorites) ShowSources();
        else { RefreshFooter(); _grid.InvalidateVisual(); }
    }

    private void PinFolder(bool keep)
    {
        if (_folder is not { } folder) return;
        _settings.MediaFolders.RemoveAll(entry => string.Equals(entry, folder, StringComparison.OrdinalIgnoreCase));
        if (keep) _settings.MediaFolders.Add(folder);
        SettingsChanged?.Invoke();
        RefreshPath();
    }

    private void OpenFolderMenu()
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        void Add(string label, string path)
        {
            var item = Ui.MenuAction(label, () => Open(path));
            ToolTip.SetTip(item, path);
            menu.Items.Add(item);
        }
        foreach (var path in _settings.MediaFolders) Add("★  " + (Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path), path);
        if (_settings.MediaFolders.Count > 0) menu.Items.Add(new Separator());
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var (label, path) in new[] { ("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)), ("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
            ("Downloads", home.Length > 0 ? Path.Combine(home, "Downloads") : ""), ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)) })
            if (path.Length > 0) Add(label, path);
        menu.Items.Add(new Separator());
        // Only the letters: a question about its state would wait for a network drive that is gone.
        foreach (var drive in Environment.GetLogicalDrives()) Add(drive, drive);
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuAction("Choose a folder…", () => _ = ChooseFolder()));
        menu.ShowAt(_folders);
    }

    private async Task ChooseFolder()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folder with media files" });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is { } folder) Open(folder);
    }

    private bool OpenTileMenu()
    {
        if (_grid.Selection is not { Count: > 0 } tiles) return false;
        var menu = new MenuFlyout();
        if (tiles is [{ Folder: { } folder }])
        {
            menu.Items.Add(Ui.MenuAction("Open", () => Open(folder)));
            var all = Ui.MenuAction("Add all files in it", () => Added?.Invoke(tiles));
            all.IsEnabled = !_engine.PerformanceLocked;
            menu.Items.Add(all);
        }
        else
        {
            var add = Ui.MenuAction(tiles.Count == 1 ? "Add to the matrix" : $"Add {tiles.Count} sources to the matrix", AddSelection);
            add.IsEnabled = _add.IsEnabled;
            menu.Items.Add(add);
            if (tiles is [{ Clip: { } clip } tile])
            {
                if (!GeneratorCatalog.IsAdjustment(clip)) menu.Items.Add(Ui.MenuAction("Preview…", () => Previewed?.Invoke(tile)));
                if (clip.Kind.IsFileBacked()) menu.Items.Add(Ui.MenuAction("Show in Explorer", () => _ = ShowInExplorer(clip.Source)));
            }
            if (tiles.All(tile => tile.Resource is not null) && Commands(tiles).ToArray() is { Length: > 0 } commands)
            {
                menu.Items.Add(new Separator());
                foreach (var command in commands) menu.Items.Add(command);
            }
        }
        menu.ShowAt(_grid, showAtPointer: true);
        return true;
    }

    private void OpenSetMenu()
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var command in SetCommands()) menu.Items.Add(command);
        menu.ShowAt(_manage);
    }

    private async Task ShowInExplorer(string path)
    {
        if (Path.GetDirectoryName(path) is { } folder && TopLevel.GetTopLevel(this) is { } window)
            await window.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
    }
}
