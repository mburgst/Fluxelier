using System.Globalization;
using System.Collections.Immutable;

namespace Fluxelier.Core;

/// <summary>Three parameters of an effect that form one color.</summary>
public sealed record EffectColorField(string Name, string Red, string Green, string Blue)
{
    public bool Uses(string key) => key == Red || key == Green || key == Blue;
}

public static class EffectColors
{
    private static readonly EffectColorField[] Key = [new("Key color", "red", "green", "blue")];
    private static readonly EffectColorField[] Replace =
        [new("Source color", "red", "green", "blue"), new("Replacement color", "replacementRed", "replacementGreen", "replacementBlue")];
    private static readonly EffectColorField[] Inks = [new("Dark ink", "darkRed", "darkGreen", "darkBlue"), new("Light ink", "lightRed", "lightGreen", "lightBlue")];
    private static readonly EffectColorField[] Gradient = [new("Shadows", "shadowRed", "shadowGreen", "shadowBlue"),
        new("Midtones", "midRed", "midGreen", "midBlue"), new("Highlights", "highlightRed", "highlightGreen", "highlightBlue")];
    private static readonly EffectColorField[] Outline = [new("Outline color", "red", "green", "blue")];
    private static readonly EffectColorField[] Fog = [new("Fog color", "red", "green", "blue")];

    public static IReadOnlyList<EffectColorField> For(EffectDefinition effect) => effect.Kind switch
    {
        EffectKind.ChromaKey => Key, EffectKind.ColorReplace => Replace, EffectKind.Dither1Bit => Inks,
        EffectKind.GradientMap => Gradient, EffectKind.AlphaContour => Outline, EffectKind.DepthFog => Fog,
        EffectKind.IsfFilter when effect.Isf is { } filter => filter.Inputs.Where(input => input.Type == IsfInputType.Color)
            .Select(input => new EffectColorField(input.Parameters[0].Label.Split(" · ")[0], input.Parameters[0].Key, input.Parameters[1].Key, input.Parameters[2].Key)).ToArray(),
        _ => []
    };
}

public readonly record struct RgbColor(byte Red,byte Green,byte Blue)
{
    public string Hex => $"#{Red:X2}{Green:X2}{Blue:X2}";
    public uint Packed => (uint)((Red << 16) | (Green << 8) | Blue);
    public static RgbColor FromPacked(uint value) => new((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    public static bool TryParse(string? text,out RgbColor color)
    {
        color = default; var hex = (text ?? "").Trim();
        if (hex.StartsWith('#')) hex = hex[1..];
        if (hex.Length == 3) hex = string.Concat(hex.SelectMany(c => new[] { c,c }));
        if (hex.Length != 6 || !uint.TryParse(hex,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var value)) return false;
        color = FromPacked(value); return true;
    }
    public static RgbColor FromEffect(EffectDefinition effect, EffectColorField field)
    {
        byte Read(string key) => (byte)Math.Round(effect.Parameter(key) * 255);
        return new(Read(field.Red), Read(field.Green), Read(field.Blue));
    }

    /// <summary>Hue from 0 to 1, saturation and brightness from 0 to 1.</summary>
    public (double Hue, double Saturation, double Brightness) ToHsv()
    {
        double r = Red / 255d, g = Green / 255d, b = Blue / 255d;
        var (high, low) = (Math.Max(r, Math.Max(g, b)), Math.Min(r, Math.Min(g, b)));
        var span = high - low;
        if (span == 0) return (0, 0, high);
        var hue = high == r ? (g - b) / span : high == g ? 2 + (b - r) / span : 4 + (r - g) / span;
        return ((hue < 0 ? hue + 6 : hue) / 6, span / high, high);
    }

    public static RgbColor FromHsv(double hue, double saturation, double brightness)
    {
        byte Channel(double offset)
        {
            var place = (offset + (hue - Math.Floor(hue)) * 6) % 6;
            var level = brightness - brightness * saturation * Math.Clamp(Math.Min(place, 4 - place), 0, 1);
            return (byte)Math.Round(Math.Clamp(level, 0, 1) * 255);
        }
        return new(Channel(5), Channel(3), Channel(1));
    }
}

public sealed partial class MixerEngine
{
    /// <summary>Changes the three parts of a color as one edit and leaves everything else as it is.</summary>
    /// <param name="mergeKey">Edits with the same key that follow each other quickly become one undo step.</param>
    public bool SetEffectColor(Guid effectId, EffectColorField field, RgbColor color, string? mergeKey = null)
    {
        if (PerformanceLocked || FindEffect(effectId) is not { } effect || !EffectColors.For(effect).Contains(field)) return false;
        string[] keys = [field.Red, field.Green, field.Blue];
        var before = keys.Select(effect.Parameter).ToArray(); double[] after = [color.Red/255d,color.Green/255d,color.Blue/255d];
        var targets=keys.Select(key=>new ControlTarget(ControlAction.EffectParameter,EffectId:effect.Id,ParameterKey:key)).ToArray();
        var manual=targets.Select(IsManual).ToArray();
        if (before.SequenceEqual(after) && targets.All(t=>!IsDriven(t))) return true;
        void Apply(double[] values,bool[] flags)
        {
            for(var i=0;i<targets.Length;i++)SetManualFlag(targets[i],flags[i]);
            effect.Parameters = effect.Parameters.SetItems(keys.Select((key,i) => KeyValuePair.Create(key,values[i])));
            Changed?.Invoke(ChangeKind.Parameter);
        }
        var taken=targets.Select(_=>true).ToArray();
        Apply(after,taken); RecordEdit("Change color · "+field.Name,() => Apply(before,manual),() => Apply(after,taken),mergeKey); return true;
    }

    public bool ResetEffect(Guid effectId)
    {
        if (PerformanceLocked) return false;
        if (FindEffect(effectId) is not { } effect) return false;
        var amount = effect.Amount; var mix = effect.Mix; var blend = effect.MixBlend; var parameters = effect.Parameters;
        var defaultAmount = EffectCatalog.Get(effect.Kind).Default;
        var targets=new[] { new ControlTarget(ControlAction.EffectParameter,EffectId:effectId),new ControlTarget(ControlAction.EffectMix,EffectId:effectId) }
            .Concat(EffectParameters.For(effect).Where(p=>p.Type==EffectParameterType.Number).Select(p=>new ControlTarget(ControlAction.EffectParameter,EffectId:effectId,ParameterKey:p.Key))).ToArray();
        var manual=targets.Select(IsManual).ToArray(); var taken=targets.Select(_=>true).ToArray();
        if (amount == defaultAmount && mix == 1 && blend == BlendMode.Normal && EffectParameters.For(effect).All(p => effect.Parameter(p.Key)==p.Default) && targets.All(t=>!IsDriven(t))) return true;
        void Apply(double a,double m,ImmutableDictionary<string,double> values,bool[] flags,BlendMode mode = BlendMode.Normal)
        { for(var i=0;i<targets.Length;i++)SetManualFlag(targets[i],flags[i]); effect.Amount = a; effect.Mix = m; effect.MixBlend = mode; effect.Parameters = values; Changed?.Invoke(ChangeKind.Parameter); }
        Apply(defaultAmount,1,ImmutableDictionary<string,double>.Empty,taken);
        RecordEdit("Reset "+EffectCatalog.Get(effect.Kind).Name,() => Apply(amount,mix,parameters,manual,blend),
            () => Apply(defaultAmount,1,ImmutableDictionary<string,double>.Empty,taken)); return true;
    }
}
