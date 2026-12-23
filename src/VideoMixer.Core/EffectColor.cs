using System.Globalization;
using System.Collections.Immutable;

namespace VideoMixer.Core;

public enum EffectColorSlot { Source, Replacement }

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
    internal static (string Red, string Green, string Blue) ParameterKeys(EffectColorSlot slot) => slot switch
    {
        EffectColorSlot.Source => ("red", "green", "blue"),
        EffectColorSlot.Replacement => ("replacementRed", "replacementGreen", "replacementBlue"),
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    public static RgbColor FromEffect(EffectDefinition effect, EffectColorSlot slot = EffectColorSlot.Source)
    {
        var (red, green, blue) = ParameterKeys(slot);
        byte Read(string key) => (byte)Math.Round(effect.Parameter(key) * 255);
        return new(Read(red), Read(green), Read(blue));
    }
}

public sealed partial class MixerEngine
{
    public bool SetChromaColor(Guid effectId, RgbColor color) => !PerformanceLocked &&
        FindEffect(effectId) is { Kind: EffectKind.ChromaKey } effect &&
        CommitEffectColor(effect, EffectColorSlot.Source, color, "Change key color");

    public bool SetColorReplaceColor(Guid effectId, EffectColorSlot slot, RgbColor color) => !PerformanceLocked &&
        slot is EffectColorSlot.Source or EffectColorSlot.Replacement &&
        FindEffect(effectId) is { Kind: EffectKind.ColorReplace } effect &&
        CommitEffectColor(effect, slot, color, slot == EffectColorSlot.Source ? "Change source color" : "Change replacement color");

    /// <summary>Commit one RGB triplet as an edit while preserving unrelated live parameters.</summary>
    private bool CommitEffectColor(EffectDefinition effect, EffectColorSlot slot, RgbColor color, string label)
    {
        var (red, green, blue) = RgbColor.ParameterKeys(slot);
        string[] keys = [red, green, blue];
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
        Apply(after,taken); RecordEdit(label,() => Apply(before,manual),() => Apply(after,taken)); return true;
    }

    public bool ResetEffect(Guid effectId)
    {
        if (PerformanceLocked) return false;
        if (FindEffect(effectId) is not { } effect) return false;
        var amount = effect.Amount; var mix = effect.Mix; var parameters = effect.Parameters;
        var defaultAmount = EffectCatalog.Get(effect.Kind).Default;
        var targets=new[] { new ControlTarget(ControlAction.EffectParameter,EffectId:effectId),new ControlTarget(ControlAction.EffectMix,EffectId:effectId) }
            .Concat(EffectParameters.For(effect).Where(p=>p.Type==EffectParameterType.Number).Select(p=>new ControlTarget(ControlAction.EffectParameter,EffectId:effectId,ParameterKey:p.Key))).ToArray();
        var manual=targets.Select(IsManual).ToArray(); var taken=targets.Select(_=>true).ToArray();
        if (amount == defaultAmount && mix == 1 && EffectParameters.For(effect).All(p => effect.Parameter(p.Key)==p.Default) && targets.All(t=>!IsDriven(t))) return true;
        void Apply(double a,double m,ImmutableDictionary<string,double> values,bool[] flags)
        { for(var i=0;i<targets.Length;i++)SetManualFlag(targets[i],flags[i]); effect.Amount = a; effect.Mix = m; effect.Parameters = values; Changed?.Invoke(ChangeKind.Parameter); }
        Apply(defaultAmount,1,ImmutableDictionary<string,double>.Empty,taken);
        RecordEdit("Reset "+EffectCatalog.Get(effect.Kind).Name,() => Apply(amount,mix,parameters,manual),
            () => Apply(defaultAmount,1,ImmutableDictionary<string,double>.Empty,taken)); return true;
    }
}
