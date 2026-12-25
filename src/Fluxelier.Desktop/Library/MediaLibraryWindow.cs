using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed record ResourceDrag(MixerProject Project, Guid[] ResourceIds, long EditRevision);
internal static class ResourceTransfer
{
    internal static readonly DataFormat<ResourceDrag> Format = DataFormat.CreateInProcessFormat<ResourceDrag>("videomixer-resources");
}

/// <summary>Paged source browser; selection never launches media. Uses the host's shared poster cache.</summary>
internal sealed class MediaLibraryWindow : Window
{
    private const int PageSize = 16;
    private readonly MixerEngine _engine;
    private readonly ThumbnailCache _thumbnails;
    private readonly MediaProbeCache _probes;
    private int _probeVersion;
    private readonly TextBox _search = new() { PlaceholderText = "Search name, file or origin…", MinHeight = 44 };
    private readonly ComboBox _type = new() { ItemsSource = new[] { "All types", "Video", "Image", "Gif", "Shader", "Generator", "Live input", "Spout" }, SelectedIndex = 0, Width = 132, MinHeight = 44 };
    private readonly CheckBox _missing = new() { Content = "Missing only", MinHeight = 44 };
    private readonly StackPanel _rows = new() { Spacing = 6 };
    private readonly ScrollViewer _results = new() { AllowAutoHide = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBlock _summary = Ui.Help(""), _destination = Ui.Text("",12,StudioColors.Accent), _status = Ui.Help("Drop local files here to add reusable sources.");
    private readonly HashSet<Guid> _selected = [];
    private readonly List<(MediaResource Resource, Image Image, CheckBox Selected, TextBlock State)> _views = [];
    private readonly Button _previous, _next, _insert, _remove, _cancel, _import, _inspect, _relink, _findMissing, _youtube, _shadertoy, _createProxies;
    private readonly ProgressBar _proxyProgress = new() { Minimum = 0, Maximum = 1, Height = 6, IsVisible = false };
    private MixerProject _project;
    private Dictionary<Guid, (int Clips, int Patches)> _usage = [];
    private List<MediaResource> _filtered = [];
    private List<ClipDefinition> _posters = [];
    private int _page;
    private bool _refreshing;
    private bool _busy;
    internal Button PreviewButton { get; }
    public event Action? VisibleResourcesChanged, ImportRequested, CancelImportRequested, YoutubeRequested, ShadertoyRequested;
    public event Action<IReadOnlyList<Guid>>? InsertRequested, RemoveRequested, CreateProxiesRequested;
    public event Action<Guid>? InspectRequested, RelinkRequested, PreviewRequested;
    public event Action<IReadOnlyList<Guid>>? FindMissingRequested;
    public event Action<bool>? DraggingChanged;
    public IEnumerable<ClipDefinition> VisiblePosters => _posters;
    public IReadOnlyList<Guid> SelectedIds => _engine.Project.Resources.Where(r => _selected.Contains(r.Id)).Select(r => r.Id).ToArray();

    public MediaLibraryWindow(MixerEngine engine, ThumbnailCache thumbnails, MediaProbeCache probes)
    {
        _engine = engine; _project = engine.Project; _thumbnails = thumbnails; _probes = probes;
        Title = $"{Program.ProductName} · Media library"; Width = 760; Height = 730; MinWidth = 650; MinHeight = 460;
        var root = new Grid { Margin = new Thickness(18), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto,Auto,Auto"), RowSpacing = 10 };
        _import = Ui.Button("Add files…", () => ImportRequested?.Invoke(), "primary");
        _youtube = Ui.Button("YouTube…", () => YoutubeRequested?.Invoke());
        _shadertoy = Ui.Button("Shadertoy…", () => ShadertoyRequested?.Invoke());
        var refresh = Ui.Button("Refresh",RefreshCatalog);
        foreach (var button in new[] { refresh, _youtube, _shadertoy, _import }) button.Classes.Add("dialogAction");
        Ui.Place(root, Ui.Columns("*,Auto",Ui.Text("Media library",23,bold:true),Ui.Row(refresh,_youtube,_shadertoy,_import)),0);
        AutomationProperties.SetName(_search,"Search media sources");
        AutomationProperties.SetName(_type,"Media type");
        Ui.Place(root,Ui.Columns("*,Auto,Auto",_search,_type,_missing),0,1);
        _previous = Ui.Button("‹", () => { _page--; Rebuild(resetScroll: true); });
        _next = Ui.Button("›", () => { _page++; Rebuild(resetScroll: true); });
        _previous.MinWidth = _next.MinWidth = 44;
        _previous.Classes.Add("dialogAction"); _next.Classes.Add("dialogAction");
        AutomationProperties.SetName(_previous,"Previous results page"); ToolTip.SetTip(_previous,"Previous results page");
        AutomationProperties.SetName(_next,"Next results page"); ToolTip.SetTip(_next,"Next results page");
        var selectResults = Ui.Button("Select results", () => { _selected.UnionWith(_filtered.Select(r => r.Id)); RefreshSelection(); }, "dialogAction");
        var clearSelection = Ui.Button("Clear", () => { _selected.Clear(); RefreshSelection(); }, "dialogAction");
        AutomationProperties.SetName(clearSelection,"Clear source selection");
        Ui.Place(root,Ui.Columns("*,Auto,Auto,Auto,Auto",_summary,selectResults,clearSelection,_previous,_next),0,2);
        _results.Content = _rows;
        Ui.Place(root,_results,0,3);
        _insert = Ui.Button("Insert selected", () => InsertRequested?.Invoke(SelectedIds), "primary");
        _remove = Ui.Button("Remove unused", () => RemoveRequested?.Invoke(SelectedIds));
        ToolTip.SetTip(_remove, "Remove selected sources that have no clip placements or node patches.");
        PreviewButton=Ui.Button("Preview source…",() => { if(SelectedIds.Count==1) PreviewRequested?.Invoke(SelectedIds[0]); });
        _createProxies = Ui.Button("Create video proxies", () => CreateProxiesRequested?.Invoke(SelectedIds));
        ToolTip.SetTip(_createProxies,"Prepare local proxies for the selected videos, including selections on other pages.");
        Ui.Place(root,Ui.Stack(_destination,Ui.DialogFooter(_remove,PreviewButton,_createProxies,_insert)),0,5);
        _inspect = Ui.Button("Inspect…", () => { if (SelectedIds.Count == 1) InspectRequested?.Invoke(SelectedIds[0]); });
        _relink = Ui.Button("Relink…", () => { if (SelectedIds.Count == 1) RelinkRequested?.Invoke(SelectedIds[0]); });
        _findMissing = Ui.Button("Find missing…", () => FindMissingRequested?.Invoke(SelectedIds));
        foreach (var button in new[] { _inspect,_relink,_findMissing }) button.Classes.Add("dialogAction");
        ToolTip.SetTip(_findMissing,"Search a folder for missing selected sources; clear selection to search for all missing sources. Review matches before applying.");
        Ui.Place(root,new Expander { Header = "File tools · details / relink", HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = Ui.Row(_inspect,_relink,_findMissing) },0,4);
        _cancel = Ui.Button("Cancel operation", () => CancelImportRequested?.Invoke()); _cancel.IsVisible = false;
        _cancel.Classes.Add("dialogAction");
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        AutomationProperties.SetName(_proxyProgress,"Video proxy batch progress");
        Ui.Place(footer,Ui.Stack(_status,_proxyProgress),0); Ui.Place(footer,_cancel,1); Ui.Place(root,footer,0,6);
        Content = root;
        _search.TextChanging += (_,_) => ResetResults();
        _type.SelectionChanged += (_,_) => ResetResults();
        _missing.IsCheckedChanged += (_,_) => ResetResults();
        _engine.PerformanceLockChanged += RefreshSelection;
        Closed += (_,_) => _engine.PerformanceLockChanged -= RefreshSelection;
        RefreshCatalog();
    }

    internal void SetSearch(string text) => _search.Text = text;
    public void SetDestination(string name, int slot) => _destination.Text = $"Insert into {name} · slot {slot+1:00} · occupied clips move right";
    public void SetStatus(string text) { _status.Text = text; ToolTip.SetTip(_status,text); }
    public void SetBusy(bool busy)
    {
        _busy = busy; _cancel.IsVisible = busy;
        if (!busy) _proxyProgress.IsVisible = false;
        RefreshSelection();
    }
    public void SetProxyProgress(double fraction)
    { _proxyProgress.Value = fraction; _proxyProgress.IsVisible = true; }
    public void SelectResources(IEnumerable<Guid> ids)
    { _selected.Clear(); _selected.UnionWith(ids); RefreshSelection(); }
    public void RefreshCatalog()
    {
        var projectChanged = !ReferenceEquals(_project,_engine.Project);
        if (projectChanged) { _project = _engine.Project; _selected.Clear(); _page = 0; }
        _usage = ResourceCatalog.EnumerateUses(_project).GroupBy(use => use.ResourceId).ToDictionary(group => group.Key,
            group => (group.Count(use => use.Clip.Patch is null), group.Count(use => use.Clip.Patch is not null)));
        _selected.IntersectWith(_project.Resources.Select(r => r.Id)); Rebuild(resetScroll: projectChanged);
    }
    private void ResetResults() { _page = 0; Rebuild(resetScroll: true); }
    private void Rebuild(bool resetScroll = false)
    {
        var query = _search.Text?.Trim() ?? "";
        var type = _type.SelectedItem as string;
        _filtered = _engine.Project.Resources.Where(r => (type == "All types" || type == (r.Kind == SourceKind.LiveCapture ? "Live input" : r.Kind.ToString())) &&
            (query.Length == 0 || r.Name.Contains(query,StringComparison.OrdinalIgnoreCase) || r.Kind != SourceKind.LiveCapture && r.Source.Contains(query,StringComparison.OrdinalIgnoreCase) || r.OriginUrl?.Contains(query,StringComparison.OrdinalIgnoreCase) == true) &&
            (_missing.IsChecked != true || IsMissing(r))).ToList();
        var page = Math.Clamp(_page,0,Math.Max(0,(_filtered.Count-1)/PageSize));
        if (resetScroll || page != _page) _results.Offset = default;
        _page = page;
        _views.Clear(); _rows.Children.Clear(); _posters.Clear();
        if (_filtered.Count == 0)
            _rows.Children.Add(Ui.Card(Ui.Help(_project.Resources.Count == 0
                ? "Add files to start your media library."
                : "No sources match these filters."),12));
        foreach (var resource in _filtered.Skip(_page*PageSize).Take(PageSize))
        {
            _posters.Add(resource.CreateClip() with { Id = resource.Id });
            var selected = new CheckBox
            {
                IsChecked = _selected.Contains(resource.Id), Background = Brushes.Transparent,
                MinWidth = 44, MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(selected,$"Select {resource.Name}");
            var image = new Image { Width = 96, Height = 54, Stretch = Stretch.Uniform };
            var state = Ui.Text("",10,StudioColors.Muted);
            var detail = Ui.Stack(Ui.Text(resource.Name,14,bold:true),state); detail.Spacing = 4;
            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("106,*"), MinHeight = 60, Background = Brushes.Transparent };
            Ui.Place(body,image,0); Ui.Place(body,detail,1);
            ToolTip.SetTip(body,resource.Kind == SourceKind.LiveCapture ? "Windows video device" :
                resource.Source+(resource.Attribution is { } attribution ? "\n"+attribution : ""));
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*"), ColumnSpacing = 4 };
            Ui.Place(row,selected,0); Ui.Place(row,body,1);
            var card = new Border
            {
                Child = row, Padding = new Thickness(8,4), CornerRadius = new CornerRadius(6),
                Background = Ui.Brush(StudioColors.Raised), BorderThickness = new Thickness(2,0,0,0),
                BorderBrush = selected.IsChecked == true ? Ui.Brush(StudioColors.Accent) : Brushes.Transparent
            };
            _rows.Children.Add(card);
            _views.Add((resource,image,selected,state));
            selected.IsCheckedChanged += (_,_) =>
            {
                card.BorderBrush = selected.IsChecked == true ? Ui.Brush(StudioColors.Accent) : Brushes.Transparent;
                if (_refreshing) return;
                if (selected.IsChecked == true) _selected.Add(resource.Id); else _selected.Remove(resource.Id);
                RefreshSelection();
            };
            WireDrag(body,resource.Id);
        }
        _previous.IsEnabled = _page > 0; _next.IsEnabled = (_page+1)*PageSize < _filtered.Count;
        RefreshAvailability(); RefreshSelection(); VisibleResourcesChanged?.Invoke(); RefreshPosters();
    }
    private static bool IsMissing(MediaResource resource) => resource.Kind.IsFileBacked() && !File.Exists(resource.Source);
    public void RefreshMetadata() { if (_probeVersion != _probes.Version) RefreshAvailability(); }
    public void RefreshAvailability()
    {
        _probeVersion = _probes.Version;
        foreach (var (resource,_,_,state) in _views)
        {
            var missing = resource.Kind.IsFileBacked() && _thumbnails.IsMissing(resource.Source);
            var (clips, patches) = _usage.GetValueOrDefault(resource.Id);
            var uses = ClipPresentation.ResourceUsage(clips, patches);
            state.Text = ClipPresentation.TypeLabel(resource.CreateClip())+" · "+(missing ? "MISSING FILE · " : "")+uses;
            if (resource.Kind.IsLiveInput()) state.Text += " · local input";
            else if (_probes.GetCached(resource.Kind,resource.Source) is { } metadata) state.Text += " · "+metadata.Summary;
            if (resource.Proxy is not null) state.Text += " · proxy linked";
            ToolTip.SetTip(state,state.Text);
            state.Foreground = Ui.Brush(missing ? StudioColors.Danger : StudioColors.Muted);
        }
    }
    private void RefreshSelection()
    {
        _refreshing = true;
        foreach (var (resource,_,selected,_) in _views) selected.IsChecked = _selected.Contains(resource.Id);
        _refreshing = false;
        _summary.Text = $"{_filtered.Count} results / {_engine.Project.Resources.Count} sources · page {_page+1}/{Math.Max(1,(_filtered.Count+PageSize-1)/PageSize)} · {_selected.Count} selected (all pages)";
        var editable = !_busy && !_engine.PerformanceLocked;
        _shadertoy.IsEnabled = _youtube.IsEnabled = _import.IsEnabled = _findMissing.IsEnabled = editable;
        _insert.IsEnabled = editable && _selected.Count > 0;
        _remove.IsEnabled = _insert.IsEnabled && !_selected.Any(_usage.ContainsKey);
        _createProxies.IsEnabled = editable && _engine.Project.Resources.Any(resource => resource.Kind == SourceKind.Video && _selected.Contains(resource.Id));
        var singleSource = _selected.Count == 1 && !_busy
            ? _engine.Project.Resources.FirstOrDefault(r => _selected.Contains(r.Id))
            : null;
        PreviewButton.IsEnabled = singleSource is not null;
        _inspect.IsEnabled = singleSource is not null && !singleSource.Kind.IsLiveInput();
        _relink.IsEnabled = editable && singleSource is not null && singleSource.Kind.IsFileBacked();
    }
    public void RefreshPosters()
    { foreach (var (resource,image,_,_) in _views) { image.Source = _thumbnails.Get(resource.Id); ToolTip.SetTip(image,_thumbnails.ErrorFor(resource.Id)); } }
    private void WireDrag(Control body, Guid resourceId)
    {
        PointerPressedEventArgs? pressed = null; var origin = new Point();
        void SelectResource(KeyModifiers modifiers)
        { if (!_selected.Contains(resourceId)) { if (!modifiers.HasFlag(KeyModifiers.Control)) _selected.Clear(); _selected.Add(resourceId); RefreshSelection(); } }
        body.PointerPressed += (_,e) =>
        {
            if (!e.GetCurrentPoint(body).Properties.IsLeftButtonPressed && e.Pointer.Type != PointerType.Touch) return;
            pressed = e; origin = e.GetPosition(body);
            if (e.Pointer.Type != PointerType.Touch) { SelectResource(e.KeyModifiers); e.Pointer.Capture(body); e.Handled = true; }
        };
        body.PointerMoved += async (_,e) =>
        {
            var distance = e.GetPosition(body)-origin;
            if (pressed is not { } press || distance.X*distance.X+distance.Y*distance.Y < 64) return;
            pressed = null;
            if (e.Pointer.Type == PointerType.Touch) return; // Touch can scroll; checkboxes + Insert support groups.
            e.Pointer.Capture(null); e.Handled = true;
            if (_engine.PerformanceLocked) return;
            var data = new DataTransfer(); data.Add(DataTransferItem.Create(ResourceTransfer.Format,new ResourceDrag(_engine.Project,SelectedIds.ToArray(),_engine.PerformanceLockRevision)));
            DraggingChanged?.Invoke(true);
            try { await DragDrop.DoDragDropAsync(press,data,DragDropEffects.Copy); }
            catch (Exception error) { SetStatus(error.Message); }
            finally { DraggingChanged?.Invoke(false); }
        };
        body.PointerReleased += (_,e) => { if (pressed is not null && e.Pointer.Type == PointerType.Touch) SelectResource(e.KeyModifiers); pressed = null; e.Pointer.Capture(null); };
        body.PointerCaptureLost += (_,_) => pressed = null;
    }
}
