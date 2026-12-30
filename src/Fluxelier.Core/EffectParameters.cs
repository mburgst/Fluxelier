namespace Fluxelier.Core;

public enum EffectParameterType { Number, Choice }

/// <summary>Keys are persistent MIDI/storage addresses. Values are normalized for controllers.</summary>
public sealed record EffectParameterDescriptor(string Key,string Label,double Default,
    double Minimum = 0,double Maximum = 100,string Unit = "%",EffectParameterType Type = EffectParameterType.Number,
    string[]? Choices = null)
{
    internal string NumberFormat { get; init; } = "0.#";
    public string UniformName { get; } = "u_"+Key;
    public double Normalize(double value) => Type == EffectParameterType.Choice
        ? Math.Round(Math.Clamp(value,0,1)*(Choices!.Length-1))/(Choices.Length-1) : Math.Clamp(value,0,1);
    public string Format(double value) => Type == EffectParameterType.Choice ? Choices![(int)Math.Round(Normalize(value)*(Choices.Length-1))]
        : (Minimum + value * (Maximum - Minimum)).ToString(NumberFormat) + Unit;
}

public static class EffectParameters
{
    private static readonly EffectParameterDescriptor[] Luma = [new("softness","Softness",.05),
        new("invert","Remove",0,Type:EffectParameterType.Choice,Choices:["Dark pixels","Bright pixels"])];
    private static readonly EffectParameterDescriptor[] Chroma = [new("red","Key red",0,0,255,""),
        new("green","Key green",1,0,255,""), new("blue","Key blue",0,0,255,""),
        new("softness","Softness",.08),new("spill","Spill reduction",0),
        new("invert","Keep",0,Type:EffectParameterType.Choice,Choices:["Other colors","Key color"])];
    private static readonly EffectParameterDescriptor[] ColorReplace = [
        new("red", "Source red", 0, 0, 255, ""), new("green", "Source green", 1, 0, 255, ""), new("blue", "Source blue", 0, 0, 255, ""),
        new("replacementRed", "Replacement red", 1, 0, 255, ""), new("replacementGreen", "Replacement green", 0, 0, 255, ""),
        new("replacementBlue", "Replacement blue", 1, 0, 255, ""), new("softness", "Feather", .12)];
    private static readonly EffectParameterDescriptor[] Transform = [new("x","Position X",.5,-100,100),
        new("y","Position Y",.5,-100,100), new("scaleX","Width",.5,0,200),new("scaleY","Height",.5,0,200),
        new("rotation","Rotation",.5,-180,180,"°"),new("pivotX","Pivot X",.5),new("pivotY","Pivot Y",.5),
        new("travel","Position range",0,Type:EffectParameterType.Choice,Choices:["Canvas","Source edges"])];
    private static readonly EffectParameterDescriptor[] Mask = [
        new("shape","Shape",0,Type:EffectParameterType.Choice,Choices:["Rectangle","Ellipse"]),
        new("centerX","Center X",.5),new("centerY","Center Y",.5),new("width","Width",.8),new("height","Height",.8),
        new("rotation","Rotation",.5,-180,180,"°"),new("softness","Feather",.03),
        new("invert","Keep",0,Type:EffectParameterType.Choice,Choices:["Inside","Outside"])];
    private static readonly EffectParameterDescriptor[] Bloom = [new("threshold","Threshold",.6),
        new("softness","Transition",.15),new("radius","Radius",.4,0,5,"% height")];
    private static readonly EffectParameterDescriptor[] Halation = [new("threshold", "Threshold", .68),
        new("softness", "Transition", .12), new("radius", "Radius", .6, 0, 3.5, "% height")];
    private static readonly EffectParameterDescriptor[] Beat = [
        new("rate","Cycle",.4,Type:EffectParameterType.Choice,Choices:["¼ beat","½ beat","1 beat","2 beats","4 beats","8 beats"]),
        new("shape","Waveform",0,Type:EffectParameterType.Choice,Choices:["Sine","Triangle","Gate"]),
        new("phase","Phase",0,0,360,"°"),new("duty","Gate width",.5,5,95)];
    private static readonly EffectParameterDescriptor[] Pulse = [..Beat,
        new("target","Modulate",0,Type:EffectParameterType.Choice,Choices:["Brightness","Opacity"])];
    private static readonly EffectParameterDescriptor[] Motion = [..Beat,
        new("motion","Motion",0,Type:EffectParameterType.Choice,Choices:["Zoom","Rotation","Pan X","Pan Y"])];
    private static readonly EffectParameterDescriptor[] LightLeak = [
        new("beatAnimation", "Beat animation", 0), ..Beat];
    private static readonly EffectParameterDescriptor[] TiltShift = [
        new("centerX", "Band position X", .5),
        new("centerY", "Band position Y", .5),
        new("rotation", "Band angle", .5, -90, 90, "°"),
        new("width", "Band width", .28, 0, 100, "% short edge")];
    private static readonly EffectParameterDescriptor[] Vignette = [
        new("centerX", "Center X", .5), new("centerY", "Center Y", .5),
        new("radius", "Radius", .18), new("feather", "Feather", .52)];
    private static readonly EffectParameterDescriptor[] Crt = [
        new("curvature", "Tube curvature", .36),
        new("scanlines", "Scanlines", .55),
        new("mask", "Phosphor mask", .34),
        new("density", "Raster density", .44),
        new("vignette", "Edge falloff", .28)];
    private static readonly EffectParameterDescriptor[] Vhs = [
        new("jitter", "Line jitter", .4),
        new("bleed", "Color bleed", .52),
        new("tracking", "Tracking band", .36),
        new("dropout", "Dropout streaks", .22)];
    private static readonly EffectParameterDescriptor[] VhsGlitch = [
        new("roll", "Picture roll", .8),
        new("tear", "Horizontal tear", .64),
        new("static", "Tape static", .72),
        new("bleed", "Color bleed", .48),
        new("rate", "Burst rate", .06, .25, 2, " Hz"),
        new("startDelay", "Start delay", 0, 0, 4, " s")];
    private static readonly EffectParameterDescriptor[] Dither = [
        new("cutoff", "Luminance cutoff", .5),
        new("cellSize", "Cell size", .24),
        new("darkRed", "Dark ink red", 0, 0, 255, ""),
        new("darkGreen", "Dark ink green", 0, 0, 255, ""),
        new("darkBlue", "Dark ink blue", 0, 0, 255, ""),
        new("lightRed", "Light ink red", 1, 0, 255, ""),
        new("lightGreen", "Light ink green", 1, 0, 255, ""),
        new("lightBlue", "Light ink blue", 1, 0, 255, "")];
    private static readonly EffectParameterDescriptor[] Grain = [
        new("size", "Grain size", .25),
        new("shadows", "Shadow weighting", .65),
        new("color", "Color grain", 0),
        new("rate", "Grain rate", .6, 0, 40, " Hz")];
    private static readonly EffectParameterDescriptor[] Film = [
        new("contrast", "Tone curve contrast", .58),
        new("fade", "Fade", .14),
        new("saturation", "Saturation", .51, 0, 200),
        new("shadowsTint", "Shadows · cool to warm", .45, -100, 100),
        new("highlightsTint", "Highlights · cool to warm", .62, -100, 100),
        new("monochrome", "Monochrome", 0),
        new("monoRed", "Monochrome red weight", .2126),
        new("monoGreen", "Monochrome green weight", .7152),
        new("monoBlue", "Monochrome blue weight", .0722)];
    private static readonly EffectParameterDescriptor[] Trails = [new("decay", "Half-life", .34,
        TemporalEffects.MinimumDecaySeconds, TemporalEffects.MaximumDecaySeconds, " s")];
    private static readonly EffectParameterDescriptor[] Echo = [new("interval", "Sample interval", .24,
        TemporalEffects.MinimumEchoSeconds, TemporalEffects.MaximumEchoSeconds, " s")];
    private static readonly EffectParameterDescriptor[] BeatMultiEcho = [
        new("beatSpacing", "Spacing", .25, Type: EffectParameterType.Choice, Choices: ["⅛ beat", "¼ beat", "½ beat", "1 beat", "2 beats"]),
        new("stepOffset", "X offset per echo", .73, -15, 15, "% width"),
        new("falloff", "Opacity per step", .6, 20, 90)];
    private static readonly EffectParameterDescriptor[] SlitScan = [
        new("direction", "Direction", 0, Type: EffectParameterType.Choice,
            Choices: ["Left to right", "Right to left", "Top to bottom", "Bottom to top"]),
        new("timeSpan", "Time span", .5, 0, TemporalEffects.MaximumSlitScanSeconds, " s")];
    private static readonly EffectParameterDescriptor[] PixelSorting = [
        new("direction", "Sort direction", 0, Type: EffectParameterType.Choice, Choices: ["Horizontal", "Vertical"]),
        new("threshold", "Brightness threshold", .36),
        new("maxLength", "Max streak length", 9d / 19, 1, 20, "% of axis")];
    private static readonly EffectParameterDescriptor[] RetroPalette = [
        new("palette", "Palette", 0, Type: EffectParameterType.Choice,
            Choices: ["IBM EGA", "Commodore 64 · PAL", "ZX Spectrum", "IBM CGA · Mode 4",
                "Amstrad CPC", "Game Boy · DMG", "Sega Master System"]),
        new("ditherMethod", "Dithering", 0, Type: EffectParameterType.Choice,
            Choices: ["Off", "Bayer 2 × 2", "Bayer 4 × 4", "Bayer 8 × 8", "Clustered dots", "Random"]),
        new("ditherStrength", "Dither strength", 1),
        new("ditherSize", "Dither cell size", 3d / 11, 1, 12, " px at 1080p")];
    private static readonly EffectParameterDescriptor[] Feedback = [..Trails,
        new("zoom", "Scale per second", .7, 50, 150, "%"),
        new("rotation", "Rotation per second", .56, -180, 180, "°"),
        new("shiftX", "Horizontal drift per second", .5, -50, 50, "%"),
        new("shiftY", "Vertical drift per second", .5, -50, 50, "%")];
    private static readonly EffectParameterDescriptor[] FrameDifference = [
        new("threshold", "Change threshold", .08), new("softness", "Transition", .18, 0, 30),
        new("output", "Output", 0, Type: EffectParameterType.Choice, Choices: ["Motion matte", "Motion cutout"]),
        new("reference", "File reference", 0, Type: EffectParameterType.Choice, Choices: ["Previous frame", "Static background"]),
        new("handFill", "Camera hand fill", 0, Type: EffectParameterType.Choice, Choices: ["Off", "On"])];
    private static readonly EffectParameterDescriptor[] GradientMap = [
        new("midpoint", "Midpoint", .5, 5, 95),
        new("shadowRed", "Shadows red", .08, 0, 255, ""),
        new("shadowGreen", "Shadows green", .06, 0, 255, ""),
        new("shadowBlue", "Shadows blue", .13, 0, 255, ""),
        new("midRed", "Midtones red", .79, 0, 255, ""),
        new("midGreen", "Midtones green", .34, 0, 255, ""),
        new("midBlue", "Midtones blue", .20, 0, 255, ""),
        new("highlightRed", "Highlights red", .98, 0, 255, ""),
        new("highlightGreen", "Highlights green", .88, 0, 255, ""),
        new("highlightBlue", "Highlights blue", .69, 0, 255, "")];

