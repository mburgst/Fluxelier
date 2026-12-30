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
    private sealed record MappedSlice(OutputSlice Slice, OutputHomography Map, OutputPoint Scale, OutputRect Bounds, float[] Mask, float[]? Mesh)
    {
        public (uint Vao, uint Buffer) MeshBuffer { get; set; }
    }
    private MappedSlice[] _mappedSlices = [];
    internal int MeshBuildCount { get; private set; }

    private float[]? PrepareMesh(OutputSlice slice, OutputHomography map)
    {
        if (slice.Mesh is null) return null;
        // A geometry change in one slice leaves the other vertex arrays intact.
        // Screen matching, input, crop and rotation are shader state only.
        foreach (var old in _mappedSlices)
            if (old.Slice.Id == slice.Id && ReferenceEquals(old.Slice.Mesh, slice.Mesh) &&
                old.Slice.Destination == slice.Destination) return old.Mesh;
        MeshBuildCount++;
        return slice.Mesh.Triangulate(map);
    }
    private static readonly OutputSlice FullCanvas = new();
    private static readonly OutputCalibration NeutralCalibration=new();
    private OutputCalibration _calibration = NeutralCalibration;
    private bool _canPresentUnwarped, _hasColorCorrection, _hasSoftEdges;
    private double _outputAspect;
    internal (int Width,int Height) CompositionPixels=>(_width,_height);
    internal Guid? ActivePlaylistFeed => engine.Project.Mode == SetMode.Presentation
        ? engine.AssignedPlaylistFeed ?? PlaylistFeedId ?? engine.Project.Layers.FirstOrDefault()?.Id : null;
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
        MappedSlice[] nextSlices = !_outputConfig.Enabled || _missingOutput ? [] :
            (_outputProfile?.Slices ?? [FullCanvas]).Where(slice => slice.Enabled).Select(slice =>
            {
                if (!OutputHomography.TryCreate(slice.Destination, out var map)) throw new InvalidOperationException("Invalid output warp.");
                var points = slice.Destination.Points();
                var left = points.Min(point => point.X);
                var top = points.Min(point => point.Y);
                var bounds = new OutputRect(left, top, points.Max(point => point.X) - left, points.Max(point => point.Y) - top);
                var mask = slice.Mask?.Vertices.SelectMany(point => new[] { (float)point.X, (float)point.Y }).ToArray() ?? [];
                // A bent slice can leave its corners, so it draws without a scissor.
                return new MappedSlice(slice, map, OutputFraming.SampleScale(_outputConfig, _outputProfile, slice),
                    slice.Mesh is null ? bounds : FullCanvas.Source, mask, PrepareMesh(slice, map));
            }).ToArray();
        // Transfer GL ownership only after all new geometry has been prepared.
        foreach (var next in nextSlices)
        {
            if (next.Mesh is null) continue;
            foreach (var old in _mappedSlices)
            {
                if (!ReferenceEquals(next.Mesh, old.Mesh)) continue;
                next.MeshBuffer = old.MeshBuffer;
                old.MeshBuffer = default;
                break;
            }
        }
        ReleaseMeshes();
        _mappedSlices = nextSlices;
        PlanSlicePasses();
        _canPresentUnwarped = !_hasColorCorrection && !_hasSoftEdges && _mappedSlices is [var only] &&
            only.Slice.Source == FullCanvas.Source && only.Slice.Destination == FullCanvas.Destination &&
            only.Slice.QuarterTurns == 0 && !only.Slice.FlipX && !only.Slice.FlipY && only.Scale == new OutputPoint(1, 1) && only.Mask.Length == 0 && only.Mesh is null;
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
        GpuProgram? current = null;
        var scissor = false;
        try
        {
            var end = _activePass?.End ?? _mappedSlices.Length;
            for (var index = _activePass?.Start ?? 0; index < end; index++)
            {
                var mapped = _mappedSlices[index];
                var (slice, map, scale, bounds, mask, mesh) = mapped;
                var program = mesh is null
                    ? CachedProgram("output:map", static es => OutputMappingShader.Fragment(es, bent: false))
                    : CachedProgram("output:bent", static es => OutputMappingShader.Fragment(es, bent: true), OutputMappingShader.BentVertex);
                if (!ReferenceEquals(program, current))
                {
                    current = program;
                    Use(program, 0);
                    BindInput(source);
                    gl.Uniform1(program.Uniform("uPattern"), (int)TestPattern);
                    gl.Uniform1(program.Uniform("uMaster"), master);
                    gl.Uniform1(program.Uniform("uColorCorrection"), _hasColorCorrection ? 1 : 0);
                    gl.Uniform1(program.Uniform("uSoftEdges"), _hasSoftEdges ? 1 : 0);
                    gl.Uniform4(program.Uniform("uEdges"), (float)_calibration.Left, (float)_calibration.Right, (float)_calibration.Top, (float)_calibration.Bottom);
                    gl.Uniform3(program.Uniform("uGain"), (float)_calibration.Red, (float)_calibration.Green, (float)_calibration.Blue);
                    gl.Uniform2(program.Uniform("uGamma"), (float)_calibration.Gamma, (float)_calibration.BlendGamma);
                    if (mesh is not null) gl.Uniform4(program.Uniform("uViewport"), (float)x, y, width, height);
                }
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
                if (mesh is null)
                {
                    gl.Uniform3(program.Uniform("uRow0"), (float)map.A, (float)map.B, (float)map.C);
                    gl.Uniform3(program.Uniform("uRow1"), (float)map.D, (float)map.E, (float)map.F);
                    gl.Uniform3(program.Uniform("uRow2"), (float)map.G, (float)map.H, 1f);
                }
                gl.Uniform4(program.Uniform("uSource"), (float)slice.Source.X, (float)slice.Source.Y, (float)slice.Source.Width, (float)slice.Source.Height);
                gl.Uniform1(program.Uniform("uTurns"), slice.QuarterTurns);
                gl.Uniform2(program.Uniform("uFlip"), slice.FlipX ? 1f : 0f, slice.FlipY ? 1f : 0f);
                gl.Uniform2(program.Uniform("uSampleScale"), (float)scale.X, (float)scale.Y);
                gl.Uniform1(program.Uniform("uMaskCount"), mask.Length/2);
                if (mask.Length > 0)
                    fixed (float* vertices = mask) gl.Uniform2(program.Uniform("uMaskPoints[0]"), (uint)(mask.Length/2), vertices);
                if (mesh is null) Draw();
                else DrawMesh(mapped, mesh);
            }
        }
        finally { if (scissor) gl.Disable(EnableCap.ScissorTest); }
    }

    private unsafe void DrawMesh(MappedSlice slice, float[] mesh)
    {
        const int numbers = 5, bytes = numbers * sizeof(float);
        var gl = _gl!;
        if (slice.MeshBuffer.Vao == 0)
        {
            slice.MeshBuffer = (gl.GenVertexArray(), gl.GenBuffer());
            gl.BindVertexArray(slice.MeshBuffer.Vao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, slice.MeshBuffer.Buffer);
            fixed (float* data = mesh) gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(mesh.Length * sizeof(float)), data, BufferUsageARB.StaticDraw);
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, bytes, (void*)0);
            gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, bytes, (void*)(3 * sizeof(float)));
            gl.EnableVertexAttribArray(0);
            gl.EnableVertexAttribArray(1);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, 0);
        }
        else gl.BindVertexArray(slice.MeshBuffer.Vao);
        gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(mesh.Length / numbers));
        gl.BindVertexArray(_vao);
    }

    /// <summary>After a lost context there is nothing left to delete.</summary>
    private void ReleaseMeshes()
    {
        foreach (var slice in _mappedSlices)
        {
            if (slice.MeshBuffer.Vao == 0) continue;
            _gl?.DeleteVertexArray(slice.MeshBuffer.Vao);
            _gl?.DeleteBuffer(slice.MeshBuffer.Buffer);
            slice.MeshBuffer = default;
        }
    }
}
