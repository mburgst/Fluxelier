using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Descriptions also supply the words used by the local generator search.</summary>
internal static class GeneratorBrowser
{
    internal enum Filter { All, Animated, Overlays, Gallery, Titles, Tools }

    internal static readonly string[] Visuals = [.. GeneratorCatalog.Names.Where(IsVisual)];
    internal static bool IsVisual(string name) => name != GeneratorCatalog.Color && GeneratorCatalog.IsPicture(name);
    internal static bool IsOverlay(string name) => name is "Light fan" or "Rosette" or "Rings" or "Orbit" or "Grid" or GeneratorCatalog.HudScanner;

    internal static bool Matches(string name, Filter filter) => filter switch
    {
        Filter.Animated => IsVisual(name),
        Filter.Overlays => IsOverlay(name),
        Filter.Gallery => GeneratorCatalog.GalleryNames.Contains(name),
        Filter.Titles => GeneratorCatalog.IsTitle(name),
        Filter.Tools => name is GeneratorCatalog.Color or GeneratorCatalog.LayersBelow,
        _ => true
    };

    internal static string Description(string name) => name switch
    {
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
        GeneratorCatalog.Text => "An editable text title.",
        GeneratorCatalog.LowerThird => "An editable lower-third title.",
        GeneratorCatalog.Countdown => "Count down from a chosen duration.",
        GeneratorCatalog.LayersBelow => "An adjustment clip applies effects to the layers below.",
        _ => name
    };

    internal static string Keywords(string name) => Description(name) + (IsOverlay(name) ? " alpha overlay" : "") +
        (IsVisual(name) ? " animated" : "") + (GeneratorCatalog.IsTitle(name) ? " text" : "");
}
