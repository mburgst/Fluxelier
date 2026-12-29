# Beat and launch control · 0.10

## Usage

The global tempo is between 30 and 300 BPM, with a default of 120. A tempo change keeps the current beat phase. Tap measures up to seven intervals from eight presses, averages them and aligns the phase to a whole beat. Two taps are enough for the first estimate. Very short double impulses are ignored; a pause of more than 2.2 seconds begins a new series. `Sync 1` makes the moment the start of a bar of four and reschedules waiting launches to the next grid boundary.

The grid is Immediate, the next beat, every 2 beats, the next bar of four, or every 2 or 4 bars. The steps are counted from `Sync 1`, so a launch on every 4 bars lands on the beginning of a phrase. The beat clock runs permanently, independent of active clips, pause and blackout. There is no selectable time signature yet. Tempo and grid are global session values and not undo steps. The phase itself is not stored.

Column buttons launch the eligible clips of an absolute column. Empty cells and [protected layers or clips](SHOW_PREPARATION.md#column-launch-protection) leave playing clips alone. The buttons scroll together with their tiles. Learned MIDI column targets address the respective absolute slot number. Completely empty columns cause no change.

## Pause clips together

In **VJ** mode, click **Pause clips** beside Readiness or press **Ctrl+Space** in the mixer. This works under **Lock edits**. The footer changes to **Resume** with the number of clips still paused together. Readiness also shows the hold.

- Pausing holds local clip clocks, including muted layers. It cancels queued launches, queued Go and Follow. A cue prepared without Go stays prepared. Autopilot waits while any clip remains in the group.
- Press again to resume only that group. Clips already paused by hand stay paused. Stopping, retriggering or toggling a layer separately releases it from the group. A manual launch still takes priority.
- The beat clock, time-based effects, transitions, live inputs and shared node timelines can keep moving. This is a transport control. It does not freeze the final output. Independent Presentation feeds keep their own controls.
- Group membership lasts for this playback only. It never enters Undo, saved sets or deployment. Fields, menus, lists and the Media grid keep their own keys.

## Tempo from a MIDI clock

Fluxelier can follow the tempo of a DJ program, a drum machine or a sequencer. Choose the sending device under **MIDI → Tempo from MIDI clock**. The setting is off by default and belongs to the computer, not to the set.

- While the clock runs, the beat display shows **MIDI** and the BPM field and **Tap** are locked. Learned MIDI controls for tempo and Tap have no effect either.
- If the sender transmits **Start**, **Continue** or a song position, beat 1 follows the sender. If it only transmits the clock, press **Sync 1** on the first beat. This position is then kept.
- **Sync 1** also works while the sender sets the position, for example to correct a constant offset. The next Start from the sender applies again.
- When the clock stops, the last tempo continues and manual control returns. When it comes back, Fluxelier follows it again.

Programs on the same computer need a virtual MIDI cable, for example loopMIDI. Windows usually lets only one program open a MIDI input at a time.

The tempo is averaged over about two seconds and shown in steps of 0.1 BPM. A jump in tempo is recognized within about one beat. Clips with **Set tempo**, beat effects and the launch grid follow the same clock. Fluxelier does not send a MIDI clock.

## Tempo from the music

Without a MIDI clock, Fluxelier can detect tempo and beat in a sound input. Choose the input in the **Audio** tab and switch on **Tempo from this sound**. The controls are locked in the same way as with a MIDI clock, and **Sync 1** sets the first beat of the bar. Only one of the two sources can be active. [Sound input](AUDIO.md#tempo-from-the-music)

## State contract

- `Core/MidiClockFollower.cs` receives pulses on the driver's thread and fits a line through the last 48 to 240 of them. Three pulses in a row outside the expected range start a new measurement. A gap of more than 0.35 seconds, or six pulses at slow tempos, counts as signal loss.
- `MixerEngine.FollowClock` runs with the 16 ms timer of the control owner. It corrects a phase error of up to 0.2 beats in small steps, so beats do not run backwards. A larger error moves the beat at once and reschedules queued launches like **Sync 1**. Only the position within the bar of four is adopted. A source that knows the beat but not the bar, such as detected music, is only compared with the nearest beat.

- `Core/BeatClock.cs` measures monotonic time through an injectable `TimeProvider`. Tempo changes set a new anchor at the same phase; no wall clock time is used. Next beat/bar always means the next boundary, even for a request exactly on a boundary.
- `Core/PerformanceTransport.cs` holds at most one `QueuedLaunch` per layer: stable layer ID, clip ID and target beat. A later clip request only replaces this layer. A column with eligible targets replaces pending launches on participating rows and clears unprotected empty rows. Protected destinations retain their previous requests.
- Queueing changes neither ActiveSlot nor pause, the playback clock or PlaybackRevision. `ChangeKind.Transport` updates the matrix, display and MIDI LEDs but triggers no decoder synchronization and no unsaved mark. When a launch is actually executed, the existing playback path applies.
- `AdvanceTransport()` runs exclusively on the control owner. All due launches of one pass receive the same playback timestamp and exactly one playback event. A late call launches every due clip once; there are no multiple launches to catch up. Without queued launches, no plan snapshot is created per timer tick.
- `Desktop/Performance/TransportPanel.cs` calls the scheduler with a 16 ms DispatcherTimer and updates the small beat display. The whole matrix is not refreshed with every tick. UI and MIDI use the same core commands.
- Tempo changes keep the target beats. A change between beat and bar schedules waiting launches at the next new grid boundary; Immediate executes them together at once. Tap can reach a due boundary and release the launch.
- Stopping a layer deletes its queued launch immediately; Stop all deletes all of them. Cancel queued leaves running clips unchanged. Pause and blackout do not delete queued launches. A clip launch executed later starts from the beginning and lifts the layer pause.
- Structural changes check the waiting IDs before the UI is notified. Inserting, moving and undo within the same layer keep the reference. Deleting, removing the layer and moving to another layer discard it. Undo never restores discarded launch requests. Loading a session empties the plan and resets the phase.

## MIDI and persistence

`ControlAction` adds Tempo, TapTempo, LaunchColumn, CancelQueued and SyncBeat; existing numeric command values stay the same. An absolute BPM control maps 0–1 linearly to 30–300 BPM. Switch commands use the existing CC edge detection; Note-Off launches nothing. Your own mappings still take precedence over the APC profile.

APC LEDs optionally receive the same launch plan. Queued clips are temporarily shown in bright amber with the existing color/brightness message; PadColor is not changed. After the launch or a cancellation, the configured colors and the normal live status apply again. The physical LED appearance must be checked on the device.

Since schema 5, `TempoBpm`, `LaunchQuantization` and transport MIDI targets are stored. The current schema 6 adds optional MIDI value pickup and bank targets; versions 1–5 can still be read. Missing transport values become 120 BPM/Immediate. Existing resource IDs from schema 4 are kept. Invalid numbers, unknown grid values and columns outside the slot limit are rejected. The launch plan, beat phase and tap history are not serialized. Newly saved sessions need VideoMixer 0.10 or later.

MIDI BPM controls support the optional value pickup. A new Tap/UI tempo value requires another pickup on the next control input. Bank navigation can be assigned through MIDI learn and keeps all waiting launches. Details: [MIDI_CONTROL.md](MIDI_CONTROL.md).

## Tests and limits

`MidiClockTests` sends synthetic pulses with up to 2 ms of jitter at 60 to 299 BPM and checks tempo, phase over five minutes, tempo jumps, Start, Stop, Continue, song position, signal loss and queued launches. The GPU/UI suite sends a clock through the handler of the MIDI driver. Real MIDI devices were not tested.

`TransportTests` uses a manual monotonic clock for boundary times, tempo/tap/sync, late tick behavior, columns across 16 core layers, stop/cancel, move/undo, schema migration and MIDI. A real FFmpeg decoder check confirms that queueing and cancelling keep the running instance and that only the release replaces the decoder.

The GPU/UI test operates the real controls and checks waiting marks, unchanged paused pixels, bank columns, release by the DispatcherTimer, both GPU outputs, stop, session round trip and the layout at 1100 × 720. Check images: `artifacts/transport-queued.png` and `artifacts/transport-compact.png`.

The launch grid quantizes the launch commands. With ordinary file launches, FFmpeg then delivers the first image asynchronously. Under load, the UI timer can release the launch later. In the development build, video and GIF loops with **Set tempo** also use the session BPM for the duration of every pass. Tempo changes keep the running loop phase. [Clip playback](CLIP_PLAYBACK.md) · [Beat effects](BEAT_EFFECTS.md)
