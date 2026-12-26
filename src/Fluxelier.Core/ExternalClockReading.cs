namespace Fluxelier.Core;

/// <summary>Tempo and position of a clock outside the session, a MIDI clock or music, at one point in time.</summary>
/// <param name="Receiving">The signal is present. False after a short gap.</param>
/// <param name="Playing">The sender has announced a song position and has not stopped since. The whole bar is known.</param>
/// <param name="Bpm">Measured tempo, or null until it is known.</param>
/// <param name="Beat">Position in beats. Meaningful while playing, or up to whole beats with <paramref name="BeatKnown"/>.</param>
/// <param name="BeatKnown">The signal shows where the beats are, but not which one is the first of a bar.</param>
public readonly record struct ExternalClockReading(bool Receiving, bool Playing, double? Bpm, double Beat, bool BeatKnown = false);
