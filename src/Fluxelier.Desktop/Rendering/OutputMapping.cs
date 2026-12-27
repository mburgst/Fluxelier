using Silk.NET.OpenGL;
using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

public enum OutputTestPattern { Off, Grid, ColorBars, SafeArea }

public sealed partial class MixerSurface
{
    // Owner-set configuration; GL resources are accessed only by the render callback.
    private Guid? _outputProfileId;
    private OutputConfiguration? _outputOverride;
    private OutputTestPattern _testPattern;
    public Guid? OutputProfileId
    {
        get => _outputProfileId;
        set
        {
            if (_outputProfileId == value) return;
            _outputProfileId = value;
            _readyOutput?.OnOwnerScopeChanged();
        }
    }
    public Guid? PlaylistFeedId { get; set; }
    public OutputConfiguration? OutputOverride
    {
        get => _outputOverride;
        set
        {
            if (ReferenceEquals(_outputOverride, value)) return;
            _outputOverride = value;
            _readyOutput?.OnOwnerScopeChanged();
        }
    }
    public OutputTestPattern TestPattern
    {
        get => _testPattern;
        set
        {
            if (_testPattern == value) return;
            _testPattern = value;
            _readyOutput?.OnOwnerScopeChanged();
        }
    }
    public int RenderPixelLimit { get; set; }=OutputConfiguration.MaxPixels;
    /// <summary>This picture goes to a screen that can hang upright. Previews always show it the way the audience sees it.</summary>
    internal bool FillsScreen { get; init; }
    private bool _portraitFeed;
    private OutputConfiguration _outputConfig=new();
    private OutputProfile? _outputProfile;
    private bool _missingOutput;
    private OutputConfiguration? _mappedConfiguration;
    private Guid? _mappedProfile;
    private readonly record struct MappedSlice(OutputSlice Slice, OutputHomography Map, OutputPoint Scale, OutputRect Bounds, float[] Mask);
    private MappedSlice[] _mappedSlices = [];
    private static readonly OutputSlice FullCanvas = new();
    private static readonly OutputCalibration NeutralCalibration=new();
    private OutputCalibration _calibration = NeutralCalibration;
    private bool _canPresentUnwarped, _hasColorCorrection, _hasSoftEdges;
    private double _outputAspect;
    internal (int Width,int Height) CompositionPixels=>(_width,_height);
    internal Guid? ActivePlaylistFeed => engine.Project.Mode == SetMode.Presentation
        ? engine.AssignedPlaylistFeed ?? PlaylistFeedId ?? engine.Project.Layers.FirstOrDefault()?.Id : null;
    private bool IncludesLayer(LayerState layer) => engine.Project.Mode == SetMode.Presentation
        ? ActivePlaylistFeed == layer.Id
        : _outputProfile is not { UseSelectedLayers:true } selected || selected.LayerIds.Contains(layer.Id);
    private void ReadOutputConfiguration()
    {
        _outputConfig = OutputOverride ?? engine.Project.Outputs;
        var portrait = !_outputConfig.Enabled && ActivePlaylistFeed is { } feed && engine.Find(feed) is { } owner
            ? OutputConfiguration.ForScreen(owner.Playlist.Screen) : null;
        _portraitFeed = portrait is not null;
        _outputConfig = portrait ?? _outputConfig;
        if (ReferenceEquals(_mappedConfiguration, _outputConfig) && _mappedProfile == OutputProfileId) return;

        // Every upright canvas has one profile. It turns the picture, which only the window for the screen needs.
        _outputProfile = _portraitFeed ? FillsScreen ? _outputConfig.Profiles[0] : null :
            _outputConfig.Enabled && OutputProfileId is { } id ? _outputConfig.Profiles.FirstOrDefault(p => p.Id == id) : null;
        _missingOutput = !_portraitFeed && _outputConfig.Enabled && OutputProfileId is not null && _outputProfile is null;
        _outputAspect = (_outputProfile?.Width ?? _outputConfig.CanvasWidth) / (double)(_outputProfile?.Height ?? _outputConfig.CanvasHeight);
        _calibration = _outputProfile?.Calibration ?? NeutralCalibration;
        _hasColorCorrection = _calibration.Red != 1 || _calibration.Green != 1 || _calibration.Blue != 1 || _calibration.Gamma != 1;
        _hasSoftEdges = _calibration.Left > 0 || _calibration.Right > 0 || _calibration.Top > 0 || _calibration.Bottom > 0;
        _mappedSlices = !_outputConfig.Enabled || _missingOutput ? [] :
            (_outputProfile?.Slices ?? [FullCanvas]).Where(slice => slice.Enabled).Select(slice =>
            {
                if (!OutputHomography.TryCreate(slice.Destination, out var map)) throw new InvalidOperationException("Invalid output warp.");
                var points = slice.Destination.Points();
                var left = points.Min(point => point.X);
                var top = points.Min(point => point.Y);
                var bounds = new OutputRect(left, top, points.Max(point => point.X) - left, points.Max(point => point.Y) - top);
                var mask = slice.Mask?.Vertices.SelectMany(point => new[] { (float)point.X, (float)point.Y }).ToArray() ?? [];
                return new MappedSlice(slice, map, OutputFraming.SampleScale(_outputConfig, _outputProfile, slice), bounds, mask);
            }).ToArray();
        _canPresentUnwarped = !_hasColorCorrection && !_hasSoftEdges && _mappedSlices is [var only] &&
            only.Slice.Source == FullCanvas.Source && only.Slice.Destination == FullCanvas.Destination &&
            only.Slice.QuarterTurns == 0 && !only.Slice.FlipX && !only.Slice.FlipY && only.Scale == new OutputPoint(1, 1) && only.Mask.Length == 0;
        _mappedConfiguration = _outputConfig;
        _mappedProfile = OutputProfileId;
    }

