# Sound input: levels, tempo and recorded sound

The **Audio** tab of the inspector listens to one sound input. It can move macros, set the tempo and add sound to recordings. The input runs in the background, so you can work in any other tab or window. Fluxelier never plays sound.

![Routed macro inputs in the Audio tab](images/audio.webp)

The example uses a generated test signal. The fixture device is deliberately absent. No microphone or system output was opened.

## Choosing an input

| Entry | What it hears |
| --- | --- |
| **Off** | Nothing. This is the default. |
| **System sound** | Everything the computer plays through its current default output, for example a DJ program. It follows a change of the default output. |
| **Output · …** | Everything that is played through this output |
| All others | Microphones and line inputs, for example the record output of a mixer on a sound card |

The pinned meter shows the peak before sensitivity and smoothing, in dB relative to digital full scale (dBFS). The reading turns amber near 0 dBFS. The line below shows the connection state.

- **Listening**: sound arrives.
- **Connected · silent**: the device is open, but nothing is playing.
- **Waiting for …**: the device is missing. Fluxelier opens it again as soon as it is back.
- Windows can block microphones and line inputs. The message then names the Windows setting. System sound does not need this permission.

The choice belongs to the computer, not to the set. An input that was in use when Fluxelier was closed is opened again at the next start. Render nodes started with node options do not open it.

## Levels on macros

Pick a macro beside a meter, then choose the targets under **Macro targets…** ([Perform](PERFORMANCE_CONTROLS.md)). For example, assign **Kick** to one macro for a layer's opacity and **Air** to another for highlight intensity. Choose **Onset** for a short response to new attacks even before tempo detection locks.

| View | Inputs |
| --- | --- |
| **Main** | Bass, Mids, Highs, overall Level and Onset |
| **Detail** | Sub, Kick, Low mids, Voice, High mids, Presence and Air |
| **Routed** | All assigned inputs from both views. The count shows how many are linked. Choose **No macro** to remove a link. |

All assignments stay active when you switch views. If several inputs drive one macro, the strongest wins. **Drive macros** lets you bypass all these links at once while retaining assignments, audio tempo, recording and direct sound drivers. This switch resets on application restart.

The assignments belong to this computer and use the eight macro positions in the current set. The earlier Bass, Mids and Highs assignments keep their positions. The nine additional inputs start unassigned. For an Onset-driven parameter, use a macro. The set's direct sound drivers retain their existing eleven choices.

- Each band is compared with its own loudest recent moment. A quiet input and the naturally weak highs therefore use the whole range as well. After a loud passage, the comparison value falls over about half a minute.
- **Attack** and **Release** set how fast a value rises and falls. **Sensitivity** scales all bands.
- The levels replace the value of the macro while the input runs. The stored value in the set and the undo history stay unchanged, and the stored value returns when the input is switched off.
- A playing gesture loop has priority on its macro. A parameter that you move by hand stays manual until **Resume driver**, as with every other driver.
- The levels act on this computer. They are not sent to render nodes.

## Tempo from the music

**Tempo from this sound** detects BPM and beat. With a clear rhythm this takes about five to ten seconds. The beat display then shows **Audio**, and the BPM field and **Tap** are locked. Clips with **Set tempo**, beat effects, LFOs in beats and the launch grid follow.

- The detection knows the beat, but not the first beat of the bar. Press **Sync 1** on it once. The position is then kept. This also corrects a beat that was detected between the real beats.
- **½ ×** and **2 ×** correct a tempo that is counted twice or half as fast. This happens with drum and bass, for example, which is often counted at 87 instead of 174 BPM.
- Without a clear beat, the last tempo continues and after about six seconds manual control returns. When the beat comes back, Fluxelier follows it again.
- The range is 60 to 200 BPM. Speech, noise and music without a steady beat are not followed.
- If a DJ program sends a [MIDI clock](TRANSPORT.md#tempo-from-a-midi-clock), prefer it. It is exact and also knows the bar. Only one of the two sources is active at a time.

## Sound in recordings

In MP4 mode, enable **Sound in recordings** or **••• → Record sound** to include stereo AAC. ProRes 422 MOV is video only. Switching back to MP4 restores the sound preference. The setting is off by default, because a microphone also records conversations. The tooltip of **● Rec** says whether and which sound is recorded. [Recording](RECORDING.md)

## Implementation

- `Desktop/Inputs/AudioInputCapture.cs` opens a Windows endpoint through WASAPI in shared mode, for outputs in loopback mode. Windows converts to 48 kHz stereo. One thread reads the blocks with the time stamps of the device and hands them on. After an error it tries again every half second.
- `Media/AudioAnalysis.cs` measures the bands about 47 times per second with half-overlapping windows. `Media/AudioBeatTracker.cs` compares the spectrum of consecutive blocks 100 times per second, searches the resulting attacks for their period and keeps the phase of the beat. Both work on the time axis of the computer, so a delayed block does not shift the beat.
- **Onset** reuses the seven adjacent ranges of that FFT. It takes the strongest rise between successive windows before automatic gain, with a threshold for small fluctuations and quiet background noise. The peak covers two updates (about 43 ms) before the normal Attack and Release controls. The bands are approximate spectral ranges. Voice and Kick refer to frequencies, without isolating instruments or speech.
- `Desktop/Inputs/AudioPanel.cs` contains the tab and reads the results with the 16 ms timer of the control owner. `MixerEngine.SetMacroInputs` replaces macro values only in the sampled performance frame. `MixerEngine.FollowClock` applies the tempo like that of a MIDI clock.
- `Media/RecordingSound.cs` keeps the last four seconds on the time axis of the computer. The recorder reads from it half a second behind the picture. Gaps become silence, and small differences between the clocks of the device and the computer are corrected sample by sample.

## Tests and limits

`AudioBeatTests` checks computed rhythms, a change of song, breaks, steady tones, noise and silence. `AudioAnalysisTests` and `RecordingSoundTests` cover band separation, onset above a held tone, peak timing, local assignments, gaps and clock differences. The GPU/UI suite feeds computed music through the entry point of the device thread and checks tempo, beat, the compact spectrum display, routing across views, bypass and a recording in which picture and sound change at the same moment.

The device path was tested once on Windows with a virtual sound card, see [Test status](VALIDATION.md). Real sound cards, microphones and mixers were not tested. Exclusive mode, ASIO and single channels of a multichannel interface are not available.
