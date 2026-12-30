namespace Fluxelier.Core;

/// <summary>How a clip or slide replaces the one before it. New styles are appended.</summary>
public enum TransitionStyle
{
    Cut, Dissolve, Wipe, Push, WipeUp, WipeDiagonal, Split, Iris, Clock, Blinds, Checker, Tiles, Grain, Luma, Glitch,
    PushUp, Slide, Zoom, Dip, Random,
    Bars, Diamond, Edges, Fan, Spiral, Clouds, Mosaic, SoftFocus, Rush, Swirl, Ripple, ColorSplit, Melt, Flash, Burn,
    Chevron, Wave, Corners, Rings, Star, Cross, Halftone, Staircase, Weave, Rain, Zipper, Lattice,
    Monochrome, Negative, Lens, Whip, PushRight, PushDown, Inset, FlyIn
}

public sealed record TransitionDescriptor(TransitionStyle Style, string Name, string Hint)
{
    public string Family => Style switch
    {
        TransitionStyle.Cut or TransitionStyle.Dissolve or TransitionStyle.Dip or TransitionStyle.Random => "Basics",
        TransitionStyle.Wipe or TransitionStyle.WipeUp or TransitionStyle.WipeDiagonal or TransitionStyle.Split or
            TransitionStyle.Edges or TransitionStyle.Chevron or TransitionStyle.Wave or TransitionStyle.Staircase or TransitionStyle.Zipper => "Wipes",
        TransitionStyle.Iris or TransitionStyle.Diamond or TransitionStyle.Clock or TransitionStyle.Fan or TransitionStyle.Spiral or
            TransitionStyle.Corners or TransitionStyle.Rings or TransitionStyle.Star or TransitionStyle.Cross => "Shapes",
        TransitionStyle.Blinds or TransitionStyle.Bars or TransitionStyle.Checker or TransitionStyle.Tiles or
            TransitionStyle.Halftone or TransitionStyle.Weave or TransitionStyle.Rain or TransitionStyle.Lattice => "Patterns",
        TransitionStyle.Grain or TransitionStyle.Clouds or TransitionStyle.Burn or TransitionStyle.Melt or TransitionStyle.Glitch => "Texture",
        TransitionStyle.Luma or TransitionStyle.Flash or TransitionStyle.Monochrome or TransitionStyle.Negative or TransitionStyle.ColorSplit => "Color",
        TransitionStyle.Mosaic or TransitionStyle.SoftFocus or TransitionStyle.Ripple or TransitionStyle.Swirl or
            TransitionStyle.Rush or TransitionStyle.Whip or TransitionStyle.Lens => "Distortion",
        _ => "Motion"
    };
}

/// <summary>Position of a whole picture during a transition. Offsets are in picture widths and heights, upwards and to the right.</summary>
public readonly record struct PicturePlacement(double Scale, double X = 0, double Y = 0, double Opacity = 1)
{
    public static PicturePlacement Full { get; } = new(1);
    public bool IsMoved => Scale != 1 || X != 0 || Y != 0;
}

