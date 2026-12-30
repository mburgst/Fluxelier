using System.Globalization;
using System.Text.Json.Serialization;

namespace Fluxelier.Core;

public enum TitleAlignment { Automatic, Left, Center, Right }

/// <summary>What keeps the letters readable on a moving picture.</summary>
public enum TitleLook { Box, Plain, Shadow, Outline }

/// <summary>How the letters come in or move. All of them follow the clock of the clip, so a new start begins from the front.</summary>
public enum TitleMotion { Still, Typewriter, Rise, Fade, Wave, Beat, Ticker, Credits, ScaleUp, ScaleDown, Bounce }

public sealed record TitleGraphic(string Text, string Subtitle = "", int Seconds = 60,
    uint Color = 0xFFFFFF, TitleAlignment Alignment = TitleAlignment.Automatic)
{
    public const int MaximumCharacters = 100, MaximumTextCharacters = 600, MaximumLines = 40;
    public const int MaximumSeconds = 5999;
    public const double MinimumMotionSeconds = .1, MaximumMotionSeconds = 30;
    public const double MinimumMotionScale = .1, MaximumMotionScale = 1;
    public const double MinimumSize = .25, MaximumSize = 4, MaximumOffset = .6;

    /// <summary>A font family of this computer, or null for the default one. Another computer without it shows the default font.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Font { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Light { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public TitleLook Look { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public TitleMotion Motion { get; init; }
    /// <summary>Duration of one scale movement. A loop adds an equal time to return.</summary>
    public double MotionSeconds { get; init; } = 1;
    /// <summary>Smallest scale relative to the authored size of the text.</summary>
    public double MotionScale { get; init; } = .5;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MotionLoop { get; init; }
    public double Size { get; init; } = 1;
    /// <summary>Distance from the usual place in parts of the picture.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double X { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Y { get; init; }
    /// <summary>From 0 to 1. The middle is the normal speed, the ends are four times slower and faster.</summary>
    public double Speed { get; init; } = .5;

    [JsonIgnore] public double SpeedFactor => Math.Pow(4, 2 * Speed - 1);

    [JsonIgnore] public bool IsScaleMotion => Motion is TitleMotion.ScaleUp or TitleMotion.ScaleDown or TitleMotion.Bounce;

    /// <summary>Scale of the entire title at a local clip time. Pauses and retriggers follow the clip clock.</summary>
    public double ScaleAt(double clipSeconds)
    {
        if (!IsScaleMotion || !double.IsFinite(clipSeconds)) return 1;
        var seconds = Math.Max(0, clipSeconds);
        var phase = MotionLoop ? seconds % (2 * MotionSeconds) / MotionSeconds : Math.Min(1, seconds / MotionSeconds);
        var t = phase <= 1 ? phase : 2 - phase;
        var progress = t * t * (3 - 2 * t);
        if (Motion == TitleMotion.Bounce && phase < 1)
        {
            // Two diminishing rebounds inside the authored size. Return smoothly on the second leg.
            var remaining = (1 - progress) * Math.Cos(2.5 * Math.PI * t);
            progress = 1 - remaining * remaining;
        }
        if (Motion == TitleMotion.ScaleDown) progress = 1 - progress;
        return MotionScale + (1 - MotionScale) * progress;
    }

    public static bool Supports(ClipDefinition clip) => clip.Kind == SourceKind.Generator && GeneratorCatalog.IsTitle(clip.Source);

    /// <summary>A countdown changes its letters every second, so they can only stay or follow the beat.</summary>
    public static IReadOnlyList<TitleMotion> MotionsFor(string generator) =>
        generator == GeneratorCatalog.Countdown ? [TitleMotion.Still, TitleMotion.Beat] :
        generator == GeneratorCatalog.LowerThird ? [TitleMotion.Still, TitleMotion.Typewriter, TitleMotion.Rise, TitleMotion.Fade] :
        generator == GeneratorCatalog.Text ? Enum.GetValues<TitleMotion>() : [];

    public static TitleGraphic For(ClipDefinition clip) => clip.TitleGraphic ?? (clip.Source switch
    {
        GeneratorCatalog.Countdown => new(""),
        GeneratorCatalog.LowerThird => new("Name", "Role or event"),
        _ => new("Your text")
    });

    public bool IsValidFor(ClipDefinition clip) => Supports(clip) && ValidLine(Subtitle) && Color <= 0xFFFFFF && Enum.IsDefined(Alignment) &&
        (clip.Source == GeneratorCatalog.Text ? ValidText(Text) : ValidLine(Text)) &&
        Seconds is >= 1 and <= MaximumSeconds && (clip.Source == GeneratorCatalog.Countdown || !string.IsNullOrWhiteSpace(Text)) &&
        (Font is null || Font.Length is > 0 and <= 128 && !Font.Any(char.IsControl)) && Enum.IsDefined(Look) && MotionsFor(clip.Source).Contains(Motion) &&
        MotionSeconds is >= MinimumMotionSeconds and <= MaximumMotionSeconds && MotionScale is >= MinimumMotionScale and <= MaximumMotionScale &&
        Size is >= MinimumSize and <= MaximumSize && Math.Abs(X) <= MaximumOffset && Math.Abs(Y) <= MaximumOffset && Speed is >= 0 and <= 1;

    /// <summary>The lines of the main text. Line ends of other systems and spare ones at the end do not count.</summary>
    [JsonIgnore] public IReadOnlyList<string> Lines => Text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');

    /// <summary>Reads minutes and seconds such as 5:00, or just a number of seconds.</summary>
    public static int? ReadTime(string? text)
    {
        var parts = (text ?? "").Trim().Split(':');
        if (parts.Length is < 1 or > 2 || !parts.All(part => part.Length is > 0 and < 5 && part.All(char.IsAsciiDigit))) return null;
        var seconds = parts.Aggregate(0, (sum, part) => sum * 60 + int.Parse(part, CultureInfo.InvariantCulture));
        return seconds is >= 1 and <= MaximumSeconds ? seconds : null;
    }

    private static bool ValidLine(string? line) => line is { Length: <= MaximumCharacters } && !line.Any(char.IsControl);
    private static bool ValidText(string? text) => text is { Length: <= MaximumTextCharacters } && text.All(letter => !char.IsControl(letter) || letter is '\n' or '\r') &&
        text.Count(letter => letter == '\n') < MaximumLines;
}

