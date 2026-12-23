namespace VideoMixer.Core;

public readonly record struct EffectGeometry(double X, double Y, double Size, double Rotation)
{
    public static bool Supports(EffectKind kind) => kind is EffectKind.Vignette or EffectKind.TiltShift;
    public static EffectGeometry From(EffectDefinition effect) => new(effect.Parameter("centerX"), effect.Parameter("centerY"),
        effect.Parameter(effect.Kind == EffectKind.Vignette ? "radius" : "width"), effect.Parameter("rotation"));
}

public sealed partial class MixerEngine
{
    public bool ApplyEffectGeometry(EffectDefinition effect, EffectGeometry expected, EffectGeometry edited)
    {
        if (PerformanceLocked || !EffectGeometry.Supports(effect.Kind) || !ReferenceEquals(FindEffect(effect.Id), effect)) return false;
        var current = EffectGeometry.From(effect);
        var widthKey = effect.Kind == EffectKind.Vignette ? "radius" : "width";
        (string Key, double Before, double After, double Current)[] values =
        [
            ("centerX", expected.X, edited.X, current.X), ("centerY", expected.Y, edited.Y, current.Y),
            (widthKey, expected.Size, edited.Size, current.Size), ("rotation", expected.Rotation, edited.Rotation, current.Rotation)
        ];
        var changes = values.Where(value => value.Before != value.After).ToArray();
        if (changes.Any(value => value.After is not (>= 0 and <= 1) || value.Before != value.Current ||
            EffectParameters.Get(effect.Kind, value.Key) is null)) return false;
        if (changes.Length == 0) return true;
        var targets = changes.Select(value => new ControlTarget(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: value.Key)).ToArray();
        var manual = targets.Select(IsManual).ToArray();
        var hadAuthoredValue = changes.Select(value => effect.Parameters.ContainsKey(value.Key)).ToArray();
        void Set(bool undo)
        {
            for (var index = 0; index < changes.Length; index++)
            {
                var change = changes[index];
                SetManualFlag(targets[index], !undo || manual[index]);
                effect.Parameters = undo && !hadAuthoredValue[index] ? effect.Parameters.Remove(change.Key) :
                    effect.Parameters.SetItem(change.Key, undo ? change.Before : change.After);
            }
            Changed?.Invoke(ChangeKind.Parameter);
        }
        Set(false);
        RecordEdit("Position "+EffectCatalog.Get(effect.Kind).Name, () => Set(true), () => Set(false));
        return true;
    }
}
