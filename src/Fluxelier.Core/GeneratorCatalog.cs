namespace Fluxelier.Core;

public static class GeneratorCatalog
{
    public const string HudScanner = "HUD Scanner";
    public const string Text = "Text";
    public const string Countdown = "Countdown";
    public const string LowerThird = "Lower third";
    /// <summary>An adjustment clip: its picture is the mix of all layers below, so its effects change them together.</summary>
    public const string LayersBelow = "Layers below";
    public static IReadOnlyList<string> StarterNames { get; } = ["Aurora", "Rings", "Prism", "Grid", "Tunnel", "Plasma", "Orbit", "Checker"];
    public static IReadOnlyList<string> Names { get; } = [..StarterNames, HudScanner, Text, Countdown, LowerThird, LayersBelow];
    public static bool IsTitle(string name) => name is Text or Countdown or LowerThird;
    /// <summary>Generators that draw a picture without knowing the mix around them.</summary>
    public static bool IsPicture(string name) => !IsTitle(name) && name != LayersBelow;
    public static bool IsAdjustment(ClipDefinition clip) => clip is { Kind: SourceKind.Generator, Source: LayersBelow };
}