/// <summary>What the color generator fills the picture with: one color, or two with a soft change from one to the other.</summary>
/// <param name="Angle">Direction of the change in degrees. 0 leads from left to right and 90 from top to bottom.</param>
public sealed record ColorFill(uint Color = ColorFill.DefaultColor, uint Second = 0x101014, FillShape Shape = FillShape.Plain, double Angle = 90)
{
    public const uint DefaultColor = 0xFF5A1F;
    public static bool Supports(ClipDefinition clip) => clip is { Kind: SourceKind.Generator, Source: GeneratorCatalog.Color };
    public static ColorFill For(ClipDefinition clip) => clip.Fill ?? new();
    [JsonIgnore] public bool IsValid => Color <= 0xFFFFFF && Second <= 0xFFFFFF && Enum.IsDefined(Shape) && Angle is >= 0 and <= 360;
}

public enum FillShape { Plain, Linear, Round }

public sealed partial class MixerEngine
{
    /// <param name="mergeKey">Changes with the same key become one step in the history, for example while somebody types.</param>
    public bool SetTitleGraphic(Guid layerId, ClipDefinition clip, TitleGraphic? expected, TitleGraphic graphic, string? mergeKey = null) =>
        graphic.IsValidFor(clip) && clip.TitleGraphic == expected &&
        ChangeGenerator(layerId, clip, "Edit title generator", expected, graphic, value => clip.TitleGraphic = value, mergeKey);

    public bool SetColorFill(Guid layerId, ClipDefinition clip, ColorFill fill, string? mergeKey = null) =>
        ColorFill.Supports(clip) && fill.IsValid && ChangeGenerator(layerId, clip, "Edit color", clip.Fill, fill, value => clip.Fill = value, mergeKey);

    private bool ChangeGenerator<T>(Guid layerId, ClipDefinition clip, string name, T? before, T after, Action<T?> write, string? mergeKey) where T : class
    {
        if (PerformanceLocked || Find(layerId)?.Clips.Any(candidate => ReferenceEquals(candidate, clip)) != true) return false;
        if (Equals(before, after)) return true;
        void Set(T? next)
        {
            write(next);
            Changed?.Invoke(ChangeKind.Presentation);
        }
        Set(after);
        RecordEdit(name, () => Set(before), () => Set(after), mergeKey);
        return true;
    }
}
