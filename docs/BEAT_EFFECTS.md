# Beat pulse and Beat motion · 0.28

An original implementation of the common idea of tempo-driven modulation. No programs, effect shaders or assets were taken over. Both effects can be added to a clip, layer or master through the effect search, reordered freely and learned over MIDI.

## Controls

- **Cycle:** ¼, ½, 1, 2, 4 or 8 beats per full pass. BPM, Tap and Sync come from the existing transport.
- **Waveform:** Sine, Triangle or Gate. The cycle starts at its maximum. Phase shifts it by 0–360°. Gate width is the bright/active portion from 5–95% and only affects Gate.
- **Beat pulse / Depth:** a depth of 0 is neutral; at 100% the pulse reaches zero. Brightness darkens RGB and keeps alpha. Opacity changes premultiplied RGB and alpha together and reveals the layers below.
- **Beat motion / Travel:** zoom from original size up to 2×, rotation up to ±90°, pan X/Y up to ±50% of the image width/height. The Travel value scales this excursion. Areas outside the image stay transparent. Zoom starts large and breathes back to the original size; pan and rotation move to both sides of the center.
- **Light Leak / Beat animation** (from 0.67.0) uses the same beat parameters for a red-gold light leak. Adjust its movement and pulsing separately from the overall strength. [Light Leak](EFFECTS.md#light-leak-and-tilt-shift)
- Wet/dry, single stages and whole chains can be mixed or bypassed as usual. The four bundled beat presets are independent recipes in the preset library.

## Implementation contract

`BeatModulation.Evaluate` is pure and uses double precision. The renderer reads the beat once per GL frame and only loads the computed wave value into the new, original shaders. No history or dirty events, no changes to stored effect values and no parameter dictionaries created per frame. Zero depth/travel and wet/dry=0 skip the pass. No additional FBOs.

Tempo changes keep the phase; Tap/Sync align it according to the existing transport rules. All effect scopes use the global session beat. Pausing a source pauses its image and time, not the beat effects. The independent clip preview uses its own beat with the BPM captured when it was opened; it is not a phase-synchronous stage of the live signal. Preview and live output render on the same session clock, without a guarantee of frame synchronization. Network nodes still have their own clocks.

Named values use `EditEffect`/`Execute` and the existing MIDI pickup. Copies and presets get independent effect IDs and immutable values. Session schema 9 and preset format 2 stay unchanged; older Fluxelier versions without these effect types cannot load such sets or presets. Existing Strobe effects keep their time-based 1–20 Hz contract.

This extension has no general LFO on arbitrary parameters, no audio analysis and no network tempo. The session tempo itself can follow a [MIDI clock](TRANSPORT.md#tempo-from-a-midi-clock). The general modulator graph is outlined in [ALTERNATIVES_REVIEW.md](ALTERNATIVES_REVIEW.md).
