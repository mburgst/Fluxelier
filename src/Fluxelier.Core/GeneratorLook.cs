using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fluxelier.Core;

/// <summary>A portable snapshot of one built-in generator. The file contains no set IDs or resource references.</summary>
public sealed class GeneratorLook
{
    public const string Extension = ".visual.json";
    public const int MaximumBytes = 64 * 1024;
    private const string SizeError = "Generator look exceeds 64 KiB.";
    private const string Format = "Fluxelier.GeneratorLook";
    private const int Version = 1;
    private static readonly JsonSerializerOptions Options = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 10,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private sealed record FileData(string Format, int Version, string Name, string Source, int PadColor,
        BlendMode Blend, TitleGraphic? Title, ColorFill? Fill, bool EffectsEnabled, ImmutableArray<Stage> Effects);

    // Keep a separate wire format. A normal effect preset can carry an entire shader or image.
    private sealed record Stage(EffectKind Kind, bool Enabled, double Amount, double Mix, BlendMode MixBlend,
        ImmutableDictionary<string, double> Parameters)
    {
        public EffectDefinition Create() => new()
        {
            Kind = Kind, Enabled = Enabled, Amount = Amount, Mix = Mix, MixBlend = MixBlend, Parameters = Parameters
        };
    }

    private readonly FileData _data;
    private GeneratorLook(FileData data) => _data = data;

    public string Name => _data.Name;
    public string Source => _data.Source;
    public int EffectCount => _data.Effects.Length;

    public static bool CanCapture(ClipDefinition? clip) => Problem(clip) is null;

    private static string? Problem(ClipDefinition? clip)
    {
        if (clip is not { Kind: SourceKind.Generator, Patch: null, OriginUrl: null, Attribution: null } ||
            GeneratorCatalog.IsAdjustment(clip) || GeneratorCatalog.IsBlank(clip) || !GeneratorCatalog.Names.Contains(clip.Source, StringComparer.Ordinal))
            return "Choose a built-in animation, title or color clip.";
        if (string.IsNullOrWhiteSpace(clip.Name) || clip.Name.Length > 128 || clip.Name.Any(char.IsControl) ||
            clip.PadColor is < 0 or > 127 || !Enum.IsDefined(clip.Blend))
            return "Check the clip name, pad color and blend mode.";
        // A font is a family name. Never accept a URI, path or font resource fragment from a look.
        if (clip.TitleGraphic is { } title && (!title.IsValidFor(clip) ||
            title.Font is { } font && font.IndexOfAny([':', '/', '\\', '#']) >= 0))
            return "Choose a valid title and a local font family.";
        if (clip.Fill is { } fill && (!ColorFill.Supports(clip) || !fill.IsValid))
            return "Check the color generator settings.";
        if (clip.Effects is null || clip.Effects.Count > EffectCatalog.MaxPerChain)
            return $"A generator look supports up to {EffectCatalog.MaxPerChain} effects.";

        foreach (var effect in clip.Effects)
        {
            if (effect is null || !Enum.IsDefined(effect.Kind) || effect.Amount is not (>= 0 and <= 1) ||
                effect.Mix is not (>= 0 and <= 1))
                return "Invalid effect, amount or wet mix.";
            if (effect.Kind is EffectKind.IsfFilter or EffectKind.CubeLut or EffectKind.ImageMask or
                EffectKind.Displacement or EffectKind.HandCutout || ModelDepthEffects.Supports(effect.Kind) ||
                effect.Isf is not null || effect.Lut is not null || effect.ImageMask is not null ||
                effect.DisplacementMap is not null || effect.CustomPalette is not null)
                return "Remove external shaders, masks, maps, custom palettes, LUTs and model effects before saving a look.";
            try { EffectParameters.Validate(effect); }
            catch (InvalidDataException) { return "Check the effect blend mode and parameters."; }
        }
        return null;
    }

    /// <summary>Capture authored values on the control owner. Launch rules, keyframes and mappings stay in the set.</summary>
    public static GeneratorLook Capture(ClipDefinition clip)
    {
        if (Problem(clip) is { } error) throw new InvalidDataException(error);
        return new(new(Format, Version, clip.Name, clip.Source, clip.PadColor, clip.Blend, clip.TitleGraphic,
            clip.Fill, clip.EffectsEnabled, [.. clip.Effects.Select(e =>
                new Stage(e.Kind, e.Enabled, e.Amount, e.Mix, e.MixBlend, e.Parameters))]));
    }

    public ClipDefinition CreateClip() => new()
    {
        Name = Name, Kind = SourceKind.Generator, Source = Source, Blend = _data.Blend, PadColor = _data.PadColor,
        TitleGraphic = _data.Title, Fill = _data.Fill, EffectsEnabled = _data.EffectsEnabled,
        Effects = [.. _data.Effects.Select(stage => stage.Create())]
    };

    // Even opening a file can block when the show folder is on a disconnected share.
    public Task SaveAsync(string path, CancellationToken cancellation = default) => Task.Run(async () =>
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(_data, Options);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException(SizeError);
        await AtomicFile.ReplaceAsync(Path.GetFullPath(path), bytes, cancellation);
    }, cancellation);

    public static Task<GeneratorLook> LoadAsync(string path, CancellationToken cancellation = default) => Task.Run(async () =>
    {
        var bytes = await AtomicFile.ReadBoundedAsync(path, MaximumBytes, SizeError, cancellation);
        cancellation.ThrowIfCancellationRequested();
        try
        {
            var data = JsonSerializer.Deserialize<FileData>(bytes, Options);
            if (data is null || data.Format != Format || data.Version != Version)
                throw new InvalidDataException("Unsupported generator look format or version.");
            if (data.Effects.IsDefault || data.Effects.Length > EffectCatalog.MaxPerChain || data.Effects.Any(e => e is null))
                throw new InvalidDataException("Invalid generator effect chain.");
            var look = new GeneratorLook(data);
            if (Problem(look.CreateClip()) is { } problem) throw new InvalidDataException(problem);
            cancellation.ThrowIfCancellationRequested();
            return look;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Choose a valid Fluxelier generator look file.", error);
        }
    }, cancellation);
}
