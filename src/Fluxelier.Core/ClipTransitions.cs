namespace Fluxelier.Core;

/// <summary>How a clip or slide replaces the one before it. New styles are appended.</summary>
public enum TransitionStyle
{
    Cut, Dissolve, Wipe, Push, WipeUp, WipeDiagonal, Split, Iris, Clock, Blinds, Checker, Tiles, Grain, Luma, Glitch,
    PushUp, Slide, Zoom, Dip, Random,
    Bars, Diamond, Edges, Fan, Spiral, Clouds, Mosaic, SoftFocus, Rush, Swirl, Ripple, ColorSplit, Melt, Flash, Burn
}

public sealed record TransitionDescriptor(TransitionStyle Style, string Name, string Hint);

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
        new(TransitionStyle.Split, "Split", "Opens from the middle to both sides"),
        new(TransitionStyle.Edges, "Closing frame", "From the edges to the middle"),
        new(TransitionStyle.Iris, "Iris", "A growing circle"),
        new(TransitionStyle.Diamond, "Diamond", "A growing diamond"),
        new(TransitionStyle.Clock, "Clock", "Once around, like a clock hand"),
        new(TransitionStyle.Fan, "Fan", "Eight blades open around the middle"),
        new(TransitionStyle.Spiral, "Spiral", "Unwinds from the middle"),
        new(TransitionStyle.Blinds, "Blinds", "Vertical slats"),
        new(TransitionStyle.Bars, "Bars", "Horizontal slats"),
        new(TransitionStyle.Checker, "Checkerboard", "First the dark fields, then the light ones"),
        new(TransitionStyle.Tiles, "Tiles", "Squares in random order"),
        new(TransitionStyle.Grain, "Grain", "Fine grain in random order"),
        new(TransitionStyle.Clouds, "Clouds", "Soft shapes that grow together"),
        new(TransitionStyle.Luma, "Bright first", "Bright parts of the new picture appear first"),
        new(TransitionStyle.Burn, "Burn", "Glowing holes eat the old picture"),
        new(TransitionStyle.Melt, "Melt", "The old picture runs down"),
        new(TransitionStyle.Glitch, "Glitch", "Strips flicker between both pictures"),
        new(TransitionStyle.ColorSplit, "Color split", "Red, green and blue drift apart and meet again"),
        new(TransitionStyle.Mosaic, "Mosaic", "Through large blocks"),
        new(TransitionStyle.SoftFocus, "Soft focus", "Through a blurred picture"),
        new(TransitionStyle.Ripple, "Ripple", "Waves run outwards"),
        new(TransitionStyle.Swirl, "Swirl", "Winds one picture up and the other one off"),
        new(TransitionStyle.Rush, "Rush", "Speeds towards the middle"),
        new(TransitionStyle.Push, "Push", "The new picture pushes the old one to the left"),
        new(TransitionStyle.PushUp, "Push up", "The new picture pushes the old one upwards"),
        new(TransitionStyle.Slide, "Slide over", "The new picture slides over the old one"),
        new(TransitionStyle.Zoom, "Zoom", "Moves through the old picture into the new one"),
        new(TransitionStyle.Random, "Random", "A different transition each time")
    ];
    /// <summary>What Random chooses from.</summary>
    public static IReadOnlyList<TransitionStyle> Varied { get; } =
        All.Select(entry => entry.Style).Where(style => style is not (TransitionStyle.Cut or TransitionStyle.Random)).ToArray();

    public static TransitionDescriptor Get(TransitionStyle style) => All.First(entry => entry.Style == style);

    /// <summary>These styles move or fade whole pictures. All others decide for each pixel which picture it shows.</summary>
    public static bool Moves(TransitionStyle style) => style is TransitionStyle.Push or TransitionStyle.PushUp or TransitionStyle.Slide or
        TransitionStyle.Zoom or TransitionStyle.Dip;

    /// <summary>These styles change the pictures themselves on the way, for example with blocks or waves.</summary>
    public static bool Treats(TransitionStyle style) => style is TransitionStyle.Mosaic or TransitionStyle.SoftFocus or TransitionStyle.Rush or
        TransitionStyle.Swirl or TransitionStyle.Ripple or TransitionStyle.ColorSplit or TransitionStyle.Melt or TransitionStyle.Flash or TransitionStyle.Burn;

    /// <summary>The new picture lies on top of the old one.</summary>
    public static (PicturePlacement Old, PicturePlacement New) Place(TransitionStyle style, double progress)
    {
        progress = Math.Clamp(progress, 0, 1);
        var eased = Ease(progress);
        return style switch
        {
            TransitionStyle.Push => (new(1, X: -eased), new(1, X: 1 - eased)),
            TransitionStyle.PushUp => (new(1, Y: eased), new(1, Y: eased - 1)),
            TransitionStyle.Slide => (PicturePlacement.Full, new(1, X: 1 - eased)),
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
