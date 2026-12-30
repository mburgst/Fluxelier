using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Fluxelier.Core;

// Geometry uses normalized top-left coordinates, independently of canvas and display pixels.
public readonly record struct OutputPoint(double X,double Y);
public enum OutputFit { Stretch, Fit, Fill }

// Output calibration is authored with the profile, never with a local monitor/window.
public sealed record OutputCalibration
{
    public double Left { get; init; }
    public double Right { get; init; }
    public double Top { get; init; }
    public double Bottom { get; init; }
    public double BlendGamma { get; init; }=1;
    public double Red { get; init; }=1;
    public double Green { get; init; }=1;
    public double Blue { get; init; }=1;
    public double Gamma { get; init; }=1;
    [JsonIgnore] public bool IsValid=>new[] { Left,Right,Top,Bottom }.All(v=>double.IsFinite(v) && v is >=0 and <=.5) &&
        new[] { Red,Green,Blue }.All(v=>double.IsFinite(v) && v is >=0 and <=2) &&
        double.IsFinite(Gamma) && Gamma is >=.25 and <=4 && double.IsFinite(BlendGamma) && BlendGamma is >=.25 and <=4;
}
public sealed record OutputRect(double X=0,double Y=0,double Width=1,double Height=1)
{
    [JsonIgnore] public bool IsValid=>double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Width) && double.IsFinite(Height) &&
        X>=0 && Y>=0 && Width>=.0001 && Height>=.0001 && X+Width<=1.000000001 && Y+Height<=1.000000001;
}
public sealed record OutputQuad
{
    public OutputPoint TopLeft { get; init; }=new(0,0);
    public OutputPoint TopRight { get; init; }=new(1,0);
    public OutputPoint BottomRight { get; init; }=new(1,1);
    public OutputPoint BottomLeft { get; init; }=new(0,1);
    public OutputPoint[] Points()=>[TopLeft,TopRight,BottomRight,BottomLeft];
    [JsonIgnore] public bool IsValid {
        get {
            var p=Points();
            if(p.Any(v=>!double.IsFinite(v.X) || !double.IsFinite(v.Y) || v.X is <0 or >1 || v.Y is <0 or >1))return false;
            // Strictly clockwise in top-left screen coordinates: no folds, crossing or collapsed edges.
            for(var i=0;i<4;i++) {
                var a=p[i]; var b=p[(i+1)%4]; var c=p[(i+2)%4];
                if((b.X-a.X)*(c.Y-b.Y)-(b.Y-a.Y)*(c.X-b.X)<.0001)return false;
            }
            return true;
        }
    }
}
public enum OutputSliceSource { Profile, Program, Layer, Group }