public static class TransitionCatalog
{
    public static IReadOnlyList<TransitionDescriptor> All { get; } =
    [
        new(TransitionStyle.Cut, "Cut", "No transition"),
        new(TransitionStyle.Dissolve, "Dissolve", "Fades from one picture to the other"),
        new(TransitionStyle.Dip, "Dip", "Fades out, then in"),
        new(TransitionStyle.Flash, "Flash", "Through a white flash"),
        new(TransitionStyle.Wipe, "Soft wipe", "From left to right with a soft edge"),
        new(TransitionStyle.WipeUp, "Wipe up", "From the bottom to the top"),
        new(TransitionStyle.WipeDiagonal, "Diagonal wipe", "From one corner to the other"),
        new(TransitionStyle.Chevron, "Chevron", "An arrow sweeps from left to right"),
        new(TransitionStyle.Wave, "Wave", "A rolling wave rises from below"),
        new(TransitionStyle.Staircase, "Staircase", "Steps climb from the bottom left"),
        new(TransitionStyle.Zipper, "Zipper", "Alternating teeth close from both sides"),
        new(TransitionStyle.Split, "Split", "Opens from the middle to both sides"),
        new(TransitionStyle.Edges, "Closing frame", "From the edges to the middle"),
        new(TransitionStyle.Iris, "Iris", "A growing circle"),
        new(TransitionStyle.Diamond, "Diamond", "A growing diamond"),
        new(TransitionStyle.Corners, "Corners", "Four arcs meet in the middle"),
        new(TransitionStyle.Cross, "Cross", "Two bars widen across the middle"),
        new(TransitionStyle.Star, "Star", "A five-pointed star expands from the center"),
        new(TransitionStyle.Rings, "Rings", "Concentric rings spread outwards together"),
        new(TransitionStyle.Clock, "Clock", "Once around, like a clock hand"),
        new(TransitionStyle.Fan, "Fan", "Eight blades open around the middle"),
        new(TransitionStyle.Spiral, "Spiral", "Unwinds from the middle"),
        new(TransitionStyle.Blinds, "Blinds", "Vertical slats"),
        new(TransitionStyle.Bars, "Bars", "Horizontal slats"),
        new(TransitionStyle.Checker, "Checkerboard", "First the dark fields, then the light ones"),
        new(TransitionStyle.Tiles, "Tiles", "Squares in random order"),
        new(TransitionStyle.Halftone, "Halftone", "Dots grow into a solid picture from left to right"),
        new(TransitionStyle.Lattice, "Lattice", "Diagonal strips widen into a diamond mesh"),
        new(TransitionStyle.Weave, "Weave", "Interlocking horizontal and vertical ribbons"),
        new(TransitionStyle.Rain, "Rain", "Columns of blocks fall at different speeds"),
        new(TransitionStyle.Grain, "Grain", "Fine grain in random order"),
        new(TransitionStyle.Clouds, "Clouds", "Soft shapes that grow together"),
        new(TransitionStyle.Luma, "Bright first", "Bright parts of the new picture appear first"),
        new(TransitionStyle.Burn, "Burn", "Glowing holes eat the old picture"),
        new(TransitionStyle.Melt, "Melt", "The old picture runs down"),
        new(TransitionStyle.Glitch, "Glitch", "Strips flicker between both pictures"),
        new(TransitionStyle.ColorSplit, "Color split", "Red, green and blue drift apart and meet again"),
        new(TransitionStyle.Monochrome, "Monochrome", "Color drains away and returns in the new picture"),
        new(TransitionStyle.Negative, "Negative", "Colors invert as the pictures cross"),
        new(TransitionStyle.Mosaic, "Mosaic", "Through large blocks"),
        new(TransitionStyle.SoftFocus, "Soft focus", "Through a blurred picture"),
        new(TransitionStyle.Ripple, "Ripple", "Waves run outwards"),
        new(TransitionStyle.Swirl, "Swirl", "Winds one picture up and the other one off"),
        new(TransitionStyle.Rush, "Rush", "Speeds towards the middle"),
        new(TransitionStyle.Lens, "Lens", "A magnifying lens swells in the center"),
        new(TransitionStyle.Whip, "Whip pan", "A rapid sideways pan with motion blur"),
        new(TransitionStyle.Push, "Push", "The new picture pushes the old one to the left"),
        new(TransitionStyle.PushRight, "Push right", "The new picture pushes the old one to the right"),
        new(TransitionStyle.PushUp, "Push up", "The new picture pushes the old one upwards"),
        new(TransitionStyle.PushDown, "Push down", "The new picture pushes the old one downwards"),
        new(TransitionStyle.Slide, "Slide over", "The new picture slides over the old one"),
        new(TransitionStyle.Zoom, "Zoom", "Moves through the old picture into the new one"),
        new(TransitionStyle.Inset, "Inset", "The new picture grows from the bottom right corner"),
        new(TransitionStyle.FlyIn, "Fly in", "The new picture glides in diagonally and settles at full size"),
        new(TransitionStyle.Random, "Random", "A different transition each time")
    ];
    /// <summary>What Random chooses from.</summary>
    public static IReadOnlyList<TransitionStyle> Varied { get; } =
        All.Select(entry => entry.Style).Where(style => style is not (TransitionStyle.Cut or TransitionStyle.Random)).ToArray();

