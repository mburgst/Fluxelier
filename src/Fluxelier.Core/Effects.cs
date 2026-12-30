using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Fluxelier.Core;

public enum EffectScope { Clip, Layer, Master, Group }
public enum EffectKind
{
    Desaturate, Invert, Brightness, Contrast, Saturation, HueShift, Pixelate,
    Blur, Mirror, Zoom, Rotate, Kaleidoscope, Vignette, Posterize, Threshold, RgbShift, EdgeDetect, Strobe,
    ChromaticAberration, Halftone, Scanlines, Sepia, Solarize, Sharpen, Twirl, WaveDistortion,
    LumaKey, ChromaKey, Transform, ShapeMask, Bloom, BeatPulse, BeatMotion,
    Crt, Vhs, Dither1Bit, FilmGrain, FilmLook, Trails, Echo, Feedback, FrameDifference, GradientMap, HandCutout,
    PrismaticShards, LightRays, ImageParticles, ContourLines, BeatMultiEcho, FluidWarp, ImageMask, ReliefLight,
    GoldenHour, MatteEditorial, BleachBypass, Halation, VintageGlass, AnamorphicStreaks, HslColorMixer,
    LightLeak, TiltShift, SlitScan, PixelSorting, RetroPalette, LumaMesh,
    AlphaContour, DirectionalBlur, RadialBlur, ColorCurves, Freeze, BeatStutter, CubeLut, MotionParticles, IsfFilter,
    DepthFog, DepthFocus, DepthMap, VhsGlitch, DepthMask, ColorReplace, Displacement,
    AutoScroll, PolarWarp, CameraShake, Stipple, BlockShuffle
}

