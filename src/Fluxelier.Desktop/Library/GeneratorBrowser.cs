using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Descriptions also supply the words used by the local generator search.</summary>
internal static class GeneratorBrowser
{
    internal enum Filter { All, Animated, Overlays, Gallery, Titles, Tools, Stage, Favorites, Motion, Backgrounds }

    internal static readonly string[] Visuals = [.. GeneratorCatalog.Names.Where(IsVisual)];
    internal static bool IsVisual(string name) => name != GeneratorCatalog.Color && GeneratorCatalog.IsPicture(name);
    internal static bool IsOverlay(string name) => name is "Light fan" or "Rosette" or "Rings" or "Orbit" or "Grid" or GeneratorCatalog.HudScanner
        or GeneratorCatalog.PaperRain or GeneratorCatalog.SignalWeave or GeneratorCatalog.StarFlight
        or GeneratorCatalog.BubbleRise or GeneratorCatalog.PulseBars or GeneratorCatalog.Snowfall;

    internal static bool Matches(string name, Filter filter, IReadOnlyList<string> favorites) => filter switch
    {
        Filter.Favorites => favorites.Contains(name),
        Filter.Motion => GeneratorCatalog.MotionNames.Contains(name),
        Filter.Backgrounds => IsVisual(name) && !IsOverlay(name),
        Filter.Stage => GeneratorCatalog.StageNames.Contains(name),
        Filter.Animated => IsVisual(name),
        Filter.Overlays => IsOverlay(name),
        Filter.Gallery => GeneratorCatalog.GalleryNames.Contains(name),
        Filter.Titles => GeneratorCatalog.IsTitle(name),
        Filter.Tools => name is GeneratorCatalog.Color or GeneratorCatalog.LayersBelow or GeneratorCatalog.Blank,
        _ => true
    };

    internal static string Description(string name) => name switch
    {
        GeneratorCatalog.MoonBay => "A golden moon shimmers over a dark blue sea.",
        GeneratorCatalog.CubeWave => "A wave moves through colorful isometric towers.",
        GeneratorCatalog.Contours => "Gold and jade elevation lines flow across a shifting map.",
        GeneratorCatalog.CoralMaze => "Salmon and cream paths curve across a dark teal field.",
        GeneratorCatalog.BubbleRise => "Iridescent soap bubbles rise through the air.",
        GeneratorCatalog.PulseBars => "Glowing equalizer bars move with time, independent of sound.",
        GeneratorCatalog.Snowfall => "Six-point snowflakes spin at different depths.",
        GeneratorCatalog.NightDrive => "A neon road races toward a striped sunset.",
        GeneratorCatalog.SeaGlass => "Turquoise stained glass shifts between golden seams.",
        GeneratorCatalog.ChromePool => "Silver ripples catch blue and orange reflections.",
        GeneratorCatalog.PaperRain => "Mint, gold and pink confetti tumble against a transparent background.",
        GeneratorCatalog.SignalWeave => "Waves of violet and yellow light braid over a transparent background.",
        GeneratorCatalog.StarFlight => "Bright star trails stream out from a vanishing point.",
        "Hex tide" => "Waves of emerald and gold move through hexagonal tiles.",
        "Silk" => "Soft ribbons bend like folds of satin.",
        "Light fan" => "Stage beams sweep across a transparent background.",
        "Ridgeline" => "A glowing sun above scrolling mountain silhouettes.",
        "Rosette" => "A geometric flower turns against a transparent background.",
        "Ink flow" => "Swirls of blue and amber ink blend into one another.",
        "Aurora" => "A sky of slowly shifting colored light.",
        "Rings" => "Concentric rings with a transparent background.",
        "Prism" => "A rotating spectrum of rainbow colors.",
        "Grid" => "Glowing lines on a transparent background.",
        "Tunnel" => "Travel through a tunnel of colored rings.",
        "Plasma" => "Smooth fields of swirling color.",
        "Orbit" => "Moving points of light on a transparent background.",
        "Checker" => "A high-contrast field of moving squares.",
        GeneratorCatalog.HudScanner => "A transparent radar scanner with a beat pulse.",
        GeneratorCatalog.Color => "A solid color or a two-color gradient.",
        GeneratorCatalog.Blank => "Launch this transparent clip from a column or cue to reveal the layers below.",
        GeneratorCatalog.Text => "An editable text title.",
        GeneratorCatalog.LowerThird => "An editable lower-third title.",
        GeneratorCatalog.Countdown => "Count down from a chosen duration.",
        GeneratorCatalog.LayersBelow => "An adjustment clip applies effects to the layers below.",
        _ => name
    };

    internal static string Keywords(string name) => Description(name) + (IsOverlay(name) ? " alpha overlay transparent" : IsVisual(name) ? " background" : "") +
        (IsVisual(name) ? " animated" : "") + (GeneratorCatalog.IsTitle(name) ? " text" : "");
}