    private static readonly Dictionary<TransitionStyle, TransitionDescriptor> Descriptors = All.ToDictionary(entry => entry.Style);
    public static TransitionDescriptor Get(TransitionStyle style) => Descriptors[style];

    /// <summary>These styles move or fade whole pictures. All others decide for each pixel which picture it shows.</summary>
    public static bool Moves(TransitionStyle style) => style is TransitionStyle.Push or TransitionStyle.PushUp or TransitionStyle.Slide or
        TransitionStyle.Zoom or TransitionStyle.Dip or TransitionStyle.PushRight or TransitionStyle.PushDown or
        TransitionStyle.Inset or TransitionStyle.FlyIn;

    /// <summary>These styles change the pictures themselves on the way, for example with blocks or waves.</summary>
    public static bool Treats(TransitionStyle style) => style is TransitionStyle.Mosaic or TransitionStyle.SoftFocus or TransitionStyle.Rush or
        TransitionStyle.Swirl or TransitionStyle.Ripple or TransitionStyle.ColorSplit or TransitionStyle.Melt or TransitionStyle.Flash or TransitionStyle.Burn or
        TransitionStyle.Monochrome or TransitionStyle.Negative or TransitionStyle.Lens or TransitionStyle.Whip;

    /// <summary>The new picture lies on top of the old one.</summary>
    public static (PicturePlacement Old, PicturePlacement New) Place(TransitionStyle style, double progress)
    {
        progress = Math.Clamp(progress, 0, 1);
        var eased = Ease(progress);
        return style switch
        {
            TransitionStyle.Push => (new(1, X: -eased), new(1, X: 1 - eased)),
            TransitionStyle.PushRight => (new(1, X: eased), new(1, X: eased - 1)),
            TransitionStyle.PushUp => (new(1, Y: eased), new(1, Y: eased - 1)),
            TransitionStyle.PushDown => (new(1, Y: -eased), new(1, Y: 1 - eased)),
            TransitionStyle.Slide => (PicturePlacement.Full, new(1, X: 1 - eased)),
            // Fade away the outgoing clip under the expanding picture, even when the new clip is transparent.
            TransitionStyle.Inset => (new(1, Opacity: 1 - Ease(Math.Max(0, 3 * progress - 2))), new(.1 + .9 * eased, .45 * (1 - eased), -.45 * (1 - eased),
                Ease(Math.Min(1, progress * 5)))),
            TransitionStyle.FlyIn => (new(1, Opacity: 1 - Ease(Math.Max(0, 3 * progress - 2))), new(.5 + .5 * eased, eased - 1, (1 - eased) * .55)),
            // The old picture stays opaque until the new one nearly fills the frame.
            TransitionStyle.Zoom => (new(1 + eased, Opacity: 1 - Ease(Math.Max(0, (progress - .55) / .45))),
                new(.6 + .4 * eased, Opacity: Ease(Math.Min(1, progress * 2)))),
            TransitionStyle.Dip => (new(1, Opacity: Math.Max(0, 1 - 2 * progress)), new(1, Opacity: Math.Max(0, 2 * progress - 1))),
            _ => (PicturePlacement.Full, new(1, Opacity: progress))
        };
    }

    /// <summary>Moving pictures start and stop gently.</summary>
    public static double Ease(double progress) => progress * progress * (3 - 2 * progress);
}
