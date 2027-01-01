namespace Fluxelier.Core;

public static class GeneratorCatalog
{
    public const string HudScanner = "HUD Scanner";
    public const string HexTide = "Hex tide";
    public const string Silk = "Silk";
    public const string LightFan = "Light fan";
    public const string Ridgeline = "Ridgeline";
    public const string Rosette = "Rosette";
    public const string InkFlow = "Ink flow";
    public const string NightDrive = "Night drive";
    public const string SeaGlass = "Sea glass";
    public const string ChromePool = "Chrome pool";
    public const string PaperRain = "Paper rain";
    public const string SignalWeave = "Signal weave";
    public const string StarFlight = "Star flight";
    public const string MoonBay = "Moon bay";
    public const string CubeWave = "Cube wave";
    public const string Contours = "Contours";
    public const string CoralMaze = "Coral maze";
    public const string BubbleRise = "Bubble rise";
    public const string PulseBars = "Pulse bars";
    public const string Snowfall = "Snowfall";
    /// <summary>A launchable, fully transparent source. Empty slots have no launch target.</summary>
    public const string Blank = "Blank";
    public const string Color = "Color";
    public const string Text = "Text";
    public const string Countdown = "Countdown";
    public const string LowerThird = "Lower third";
    /// <summary>An adjustment clip: its picture is the mix of all layers below, so its effects change them together.</summary>
    public const string LayersBelow = "Layers below";
    public static IReadOnlyList<string> StarterNames { get; } = ["Aurora", "Rings", "Prism", "Grid", "Tunnel", "Plasma", "Orbit", "Checker"];
    /// <summary>Additional animated pictures available on demand, separate from the eight starter slots.</summary>
    public static IReadOnlyList<string> GalleryNames { get; } = [HexTide, Silk, LightFan, Ridgeline, Rosette, InkFlow];
    public static IReadOnlyList<string> StageNames { get; } = [NightDrive, SeaGlass, ChromePool, PaperRain, SignalWeave, StarFlight];
    public static IReadOnlyList<string> MotionNames { get; } = [MoonBay, CubeWave, Contours, CoralMaze, BubbleRise, PulseBars, Snowfall];
    public static IReadOnlyList<string> Names { get; } = [Color, ..StarterNames, HudScanner, ..GalleryNames, ..StageNames, ..MotionNames, Text, Countdown, LowerThird, LayersBelow, Blank];
    /// <summary>These need settings of a clip, so a node patch cannot use them.</summary>
    public static bool HasSettings(string name) => IsTitle(name) || name == Color;
    public static bool IsTitle(string name) => name is Text or Countdown or LowerThird;
    /// <summary>Generators that draw a picture without knowing the mix around them.</summary>
    public static bool IsPicture(string name) => !IsTitle(name) && name is not (LayersBelow or Blank);
    public static bool IsBlank(ClipDefinition clip) => clip is { Kind: SourceKind.Generator, Source: Blank };
    /// <summary>An imported shader that draws the whole picture of a clip, or null for all other clips. It is the first effect on a plain color.</summary>
    public static EffectDefinition? DrawnBy(ClipDefinition clip) => ColorFill.Supports(clip) ? clip.Effects.FirstOrDefault(effect => effect.Isf is { NeedsImage: false }) : null;
    public static bool IsAdjustment(ClipDefinition clip) => clip is { Kind: SourceKind.Generator, Source: LayersBelow };
}