public sealed record EffectDefinition
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public EffectKind Kind { get; init; }
    public bool Enabled { get; set; } = true;
    public double Amount { get; set; } = 1;
    public double Mix { get; set; } = 1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public BlendMode MixBlend { get; set; }
    public ImmutableDictionary<string,double> Parameters { get; set; } = ImmutableDictionary<string,double>.Empty;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImageMaskData? ImageMask { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RetroPaletteData? CustomPalette { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CubeLutData? Lut { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IsfFilter? Isf { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DisplacementMap? DisplacementMap { get; set; }
    public double Parameter(string key) => Parameters.TryGetValue(key,out var value) ? value : EffectParameters.Get(this,key)?.Default ?? 0;
    public EffectDefinition Duplicate() => this with { Id = Guid.NewGuid() };
}

public sealed record EffectAddress(EffectScope Scope, Guid? LayerId = null, Guid? ClipId = null, Guid? GroupId = null);
public sealed record EffectDescriptor(EffectKind Kind, string Name, string Parameter, double Default, string Description)
{
    public override string ToString() => Name;
}

public static class EffectCatalog
{
    public const int MaxPerChain = 16;
    public static IReadOnlyList<EffectDescriptor> All { get; } =
    [
        new(EffectKind.Desaturate, "Desaturate", "Strength", 1, "Reduce color to monochrome."),
        new(EffectKind.Invert, "Invert", "Strength", 1, "Invert RGB while preserving transparency."),
        new(EffectKind.Brightness, "Brightness", "Gain · 50% = neutral", .5, "Gain from black to twice the original brightness."),
        new(EffectKind.Contrast, "Contrast", "Contrast · 50% = neutral", .5, "Adjust contrast around middle gray."),
        new(EffectKind.Saturation, "Saturation", "Saturation · 50% = neutral", .5, "From monochrome to twice the original saturation."),
        new(EffectKind.HueShift, "Hue shift", "Hue · 50% = neutral", .5, "Rotate hue through the color wheel."),
        new(EffectKind.Pixelate, "Pixelate", "Cell size", .3, "Pixelize the image into a grid of blocks."),
        new(EffectKind.Blur, "Blur", "Radius", .3, "Nine-tap softening of color and alpha."),
        new(EffectKind.Mirror, "Mirror", "Strength", 1, "Reflect both axes into a symmetrical image."),
        new(EffectKind.Zoom, "Zoom", "Scale · 50% = neutral", .5, "Scale around the image center; outside pixels are transparent."),
        new(EffectKind.Rotate, "Rotate", "Angle · 50% = neutral", .5, "Rotate from -180 to +180 degrees."),
        new(EffectKind.Kaleidoscope, "Kaleidoscope", "Segments", .35, "Fold the image into radial segments."),
        new(EffectKind.Vignette, "Vignette", "Strength", .6, "Darken the edges around an adjustable center, radius and feather."),
        new(EffectKind.Posterize, "Posterize", "Reduction", .8, "Reduce the number of color levels."),
        new(EffectKind.Threshold, "Threshold", "Cutoff", .5, "Convert luminance into black and white."),
        new(EffectKind.RgbShift, "RGB shift", "Separation", .3, "Separate the red and blue channels horizontally."),
        new(EffectKind.EdgeDetect, "Edge detect", "Strength", 1, "Highlight neighboring color differences."),
        new(EffectKind.Strobe, "Strobe", "Rate · 1–20 Hz", .2, "Gate opacity with a shared, time-based pulse."),
        new(EffectKind.ChromaticAberration, "Chromatic aberration", "Radial separation", .3, "Separate color channels radially, strongest towards the image edges."),
        new(EffectKind.Halftone, "Halftone", "Dot size", .35, "Monochrome print dots whose size follows the local luminance."),
        new(EffectKind.Scanlines, "Scanlines", "Strength", .5, "Dark horizontal CRT-style lines; spacing is consistent between output sizes."),
        new(EffectKind.Sepia, "Sepia", "Strength", 1, "Warm photographic toning while preserving transparency."),
        new(EffectKind.Solarize, "Solarize", "Cutoff", .5, "Invert channels above an adjustable threshold."),
        new(EffectKind.Sharpen, "Sharpen", "Strength", .3, "Enhance local contrast with a four-neighbor unsharp filter."),
        new(EffectKind.Twirl, "Twirl", "Turn · 50% = neutral", .65, "Twist the image around its center, fading towards the edges."),
        new(EffectKind.WaveDistortion, "Wave distortion", "Amplitude", .3, "Animate a horizontal ripple using the clip/layer or master clock."),
        new(EffectKind.AutoScroll, "Auto scroll", "Strength", 1, "Move repeating tiles in any direction. Choose wrap or mirror edges and set speed to zero to position the tiles by hand."),
        new(EffectKind.PolarWarp, "Polar warp", "Strength", 1, "Wrap the picture into concentric rings around a movable center. Turn the seam and repeat the image around each ring."),
        new(EffectKind.CameraShake, "Camera shake", "Travel", .35, "Shake and roll the frame with adjustable speed and horizontal or vertical bias. Reflected edges fill the frame."),
        new(EffectKind.Stipple, "Stipple", "Strength", 1, "Scatter colored ink dots across the image. Choose a black ground, white paper or transparent gaps for layering."),
        new(EffectKind.BlockShuffle, "Block shuffle", "Travel", .52, "Break the signal into displaced rectangular blocks. Control corruption density, hold rate and color separation."),
        new(EffectKind.Displacement, "Displacement", "Strength", .25, "Distort the input using a local image or a built-in generator. Red and green control horizontal and vertical offsets."),
        new(EffectKind.LumaKey, "Luma key", "Cutoff", .2, "Remove dark pixels or invert the key to remove bright pixels."),
        new(EffectKind.ChromaKey, "Chroma key", "Tolerance", .12, "Remove a selected RGB color with a soft edge and optional spill suppression."),
        new(EffectKind.ColorReplace, "Color Replace", "Tolerance", .08, "Replace a sampled color with another color. Adjust tolerance and feather the transition to the original image."),
        new(EffectKind.Transform, "Transform", "Scale · 50% = 100%", .5, "Position, scale and rotate around an adjustable pivot. Outside pixels are transparent."),
        new(EffectKind.ShapeMask, "Shape mask", "Strength", 1, "Reveal a rectangle or ellipse with a soft edge; move, rotate or invert the mask."),
        new(EffectKind.Bloom, "Bloom", "Glow strength", .65, "Spread bright highlights into a soft glow. Adjust threshold, transition and radius."),
        new(EffectKind.BeatPulse, "Beat pulse", "Depth", .65, "Pulse brightness or opacity to the session BPM. Sine, triangle or gate; phase and gate width are adjustable."),
        new(EffectKind.BeatMotion, "Beat motion", "Travel", .25, "Animate zoom, rotation or pan to the session BPM. Continues while the source is paused."),
        new(EffectKind.Crt, "CRT", "Strength", .8, "Retro tube curvature, scanlines, phosphor mask and edge falloff."),
        new(EffectKind.Vhs, "VHS", "Strength", .65, "Retro tape jitter, color bleed, tracking and dropout streaks."),
        new(EffectKind.VhsGlitch, "VHS Glitch", "Strength", 1, "Short tape tracking failures with vertical picture roll, horizontal tears and bright static."),
        new(EffectKind.Dither1Bit, "1-bit dithering", "Dither strength", .85, "Retro ordered 4 × 4 dithering between two adjustable ink colors."),
        new(EffectKind.FilmGrain, "Film grain", "Strength", .35, "Animated luminance and color grain with adjustable size, shadow weighting and rate."),
        new(EffectKind.FilmLook, "Film look", "Strength", .8, "Photographic tone curve, fade, split toning and weighted monochrome."),
        new(EffectKind.Trails, "Trails", "Strength", .85, "Retain fading highlights from earlier images, including over opaque footage."),
        new(EffectKind.Echo, "Echo", "Strength", .5, "Mix in a held sample of the earlier input at a regular interval."),
        new(EffectKind.Feedback, "Feedback", "Strength", .75, "Reintroduce the previous result with decay, scale, rotation and drift."),
        new(EffectKind.FrameDifference, "Frame difference", "Strength", 1, "Show frame changes or cut out live foreground from a clean camera reference. Keep the camera view clear briefly when enabling cutout."),
        new(EffectKind.GradientMap, "Gradient map", "Strength", 1, "Map brightness to three custom colors for shadows, midtones and highlights."),
        new(EffectKind.HandCutout, "Hand cutout", "Coverage", 1, "Reveal one hand using local hand recognition at the camera source, before other clip and layer effects."),
        new(EffectKind.PrismaticShards, "Prismatic shards", "Offset", .46, "Shift angled shards of the image in opposite directions and add color separation along their seams. At 0% the image is intact."),
        new(EffectKind.LightRays, "Light rays", "Ray strength", .7, "Stretch highlights into light rays radiating from an adjustable point."),
        new(EffectKind.ImageParticles, "Image to particles", "Scatter", .68, "Break the image into moving dots with its color and transparency. Link strength can connect nearby particles. Scatter at 0% restores the image."),
        new(EffectKind.ContourLines, "Contour lines", "Strength", 1, "Draw topographic contour lines at equal brightness levels. Adjust density, line width and the moving scan band."),
        new(EffectKind.BeatMultiEcho, "Beat multi-echo", "Strength", .82, "Layer up to three earlier beat-sampled images with horizontal spacing and fading opacity."),
        new(EffectKind.FluidWarp, "Fluid warp", "Strength", .55, "Bend the image with a flowing two-dimensional field. Set the structure size and animation speed. At 0 Hz the field holds still."),
        new(EffectKind.ImageMask, "Image / text mask", "Strength", 1, "Reveal the input through a local PNG mask. Use its alpha or luma, feather the edge, or invert the mask."),
        new(EffectKind.ReliefLight, "Relief light", "Strength", .72, "Create directional shadows and metallic highlights from the image's luminance gradients."),
        new(EffectKind.GoldenHour, "Golden Hour", "Strength", 1, "Photo look with golden highlights and soft contrast."),
        new(EffectKind.MatteEditorial, "Matte Editorial", "Strength", 1, "Photo look with lifted blacks, soft whites and muted color."),
        new(EffectKind.BleachBypass, "Bleach Bypass", "Strength", 1, "Photo look with deep shadows, bright highlights and reduced color."),
        new(EffectKind.Halation, "Halation", "Strength", .5, "Add a warm red-orange halo around bright edges. Adjust threshold, transition and radius."),
        new(EffectKind.VintageGlass, "Vintage Glass", "Strength", 1, "Lens look with gentle edge softness, vignetting and subtle color fringing."),
        new(EffectKind.AnamorphicStreaks, "Anamorphic Streaks", "Strength", 1, "Lens look with thin blue horizontal light streaks from bright highlights."),
        new(EffectKind.HslColorMixer, "HSL Color Mixer", "Strength", 1, "Adjust hue, saturation and lightness in eight color ranges, with optional protection for warm skin hues."),
        new(EffectKind.LightLeak, "Light Leak", "Strength", .65, "Wash the edge of the image with warm light. Animate the flare with the session beat."),
        new(EffectKind.TiltShift, "Tilt-Shift", "Strength", 1, "Blur around a movable, rotatable focus band for a miniature look."),
        new(EffectKind.SlitScan, "Slit Scan", "Strength", 1, "Show recent frames in narrow strips, from the current image at one edge to older images at the other."),
        new(EffectKind.PixelSorting, "Pixel Sorting", "Strength", 1, "Sort continuous bright runs from dark to light in horizontal or vertical streaks."),
        new(EffectKind.RetroPalette, "Retro Palette", "Strength", 1, "Map the image to a classic system palette or your own colors, with optional dithering."),
        new(EffectKind.LumaMesh, "Luma Mesh", "Strength", 1, "Turn image brightness into a perspective wireframe or shaded surface. Adjust grid density, relief height and tilt."),
        new(EffectKind.AlphaContour, "Alpha Contour", "Opacity", 1, "Draw a colored outline or halo from transparency. Use it after a key, mask or cutout."),
        new(EffectKind.DirectionalBlur, "Directional Blur", "Distance", .28, "Soften the image along an adjustable angle."),
        new(EffectKind.RadialBlur, "Radial Blur", "Distance", .28, "Blur towards a movable center or spin the image around it."),
        new(EffectKind.ColorCurves, "Color Curves", "Strength", 1, "Grade luminance and the red, green and blue channels independently."),
        new(EffectKind.Freeze, "Freeze", "Strength", 1, "Hold the first frame when enabled. Bypass to release it, then enable again to sample a new frame."),
        new(EffectKind.BeatStutter, "Beat Stutter", "Strength", 1, "Sample and hold a frame on each beat subdivision. The Hold control sets how long it replaces the live image."),
        new(EffectKind.CubeLut, "3D LUT", "Strength", 1, "Grade the image with a local 3D .cube table."),
        new(EffectKind.MotionParticles, "Motion Particles", "Travel", .72, "Draw colored particles along motion estimated from successive frames."),
        new(EffectKind.IsfFilter, "Import ISF or GLSL…", "Strength", 1, "Choose a local ISF or GLSL main() shader. Use one image input to filter the picture or no image to draw a new one."),
        new(EffectKind.DepthFog, "Depth Fog", "Density", .8, "Use estimated distance to tint the background while keeping foreground objects clear."),
        new(EffectKind.DepthFocus, "Depth Focus", "Blur radius", .65, "Set a relative focus distance and soften objects in front of and behind it."),
        new(EffectKind.DepthMap, "Depth Map", "Strength", 1, "Show model-estimated depth with nearer objects brighter than farther ones."),
        new(EffectKind.DepthMask, "Depth Mask", "Strength", 1, "Keep the foreground or background using estimated depth. Adjust the depth cutoff and feather the transition to transparency.")
    ];
    public static EffectDescriptor Get(EffectKind kind) => All.First(e => e.Kind == kind);
    public static EffectDefinition Create(EffectKind kind) => new() { Kind = kind, Amount = Get(kind).Default };
}

public static class HandCutoutEffect
{
    public static bool IsAssisted(EffectDefinition effect) => effect.Enabled && effect.Kind == EffectKind.FrameDifference &&
        effect.Parameter("output") >= .5 && effect.Parameter("handFill") >= .5;

    public static EffectDefinition? FindAssisted(ClipDefinition clip, LayerState layer)
    {
        if (clip.Kind != SourceKind.LiveCapture) return null;
        if (clip.EffectsEnabled)
            foreach (var effect in clip.Effects)
                if (IsAssisted(effect)) return effect;
        if (layer.EffectsEnabled)
            foreach (var effect in layer.Effects)
                if (IsAssisted(effect)) return effect;
        return null;
    }

    public static EffectDefinition? Find(ClipDefinition clip, LayerState layer)
    {
        if (clip.Kind != SourceKind.LiveCapture) return null;
        if (clip.EffectsEnabled)
            foreach (var effect in clip.Effects)
                if (effect.Kind == EffectKind.HandCutout && effect.Enabled) return effect;
        if (layer.EffectsEnabled)
            foreach (var effect in layer.Effects)
                if (effect.Kind == EffectKind.HandCutout && effect.Enabled) return effect;
        return null;
    }
}

public static class TemporalEffects
{
    public static bool Supports(EffectKind kind) => kind is EffectKind.Trails or EffectKind.Echo or EffectKind.Feedback
        or EffectKind.FrameDifference or EffectKind.BeatMultiEcho or EffectKind.SlitScan or EffectKind.Freeze or EffectKind.BeatStutter
        or EffectKind.MotionParticles;
    public const double MinimumDecaySeconds = .1, MaximumDecaySeconds = 2.5;
    public const double MinimumEchoSeconds = .1, MaximumEchoSeconds = 1;
    public const double MaximumSlitScanSeconds = 2;
}

public static class ModelDepthEffects
{
    public static bool Supports(EffectKind kind) => kind is EffectKind.DepthFog or EffectKind.DepthFocus or EffectKind.DepthMap or EffectKind.DepthMask;
}
