namespace VideoMixer.Core;

public static class GeneratorCatalog
{
    public const string HudScanner = "HUD Scanner";
    public const string Text = "Text";
    public const string Countdown = "Countdown";
    public const string LowerThird = "Lower third";
    public static IReadOnlyList<string> StarterNames { get; } = ["Aurora", "Rings", "Prism", "Grid", "Tunnel", "Plasma", "Orbit", "Checker"];
    public static IReadOnlyList<string> Names { get; } = [..StarterNames, HudScanner, Text, Countdown, LowerThird];
    public static bool IsTitle(string name) => name is Text or Countdown or LowerThird;
}
