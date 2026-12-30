namespace Fluxelier.Core;

public sealed record BlendDescriptor(BlendMode Mode, string Name, string Group, string Description)
{
    public override string ToString() => Name;
}

public static class BlendCatalog
{
    public static IReadOnlyList<BlendDescriptor> All { get; } = [
        new(BlendMode.Normal, "Normal", "Basic", "Place this clip over the layers below, using its alpha."),
        new(BlendMode.Add, "Add", "Lighten", "Add light to the layers below. Black stays transparent."),
        new(BlendMode.Screen, "Screen", "Lighten", "Combine light without the harsh clipping of Add."),
        new(BlendMode.Lighten, "Lighten", "Lighten", "Keep the brighter value in each color channel."),
        new(BlendMode.ColorDodge, "Color dodge", "Lighten", "Intensify highlights in the layers below."),
        new(BlendMode.Multiply, "Multiply", "Darken", "Multiply colors. White reveals the layers below; black darkens them."),
        new(BlendMode.Darken, "Darken", "Darken", "Keep the darker value in each color channel."),
        new(BlendMode.ColorBurn, "Color burn", "Darken", "Deepen shadows and increase color contrast."),
        new(BlendMode.LinearBurn, "Linear burn", "Darken", "Combine colors by subtracting light."),
        new(BlendMode.Overlay, "Overlay", "Contrast", "Darken shadows and brighten highlights of the layers below."),
        new(BlendMode.SoftLight, "Soft light", "Contrast", "Gently tint and change contrast using this clip."),
        new(BlendMode.HardLight, "Hard light", "Contrast", "Use this clip as a strong light-and-shadow pattern."),
        new(BlendMode.LinearLight, "Linear light", "Contrast", "Add or subtract light around neutral gray."),
        new(BlendMode.VividLight, "Vivid light", "Contrast", "Combine color burn and color dodge for intense contrast."),
        new(BlendMode.PinLight, "Pin light", "Contrast", "Replace dark or bright tones according to this clip."),
        new(BlendMode.HardMix, "Hard mix", "Contrast", "Threshold vivid light into bold primary colors."),
        new(BlendMode.Difference, "Difference", "Compare", "Show color differences; white inverts the layers below."),
        new(BlendMode.Exclusion, "Exclusion", "Compare", "A softer, lower-contrast difference blend."),
        new(BlendMode.Subtract, "Subtract", "Compare", "Subtract this clip from the layers below."),
        new(BlendMode.Divide, "Divide", "Compare", "Divide the layers below by this clip, brightening dark tones."),
        new(BlendMode.Hue, "Hue", "Color", "Use this clip's hue, keeping the backdrop's saturation and luminosity."),
        new(BlendMode.Saturation, "Saturation", "Color", "Use this clip's saturation, keeping the backdrop's hue and luminosity."),
        new(BlendMode.Color, "Color", "Color", "Use this clip's hue and saturation, keeping the backdrop's luminosity."),
        new(BlendMode.Luminosity, "Luminosity", "Color", "Use this clip's luminosity, keeping the backdrop's hue and saturation."),
        new(BlendMode.AlphaMatte, "Alpha matte", "Matte", "Show the layers below through the opaque parts of this source. Transparent areas cut holes."),
        new(BlendMode.LumaMatte, "Luma matte", "Matte", "White reveals the layers below. Black and transparent areas hide them. Gray reveals part of the image.")
    ];
    // A wet/dry effect changes the color of its own stage. Mattes operate on a different layer.
    public static IReadOnlyList<BlendDescriptor> EffectModes { get; } =
        All.Where(entry => !IsMatte(entry.Mode)).ToArray();

    public static bool ValidEffectMode(EffectKind kind, BlendMode mode) =>
        mode == BlendMode.Normal || kind != EffectKind.HandCutout && Enum.IsDefined(mode) && !IsMatte(mode);

    public static bool IsMatte(BlendMode mode) => mode is BlendMode.AlphaMatte or BlendMode.LumaMatte;
    public static BlendDescriptor Get(BlendMode mode) => All.First(d => d.Mode == mode);
}
