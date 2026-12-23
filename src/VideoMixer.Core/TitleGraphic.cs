namespace VideoMixer.Core;

public enum TitleAlignment { Automatic, Left, Center, Right }

public sealed record TitleGraphic(string Text, string Subtitle = "", int Seconds = 60,
    uint Color = 0xFFFFFF, TitleAlignment Alignment = TitleAlignment.Automatic)
{
    public const int MaximumCharacters = 100;
    public const int MaximumSeconds = 5999;

    public static bool Supports(ClipDefinition clip) => clip.Kind == SourceKind.Generator && GeneratorCatalog.IsTitle(clip.Source);

    public static TitleGraphic For(ClipDefinition clip) => clip.TitleGraphic ?? (clip.Source switch
    {
        GeneratorCatalog.Countdown => new(""),
        GeneratorCatalog.LowerThird => new("Name", "Role or event"),
        _ => new("Your text")
    });

    public bool IsValidFor(ClipDefinition clip) => Supports(clip) && ValidLine(Text) && ValidLine(Subtitle) && Color <= 0xFFFFFF && Enum.IsDefined(Alignment) &&
        Seconds is >= 1 and <= MaximumSeconds && (clip.Source == GeneratorCatalog.Countdown || !string.IsNullOrWhiteSpace(Text));

    private static bool ValidLine(string? line) => line is { Length: <= MaximumCharacters } && !line.Any(char.IsControl);
}

public sealed partial class MixerEngine
{
    public bool SetTitleGraphic(Guid layerId, ClipDefinition clip, TitleGraphic? expected, TitleGraphic graphic)
    {
        if (PerformanceLocked || !graphic.IsValidFor(clip) || clip.TitleGraphic != expected ||
            Find(layerId)?.Clips.Any(candidate => ReferenceEquals(candidate, clip)) != true) return false;
        if (expected == graphic) return true;
        void Set(TitleGraphic? next)
        {
            clip.TitleGraphic = next;
            Changed?.Invoke(ChangeKind.Presentation);
        }
        Set(graphic);
        RecordEdit("Edit title generator", () => Set(expected), () => Set(graphic));
        return true;
    }
}
