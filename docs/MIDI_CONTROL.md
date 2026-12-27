# MIDI, keys, value pickup and mappings

## Usage

In the MIDI tab, **Pick up faders / knobs** switches between taking over values directly and picking them up. Direct takeover remains the default, also for old sessions. With pickup, an absolute CC control only takes effect once it has reached or crossed the current target value. The last input shows the source, target, waiting state and the physical direction in which to move. An inversion is taken into account in this direction.

The function applies to master/layer opacity, effect Amount, Wet/Dry and BPM, including the existing APC profile. Note inputs and switch functions are not intercepted. Movements during learning only create a mapping. Afterwards, the same pickup rules apply as for the default profile.

**Manage mappings…** only shows learned mappings. The fixed APC profile is not a stored mapping entry. The list on the left can be searched by device, MIDI channel/number and the named target. It shows up to eight rows per page. The value range and removal are to the right of the list. **Undo**, **Redo** and **Close** stay visible at the bottom. Device channels are displayed as 1–16 for people and still stored internally as 0–15.

**MIDI…** next to an assigned numeric effect control opens the management filtered to this parameter. For each input, the list shows whether pickup is waiting, has been released or the effective value lies outside the configured range. **MIDI direct** marks direct takeover. **Show all mappings** opens the entire list. With **Lock edits**, the list can still be viewed. **F12** also toggles blackout from this window.

For continuous CC targets, the minimum/maximum between 0 and 100 % and the inversion can be applied together. The values refer to the normalized target parameter. Example: a BPM range of 25–75 % corresponds to 97.5–232.5 BPM. Minimum may not exceed maximum. An equal minimum/maximum means a constant target value; pickup only releases it if the software is already there. A target outside the range stays locked until the software value or range is adjusted or pickup is switched off.

Removing restores the device default target, if there is one. Changing a range and removing are each one atomic undo step. Undo/redo use the shared history and the existing locks during import/drag/file dialogs. They do not restore earlier live values.

**Learn controls…** opens the learning targets for transport, column launch and bank change. **Cancel learn** stays available at the top of the tab. **Learn bank ‹ / ›** learns relative bank navigation by note or CC edge. The navigation switches between the existing slot groups and stops at either end. A bank change shows the group in the matrix and updates the APC default profile. The horizontal scroll bar only moves the view. Learned column launch targets address the respective absolute slot number.

**Learn autopilot on / off**, **Learn next autopilot change**, **Learn mute layer**, **Learn solo layer** and **Learn stop layer** are in the same menu. The layer targets belong to the layer that is selected when you learn them.

## Keys of the computer

The keyboard is a controller as well. Without any setup, two rows of keys follow the matrix:

| Keys | Action |
| --- | --- |
| **1** to **8** | Launch the eight columns in view |
| The row below, **Q W E R T Y U I** or **Q W E R T Z U I** | Launch the clips in view on the selected layer |

A key can also be learned like a pad. Start **Learn** anywhere, for example **Learn launch pad or key** in the menu of a tile, and press the key instead. Combinations with **Shift**, **Ctrl** and **Alt** are separate keys. The mapping appears as **Keyboard · Shift+K** in **Manage mappings…** and takes precedence over the two rows.

- Clips that run while held end when the key is released, or when the window loses the focus.
- Keys work while the main window has the focus. In a text field, a list or a menu they type and select as usual.
- Keys with a fixed function, such as **F12**, **Esc**, **Space**, the arrows and **Ctrl+S**, cannot be learned. Symbols such as comma and hash are not available either.
- A key has no position in between, so faders and effect values need a knob.

## Quick beat selection

Open the **MIDI Learn…** menu in **Clip timing** and choose **Learn 4 beats** or **Learn 8 beats**. Then press a MIDI pad or a CC button. A Note-On or a CC value from 64 learns the mapping. The learning impulse only creates the mapping. With CC, the button is armed again after a release below 64. After that, the quick selection uses the usual CC edge or a new Note-On.

