namespace VideoMixer.Core;

/// <summary>Pure evaluation: never writes authored parameters, MIDI state or edit history.</summary>
public static class BeatModulation
{
    public static bool Supports(EffectKind kind) => kind is EffectKind.BeatPulse or EffectKind.BeatMotion or EffectKind.LightLeak;
    public static double Evaluate(EffectDefinition effect,double beat)
    {
        if (!Supports(effect.Kind)) throw new ArgumentException("Expected a beat effect.",nameof(effect));
        if (!double.IsFinite(beat)) return 1;
        var period = Math.Pow(2,Math.Round(effect.Parameter("rate")*5)-2);
        // Reduce in double precision before uploading to GL, including long-running installations.
        var phase = beat % period / period + effect.Parameter("phase");
        phase -= Math.Floor(phase);
        return (int)Math.Round(effect.Parameter("shape")*2) switch {
            1 => Math.Abs(2*phase-1),
            2 => phase < .05+.9*effect.Parameter("duty") ? 1 : 0,
            _ => .5+.5*Math.Cos(2*Math.PI*phase)
        };
    }
}
