# Perform · Fluxelier

![Perform window with macros and the XY pad](images/perform.webp)

**Perform** above the clip matrix opens eight macros and the tabs XY, Drivers, Looks, Gesture and Morph. The window can stay open during playback. **Drive** on a numeric effect control directly opens its fixed target.

## Macros and XY

The eight macros have stable IDs, their own names, a manual value and a switch for their target bindings. Edit the name and press Enter or leave the field. **Learn** connects the control with the next MIDI input. This way, you can assign the eight LPD8 knobs, for example. Your own mappings still take precedence over device profiles; ranges, inversion, removal and pickup are available in the existing MIDI management. The APC fader layout is kept.

**Targets** shows assigned parameters with name, From/To range and missing targets. Select a binding to edit it or remove it with ×. Choose further targets through the search in the Drivers tab and add them with Apply driver. A macro can control up to 16 targets at once. The mapping is `From + (To − From) × macro value`; From > To inverts the range. Switching the macro off lets the manual base values of its targets take effect and removes no bindings.

XY controls two explicitly chosen, different macros. **Use this pair** applies the assignment. X runs from left to right, Y from bottom to top. Drag with mouse/touch; arrow keys change by 1 %, Shift by 10 %. A drag applies both values with one undo step. A project change discards old gesture targets. In small windows, both areas scroll independently; in the normal window, all eight macro faders are visible.

## One driver per target

Numeric effect parameters including Amount, Wet/dry and named numeric parameters as well as layer and master opacity can be controlled. Selection fields such as the mask shape, clip launches, bypass switches and macros themselves are not driver targets. There are therefore no recursive macros or modulation cycles. Names and the inspector selection are not a target address: the effect ID plus parameter key or the stable layer ID bind the actual value.

**Drivers** offers Manual, one of the eight macros or an LFO. Apply driver explicitly replaces the previous driver of the selected target; this configuration change is one undo step. If the project, target instance or existing driver assignment changes while editing, the draft is rejected. Missing targets stay visible and stored. They are never redirected to new effects based on equal names. The search shows up to 200 matching available targets and additional missing references, at most 220 entries in total; search specifically by layer, clip or effect name.

The general LFO offers sine, triangle, sawtooth and square, From/To, phase 0–1 and a cycle length of 0.125 to 128 **beats or seconds**. It follows the session clock; a paused video source does not pause this clock. Tempo changes keep the beat phase. Seconds ignores the BPM. Sync beat can deliberately shift the beat phase. Up to 64 LFO targets are possible; exactly one macro or LFO may be assigned to a target, even if it is currently disabled.

**Base values are preserved.** The renderer calculates effective values once per frame without animating stored parameters or the undo history. UI faders stay at the base value. Perform shows Base and live/effective; driven layer/master faders show base value → effective value, effect controls additionally their driver. These displays are updated more slowly than the rendering.

A manual change by mouse, touch, captured MIDI pickup, look recall, reset or RGB color selection takes over the affected targets. **Resume driver** releases them again. Takeover flags are saved with the session. Undoing such a parameter edit restores its previous value and the affected takeover flag; other live values are kept. A waiting MIDI pickup changes neither values nor who drives them. With moving driver values, a controller can cross the effective value; after the takeover, the usual detection of external changes and reconnects applies again.

## Selective looks

In the Looks tab, explicitly tick values, assign a name and choose **Capture selected values**. Changing the filter keeps the selection. At most 128 values per look and 32 looks per session. The capture freezes **effective** values of the same evaluation time, for example an LFO state or the current gesture macro value. In addition to normal numeric targets, macro values can also be chosen.

**Recall selected** applies the stored values immediately as one edit and sets their direct drivers to manual. All targets must be available. Recall is available outside a gesture recording. Undo/redo preserve the current clip playback including paused decoders.

Looks belong to the session, not to the personal `.vfx.json` preset library. Presets remain independent effect copies without performance bindings. New clip copies still get independent effect IDs; bindings do not jump to copies. Audition and collected clip excerpts independently freeze the clip effect values that are effective when they are opened. The clip audition additionally freezes layer/master effects without adopting live macros or LFOs into its private engine.

## Look morphing

Save two looks under **Perform → Looks** and choose them under **Morph** as **Look A** and **Look B**. **Use pair** stores the pair in the set. Starting with **A → B in 4 beats** also stores the chosen pair. The progress shows the share of Look B. At 50 %, every common value is exactly in the middle. The comparison uses stable target IDs including named effect parameters. A pair needs at least one common target, and all common targets must be available. A macro value acts through its regular bindings. Directly mixed targets take manual control over their drivers.

Use **Learn MIDI fader** to assign a MIDI CC control. Range, inversion and pickup follow the settings under MIDI. With pickup enabled, the control takes over when it reaches or crosses the current fader position. The on-screen fader and a MIDI fader that has taken over can replace a running automation at any time.

**A → B in 4 beats** starts immediately at A and reaches B after four beats. Tempo changes alter the speed, while Tap and Sync keep the elapsed time in beats. The automation continues even with a paused video and a closed Perform window. **Stop** holds the current intermediate state. An automatic pass with changed values can be undone as one step after it completes or is stopped, if the performance lock is off. Fader movements run as live input. A direct change to an affected target, the start of a gesture recording or an undo/redo ends the automation.