The mapping follows the currently selected video or GIF loop in the VJ set. When switching, a running beat loop continues at the current playback position. With **Lock edits**, the learned buttons stay available for loops in **Set tempo**. Switching only changes the beat length and happens outside the undo history. MIDI Learn and the timing editors on the screen are locked.

The mappings appear as **Selected loop · 4 beats** and **Selected loop · 8 beats** in **Manage mappings…**. Sessions and portable packages store the mappings and the chosen beat length. Opening a set with these mappings requires a build with these MIDI targets.

## Starting look morphing

**Perform → Morph → Learn MIDI start** learns a MIDI pad by Note-On or a CC button from value 64. The learning impulse assigns the button. Note-Off or a CC value below 64 releases it for the next start. The button is a trigger, so it works without fader pickup. It immediately starts the pair chosen in the set from A to B over four beats. The mapping works with the Perform window closed and with **Lock edits**. The set and package store the MIDI target **Perform · Start look morph (4 beats)**. Opening a set with this mapping requires a build with the new MIDI target. [Look morphing](PERFORMANCE_CONTROLS.md#look-morphing)

## Processing

- `MixerEngine.ApplyMidi(message, profileTarget)` first chooses a learned mapping, otherwise the profile target resolved by the host. `ApplyMappedMidi` stays available as a variant without a profile target. The device library and the APC protocol stay outside Core.
- `Core/MidiControl.cs` manages volatile states by device name, message type, channel and number. The target, value range and inversion are part of the state identity. The number of pickup states is limited to 4,096; an overflow discards known positions without setting values.
- A CC input that has not been picked up yet triggers neither Execute nor Changed nor an undo step. The host updates the input display separately. The running GPU output and the unsaved mark of the session are kept.
- The tolerance is one MIDI step of the configured value range. The crossing check works in the physical control position. After the release, the parameter follows the actual value; no smoothing or artificial ramp is inserted.
- Before every further input, the current software value is compared with the value observed/set last. If it differs because of the mouse, another controller, Tap, undo or other control, the release and previous crossing position are discarded. Only the new movement can pick up the new value. The display describes the last input, not a continuously queried hardware position.
- Mapping changes, loading and `ResetMidiInput()` after a refresh discard pickup positions and CC switch states. Removed effect/layer targets are removed from the pickup state on structural changes. Undoing the removal of a target does not restore a hardware release.
- The existing CC edge detection also applies to previous/next bank. Unknown device/channel/number combinations are displayed but not executed. Invalid messages or learning targets that no longer exist are rejected. There are at most 4,096 learned mappings.

## Persistence and testing

Schema 6 adds `MidiPickupEnabled` and the two bank actions; existing numeric action values are kept. Versions 1–5 are migrated. The schema 5 tempo and resource IDs are kept. Value pickup is off by default. Physical positions, releases, the input display and switch states are not stored. New sessions need version 0.10 or later.

When loading, duplicate input mappings and invalid value ranges (not finite, outside 0–1 or minimum greater than maximum) are errors. Such files were not created by the learning interface so far; files edited by hand may have to be corrected. Invalid files do not replace the running session.

`MidiControlTests` check waiting/crossing/tolerance, mouse/multi-controller takeover, device/channel separation, inversion, limited/constant ranges, all continuous target types, profile priority, removal/undo, bank limits, CC edges, invalid/stale changes and the schema round trip. GPU/UI tests run through the same input handlers without real devices, compare waiting pixels, check the effect on preview and output as well as learning, the management window, search/pages, applying ranges, removal/undo and loading sessions.

No new packages or hardware protocols were introduced. Physical LPD8/APC tests, control tolerance under real noise, native keyboard/touch operation and controller reconnection still have to be tested separately. No support for relative encoders, MIDI clock, motorized faders, automatic hotplug or mapping files that are portable across devices. Devices with the same name cannot be distinguished in the existing name-based address model.