    private static readonly EffectParameterDescriptor[] PrismaticShards = [
        new("shardSize", "Shard size", .43),
        new("colorFringe", "Color fringe", .4)];
    private static readonly EffectParameterDescriptor[] LightRays = [
        new("threshold", "Highlight threshold", .54),
        new("length", "Ray length", .72, 5, 100),
        new("centerX", "Light origin X · from left", .28),
        new("centerY", "Light origin Y · from top", .22)];
    private static readonly EffectParameterDescriptor[] ImageParticles = [
        new("density", "Density", .42),
        new("dotSize", "Dot size", .52),
        new("motion", "Drift rate", .28, 0, 0.25, " Hz"),
        new("linkStrength", "Link strength", 0),
        new("linkReach", "Link reach", .55, 3, 28, "% height")];
    private static readonly EffectParameterDescriptor[] LumaMesh = [
        new("mode", "Render mode", 0, Type: EffectParameterType.Choice, Choices: ["Wireframe", "Surface"]),
        new("density", "Grid density", .4),
        new("height", "Height", .62, 0, 55, "% height"),
        new("tilt", "Tilt", .575, 0, 80, "°")];
    private static readonly EffectParameterDescriptor[] ContourLines = [
        new("density", "Density", .38, 4, 48, " levels"),
        new("lineWidth", "Line width", .38, .8, 5, " px at 1080p"),
        new("scanStrength", "Scan strength", .6),
        new("scanRate", "Scan rate", .2, 0, 1.5, " Hz")];
    private static readonly EffectParameterDescriptor[] FluidWarp = [
        new("structureSize", "Structure size", .39, 5, 55, "% short edge"),
        new("speed", "Speed", .25, 0, 1, " Hz")];
    private static readonly EffectParameterDescriptor[] ImageMask = [
        new("channel", "Mask channel", 0, Type: EffectParameterType.Choice, Choices: ["Alpha", "Luminance"]),
        new("softness", "Feather", 0, 0, 3, "% short edge"),
        new("invert", "Keep", 0, Type: EffectParameterType.Choice, Choices: ["Inside", "Outside"])];
    private static readonly EffectParameterDescriptor[] MaskedCurves = [.. ColorCurves.Parameters, .. ImageMask];
    public static bool SupportsImageMask(EffectKind kind) => kind is EffectKind.ImageMask or EffectKind.ColorCurves or EffectKind.CubeLut;
    private static readonly EffectParameterDescriptor[] ReliefLight = [
        new("direction", "Light direction", .28, 0, 360, "°"),
        new("sharpness", "Highlight sharpness", .44)];
    private static readonly EffectParameterDescriptor[] AlphaContour = [
        new("side", "Edge", 0, Type: EffectParameterType.Choice, Choices: ["Outside", "Inside", "Both"]),
        new("width", "Width", .24, 0.1, 5, "% short edge"),
        new("softness", "Feather", .2),
        new("red", "Outline red", .08, 0, 255, ""),
        new("green", "Outline green", .86, 0, 255, ""),
        new("blue", "Outline blue", .95, 0, 255, "")];
    private static readonly EffectParameterDescriptor[] DirectionalBlur = [
        new("angle", "Angle", .125, 0, 360, "°")];
    private static readonly EffectParameterDescriptor[] RadialBlur = [
        new("style", "Style", 0, Type: EffectParameterType.Choice, Choices: ["Zoom", "Spin"]),
        new("centerX", "Center X · from left", .5),
        new("centerY", "Center Y · from top", .5)];
    private static readonly EffectParameterDescriptor[] AutoScroll = [
        new("direction", "Direction", 0, 0, 360, "°"),
        new("speed", "Speed", .125, 0, 2, " tiles/s") { NumberFormat = "0.##" },
        new("offset", "Offset", 0),
        new("tiles", "Tiles per axis", 0, 1, 8, "×"),
        new("edges", "Edges", 0, Type: EffectParameterType.Choice, Choices: ["Wrap", "Mirror"])];
    private static readonly EffectParameterDescriptor[] PolarWarp = [
        new("centerX", "Center X", .5), new("centerY", "Center Y", .5),
        new("rotation", "Rotation", 0, 0, 360, "°"),
        new("radius", "Ring depth", .4, 10, 110, "% short edge"),
        new("copies", "Copies per turn", 0, Type: EffectParameterType.Choice, Choices: ["1", "2", "3", "4", "5", "6", "7", "8"])];
    private static readonly EffectParameterDescriptor[] CameraShake = [
        new("speed", "Speed", .36, 0, 20, " Hz"),
        new("axis", "Axis", .5, Type: EffectParameterType.Choice, Choices: ["Horizontal", "Both", "Vertical"]),
        new("roll", "Roll", .25, 0, 12, "°")];
    private static readonly EffectParameterDescriptor[] Stipple = [
        new("spacing", "Dot spacing", .25, .6, 6, "% short edge"),
        new("jitter", "Scatter", .68), new("size", "Dot size", .65),
        new("ground", "Ground", 0, Type: EffectParameterType.Choice, Choices: ["Black", "White", "Transparent"])];
    private static readonly EffectParameterDescriptor[] BlockShuffle = [
        new("density", "Density", .4), new("size", "Block size", .42, 1, 20, "% short edge"),
        new("speed", "Updates", .25, 0, 32, "/s"),
        new("split", "Channel split", .22)];
    private static readonly EffectParameterDescriptor[] BeatStutter = [
        new("rate", "Cycle", .4, Type: EffectParameterType.Choice, Choices: ["¼ beat", "½ beat", "1 beat", "2 beats", "4 beats", "8 beats"]),
        new("hold", "Hold", .68)];
    private static readonly EffectParameterDescriptor[] MotionParticles = [
        new("density", "Particle density", .55), new("dotSize", "Particle size", .6),
        new("sensitivity", "Motion sensitivity", .7)];
    private static readonly EffectParameterDescriptor[] DepthFog = [
        new("start", "Fog starts at", .28), new("softness", "Falloff", .58),
        new("red", "Fog red", .66, 0, 255, ""), new("green", "Fog green", .75, 0, 255, ""),
        new("blue", "Fog blue", .86, 0, 255, "")];
    private static readonly EffectParameterDescriptor[] DepthFocus = [
        new("focus", "Focus distance", .24), new("width", "Focus range", .32)];
    private static readonly EffectParameterDescriptor[] DepthMask = [
        new("cutoff", "Depth cutoff", .5), new("softness", "Feather", .15),
        new("keep", "Keep", 0, Type: EffectParameterType.Choice, Choices: ["Foreground", "Background"])];

