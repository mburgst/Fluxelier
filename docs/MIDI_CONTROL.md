# MIDI, keys, value pickup and mappings

## Usage

1. Open a set with editing unlocked. In the main window press **Ctrl+M** or choose **MIDI → Map controls**. The overlay marks the controls you can assign. Tabs and menus between the marked areas remain accessible.
2. Click a marked control. For a continuous value such as layer opacity, move a MIDI knob or fader. For an action such as launching a clip, press a pad, button or available keyboard key.
3. Check the assignment in the banner. The first input makes the assignment. **Further movements of the most recently assigned input can affect the live mix**, even while the overlay is open. Other mapped inputs show their target while no assignment is pending.
4. Click another marked control to continue, or press **Esc**, **Ctrl+M** or **Done** to finish. Save the set to keep the mappings.

**Removing a mapping.** Right-click a marked control or select it and press **Delete** in the overlay. This removes **all** learned inputs for that target in one undo step. To remove just one input, open **MIDI → Mappings…**, select its row and use **Remove** or **Delete**. Removing an override restores any built-in controller assignment.

**Checking a mapping.** The **Mappings…** window lists learned controls. Search by device, channel, CC or note number, key or target name. Choose a row to edit it. A mapped numeric effect parameter has a key icon that opens this window filtered to the parameter. **Show all mappings** clears that filter. **Lock edits** leaves inspection and playback available.

## Faders and relative encoders

Select a continuous Control Change (CC) mapping. **From** and **To** limit its target to a percentage range. For tempo, 25–75 % corresponds to 97.5–232.5 BPM. Moving one endpoint past the other pushes the other endpoint along. **Reversed** flips the direction. Each completed change takes effect immediately and can be undone without restoring earlier live values.

Choose **Kind of knob** to match the controller.

| Setting | What the controller sends | How to check it |
| --- | --- | --- |
| **Fixed ends** | Absolute position from 0 to 127 | A fader at its midpoint sends about 64. |
| **Endless** | Relative steps, usually 1 for up and 127 or 65 for down | Turn slowly in both directions. Each 1 moves up by one step. |
| **Endless · 64** | Relative steps around 64 | 65 moves up one step, 63 down one. |

Fluxelier estimates the type of the last learned continuous CC from up to five messages, counting the learning input. While the type is undecided some movements can appear to do nothing. Repeated 65s alone are ambiguous and favor **Endless · 64**. If the direction or step size is wrong, choose the type manually. A manual change ends detection.

An endless knob starts from the current software value and skips pickup. Each step moves by 1/128 of the full scale, clamped to **From** and **To**. A value of 64 means no movement for either endless setting.

### Pickup

**MIDI → Pick up faders / knobs** is off by default. Turn it on to prevent a jump when an absolute controller is far from the software value. The last-input display shows which way to move. A control takes over when it reaches or crosses the target. An inverted range changes the direction shown.

A value outside the configured range cannot be reached. Adjust the software value or the range, or turn off pickup. Equal endpoints define a constant and pickup can only succeed if the current value is already there. The filtered effect view distinguishes direct input, waiting, pickup and out-of-range controls. Notes, buttons and relative encoders skip pickup.

## Controllers and mapping files

Open **MIDI → Controller profiles…** or search with **Ctrl+K**. The guide lists thirteen models and puts connected inputs first. Search for a model, a port or a control such as **macro**. Press **Down** to browse the results. **Ctrl+F** returns to the search and **Esc** clears it before closing. You can inspect the supported hardware offline and with editing locked.

![Searching the controller guide and checking the CC layout](images/controller-profiles.webp)

A matching WinMM input receives its built-in assignments automatically. Selecting a model in the guide only shows its reference. It never switches a device layout, starts a clip or writes mappings. The lights section reports whether Fluxelier opened an output for that model. A matching port alone cannot verify the device layout or the LEDs.

### Supported devices

- Akai APC mini, APC mini mk2 and APC40 mkII use columns for layers. The faders below the pads mix the corresponding layers.
- Novation Launchpad Mini MK3, Launchpad X and Launchpad Pro MK3 use Programmer mode. On Launchpads the rows are layers and the columns launch slots of the current bank.
- Four earlier Launchpads support grid launches, layer stops on the right and bank navigation with the left and right arrows. Select the matching layout on the hardware and use channel 1 before playing. These profiles send pad lights without a mode switch.