To start it with a button, click **Learn MIDI start** under **Morph** and press a MIDI pad or CC button. After you release it, the next press starts the four-beat transition of the pair chosen in the set, even with the Perform window closed. Holding a button triggers once. Further presses during a running morph let it continue. The mapping is saved with the set. In **Manage mappings…** it appears as **Perform · Start look morph (4 beats)**.

**Save session** stores the chosen pair in its A/B order together with the MIDI mapping and the parameter values. When the set is opened, the fader for this pair is ready at once. Its pickup position is derived from the stored values. If individual controls were given other values after the last transition, the closest common fader position results from them. Opening adopts the stored values and waits for new input. An automation that was running last stays stopped.

**Clear pair** removes the selection from the set. **Stop all** disables the pair for the current run. **Use pair** or another press of the assigned start button enables it again. If one of the two looks is deleted, the selection is dropped as well. If a common effect or layer target is missing, the pair stays stored and both MIDI targets wait for an available pair. Once the target has been restored, the pair can be used again. The pair selection is available from set schema 25. Older sets open with their stored looks and MIDI mappings and start with a free pair selection.

## Gesture looper

Record a selected macro over **4, 8 or 16 beats**. **Record from next bar** waits for the next boundary of a bar of four. Then move it by mouse, touch or MIDI. The recording is limited to 32 values per beat, at most 512; after the chosen length it replaces the previously stored curve as exactly one undo step. During the recording, moving this macro creates no additional edit entries. The last manual control position is kept. **Stop / cancel** discards an unfinished recording and keeps the previous curve.

**Play from next bar** plays the stored curve in a loop with linear interpolation and BPM synchronization. The stored manual macro value is not overwritten. Moving this macro manually ends its loop playback. Stop all, a project change, undo/redo of the curve and Remove saved gesture stop or discard the runtime activity; they do not start a recording or playback again. On load, the curve and settings are read but **not played automatically**. Closing the Perform window keeps a recording or loop playback that has already started running; Stop / cancel or Stop all ends it.

The recording runs on the control timer. Missed sample points are filled with the macro value available at the next timer call; this is neither a frame-accurate recorder nor a MIDI sequencer. A looper for several tracks, a step sequencer, overdub and musical clip/loop transitions are not included.

## Data and implementation

The following performance fields were introduced with schema 11 in version 0.30. Since schema 12, the A/B crossfader is one of the numeric macro, LFO and look targets. [Show contract](SHOW_PLAYBACK.md).

Schema **11** stores eight macro IDs/names/base values/bindings, the XY assignment, LFO configurations, manual takeovers, looks and one bounded gesture curve. `ControlTarget.MacroId` extends the previous addresses; existing null-key Amount targets stay unchanged. Schemas 1–10 can still be read, and so can portable packages with schema 6–11. Old sessions get eight unbound macros without drivers, looks or a curve. Newly saved sessions need 0.30+. Preset format 2, source resources, MIDI device identity and node protocol 1 are kept.

Driver configurations, look values and curves use immutable collections. Target availability is prepared on the control owner after structure, effect or configuration changes and read by the renderer as an immutable lookup. Only effects that need it get resolved copies; nothing is written back into project values. GL passes, premultiplied alpha and the final master/blackout stay unchanged. Automation phases and a running recording/playback are runtime state.

Desktop and node contain the same Perform and render path. In 0.30, there are no new remote commands for macros, looks or gestures, no common bar start between computers and no frame sync. The existing remote faders can take over like local manual faders. From 0.31, [Show](SHOW_PLAYBACK.md) adds media preparation, clip fades, A/B and manual cues. Extended node deployment and synchronization remain separate work.
## Local audio input and OSC

After **Start input**, **Perform → Audio analysis…** reads an explicitly selected Windows audio input. Bass, mids and highs can each be assigned to a macro. **Attack**, **Release** and **Input gain** adjust the response. The assignments apply to the open analysis window. **Stop input** or closing releases the input. Fluxelier does not output audio.

**MIDI → OSC…** offers an optional listener on `127.0.0.1`. The default port is 9000. OSC uses UDP. OSCQuery provides the readable address tree and `/?HOST_INFO` over HTTP on the same port. Displaying current values, WebSocket and automatic discovery are not part of this scope.

| OSC address | Argument |
| --- | --- |
| `/fluxelier/master` | Float 0–1 |
| `/fluxelier/layer/1/opacity` to `/fluxelier/layer/8/opacity` | Float 0–1 |
| `/fluxelier/macro/1` to `/fluxelier/macro/8` | Float 0–1 |
| `/fluxelier/blackout` | Integer 0 or 1 |
| `/fluxelier/cue/go` and `/fluxelier/cue/cancel` | Integer 1 |
| `/fluxelier/clip/beats` | Integer 4 or 8 for the selected beat loop |

The application processes single messages on the UI thread. Closing the window or loading another set ends the listener. [OSC 1.0](https://opensoundcontrol.stanford.edu/spec-1_0.html) · [OSCQuery](https://github.com/Vidvox/OSCQueryProposal)
