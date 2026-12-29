namespace Fluxelier.Core;

/// <summary>
/// What the values of a knob mean. An endless knob has no position, it only sends steps. Endless counts up from 1 and down from 127
/// or 65, depending on the device. EndlessCentered counts from 64 in both directions.
/// </summary>
public enum MidiEncoding { Absolute, Endless, EndlessCentered }

public static class MidiSteps
{
    /// <summary>One step of an endless knob moves a value by this share of its range.</summary>
    public const double Size = 1 / 128d;

    public static int Read(MidiEncoding encoding, int value) => encoding switch
    {
        // Nobody turns a knob by more than 31 steps between two messages, so the three ways to count down do not overlap.
        MidiEncoding.EndlessCentered when value is > 32 and < 96 => value - 64,
        MidiEncoding.Endless or MidiEncoding.EndlessCentered => value switch { < 64 => value, 64 => 0, < 96 => 64 - value, _ => value - 128 },
        _ => 0
    };
}

/// <summary>
/// Recognizes an endless knob by its first values after learning. It repeats the same small steps, while a normal knob never sends the
/// same value twice in a row.
/// </summary>
public sealed class EndlessKnobDetector
{
    private const int Values = 5, Repeats = 2, LargestStep = 12;
    private int _count, _repeats, _last = -1;
    private bool _fromOne = true, _fromCenter = true;

    /// <summary>Null as long as both kinds are possible.</summary>
    public MidiEncoding? Add(int value)
    {
        _fromOne &= value is >= 1 and <= LargestStep or >= 128 - LargestStep or > 64 and <= 64 + LargestStep;
        _fromCenter &= value is >= 64 - LargestStep and <= 64 + LargestStep and not 64;
        if (!_fromOne && !_fromCenter) return MidiEncoding.Absolute;
        if (value == _last) _repeats++;
        _last = value;
        if (++_count < Values) return null;
        // Steps of 65 alone fit both kinds. Counting from 64 is the more common reading.
        return _repeats < Repeats ? MidiEncoding.Absolute : _fromCenter ? MidiEncoding.EndlessCentered : MidiEncoding.Endless;
    }
}
