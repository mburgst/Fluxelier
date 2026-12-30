using System.Text.Json;
using System.Text.Json.Serialization;
using System.Collections.Immutable;

namespace Fluxelier.Core;

public sealed record EffectPresetStage(EffectKind Kind, double Amount, double Mix = 1, bool Enabled = true)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public BlendMode MixBlend { get; init; }
    public ImmutableDictionary<string,double> Parameters { get; init; } = ImmutableDictionary<string,double>.Empty;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImageMaskData? ImageMask { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RetroPaletteData? CustomPalette { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CubeLutData? Lut { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IsfFilter? Isf { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DisplacementMap? DisplacementMap { get; init; }
}
public sealed record EffectPreset(string Name, IReadOnlyList<EffectPresetStage> Effects, bool ChainEnabled = true, int Version = 2)
{
    public override string ToString() => Name;
    public static EffectPreset Capture(string name, IEnumerable<EffectDefinition> effects, bool enabled)
    {
        var stages = effects.Select(e => new EffectPresetStage(e.Kind, e.Amount, e.Mix, e.Enabled)
        {
            MixBlend = e.MixBlend, Parameters = e.Parameters, ImageMask = e.ImageMask, CustomPalette = e.CustomPalette,
            Lut = e.Lut, Isf = e.Isf, DisplacementMap = e.DisplacementMap
        }).ToArray();
        return new(name, stages, enabled, stages.Any(s => s.MixBlend != BlendMode.Normal) ? 3 : 2);
    }
    public List<EffectDefinition> Instantiate() => Effects.Select(e => new EffectDefinition {
        Kind = e.Kind, Amount = e.Amount, Mix = e.Mix, MixBlend = e.MixBlend, Enabled = e.Enabled, Parameters = e.Parameters, ImageMask = e.ImageMask,
        CustomPalette = e.CustomPalette, Lut = e.Lut, Isf = e.Isf, DisplacementMap = e.DisplacementMap }).ToList();
}

public static class EffectPresetCatalog
{
    public static IReadOnlyList<EffectPreset> All { get; } = [
        new("Neon split", [new(EffectKind.Saturation,.7), new(EffectKind.ChromaticAberration,.22), new(EffectKind.Vignette,.45)]),
        new("Print dots", [new(EffectKind.Contrast,.6), new(EffectKind.Halftone,.3)]),
        new("CRT lines", [new(EffectKind.Scanlines,.65), new(EffectKind.RgbShift,.08), new(EffectKind.Vignette,.5)]),
        new("Mono ink", [new(EffectKind.Desaturate,1), new(EffectKind.Threshold,.45), new(EffectKind.Invert,1)]),
        new("Liquid glass", [new(EffectKind.WaveDistortion,.22), new(EffectKind.Twirl,.57), new(EffectKind.ChromaticAberration,.1)]),
        new("Warm film", [new(EffectKind.Sepia,.65), new(EffectKind.Contrast,.56), new(EffectKind.Vignette,.4)]),
        new("Soft glow", [new(EffectKind.Bloom,.55) { Parameters = ImmutableDictionary<string,double>.Empty
            .Add("threshold",.45).Add("softness",.25).Add("radius",.65) }]),
        new("Neon halo", [new(EffectKind.Saturation,.7),new(EffectKind.Bloom,.85) { Parameters = ImmutableDictionary<string,double>.Empty
            .Add("threshold",.3).Add("softness",.2).Add("radius",.35) },new(EffectKind.ChromaticAberration,.08)]),
        new("Beat breathe", [new(EffectKind.BeatPulse,.5) { Parameters=ImmutableDictionary<string,double>.Empty.Add("rate",.8) }]),
        new("Beat gate", [new(EffectKind.BeatPulse,1) { Parameters=ImmutableDictionary<string,double>.Empty.Add("shape",1).Add("target",1) }]),
        new("Beat zoom", [new(EffectKind.BeatMotion,.35) { Parameters=ImmutableDictionary<string,double>.Empty.Add("rate",.6) }]),
        new("Beat sway", [new(EffectKind.BeatMotion,.15) { Parameters=ImmutableDictionary<string,double>.Empty.Add("rate",1).Add("motion",1d/3) }]),
        new("Studio CRT", [ParameterizedStage(EffectKind.Crt, .82, ("curvature", .42), ("scanlines", .52), ("mask", .46), ("density", .5))]),
        new("Worn tape", [ParameterizedStage(EffectKind.Vhs, .8, ("jitter", .56), ("bleed", .64), ("tracking", .48), ("dropout", .36))]),
        new("Tracking failure", [ParameterizedStage(EffectKind.VhsGlitch, 1, ("roll", 1), ("tear", .82),
            ("static", .85), ("bleed", .65))]),
        new("VHS Tracking Intro", [
            ParameterizedStage(EffectKind.Vhs, .8, ("jitter", .48), ("bleed", .56), ("tracking", .28), ("dropout", .16))
                with { Mix = .25 },
            ParameterizedStage(EffectKind.VhsGlitch, 1, ("roll", 1), ("tear", .78), ("static", .86), ("bleed", .69),
                ("rate", .01), ("startDelay", .65)),
            ParameterizedStage(EffectKind.Crt, .48, ("curvature", .08), ("scanlines", .44), ("mask", .17),
                ("density", .38), ("vignette", .12))]),
        new("Tube Monitor", [
            ParameterizedStage(EffectKind.FilmGrain, .18, ("size", .18), ("shadows", .54)),
            ParameterizedStage(EffectKind.Crt, .92, ("curvature", .32), ("scanlines", .78), ("mask", .55),
                ("density", .36), ("vignette", .3))]),
        new("RGB Fringes", [new(EffectKind.RgbShift, .26), new(EffectKind.ChromaticAberration, .26)]),
        new("Pixel Tear", [
            ParameterizedStage(EffectKind.PixelSorting, .92, ("direction", 0), ("threshold", .34), ("maxLength", .68)),
            new(EffectKind.RgbShift, .12)]),
        new("Beat Skip", [
            ParameterizedStage(EffectKind.BeatStutter, 1, ("rate", .2), ("hold", .74)),
            ParameterizedStage(EffectKind.SlitScan, .38, ("direction", 2d / 3), ("timeSpan", .21))]),
        new("Two-tone print", [ParameterizedStage(EffectKind.Dither1Bit, .84, ("cellSize", .27),
            ("darkRed", .06), ("darkGreen", .15), ("darkBlue", .16), ("lightRed", .96), ("lightGreen", .88), ("lightBlue", .72))]),
        new("Pixelize", [new(EffectKind.Pixelate, .23), new(EffectKind.Posterize, .83)]),
        new("Cool slide", [
            ParameterizedStage(EffectKind.FilmLook, 1, ("contrast", .77), ("fade", .02), ("saturation", .61), ("shadowsTint", .24), ("highlightsTint", .42)),
            ParameterizedStage(EffectKind.FilmGrain, .16, ("size", .2), ("shadows", .38))]),
        new("Faded negative", [
            ParameterizedStage(EffectKind.FilmLook, 1, ("contrast", .43), ("fade", .52), ("saturation", .43), ("shadowsTint", .31), ("highlightsTint", .78)),
            ParameterizedStage(EffectKind.FilmGrain, .22, ("size", .28), ("shadows", .46), ("color", .13))]),
        new("Silver print", [
            ParameterizedStage(EffectKind.FilmLook, 1, ("contrast", .76), ("fade", .07), ("saturation", .5), ("shadowsTint", .5), ("highlightsTint", .5),
                ("monochrome", 1), ("monoRed", .32), ("monoGreen", .56), ("monoBlue", .12)),
            ParameterizedStage(EffectKind.FilmGrain, .41, ("size", .4), ("shadows", .3))]),
        new("Golden Hour", [new(EffectKind.GoldenHour, 1)]),
        new("Matte Editorial", [new(EffectKind.MatteEditorial, 1)]),
        new("Bleach Bypass", [new(EffectKind.BleachBypass, 1)]),
        new("Vintage Glass", [new(EffectKind.VintageGlass, 1)]),
        new("Anamorphic Streaks", [new(EffectKind.AnamorphicStreaks, 1)]),
        new("Light trails", [ParameterizedStage(EffectKind.Trails, .86, ("decay", .36))]),
        new("Step echo", [ParameterizedStage(EffectKind.Echo, .62, ("interval", .27))]),
        new("Spiral feedback", [ParameterizedStage(EffectKind.Feedback, .9, ("decay", .47),
            ("zoom", .82), ("rotation", .68), ("shiftX", .53), ("shiftY", .5))]),
        new("Motion cutout", [ParameterizedStage(EffectKind.FrameDifference, 1, ("output", 1))]),
        new("Motion cutout + hands", [ParameterizedStage(EffectKind.FrameDifference, 1,
            ("output", 1), ("reference", 1), ("handFill", 1))]),
        new("Copper dusk", [ParameterizedStage(EffectKind.GradientMap, .92, ("midpoint", .58),
            ("shadowRed", .12), ("shadowGreen", .055), ("shadowBlue", .085),
            ("midRed", .84), ("midGreen", .36), ("midBlue", .18),
            ("highlightRed", .99), ("highlightGreen", .89), ("highlightBlue", .70))]),
        new("Glacier ink", [ParameterizedStage(EffectKind.GradientMap, .96, ("midpoint", .42),
            ("shadowRed", .035), ("shadowGreen", .10), ("shadowBlue", .17),
            ("midRed", .20), ("midGreen", .58), ("midBlue", .67),
            ("highlightRed", .86), ("highlightGreen", .96), ("highlightBlue", .94))]),
        new("Hand cutout", [new(EffectKind.HandCutout, 1)])
    ];

    private static EffectPresetStage ParameterizedStage(EffectKind kind, double amount, params (string Key, double Value)[] parameters) =>
        new(kind, amount) { Parameters = parameters.ToImmutableDictionary(p => p.Key, p => p.Value) };
}

public static class EffectPresetStorage
{
    private const int MaxBytes = 384 * 1024;
    private static readonly JsonSerializerOptions Options = new() {
        WriteIndented = true, Converters = { new JsonStringEnumConverter(allowIntegerValues: false) } };

    public static void Validate(EffectPreset preset)
    {
        if (preset is null) throw new InvalidDataException("Missing effect preset.");
        if (preset.Version is < 1 or > 3) throw new InvalidDataException("Unsupported effect preset version.");
        if (string.IsNullOrWhiteSpace(preset.Name) || preset.Name.Length > 128) throw new InvalidDataException("Preset name must contain 1–128 characters.");
        if (preset.Effects is null || preset.Effects.Count > EffectCatalog.MaxPerChain || preset.Effects.Any(e => e is null))
            throw new InvalidDataException($"A preset can contain at most {EffectCatalog.MaxPerChain} effects.");
        if (preset.Version < 3 && preset.Effects.Any(e => e.MixBlend != BlendMode.Normal))
            throw new InvalidDataException("Effect blends require preset version 3.");
        ValidateEffects(preset.Instantiate());
    }
    public static void ValidateEffects(IEnumerable<EffectDefinition> effects)
    {
        foreach (var effect in effects)
        {
            if (effect is null || !Enum.IsDefined(effect.Kind) || !double.IsFinite(effect.Amount) || effect.Amount is < 0 or > 1 ||
                !double.IsFinite(effect.Mix) || effect.Mix is < 0 or > 1)
                throw new InvalidDataException("Invalid effect type or parameter (expected 0–1).");
            EffectParameters.Validate(effect);
        }
    }
    public static async Task SaveAsync(string path, EffectPreset preset,CancellationToken cancellation=default)
    {
        Validate(preset);
        var json = JsonSerializer.SerializeToUtf8Bytes(preset, Options); // Snapshot before yielding.
        if (json.Length > MaxBytes) throw new InvalidDataException("Effect preset exceeds 384 KiB.");
        var full = Path.GetFullPath(path); var temporary = full+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { await File.WriteAllBytesAsync(temporary, json,cancellation); cancellation.ThrowIfCancellationRequested(); File.Move(temporary, full, overwrite: true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public static async Task<EffectPreset> LoadAsync(string path,CancellationToken cancellation=default)
    {
        cancellation.ThrowIfCancellationRequested();
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxBytes) throw new InvalidDataException("Effect preset exceeds 384 KiB.");
        var bytes = new byte[(int)stream.Length]; await stream.ReadExactlyAsync(bytes,cancellation);
        var preset = JsonSerializer.Deserialize<EffectPreset>(bytes, Options) ?? throw new InvalidDataException("Empty effect preset.");
        Validate(preset); return preset;
    }
}

public sealed partial class MixerEngine
{
    public bool ApplyEffectPreset(EffectAddress address, EffectPreset preset, bool append = false)
    {
        if (PerformanceLocked) return false;
        EffectPresetStorage.Validate(preset);
        if (EffectsAt(address) is not { } chain) return false;
        if (preset.Effects.Count + (append ? chain.Count : 0) > EffectCatalog.MaxPerChain) return false;
        using var edit = EffectsEdit(address, (append ? "Append " : "Apply ")+preset.Name);
        if (!append) { chain.Clear(); SetChainFlag(address, preset.ChainEnabled); }
        chain.AddRange(preset.Instantiate()); PruneEffectBindings(); Changed?.Invoke(ChangeKind.Effects); return true;
    }
}
