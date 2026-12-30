using System.Collections.Immutable;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed partial class OutputMappingWindow : Window
{
    private const int SmallPreview = 512 * 288;
    private readonly MixerEngine _engine;
    private readonly Func<string[]> _displays;
    private readonly Func<Guid,int,bool,string> _open;
    private readonly Action<Guid,OutputTestPattern> _pattern;
    private readonly Action<OutputConfiguration?> _showDraft;
    private readonly HashSet<Guid> _tested=[];
    private MixerProject _project;
    private OutputConfiguration _original;
    internal OutputConfiguration Draft { get; private set; }
    private Guid _profileId,_sliceId;
    private bool _loading;
    internal ListBox Profiles { get; }=new() { MinHeight=120,Background=Ui.Brush(StudioColors.Recessed) };
    private readonly ComboBox _slices=new() { HorizontalAlignment=HorizontalAlignment.Stretch, MinHeight=40 };
    internal CheckBox Enabled { get; }=new() { Content="Enable output mapping",MinHeight=40 };
    internal NumericUpDown CanvasWidth { get; }=Number(16,8192,1920,16);
    internal NumericUpDown CanvasHeight { get; }=Number(16,8192,1080,16);
    private readonly TextBox _name=new() { MaxLength=64, MinHeight=40 },_sliceName=new() { MaxLength=64, MinHeight=40 };
    private readonly NumericUpDown _width=Number(16,8192,1920,16),_height=Number(16,8192,1080,16);
    private readonly NumericUpDown[] _source=Enumerable.Range(0,4).Select(i=>Number(0,100,i<2 ? 0 : 100,.1m)).ToArray();
    private readonly NumericUpDown[] _corners=Enumerable.Range(0,8).Select(_=>Number(0,100,0,.1m)).ToArray();
    private readonly CheckBox _sliceEnabled=new() { Content="Slice visible",IsChecked=true,MinHeight=40 },_flipX=new() { Content="Flip X",MinHeight=40 },_flipY=new() { Content="Flip Y",MinHeight=40 };
    private readonly ComboBox _turns=new() { ItemsSource=new[] { "0°","90°","180°","270°" },SelectedIndex=0,MinHeight=40 };
    // Two rows bend the upper and the lower edge of a pillar. More points follow domes and irregular shapes.
    private static readonly (int Columns, int Rows)[] CurveSizes = [(3, 2), (2, 3), (3, 3), (5, 2), (2, 5), (5, 3), (5, 5), (9, 9),
        (13, 5), (5, 13), (13, 13), (17, 9), (9, 17), (17, 17), (24, 12), (12, 24), (24, 24)];
    internal ComboBox Curve { get; } = new() { MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    internal CheckBox CurveSmooth { get; } = new() { Content = "Smooth", MinHeight = 40 };
    internal CheckBox ShowOnOutputs { get; } = new() { Content = "Show draft on outputs", MinHeight = 40 };
    internal ToggleButton LargePreview { get; } = new() { Content = "Large preview", Classes = { "booth" }, MinHeight = 40, FontWeight = Avalonia.Media.FontWeight.Normal };
    internal ComboBox SliceFit { get; }=new() { ItemsSource=new[] { "Stretch · fill slice","Fit · keep whole source","Fill · crop to slice" },SelectedIndex=0,MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
    internal NumericUpDown[] EdgeWidths { get; }=Enumerable.Range(0,4).Select(_=>Number(0,50,0,.5m)).ToArray();
    internal NumericUpDown[] ColorGains { get; }=Enumerable.Range(0,3).Select(_=>Number(0,200,100,1)).ToArray();
    internal NumericUpDown BlendGamma { get; }=Number(.25m,4,1,.05m);
    internal NumericUpDown ColorGamma { get; }=Number(.25m,4,1,.05m);
    private readonly CheckBox _selectedLayers=new() { Content="Use only selected layers",MinHeight=40 };
    private readonly ComboBox _routeGroup = new()
    {
        PlaceholderText = "Choose layer group", MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly Button _copyGroup;
    private readonly TextBlock _routeSummary = Ui.Text("", 13, StudioColors.Muted);
    private readonly StackPanel _groupTools = new() { Spacing = 6 };
    private readonly StackPanel _layerRows=new() { Spacing=6 };
    private readonly Dictionary<Guid,CheckBox> _layers=[];
    private readonly ComboBox _screen=new() { HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=40 },_previewPattern=new() { ItemsSource=new[] { "Preview grid","Preview color bars","Preview live","Preview safe area" },SelectedIndex=0,MinHeight=40 };
    private readonly CheckBox _fullscreen=new() { Content="Fullscreen",IsChecked=true,MinHeight=40 };
    internal MixerSurface Preview { get; }
    internal OutputWarpPad Warp { get; }=new();
    private readonly OutputPolygonPad _polygon = new() { IsVisible = false };
    private readonly TextBlock _polygonStatus = Ui.Help("");
    internal Button ApplyButton { get; }
    internal TextBlock Status { get; }=Ui.Help("Draft only · Apply updates live outputs. Close discards unapplied changes.");
    internal TabControl Tabs { get; }=new();
    private sealed record Choice(Guid Id,string Name) { public override string ToString()=>Name; }
    private static NumericUpDown Number(decimal min,decimal max,decimal value,decimal increment)=>new() { Minimum=min,Maximum=max,Value=value,Increment=increment,FormatString="0.###",MinHeight=40 };
    private static Button Button(string name,Action action,string? style=null) { var b=Ui.Button(name,action,style); b.MinHeight=40; return b; }
    private static Control Field(string label, Control input, string? accessibleName = null)
    {
        AutomationProperties.SetName(input, accessibleName ?? label);
        return Ui.Field(label, input);
    }
    public OutputMappingWindow(MixerEngine engine,MediaPool media,Stopwatch clock,Func<string[]> displays,Func<Guid,int,bool,string> open,Action<Guid,OutputTestPattern> pattern,Action<OutputConfiguration?> showDraft)
    {
        _engine=engine; _project=engine.Project; _original=Draft=_project.Outputs; _displays=displays; _open=open; _pattern=pattern; _showDraft=showDraft;
        Title="Fluxelier · Outputs & mapping"; Width=1180; Height=900; MinWidth=1000; MinHeight=620; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Preview=new(engine,media,clock) { RenderPixelLimit=SmallPreview,TestPattern=OutputTestPattern.Grid };
        var preview=new Grid { Margin=new Thickness(14) }; preview.Children.Add(Preview); preview.Children.Add(Warp); preview.Children.Add(_polygon);
        var root=new Grid { Margin=new Thickness(20),RowDefinitions=new("Auto,*,Auto"),RowSpacing=10 };
        Ui.Place(root,Ui.Columns("*,Auto",Ui.Text("Outputs & mapping",25,bold:true),Button("Close",()=>Close())),0);
        var body=new Grid { ColumnDefinitions=new("300,*"),ColumnSpacing=18 };
        var left=new Grid { RowDefinitions=new("Auto,*,Auto"),RowSpacing=10 };
        Ui.Place(left,Ui.Stack(Enabled,Ui.Columns("*,*",Field("Canvas width",CanvasWidth),Field("Canvas height",CanvasHeight)),
            Ui.Help("Canvas limit · 8192 per side and 8.3 MP total.")),0);
        AutomationProperties.SetName(Profiles, "Output profiles");
        Profiles.AutoScrollToSelectedItem = true;
        ScrollViewer.SetAllowAutoHide(Profiles, false);
        ScrollViewer.SetHorizontalScrollBarVisibility(Profiles, ScrollBarVisibility.Disabled);
        Ui.Place(left,Profiles,0,1);
        var templates=new ComboBox { ItemsSource=new[] { "Draft layout…","Left / 4K center / Right","2 projectors · 20% overlap" },SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=40 };
        templates.SelectionChanged+=(_,_)=> {
            if(templates.SelectedIndex<1)return;
            Draft=templates.SelectedIndex==1 ? OutputConfiguration.ThreeScreens() : OutputConfiguration.OverlappingPair();
            LoadConfiguration(); Status.Text="New layout draft · review source regions, overlap and display calibration before Apply."; templates.SelectedIndex=0;
        };
        Ui.Place(left,Ui.Stack(Ui.Row(Button("Add",AddProfile),Button("Copy",CopyProfile),Button("Remove",RemoveProfile)),
            Ui.Columns("*,Auto", templates, BuildProfilePresets()),
            Field("Profile name",_name),Ui.Columns("*,*",Field("Output width",_width),Field("Output height",_height))),0,2);
        Ui.Place(body,left,0);
        var right = new Grid { RowDefinitions = new RowDefinitions("2*,Auto,5*"), RowSpacing = 8 };
        right.RowDefinitions[0].MinHeight = 152;
        right.RowDefinitions[0].MaxHeight = 230;
        LargePreview.IsCheckedChanged += (_, _) =>
        {
            // The form makes room, so the points of a curve can be placed exactly.
            var large = LargePreview.IsChecked == true;
            Tabs.IsVisible = !large;
            right.RowDefinitions[0].MaxHeight = large ? double.PositiveInfinity : 230;
            right.RowDefinitions[2].Height = large ? new GridLength(0) : new GridLength(5, GridUnitType.Star);
            Preview.RenderPixelLimit = large ? 960 * 540 : SmallPreview;
        };
        Ui.Place(right,new Border { Background=Ui.Brush(StudioColors.Recessed),Child=preview,CornerRadius=new CornerRadius(8) },0);
        AutomationProperties.SetName(_previewPattern, "Editor preview pattern");
        ToolTip.SetTip(PointHint, "Click a dashed slice to select it. Ctrl + arrows select a point, Ctrl + Home selects the center. Arrows move one output pixel, Shift moves ten. Backspace resets one curve point.");
        ToolTip.SetTip(LargePreview, "Hides the settings below");
        ToolTip.SetTip(ShowOnOutputs, "Open outputs follow every change at once, so you can align a projector by eye. The set changes only with Apply outputs.");
        Ui.Place(right,Ui.Columns("*,Auto,Auto,Auto",PointHint,ShowOnOutputs,LargePreview,_previewPattern),0,1);
        _copyGroup = Button("Use group layers", CopyGroupLayers);
        Tabs.ItemsSource = new[]
        {
            new TabItem { Header = "Slices & warp", Content = BuildSliceTab() },
            new TabItem { Header = "Layer routing", Content = BuildLayerRoutingTab() },
            new TabItem { Header = "Local display", Content = BuildLocalDisplayTab() },
            new TabItem { Header = "Screen matching", Content = BuildScreenMatchingTab() },
            new TabItem { Header = "Slice mask", Content = BuildPolygonTab() }
        };
        Tabs.SelectionChanged += (_, _) =>
        {
            _polygon.IsVisible = Tabs.SelectedIndex == 4;
            Warp.IsVisible = !_polygon.IsVisible;
            UpdatePointHint();
        };
        Ui.Place(right,Tabs,0,2); Ui.Place(body,right,1); Ui.Place(root,body,0,1);
        ApplyButton=Button("Apply outputs",Apply,"primary");
        var reload = Button("Reload / discard draft", Reload);
        ApplyButton.MinHeight = reload.MinHeight = 44;
        Status.MaxLines = 2;
        Status.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        Status.Bind(ToolTip.TipProperty, Status.GetObservable(TextBlock.TextProperty));
        Ui.Place(root,Ui.Columns("*,Auto,Auto",Status,reload,ApplyButton),0,2); Content=root;
        Profiles.SelectionChanged+=(_,_)=> { if(!_loading && Profiles.SelectedItem is Choice choice) { if(Collect())LoadProfile(choice.Id); else SelectProfile(); } };
        _slices.SelectionChanged+=(_,_)=> { if(!_loading && _slices.SelectedItem is Choice choice) { if(Collect())LoadSlice(choice.Id); else SelectSlice(); } };
        foreach(var n in new[] { CanvasWidth,CanvasHeight,_width,_height,BlendGamma,ColorGamma }.Concat(_source).Concat(_corners).Concat(EdgeWidths).Concat(ColorGains))n.ValueChanged+=(_,_)=>Edit();
        _name.TextChanged+=(_,_)=>Edit(); _sliceName.TextChanged+=(_,_)=>Edit();
        foreach(var c in new[] { Enabled,_sliceEnabled,_flipX,_flipY,_selectedLayers })c.IsCheckedChanged+=(_,_)=>Edit();
        _turns.SelectionChanged+=(_,_)=>Edit();
        Curve.SelectionChanged += (_, _) => ChangeCurve();
        CurveSmooth.IsCheckedChanged += (_, _) => { if (!_loading && Slice.Mesh is { } mesh) SetMesh(mesh with { Smooth = CurveSmooth.IsChecked == true }); };
        ShowOnOutputs.IsCheckedChanged += (_, _) => { UpdateOutputs(); Collect(); };
        Warp.MeshEdited += SetMesh;
        Warp.SlicePicked += id =>
        {
            if (!_loading && Collect()) LoadSlice(id);
        };
        SliceFit.SelectionChanged+=(_,_)=>Edit();
        _previewPattern.SelectionChanged+=(_,_)=>Preview.TestPattern=_previewPattern.SelectedIndex switch { 0=>OutputTestPattern.Grid,1=>OutputTestPattern.ColorBars,3=>OutputTestPattern.SafeArea,_=>OutputTestPattern.Off };
        Warp.Edited+=quad=>SetWarp(quad); RefreshDisplays(); LoadConfiguration(); _engine.Changed+=Changed;
        _engine.PerformanceLockChanged += UpdateOutputs;
        Closed+=(_,_)=> { _engine.Changed-=Changed; _engine.PerformanceLockChanged -= UpdateOutputs; _showDraft(null); foreach(var id in _tested)_pattern(id,OutputTestPattern.Off); };
    }

    private Control BuildLayerRoutingTab()
    {
        AutomationProperties.SetName(_routeGroup, "Layer group for routing");
        _routeGroup.SelectionChanged += (_, _) => UpdateGroupAction();
        _groupTools.Children.Add(Ui.Columns("*,Auto", _routeGroup, _copyGroup));
        _groupTools.Children.Add(Ui.Help("Use the current group members for slices set to Profile. To follow future changes, choose a group on the slice itself."));
        return Ui.InspectorScroll(Ui.Stack(Ui.Columns("*,Auto", _selectedLayers, _routeSummary), _groupTools, _layerRows,
            Ui.Help("Missing layers are identified by their saved IDs. A/B, layer and master effects, and master controls remain shared.")));
    }

    private IEnumerable<Guid> Members(LayerGroup group) => _project.Layers
        .Where(layer => _project.BranchOf(layer, group.ParentId) == group).Select(layer => layer.Id);

    private void RefreshRouteGroups()
    {
        _routeGroup.SelectedIndex = -1;
        _groupTools.IsVisible = IsCurrent && _project.Mode == SetMode.Vj && _project.LayerGroups.Count > 0;
        _routeGroup.ItemsSource = _groupTools.IsVisible ? _project.LayerGroups.Select(group =>
        {
            var count = Members(group).Count();
            return new Choice(group.Id, $"{group.Name} · {count} {(count == 1 ? "layer" : "layers")}");
        }).ToArray() : Array.Empty<Choice>();
        UpdateGroupAction();
    }

    private LayerGroup? RouteGroup => IsCurrent && _project.Mode == SetMode.Vj && _routeGroup.SelectedItem is Choice choice
        ? _project.LayerGroupFor(choice.Id) : null;

    private void UpdateGroupAction() => _copyGroup.IsEnabled = RouteGroup is { } group && Members(group).Any();

    private void CopyGroupLayers()
    {
        if (_loading || RouteGroup is not { } group) return;
        var ids = Members(group).ToImmutableArray();
        if (ids.IsEmpty) return;
        // Update the whole draft selection before the optional live preview sees any change.
        _loading = true;
        try
        {
            _selectedLayers.IsChecked = true;
            LoadLayerRows(ids);
        }
        finally { _loading = false; }
        Collect();
    }

    private void LoadLayerRows(ImmutableArray<Guid> selected)
    {
        _layers.Clear();
        _layerRows.Children.Clear();
        foreach (var id in _project.Layers.Select(layer => layer.Id).Concat(selected).Distinct())
        {
            var name = _project.Layers.FirstOrDefault(layer => layer.Id == id)?.Name ?? "Missing layer · " + id.ToString("N")[..8];
            var check = new CheckBox { Content = name, MinHeight = 40, IsChecked = selected.Contains(id) };
            check.IsCheckedChanged += (_, _) => Edit();
            _layers[id] = check;
            _layerRows.Children.Add(check);
        }
        UpdateRouteSummary(selected.Length);
    }

    private void UpdateRouteSummary(int count) => _routeSummary.Text = _selectedLayers.IsChecked == true
        ? $"{count} selected" : "All layers";

    private Control BuildSliceTab()
    {
        Control MoveButton(string glyph, string name, int direction)
        {
            var button = Button(glyph, () => MoveSlice(direction));
            button.MinWidth = 44;
            AutomationProperties.SetName(button, name);
            ToolTip.SetTip(button, name);
            return button;
        }
        AutomationProperties.SetName(_slices, "Selected slice");
        AutomationProperties.SetName(_sliceName, "Slice name");
        var selector = Ui.Columns("*,Auto,Auto,Auto,Auto", _slices, Button("Add slice", AddSlice),
            MoveButton("↑", "Move slice earlier", -1), MoveButton("↓", "Move slice later", 1), Button("Remove slice", RemoveSlice));

        var source = Ui.Stack(Ui.Text("Source on canvas · %", 12, StudioColors.Accent, true),
            Ui.Columns("*,*,*,*", Field("Left", _source[0], "Source left percent"), Field("Top", _source[1], "Source top percent"),
                Field("Width", _source[2], "Source width percent"), Field("Height", _source[3], "Source height percent")));
        var reset = Button("Reset warp", () => { SetMesh(null); SetWarp(new()); ReadCurve(); });
        ToolTip.SetTip(CurveSmooth, "Off: straight lines with a fold at each point, for the corner of a room or a step.");
        var framing = Ui.Columns("*,96,Auto,Auto,Auto", Field("Source framing", SliceFit), Field("Rotation", _turns), _flipX, _flipY, reset);
        _flipX.VerticalAlignment = _flipY.VerticalAlignment = reset.VerticalAlignment = VerticalAlignment.Bottom;
        var corners = Ui.Stack(Ui.Columns("*,*,*", Ui.Text("Destination corners · %", 12, StudioColors.Accent, true), Ui.Text("X", 11), Ui.Text("Y", 11)));
        string[] labels = ["Top left", "Top right", "Bottom right", "Bottom left"];
        for (var i = 0; i < labels.Length; i++)
        {
            AutomationProperties.SetName(_corners[i * 2], labels[i] + " X percent");
            AutomationProperties.SetName(_corners[i * 2 + 1], labels[i] + " Y percent");
            corners.Children.Add(Ui.Columns("*,*,*", Ui.Text(labels[i]), _corners[i * 2], _corners[i * 2 + 1]));
        }
        var curve = Ui.Columns("*,Auto", Field("Curve · points across × down", Curve, "Curve points"), CurveSmooth);
        CurveSmooth.VerticalAlignment = VerticalAlignment.Bottom;
        var form = Ui.Stack(BuildSliceInputRow(), source, framing, curve, BuildPointTools(), corners,
            Ui.Help("Later slices cover earlier ones. Keep all four corners inside the output and the shape convex."));
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 8 };
        Ui.Place(layout, selector, 0);
        Ui.Place(layout, Ui.InspectorScroll(form), 0, 1);
        return layout;
    }

    private Control BuildPolygonTab()
    {
        var set = Button("Set mask in draft", () => ChangePolygon(new OutputPolygonMask(_polygon.Points)), "primary");
        var remove = Button("Remove mask", () => ChangePolygon(null));
        var clear = Button("Start polygon", () => _polygon.Update([]));
        var undo = Button("Remove last vertex", () =>
        {
            if (!_polygon.Points.IsEmpty) _polygon.Update(_polygon.Points.RemoveAt(_polygon.Points.Length-1));
        });
        _polygon.Edited += () =>
        {
            set.IsEnabled = new OutputPolygonMask(_polygon.Points).IsValid;
            undo.IsEnabled = !_polygon.Points.IsEmpty;
            remove.IsEnabled = Slice.Mask is not null;
            _polygonStatus.Text = $"{Slice.Name} · {_polygon.Points.Length}/{OutputPolygonMask.MaximumVertices} vertices";
        };
        return Ui.InspectorScroll(Ui.Stack(_polygonStatus, Ui.Row(clear, undo), Ui.Row(set, remove),
            Ui.Help("A polygon needs at least three vertices in order around its edge. Apply outputs commits the mask to the selected slice.")));
    }

    private void ChangePolygon(OutputPolygonMask? mask)
    {
        if (mask is { IsValid: false } || !Collect()) return;
        var profile = Profile;
        ReplaceProfile(profile with { Slices = profile.Slices.SetItem(profile.Slices.IndexOf(Slice), Slice with { Mask = mask }) });
    }

    private Control BuildLocalDisplayTab()
    {
        AutomationProperties.SetName(_screen, "Local display");
        var patterns = new[] { Button("Grid on output", () => Pattern(OutputTestPattern.Grid)), Button("Bars on output", () => Pattern(OutputTestPattern.ColorBars)),
            Button("Safe area on output", () => Pattern(OutputTestPattern.SafeArea)), Button("Test off", () => Pattern(OutputTestPattern.Off)) };
        foreach (var button in patterns) button.HorizontalAlignment = HorizontalAlignment.Stretch;
        return Ui.InspectorScroll(Ui.Stack(
            Ui.Columns("*,Auto", _screen, Button("Refresh displays", RefreshDisplays)),
            Ui.Columns("*,Auto", _fullscreen, Button("Open applied profile on display", OpenApplied, "primary")),
            Ui.Text("Calibrate open output", 12, StudioColors.Accent, true), Ui.Columns("*,*,*,*", patterns),
            Ui.Help("Monitor assignment is local. Fullscreen uses the display's actual pixels and letterboxes different aspect ratios. Calibration affects this profile and respects master and blackout.")));
    }

    private Control BuildScreenMatchingTab()
    {
        var edges = Ui.Stack(Ui.Text("Soft edges · % of output", 12, StudioColors.Accent, true),
            Ui.Columns("*,*", Field("Left", EdgeWidths[0], "Left soft edge percent"), Field("Right", EdgeWidths[1], "Right soft edge percent")),
            Ui.Columns("*,*", Field("Top", EdgeWidths[2], "Top soft edge percent"), Field("Bottom", EdgeWidths[3], "Bottom soft edge percent")),
            Field("Blend gamma", BlendGamma));
        var colors = Ui.Stack(Ui.Text("Color gain · %", 12, StudioColors.Accent, true),
            Ui.Columns("*,*", Field("Red", ColorGains[0], "Red gain percent"), Field("Green", ColorGains[1], "Green gain percent")),
            Ui.Columns("*,*", Field("Blue", ColorGains[2], "Blue gain percent"), Field("Color gamma", ColorGamma)),
            Ui.Help("Neutral color · 100% gain and gamma 1."));
        ToolTip.SetTip(BlendGamma, "Gamma 1 gives complementary digital ramps. Match source overlap and projected alignment on both screens.");
        ToolTip.SetTip(ColorGamma, "Gamma 1 is neutral. Color gain and gamma apply to this profile's SDR output.");
        return Ui.InspectorScroll(Ui.Stack(Ui.Columns("*,*", Ui.Card(edges, 8), Ui.Card(colors, 8)),
            Button("Reset screen matching", () => { if (Collect()) ReplaceProfile(Profile with { Calibration = new() }); })));
    }

    private OutputProfile Profile=>Draft.Profiles.First(p=>p.Id==_profileId);
    private OutputSlice Slice=>Profile.Slices.First(s=>s.Id==_sliceId);
    private void Edit() { if(!_loading)Collect(); }
    private bool Collect()
    {
        if(_loading)return true;
        var old=Profile; var slice=Slice;
        double Value(NumericUpDown n)=>(double)(n.Value ?? -1)/100;
        var input = SliceInput.SelectedItem as SliceInputChoice;
        var nextSlice=slice with { Input=input?.Kind ?? slice.Input,InputId=input is null ? slice.InputId : input.Id,
            Name=(_sliceName.Text ?? "").Trim(),Enabled=_sliceEnabled.IsChecked==true,
            Source=new(Value(_source[0]),Value(_source[1]),Value(_source[2]),Value(_source[3])),Destination=new() {
                TopLeft=new(Value(_corners[0]),Value(_corners[1])),TopRight=new(Value(_corners[2]),Value(_corners[3])),
                BottomRight=new(Value(_corners[4]),Value(_corners[5])),BottomLeft=new(Value(_corners[6]),Value(_corners[7])) },
            QuarterTurns=_turns.SelectedIndex,FlipX=_flipX.IsChecked==true,FlipY=_flipY.IsChecked==true,Fit=(OutputFit)SliceFit.SelectedIndex };
        // Percent fields pass through decimal controls. Preserve exact stored doubles when
        // merely displaying thirds or other non-terminating fractions, so Open is not a new edit.
        static bool Near(double a,double b)=>Math.Abs(a-b)<1e-12;
        if(Near(nextSlice.Source.X,slice.Source.X) && Near(nextSlice.Source.Y,slice.Source.Y) && Near(nextSlice.Source.Width,slice.Source.Width) && Near(nextSlice.Source.Height,slice.Source.Height))nextSlice=nextSlice with { Source=slice.Source };
        if(nextSlice.Destination.Points().Zip(slice.Destination.Points()).All(pair=>Near(pair.First.X,pair.Second.X) && Near(pair.First.Y,pair.Second.Y)))nextSlice=nextSlice with { Destination=slice.Destination };
        var layers=_layers.Where(p=>p.Value.IsChecked==true).Select(p=>p.Key).ToImmutableArray();
        UpdateRouteSummary(layers.Length);
        if(layers.SequenceEqual(old.LayerIds))layers=old.LayerIds;
        var previous=old.Calibration;
        double Preserve(double value,double original)=>Near(value,original) ? original : value;
        var matching=new OutputCalibration { Left=Preserve(Value(EdgeWidths[0]),previous.Left),Right=Preserve(Value(EdgeWidths[1]),previous.Right),
            Top=Preserve(Value(EdgeWidths[2]),previous.Top),Bottom=Preserve(Value(EdgeWidths[3]),previous.Bottom),
            Red=Preserve(Value(ColorGains[0]),previous.Red),Green=Preserve(Value(ColorGains[1]),previous.Green),Blue=Preserve(Value(ColorGains[2]),previous.Blue),
            Gamma=Preserve((double)(ColorGamma.Value ?? 0),previous.Gamma),BlendGamma=Preserve((double)(BlendGamma.Value ?? 0),previous.BlendGamma) };
        var profile=old with { Name=(_name.Text ?? "").Trim(),Width=(int)(_width.Value ?? 0),Height=(int)(_height.Value ?? 0),
            Calibration=matching,UseSelectedLayers=_selectedLayers.IsChecked==true,LayerIds=layers,Slices=nextSlice==slice ? old.Slices : old.Slices.SetItem(old.Slices.IndexOf(slice),nextSlice) };
        var next=Draft with { Enabled=Enabled.IsChecked==true,CanvasWidth=(int)(CanvasWidth.Value ?? 0),CanvasHeight=(int)(CanvasHeight.Value ?? 0),
            Profiles=profile==old ? Draft.Profiles : Draft.Profiles.SetItem(Draft.Profiles.IndexOf(old),profile) };
        if(!OutputConfiguration.IsValid(next)) { Status.Text="Check names, sizes, source bounds, convex corners and screen matching values. Selected-layer mode needs at least one layer."; ApplyButton.IsEnabled=false; return false; }
        Draft=next==Draft ? Draft : next; ApplyButton.IsEnabled=IsCurrent; UpdatePreview();
        if(profile.Name!=old.Name || nextSlice.Name!=slice.Name) {
            _loading=true;
            Profiles.ItemsSource=Draft.Profiles.Select(p=>new Choice(p.Id,p.Name)).ToArray(); Profiles.SelectedIndex=Draft.Profiles.IndexOf(profile);
            _slices.ItemsSource=profile.Slices.Select(s=>new Choice(s.Id,s.Name)).ToArray(); _slices.SelectedIndex=profile.Slices.IndexOf(nextSlice);
            _loading=false;
        }
        Status.Text=IsCurrent ? (Draft==_original ? "Applied configuration · monitor selection stays local." :
            ShowsDraft ? "Open outputs show this draft · Apply outputs keeps it in the set." : "Unapplied draft · live output is unchanged.") : "Project or output settings changed. Reload before applying.";
        return true;
    }
    private bool IsCurrent=>ReferenceEquals(_project,_engine.Project) && ReferenceEquals(_original,_project.Outputs);
    private void UpdatePreview()
    {
        Preview.OutputOverride=Draft with { Enabled=true }; Preview.OutputProfileId=_profileId;
        UpdateSliceActions();
        Warp.Profile = Profile;
        Warp.SliceId = _sliceId;
        Warp.Quad=Slice.Destination; Warp.Mesh=Slice.Mesh; Warp.Aspect=Profile.Width/(double)Profile.Height; Warp.InvalidateVisual();
        Warp.Step = new(1d / Profile.Width, 1d / Profile.Height);
        UpdatePointHint();
        _polygon.Quad = Warp.Quad; _polygon.Aspect = Warp.Aspect; _polygon.InvalidateVisual();
        UpdateOutputs();
    }

    /// <summary>Open outputs draw the draft while this is on. It never changes the set.</summary>
    private void UpdateOutputs() => _showDraft(ShowsDraft ? Draft with { Enabled = true } : null);
    private bool ShowsDraft => ShowOnOutputs.IsChecked == true && IsCurrent && !_engine.PerformanceLocked;

    private void ReadCurve()
    {
        var loading = _loading;
        _loading = true;
        var sizes = Slice.Mesh is { } mesh && !CurveSizes.Contains((mesh.Columns, mesh.Rows)) ? CurveSizes.Append((mesh.Columns, mesh.Rows)) : CurveSizes;
        Curve.ItemsSource = new[] { "Flat" }.Concat(sizes.Select(size => $"{size.Columns} × {size.Rows}")).ToArray();
        Curve.SelectedItem = Slice.Mesh is { } current ? $"{current.Columns} × {current.Rows}" : "Flat";
        CurveSmooth.IsChecked = Slice.Mesh?.Smooth ?? true;
        CurveSmooth.IsEnabled = Slice.Mesh is not null;
        _loading = loading;
    }

    private void ChangeCurve()
    {
        if (_loading || Curve.SelectedItem is not string text) return;
        Warp.Deselect();
        if (Curve.SelectedIndex == 0) SetMesh(null);
        else
        {
            var size = text.Split(" × ").Select(int.Parse).ToArray();
            SetMesh(Slice.Mesh?.Resample(size[0], size[1]) ?? OutputMesh.Flat(size[0], size[1]));
        }
        CurveSmooth.IsEnabled = Slice.Mesh is not null;
        if (!CurveSmooth.IsEnabled) CurveSmooth.IsChecked = true;
    }

    private void SetMesh(OutputMesh? mesh)
    {
        if (ReferenceEquals(Slice.Mesh, mesh)) return;
        var profile = Profile;
        var next = profile with { Slices = profile.Slices.SetItem(profile.Slices.IndexOf(Slice), Slice with { Mesh = mesh }) };
        Draft = Draft with { Profiles = Draft.Profiles.SetItem(Draft.Profiles.IndexOf(profile), next) };
        Collect();
    }

    private void LoadConfiguration()
    {
        _loading=true; Enabled.IsChecked=Draft.Enabled; CanvasWidth.Value=Draft.CanvasWidth; CanvasHeight.Value=Draft.CanvasHeight;
        Profiles.ItemsSource=Draft.Profiles.Select(p=>new Choice(p.Id,p.Name)).ToArray(); _loading=false;
        LoadProfile(Draft.Profiles.Any(p=>p.Id==_profileId) ? _profileId : Draft.Profiles[0].Id);
        Collect();
    }
    private void SelectProfile() { _loading=true; Profiles.SelectedItem=((IEnumerable<Choice>)Profiles.ItemsSource!).First(c=>c.Id==_profileId); _loading=false; }
    private void SelectSlice() { _loading=true; _slices.SelectedItem=((IEnumerable<Choice>)_slices.ItemsSource!).First(c=>c.Id==_sliceId); _loading=false; }
    private void LoadProfile(Guid id)
    {
        _profileId=id; _loading=true; var p=Profile; _name.Text=p.Name; _width.Value=p.Width; _height.Value=p.Height; _selectedLayers.IsChecked=p.UseSelectedLayers;
        var c=p.Calibration; double[] edges=[c.Left,c.Right,c.Top,c.Bottom],gains=[c.Red,c.Green,c.Blue];
        for(var i=0;i<4;i++)EdgeWidths[i].Value=(decimal)(edges[i]*100);
        for(var i=0;i<3;i++)ColorGains[i].Value=(decimal)(gains[i]*100);
        BlendGamma.Value=(decimal)c.BlendGamma; ColorGamma.Value=(decimal)c.Gamma;
        LoadLayerRows(p.LayerIds);
        RefreshRouteGroups();
        _slices.ItemsSource=p.Slices.Select(s=>new Choice(s.Id,s.Name)).ToArray(); _loading=false; SelectProfile();
        LoadSlice(p.Slices.Any(s=>s.Id==_sliceId) ? _sliceId : p.Slices[0].Id);
    }
    private void LoadSlice(Guid id)
    {
        _sliceId=id; _loading=true; var s=Slice; _sliceName.Text=s.Name; _sliceEnabled.IsChecked=s.Enabled;
        LoadSliceInputs(s);
        double[] src=[s.Source.X,s.Source.Y,s.Source.Width,s.Source.Height]; for(var i=0;i<4;i++)_source[i].Value=(decimal)(src[i]*100);
        var points=s.Destination.Points(); for(var i=0;i<4;i++) { _corners[2*i].Value=(decimal)(points[i].X*100); _corners[2*i+1].Value=(decimal)(points[i].Y*100); }
        _turns.SelectedIndex=s.QuarterTurns; _flipX.IsChecked=s.FlipX; _flipY.IsChecked=s.FlipY; SliceFit.SelectedIndex=(int)s.Fit; ReadCurve(); _loading=false; SelectSlice(); Warp.Deselect(); UpdatePreview();
        _polygon.Update(s.Mask?.Vertices ?? []);
    }
    private void ReplaceProfile(OutputProfile profile)
    { Draft=Draft with { Profiles=Draft.Profiles.SetItem(Draft.Profiles.IndexOf(Profile),profile) }; LoadConfiguration(); }
    private void AddProfile() { if(!Collect() || Draft.Profiles.Length>=8)return; var p=new OutputProfile { Name="Screen "+(Draft.Profiles.Length+1) }; Draft=Draft with { Profiles=Draft.Profiles.Add(p) }; _profileId=p.Id; LoadConfiguration(); }
    private void CopyProfile() { if(!Collect() || Draft.Profiles.Length>=8)return; var p=Profile with { Id=Guid.NewGuid(),Name="Copy · "+Profile.Name[..Math.Min(55,Profile.Name.Length)],Slices=Profile.Slices.Select(s=>s with { Id=Guid.NewGuid() }).ToImmutableArray() }; Draft=Draft with { Profiles=Draft.Profiles.Add(p) }; _profileId=p.Id; LoadConfiguration(); }
    private void RemoveProfile() { if(!Collect() || Draft.Profiles.Length<=1)return; Draft=Draft with { Profiles=Draft.Profiles.Remove(Profile) }; LoadConfiguration(); }
    private void AddSlice() { if(!Collect() || Profile.Slices.Length>=8)return; var slice=new OutputSlice { Name="Slice "+(Profile.Slices.Length+1) }; var p=Profile with { Slices=Profile.Slices.Add(slice) }; _sliceId=slice.Id; ReplaceProfile(p); }
    private void RemoveSlice() { if(!Collect() || Profile.Slices.Length<=1)return; ReplaceProfile(Profile with { Slices=Profile.Slices.Remove(Slice) }); }
    private void MoveSlice(int direction) { if(!Collect())return; var p=Profile; var s=Slice; var at=p.Slices.IndexOf(s); var to=at+direction; if(to<0 || to>=p.Slices.Length)return; ReplaceProfile(p with { Slices=p.Slices.RemoveAt(at).Insert(to,s) }); }
    private void SetWarp(OutputQuad quad)
    {
        _loading=true; var points=quad.Points(); for(var i=0;i<4;i++) { _corners[2*i].Value=(decimal)(points[i].X*100); _corners[2*i+1].Value=(decimal)(points[i].Y*100); } _loading=false; Collect();
    }
    private void Apply()
    {
        if(!Collect())return;
        if(!_engine.ApplyOutputs(_project,_original,Draft)) { Status.Text="Project or output settings changed. Reload before applying."; ApplyButton.IsEnabled=false; return; }
        _original=Draft; Status.Text="Output settings applied · one Undo step. Save the session to keep them."; ApplyButton.IsEnabled=true; LoadConfiguration();
    }
    private void Reload() { foreach(var id in _tested)_pattern(id,OutputTestPattern.Off); _tested.Clear(); _project=_engine.Project; _original=Draft=_project.Outputs; Preview.IsVisible=true; LoadConfiguration(); ApplyButton.IsEnabled=true; Status.Text="Draft reloaded from current session."; }
    private void Changed(ChangeKind kind)
    {
        if (kind is ChangeKind.ShowConfiguration or ChangeKind.Structure or ChangeKind.Presentation or ChangeKind.OutputConfiguration)
        {
            RefreshRouteGroups();
            if (IsCurrent && !_loading)
            {
                _loading = true;
                try { LoadSliceInputs(Slice); }
                finally { _loading = false; }
            }
        }
        if(!IsCurrent) { _showDraft(null); ApplyButton.IsEnabled=false; Status.Text="Project or output settings changed. Reload before applying."; if(!ReferenceEquals(_project,_engine.Project))Preview.IsVisible=false; }
    }
    private void RefreshDisplays() { _screen.ItemsSource=_displays(); _screen.SelectedIndex=0; }
    private void OpenApplied()
    {
        if(!Collect() || !IsCurrent || Draft!=_original) { Status.Text="Apply or reload the draft before opening output."; return; }
        Status.Text=_open(_profileId,_screen.SelectedIndex,_fullscreen.IsChecked==true);
    }
    private void Pattern(OutputTestPattern pattern)
    {
        if (_engine.PerformanceLocked) { Status.Text=MixerEngine.PerformanceLockMessage; return; }
        if(!Collect() || !IsCurrent || Draft!=_original) { Status.Text="Apply or reload before calibrating an output."; return; }
        _tested.Add(_profileId); _pattern(_profileId,pattern); Status.Text=pattern==OutputTestPattern.Off ? "Output test off." : "Calibration on this open output · master and blackout remain active.";
    }
    internal void SetDraft(OutputConfiguration draft) { Draft=draft; LoadConfiguration(); }
}