public sealed record OutputSlice
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public OutputSliceSource Input { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? InputId { get; init; }

    internal bool ValidInput => Input switch
    {
        OutputSliceSource.Profile or OutputSliceSource.Program => InputId is null,
        OutputSliceSource.Layer or OutputSliceSource.Group => InputId is { } id && id != Guid.Empty,
        _ => false
    };

    // Missing references survive a round trip and Undo. Never substitute a different source.
    public bool HasSource(MixerProject project)
    {
        if (Input == OutputSliceSource.Layer)
        {
            foreach (var layer in project.Layers) if (layer.Id == InputId) return true;
            return false;
        }
        return Input != OutputSliceSource.Group || project.LayerGroupFor(InputId) is not null;
    }

    public bool Includes(MixerProject project, OutputProfile profile, LayerState layer) => Input switch
    {
        OutputSliceSource.Profile => !profile.UseSelectedLayers || profile.LayerIds.Contains(layer.Id),
        OutputSliceSource.Program => true,
        OutputSliceSource.Layer => layer.Id == InputId,
        OutputSliceSource.Group => project.LayerGroupFor(InputId) is { } group && project.BranchOf(layer, group.ParentId) == group,
        _ => false
    };

    public Guid Id { get; init; }=Guid.NewGuid();
    public string Name { get; init; }="Slice";
    public bool Enabled { get; init; }=true;
    public OutputRect Source { get; init; }=new();
    public OutputQuad Destination { get; init; }=new();
    public int QuarterTurns { get; init; }
    public bool FlipX { get; init; }
    public bool FlipY { get; init; }
    public OutputFit Fit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OutputPolygonMask? Mask { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OutputMesh? Mesh { get; init; }
}
public sealed record OutputProfile
{
    public Guid Id { get; init; }=Guid.NewGuid();
    public string Name { get; init; }="Main screen";
    public int Width { get; init; }=1920;
    public int Height { get; init; }=1080;
    public bool UseSelectedLayers { get; init; }
    public ImmutableArray<Guid> LayerIds { get; init; }=[];
    public ImmutableArray<OutputSlice> Slices { get; init; }=[new()];
    public OutputCalibration Calibration { get; init; }=new();
}
public sealed record OutputConfiguration
{
    public const int MaxProfiles=8, MaxSlices=8, MaxDimension=8192, MaxPixels=3840*2160;
    private const int DefaultWidth = 1920, DefaultHeight = 1080;
    public bool Enabled { get; init; }
    public int CanvasWidth { get; init; }=DefaultWidth;
    public int CanvasHeight { get; init; }=DefaultHeight;
    [JsonIgnore] public (int Width, int Height) FramingCanvasSize =>
        Enabled ? (CanvasWidth, CanvasHeight) : (DefaultWidth, DefaultHeight);
    public ImmutableArray<OutputProfile> Profiles { get; init; }=[new()];
    public static bool ValidSize(int width,int height)=>width is >=16 and <=MaxDimension && height is >=16 and <=MaxDimension && (long)width*height<=MaxPixels;
    // Only check saved bindings. Playback, mute and solo are deliberate live choices.
    public IEnumerable<(OutputProfile Profile, OutputSlice Slice, string Reason)> InputWarnings(MixerProject project)
    {
        if (!Enabled || project.Mode != SetMode.Vj) yield break;
        foreach (var profile in Profiles)
        foreach (var slice in profile.Slices)
        {
            if (!slice.Enabled) continue;
            if (!slice.HasSource(project))
                yield return (profile, slice, $"Missing {slice.Input.ToString().ToLowerInvariant()}. This slice stays black.");
            else if (slice.Input == OutputSliceSource.Group && !project.Layers.Any(l => slice.Includes(project, profile, l)))
                yield return (profile, slice, "The selected group has no layers.");
            else if (slice.Input == OutputSliceSource.Profile && profile.UseSelectedLayers &&
                profile.LayerIds.Any(id => !project.Layers.Any(layer => layer.Id == id)))
                yield return (profile, slice, "The profile selection contains missing layers.");
        }
    }

    public static bool IsValid(OutputConfiguration? value)
    {
        if(value is null || !ValidSize(value.CanvasWidth,value.CanvasHeight) || value.Profiles.IsDefaultOrEmpty || value.Profiles.Length>MaxProfiles)return false;
        var ids=new HashSet<Guid>();
        foreach(var profile in value.Profiles) {
            if(profile is null || profile.Id==Guid.Empty || !ids.Add(profile.Id) || !ShowState.ValidName(profile.Name) || !ValidSize(profile.Width,profile.Height) ||
                profile.LayerIds.IsDefault || profile.LayerIds.Length>64 || profile.LayerIds.Any(id=>id==Guid.Empty) || profile.LayerIds.Distinct().Count()!=profile.LayerIds.Length ||
                profile.UseSelectedLayers && profile.LayerIds.IsEmpty || profile.Slices.IsDefaultOrEmpty || profile.Slices.Length>MaxSlices || profile.Calibration?.IsValid!=true)return false;
            foreach(var slice in profile.Slices)
                if(slice is null || !slice.ValidInput || slice.Id==Guid.Empty || !ids.Add(slice.Id) || !ShowState.ValidName(slice.Name) || slice.Source?.IsValid!=true ||
                    slice.Destination?.IsValid!=true || slice.QuarterTurns is <0 or >3 || !Enum.IsDefined(slice.Fit) ||
                    slice.Mask is { IsValid: false } || slice.Mesh is { IsValid: false } || !OutputHomography.TryCreate(slice.Destination,out _))return false;
        }
        return true;
    }
    private static readonly OutputConfiguration?[] Screens =
        [null, ForPortrait(), ForPortrait(quarterTurns: 3), ForPortrait(quarterTurns: 1)];
    private static OutputConfiguration ForPortrait(int quarterTurns = 0) => new()
    {
        Enabled = true, CanvasWidth = DefaultHeight, CanvasHeight = DefaultWidth,
        Profiles = quarterTurns == 0 ? [new() { Width = DefaultHeight, Height = DefaultWidth }] : [new() { Slices = [new() { QuarterTurns = quarterTurns }] }]
    };
    /// <summary>The canvas of a feed for an upright screen. Its profile turns the picture if Windows treats the screen as landscape.</summary>
    public static OutputConfiguration? ForScreen(FeedScreen screen) => Screens[(int)screen];
    public static OutputConfiguration ThreeScreens()=>new() { Enabled=true,CanvasWidth=5760,CanvasHeight=1080,
        Profiles=Enumerable.Range(0,3).Select(i=>new OutputProfile {
            Name=new[] { "Left","Center","Right" }[i],Width=i==1 ? 3840 : 1920,Height=i==1 ? 2160 : 1080,
            Slices=[new() { Name="Canvas third",Source=new(i/3d,0,1/3d,1) }]
        }).ToImmutableArray() };
    public static OutputConfiguration OverlappingPair()=>new() { Enabled=true,CanvasWidth=3456,CanvasHeight=1080,
        Profiles=[new() { Name="Projector left",Calibration=new() { Right=.2 },Slices=[new() { Source=new(0,0,5d/9,1) }] },
                  new() { Name="Projector right",Calibration=new() { Left=.2 },Slices=[new() { Source=new(4d/9,0,5d/9,1) }] }] };
}

public sealed partial class MixerEngine
{
    /// <summary>Atomically applies one immutable draft; does not touch playback, faders or device placement.</summary>
    public bool ApplyOutputs(MixerProject expectedProject,OutputConfiguration expected,OutputConfiguration value)
    {
        if (PerformanceLocked) return false;
        if(!ReferenceEquals(Project,expectedProject) || !ReferenceEquals(Project.Outputs,expected) || !OutputConfiguration.IsValid(value))return false;
        if(value==expected)return true;
        void Apply(OutputConfiguration output) { expectedProject.Outputs=output; Changed?.Invoke(ChangeKind.OutputConfiguration); }
        Apply(value); RecordEdit("Output profiles / mapping",()=>Apply(expected),()=>Apply(value)); return true;
    }
}