    public static IReadOnlyList<EffectParameterDescriptor> For(EffectKind kind) => kind switch {
        EffectKind.BeatPulse => Pulse, EffectKind.BeatMotion => Motion,
        EffectKind.AutoScroll => AutoScroll, EffectKind.PolarWarp => PolarWarp, EffectKind.CameraShake => CameraShake,
        EffectKind.Stipple => Stipple, EffectKind.BlockShuffle => BlockShuffle,
        EffectKind.LightLeak => LightLeak, EffectKind.TiltShift => TiltShift,
        EffectKind.Crt => Crt, EffectKind.Vhs => Vhs, EffectKind.VhsGlitch => VhsGlitch, EffectKind.Dither1Bit => Dither,
        EffectKind.FilmGrain => Grain, EffectKind.FilmLook => Film, EffectKind.Vignette => Vignette,
        EffectKind.Trails => Trails, EffectKind.Echo => Echo, EffectKind.Feedback => Feedback, EffectKind.BeatMultiEcho => BeatMultiEcho,
        EffectKind.FrameDifference => FrameDifference, EffectKind.SlitScan => SlitScan, EffectKind.GradientMap => GradientMap,
        EffectKind.PixelSorting => PixelSorting, EffectKind.RetroPalette => RetroPalette,
        EffectKind.HslColorMixer => HslColorMixer.Parameters,
        EffectKind.Bloom => Bloom, EffectKind.Halation => Halation, EffectKind.PrismaticShards => PrismaticShards,
        EffectKind.LightRays => LightRays, EffectKind.ImageParticles => ImageParticles, EffectKind.LumaMesh => LumaMesh,
        EffectKind.ContourLines => ContourLines,
        EffectKind.FluidWarp => FluidWarp, EffectKind.ImageMask => ImageMask, EffectKind.ReliefLight => ReliefLight,
        EffectKind.AlphaContour => AlphaContour, EffectKind.DirectionalBlur => DirectionalBlur, EffectKind.RadialBlur => RadialBlur,
        EffectKind.ColorCurves => MaskedCurves, EffectKind.CubeLut => ImageMask, EffectKind.BeatStutter => BeatStutter,
        EffectKind.MotionParticles => MotionParticles,
        EffectKind.DepthFog => DepthFog, EffectKind.DepthFocus => DepthFocus, EffectKind.DepthMask => DepthMask,
        EffectKind.ShapeMask => Mask,
        EffectKind.LumaKey => Luma, EffectKind.ChromaKey => Chroma, EffectKind.ColorReplace => ColorReplace,
        EffectKind.Transform => Transform, _ => Array.Empty<EffectParameterDescriptor>() };
    public static EffectParameterDescriptor? Get(EffectKind kind,string key) => Find(For(kind), key);
    public static IReadOnlyList<EffectParameterDescriptor> For(EffectDefinition effect) =>
        effect.Isf is { } filter ? filter.Parameters : For(effect.Kind);
    public static EffectParameterDescriptor? Get(EffectDefinition effect, string key) => Find(For(effect), key);
    private static EffectParameterDescriptor? Find(IReadOnlyList<EffectParameterDescriptor> descriptors, string key)
    {
        for (var index = 0; index < descriptors.Count; index++)
            if (descriptors[index].Key == key) return descriptors[index];
        return null;
    }
    public static bool ValidTarget(EffectDefinition effect,ControlTarget target) => target.ParameterKey is null ||
        target.Action == ControlAction.EffectParameter && Get(effect,target.ParameterKey) is not null;
    public static double Read(EffectDefinition effect,string? key) => key is null ? effect.Amount : effect.Parameter(key);
    public static bool Set(EffectDefinition effect,string? key,double value)
    {
        if (!double.IsFinite(value)) return false;
        if (key is null) { effect.Amount = Math.Clamp(value,0,1); return true; }
        if (Get(effect,key) is not { } descriptor) return false;
        effect.Parameters = effect.Parameters.SetItem(key,descriptor.Normalize(value)); return true;
    }
    public static void Validate(EffectDefinition effect)
    {
        if (!BlendCatalog.ValidEffectMode(effect.Kind, effect.MixBlend))
            throw new InvalidDataException("Invalid wet/dry blend mode for this effect.");
        if (effect.ImageMask is not null && !SupportsImageMask(effect.Kind))
            throw new InvalidDataException("This effect cannot store mask coverage.");
        if (effect.CustomPalette is not null && effect.Kind != EffectKind.RetroPalette)
            throw new InvalidDataException("Only Retro Palette can store a custom palette.");
        if (effect.Lut is not null && effect.Kind != EffectKind.CubeLut)
            throw new InvalidDataException("Only a 3D LUT effect can store a color table.");
        if (effect.Isf is not null && effect.Kind != EffectKind.IsfFilter)
            throw new InvalidDataException("Only an ISF effect can store an ISF program.");
        if (effect.DisplacementMap is not null && effect.Kind != EffectKind.Displacement)
            throw new InvalidDataException("Only Displacement can store a displacement map.");
        if (effect.Parameters is null || effect.Parameters.Count > For(effect).Count) throw new InvalidDataException("Invalid effect parameters.");
        foreach (var (key,value) in effect.Parameters)
            if (Get(effect,key) is not { } descriptor || !double.IsFinite(value) || value is < 0 or > 1 || descriptor.Normalize(value) != value)
                throw new InvalidDataException("Unknown or invalid effect parameter: "+key);
    }
}