    private float OutputMaster => engine.Project.Blackout ? 0f :
        (float)_performance.ReadMasterOpacity(engine.Project);

    private void PresentUnwarped(uint source, int x, int y, int width, int height, float master)
    {
        if (master <= 0) return;
        _gl!.Viewport(x, y, (uint)width, (uint)height);
        Use(_present!, 0);
        BindInput(source);
        _gl.Uniform1(_present!.Uniform("uMaster"), master);
        Draw();
    }

    private unsafe void PresentMapped(uint source,int fullWidth,int fullHeight,int offsetX=0,int offsetY=0)
    {
        if(_missingOutput) { RenderError="Output profile is missing. Select an existing profile; output stays black."; return; }
        var master = OutputMaster;
        if (master <= 0 || _mappedSlices.Length == 0) return;
        var width = Math.Max(1, Math.Min(fullWidth, (int)Math.Round(fullHeight * _outputAspect)));
        var height = Math.Max(1, Math.Min(fullHeight, (int)Math.Round(width / _outputAspect)));
        var x = offsetX + (fullWidth - width) / 2;
        var y = offsetY + (fullHeight - height) / 2;
        if (_canPresentUnwarped && TestPattern == OutputTestPattern.Off)
        {
            PresentUnwarped(source, x, y, width, height, master);
            return;
        }
        var gl = _gl!;
        gl.Viewport(x, y, (uint)width, (uint)height);
        if(!_programs.TryGetValue("output:map",out var program))_programs["output:map"]=program=Compile(ShaderLibrary.Header(_es)+$$"""
            in vec2 vUv;
            out vec4 outputColor;
            uniform sampler2D uTexture;
            uniform vec3 uRow0;
            uniform vec3 uRow1;
            uniform vec3 uRow2;
            uniform vec4 uSource;
            uniform float uMaster;
            uniform int uPattern;
            uniform int uTurns;
            uniform vec2 uFlip;
            uniform vec2 uSampleScale;
            uniform vec4 uEdges;
            uniform vec3 uGain;
            uniform vec2 uGamma;
            uniform int uColorCorrection;
            uniform int uSoftEdges;
            uniform int uMaskCount;
            uniform vec2 uMaskPoints[{{OutputPolygonMask.MaximumVertices}}];
            float edgeWeight(float distance,float width) {
                return width>0.0 ? smoothstep(0.0,width,distance) : 1.0;
            }
            void main() {
                vec3 point=vec3(vUv.x,1.0-vUv.y,1.0);
                float w=dot(uRow2,point);
                if(abs(w)<0.000001) discard;
                vec2 uv=vec2(dot(uRow0,point),dot(uRow1,point))/w;
                if(any(lessThan(uv,vec2(0.0))) || any(greaterThan(uv,vec2(1.0)))) discard;
                if(uMaskCount>0) {
                    bool inside=false;
                    vec2 a=uMaskPoints[uMaskCount-1];
                    for(int i=0;i<uMaskCount;i++) {
                        vec2 b=uMaskPoints[i];
                        if((a.y>point.y)!=(b.y>point.y) && point.x < (b.x-a.x)*(point.y-a.y)/(b.y-a.y)+a.x)
                            inside=!inside;
                        a=b;
                    }
                    if(!inside) discard;
                }
                uv=(uv-.5)*uSampleScale+.5;
                bool margin=any(lessThan(uv,vec2(0.0))) || any(greaterThan(uv,vec2(1.0)));
                for(int i=0;i<3;i++) { if(i<uTurns) uv=vec2(uv.y,1.0-uv.x); }
                uv=mix(uv,1.0-uv,uFlip);
                vec2 canvas=uSource.xy+uv*uSource.zw;
                vec3 color;
                if(margin) color=vec3(0.0);
                else if(uPattern==1) {
                    vec2 cell=fract(canvas*vec2(16.,9.));
                    bool line=cell.x<.025 || cell.y<.025;
                    bool border=canvas.x<.003 || canvas.y<.003 || canvas.x>.997 || canvas.y>.997;
                    color=border ? vec3(1.) : line ? vec3(.3,.9,.7) : vec3(canvas,.18);
                    if(abs(canvas.x-.5)<.003 || abs(canvas.y-.5)<.003)color=vec3(1.,.65,.15);
                }
                else if(uPattern==2) {
                    float band=floor(min(canvas.x,.99999)*6.);
                    color=band<1. ? vec3(1.,0.,0.) : band<2. ? vec3(1.,1.,0.) : band<3. ? vec3(0.,1.,0.) :
                          band<4. ? vec3(0.,1.,1.) : band<5. ? vec3(0.,0.,1.) : vec3(1.,0.,1.);
                }
                else if(uPattern==3) {
                    // Profile-space 5% / 10% guides, never persisted as media or enabled on startup.
                    vec2 edge=min(point.xy,1.0-point.xy);
                    bool outer=abs(edge.x-.05)<.003 || abs(edge.y-.05)<.003;
                    bool inner=abs(edge.x-.10)<.003 || abs(edge.y-.10)<.003;
                    bool center=abs(point.x-.5)<.002 || abs(point.y-.5)<.002;
                    color=outer ? vec3(1.,.65,.15) : inner ? vec3(.3,.9,.7) : center ? vec3(.7) : vec3(.12);
                }
                else color=texture(uTexture,vec2(canvas.x,1.0-canvas.y)).rgb;
                if(uColorCorrection!=0) {
                    color=clamp(color*uGain,0.0,1.0);
                    if(uGamma.x!=1.0)color=pow(color,vec3(1.0/uGamma.x));
                }
                if(uSoftEdges!=0) {
                    float weight=edgeWeight(point.x,uEdges.x)*edgeWeight(1.0-point.x,uEdges.y)*
                        edgeWeight(point.y,uEdges.z)*edgeWeight(1.0-point.y,uEdges.w);
                    color*=uGamma.y==1.0 ? weight : pow(weight,1.0/uGamma.y);
                }
                outputColor=vec4(color*uMaster,1.0);
            }
            """);
        Use(program, 0);
        BindInput(source);
        gl.Uniform1(program.Uniform("uPattern"), (int)TestPattern);
        gl.Uniform1(program.Uniform("uMaster"), master);
        gl.Uniform1(program.Uniform("uColorCorrection"), _hasColorCorrection ? 1 : 0);
        gl.Uniform1(program.Uniform("uSoftEdges"), _hasSoftEdges ? 1 : 0);
        gl.Uniform4(program.Uniform("uEdges"), (float)_calibration.Left, (float)_calibration.Right, (float)_calibration.Top, (float)_calibration.Bottom);
        gl.Uniform3(program.Uniform("uGain"), (float)_calibration.Red, (float)_calibration.Green, (float)_calibration.Blue);
        gl.Uniform2(program.Uniform("uGamma"), (float)_calibration.Gamma, (float)_calibration.BlendGamma);

        var scissor = false;
        try
        {
            foreach (var (slice, map, scale, bounds, mask) in _mappedSlices)
            {
                var clipped = bounds != FullCanvas.Source;
                if (clipped && !scissor) gl.Enable(EnableCap.ScissorTest);
                else if (!clipped && scissor) gl.Disable(EnableCap.ScissorTest);
                scissor = clipped;
                if (clipped)
                {
                    // Expand by a pixel for rounding and the single-precision warp boundary.
                    var left = Math.Max(0, (int)Math.Floor(bounds.X * width) - 1);
                    var right = Math.Min(width, (int)Math.Ceiling((bounds.X + bounds.Width) * width) + 1);
                    var bottom = Math.Max(0, (int)Math.Floor((1 - bounds.Y - bounds.Height) * height) - 1);
                    var top = Math.Min(height, (int)Math.Ceiling((1 - bounds.Y) * height) + 1);
                    gl.Scissor(x + left, y + bottom, (uint)(right - left), (uint)(top - bottom));
                }
                gl.Uniform3(program.Uniform("uRow0"), (float)map.A, (float)map.B, (float)map.C);
                gl.Uniform3(program.Uniform("uRow1"), (float)map.D, (float)map.E, (float)map.F);
                gl.Uniform3(program.Uniform("uRow2"), (float)map.G, (float)map.H, 1f);
                gl.Uniform4(program.Uniform("uSource"), (float)slice.Source.X, (float)slice.Source.Y, (float)slice.Source.Width, (float)slice.Source.Height);
                gl.Uniform1(program.Uniform("uTurns"), slice.QuarterTurns);
                gl.Uniform2(program.Uniform("uFlip"), slice.FlipX ? 1f : 0f, slice.FlipY ? 1f : 0f);
                gl.Uniform2(program.Uniform("uSampleScale"), (float)scale.X, (float)scale.Y);
                gl.Uniform1(program.Uniform("uMaskCount"), mask.Length/2);
                if (mask.Length > 0)
                    fixed (float* vertices = mask) gl.Uniform2(program.Uniform("uMaskPoints[0]"), (uint)(mask.Length/2), vertices);
                Draw();
            }
        }
        finally { if (scissor) gl.Disable(EnableCap.ScissorTest); }
    }
}