| Novation device and protocol reference | Layout | Top left / stop layer 1 | Lights |
| --- | --- | --- | --- |
| [Launchpad MK1](https://fael-downloads-prod.focusrite.com/customer/prod/downloads/launchpad-programmers-reference.pdf) and [Launchpad S](https://fael-downloads-prod.focusrite.com/customer/prod/s3fs-public/novation/downloads/10753/launchpad-s-prm.pdf) | X-Y | Note 0 / note 8 | Amber loaded, green playing, red queued |
| [Launchpad MK2](https://fael-downloads-prod.focusrite.com/customer/prod/s3fs-public/novation/downloads/10529/launchpad-mk2-programmers-reference-guide-v1-02.pdf) | Session | Note 81 / note 89 | Dim loaded, pulsing playing, flashing queued |
| [Launchpad Pro MK1](https://fael-downloads-prod.focusrite.com/customer/prod/s3fs-public/downloads/Launchpad%20Pro%20Programmers%20Reference%20Guide%201.01.pdf) | Programmer | Note 81 / CC 89 | Green playing, orange queued |

For **Launchpad Pro MK1**, the built-in profile uses only the standalone port pair named `MIDIIN2 (Launchpad Pro)` and `MIDIOUT2 (Launchpad Pro)`, including numbered device names. The first pair belongs to the DAW and the third serves external MIDI equipment. Learned inputs on other ports remain available.

### Akai MIDImix

Match channel 1 in the [MIDImix Editor](https://support.akaipro.com/en/support/solutions/articles/69000856691-akai-pro-midimix-using-the-editor-for-customisation) to this Fluxelier layout. The [hardware guide](https://cdn.inmusicbrands.com/akai/attachments/MIDIMIX/MIDImix-UserGuide-v1.0.pdf) describes the Solo modifier and Send All button. Numbers below run from the leftmost to the rightmost strip. Use absolute values from 0 to 127 for knobs and faders.

| Controls | Messages | Action |
| --- | --- | --- |
| Channel faders | CC 19, 23, 27, 31, 49, 53, 57, 61 | Layer opacity 1–8 |
| Master fader | CC 62 | Master opacity |
| Top row of knobs | CC 16, 20, 24, 28, 46, 50, 54, 58 | Macros 1–8 |
| Mute | Notes 1, 4, 7, 10, 13, 16, 19, 22 | Toggle layer mute 1–8 |
| Hold Solo and press Mute | Notes 2, 5, 8, 11, 14, 17, 20, 23 | Toggle layer solo 1–8 |
| Bank left / right | Notes 25 / 26 | Previous / next clip bank |

Turn on **Pick up faders / knobs** before using **Send All**. Sending the current positions can change several live values at once. The middle and bottom knob rows and Record Arm buttons are available for learned mappings.

### DJ TechTools Midi Fighter Twister

Use [Midi Fighter Utility](https://store.djtechtools.com/pages/midi-fighter-setup/midi-fighter-twister) to match one of the [Twister's programmable banks](https://store.djtechtools.com/products/midi-fighter-twister) to the Fluxelier layout. Assign CC 0–15 from left to right, starting at the top left. For each encoder use the same number on two channels. Turns send absolute positions from 0 to 127 on channel 1. Push switches send momentary values on channel 2, with 127 on press and 0 on release.

| Encoders | CC numbers | Turn | Press |
| --- | --- | --- | --- |
| Top two rows | 0–7 | Macros 1–8 | Toggle solo on layers 1–8 |
| Bottom two rows | 8–15 | Layer opacity 1–8 | Toggle mute on layers 1–8 |

For example, the bottom right encoder turns layer 8 up or down. Pressing it toggles mute for layer 8. Give the other banks different CC numbers to keep them available for **Ctrl+M**.

The MIDImix and Twister profiles are input only. Fluxelier leaves the hardware settings and lights alone. A recognized port does not verify the current preset. Check the last input in MIDI before the show. The automated tests send synthetic messages without connecting physical hardware.

### Korg nanoKONTROL2

Set the device to **CC mode**, channel 1. The [Korg parameter guide](https://cdn.korg.com/us/support/download/files/c8d0cd6808e12d3672845cadcdbbfe9b.pdf) describes the configurable controls. Match the device to this Fluxelier layout or learn your own assignments. Fluxelier leaves the device settings and lamps alone. Use **Pick up faders / knobs** to prevent jumps.

| Controls | CC numbers | Action |
| --- | --- | --- |
| Sliders | 0–7 | Layer opacity 1–8 |
| Knobs | 16–23 | Macros 1–8 |
| Solo | 32–39 | Toggle solo per layer |
| Mute | 48–55 | Toggle mute per layer |
| Track left / right | 58 / 59 | Previous / next bank |

Use the full 0–127 range for sliders and knobs. Set the buttons to momentary with 127 on press and 0 on release. The record and transport controls are available for custom mappings.

### Ports and mapping files

Learned mappings take precedence. A bank change moves the matrix view and the controller bank. Scrolling the matrix alone keeps the controller bank. A learned column launch uses an absolute slot number.

Windows devices are identified by WinMM name. Two devices with the same name cannot be distinguished. The application watches for port changes after connecting. **MIDI → ⋯ → Reconnect devices** refreshes the list manually. [MIDI clock](TRANSPORT.md#tempo-from-a-midi-clock) uses a separate, optional device choice on this computer.

**Save mappings…** and **Load mappings…** are in the same menu and in command search. The **Mappings…** window also offers **Save…** and **Load…**. A `.midimap.json` file transfers the learned MIDI and key assignments, ranges, directions and knob types to another set.

- Loading merges assignments. For an input that already has a mapping, the imported assignment wins. **Undo** reverses the import in one step.
- Match the layer, slot and macro positions in both sets. Effects are matched by chain, position and effect type. If the position has changed, the first effect of that type in the same chain can match. Check repeated effects in **Mappings…** before performing.
- The status reports skipped assignments. Matching device names are still required to operate the controls. The file reader allows up to 4,096 entries and 4 MiB.

## Keys of the computer

In VJ mode two rows of keys follow the visible matrix by default.

| Keys | Action |
| --- | --- |
| **1** to **8** | Launch the eight columns in view |
| The row below, **Q W E R T Y U I** or **Q W E R T Z U I** | Launch the clips in view on the selected layer |

Use **Ctrl+M** or choose **Learn launch pad or key** in a tile menu. Combinations with **Shift**, **Ctrl** and **Alt** are separate inputs. A learned key appears as, for example, **Keyboard · Shift+K** in **Mappings…** and takes precedence over the default rows.

- Held clips end on key release or when the window loses focus.
- Text fields, lists, menus and the media grid keep their normal keyboard behavior.
- Reserved keys and shortcuts such as **F12**, **Esc**, **Space**, the arrows and **Ctrl+S** cannot be learned.
- Use keys for actions and a knob or fader for continuous values.

## Quick beat selection

Select a video or GIF loop in VJ mode and use **Ctrl+M** to assign **4 beats** or **8 beats**. For MIDI, use a Note-On or a CC button that sends at least 64. Release the CC below 64 before pressing again.

The **Selected loop · 4 beats** and **Selected loop · 8 beats** assignments follow the current selection. The loop changes length at the current playback position. With **Lock edits**, the learned buttons remain available for loops in **Set tempo**. Changing the live beat length is outside the undo history.

## Starting look morphing

Choose **Perform → Morph → Learn MIDI start**, press a MIDI pad or CC button and release it. The next press starts the chosen pair from A to B over four beats. The mapping works with the Perform window closed and with edits locked. Find it under **Perform · Start look morph (4 beats)** in **Mappings…**. [Look morphing](PERFORMANCE_CONTROLS.md#look-morphing)

## Processing

- `MixerEngine.ApplyMidi(message, profileTarget)` prefers a learned mapping over the device profile. `ApplyMappedMidi` handles learned mappings alone. The Windows MIDI library and controller protocols stay outside Core.
- `Core/MidiControl.cs` tracks pickup by device name, message type, channel and number. Channels 1–16 in the UI correspond to 0–15 internally. At most 4,096 pickup states are kept.
- Waiting for pickup leaves playback, history and the unsaved mark unchanged. Pickup allows a tolerance of one MIDI step of the configured range and checks crossings in physical control space.
- When a mouse, another controller or an edit changes a stationary target, the next input must pick it up again. Moving targets such as driven parameters have separate tracking.
- Mapping edits, loading a set and reconnecting clear pickup positions, held switch states and pending knob detection. `Core/MidiEncoding.cs` defines relative step sizes and detection. Physical input state stays out of saved files.

## Persistence and testing

Schema 6 introduced pickup and bank navigation. Schema 47 stores the knob type. Older sets open with absolute controls. Mapping files have their own version 1. Saving a set keeps its learned assignments, including those for the keyboard.

`StudioControllerTests`, `MidiControlTests` and `MidiKnobTests` cover pickup, takeover, controller profiles, range edits, mapping transfers, automatic knob detection and manual overrides. The desktop GPU/UI suite uses synthetic inputs to check the overlay, assignments, search, removal, undo and effects on the output. These checks do not establish physical controller compatibility, LED behavior, USB reconnection or tolerance to device noise.
