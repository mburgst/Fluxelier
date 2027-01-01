# Show · Fluxelier 0.32 / stage C

![Show window with A/B groups and the cue list](images/show.webp)

**Show** above the matrix opens A/B, layer routing, clip fades and a cue list. Desktop and node use the same core, media pool and renderer. No new dependency, no third-party transition shaders, no audio output.

## Cue rehearsal and changes at the end of a loop

**Rehearse…** opens a moving rehearsal for the ready cue. The preview plays local copies of the current clips from In and preloads the next cue in separate decoders. **Rehearse Go** performs the transition in the preview. The rehearsal and the live show have separate playback. The preview uses 360p, up to eight running layers and leaves out local camera inputs.

**Go after loop** holds the ready cue until the next boundary of a running video or GIF loop. The action requires a trimmed loop without a loop fade on a layer that the cue takes over. **Cancel** discards the start. Changes to the source or range, a manual launch and missing readiness end the reservation. The change is triggered in the next UI tick.

## Performance edit lock

When active, **Lock edits** above the matrix shows **Edits locked**. The switch protects the matrix, media library, effects, clip timing, cues, output profiles, set changes, MIDI mappings and undo/redo from changes. Enabling it ends MIDI learn and cancels running media jobs that would commit to the project. Media copies that have already been saved stay in the cache for later imports.

Launches, stop, pause, bank navigation, faders, macros, XY, recalling looks and cue Prepare/Go stay available, also through their existing MIDI mappings. Learned MIDI beat buttons can still be used for selected loops with **Set tempo**. F12 works in the main window, in Show and Perform and in the output windows. The switch applies to the running instance. After a restart, the set can be edited. Booth view dims the local preview independently of this.

## A/B and layers

**Enable A/B mixing** activates two named groups with stable IDs. Every layer can be assigned to **A**, **B** or **Outside**. The additional crossfader runs from A on the left to B on the right; **Learn A/B** uses the existing MIDI value pickup. The eight APC layer faders and the master fader keep their meaning. Macros, LFOs and selective looks can also address the A/B value; base value, effective value and manual takeover follow the Perform contract.

The layers within a group keep their order, opacity, clip/layer effects and blend modes. The chain of A or B then processes the complete group image. The crossfader mixes these two results linearly with premultiplied alpha. Outside layers then sit above the A/B image, again in their layer order. Master effects, master opacity and blackout act last. When A/B is switched off, the global layer order applies. Group assignments and effect chains stay stored.

An empty group endpoint is transparent, or black on the program output. The clips of both groups keep running even with the crossfader at 0/100.

### Editing group effects

Choose **Group A** or **Group B** in the inspector's **Effects** tab. Each group has its own chain with up to 16 stages and its own **Chain on** switch. Use the effect catalog or the presets as with a clip or layer chain. Learned MIDI mappings, macros and looks reference the IDs of the respective effect stages. Chain edits can be undone and preserve running playback.

Group effects apply in VJ mode while **Enable A/B mixing** is active. The renderer uses the existing A/B and effect targets for both groups. Time-based effects get their own bounded history per group and output context. Changes to group members or to their source or range reset the affected history. Bypass and blackout release it.

## Transitions

Open **Set → Transition** to choose how clips on the selected layer change. Use **Seconds** for duration. Playlists offer the same transitions per feed and per slide. A slide can also follow its feed.

Search by name, family or description. For example, type **lens** or filter to **Motion**. Use ↑ and ↓ to browse, Enter to choose or Esc to close. The A/B look picker offers the styles that can be scrubbed manually.

![Filtering the transition picker to Shapes](images/transition-picker.webp)

| Kind | Transitions |
| --- | --- |
| Basics | Cut, Dissolve, Dip, Random |
| Wipes | Soft wipe, Wipe up, Diagonal wipe, Chevron, Wave, Staircase, Zipper, Split, Closing frame |
| Shapes | Iris, Diamond, Corners, Cross, Star, Rings, Clock, Fan, Spiral |
| Patterns | Blinds, Bars, Checkerboard, Tiles, Halftone, Lattice, Weave, Rain |
| Texture | Grain, Clouds, Burn, Melt, Glitch |
| Color | Flash, Bright first, Color split, Monochrome, Negative |
| Distortion | Mosaic, Soft focus, Ripple, Swirl, Rush, Lens, Whip pan |
| Motion | Push, Push right, Push up, Push down, Slide over, Zoom, Inset, Fly in |

**Random** picks from the 53 transitions other than Cut and Random. The style belongs to the layer, so a clip that is launched later uses it as well. The movement transitions move the clips including their effects.

## Cut and fade when clips change

**Seconds** in the **Set** tab and **Fade · sec** in the Show window are the same value: 0 means a cut, positive values of up to ten seconds a transition. Launching a clip on an empty layer stays immediate. The existing launch grid determines the launch command; the fade duration is measured in seconds, independent of the BPM or of a source that is paused afterwards.

On a change, the previous clip and its decoder are kept during the fade. Its paused state and source time are carried over. The new clip starts normally at In. Both branches follow source → clip FX → layer FX → respective blend mode over the same unchanged background. Only these two results are blended with each other. Both endpoints are therefore correct even with different clip blends; the master chain runs once afterwards.

For video/image/GIF, the fade waits for the first new image. Until then, the old image or source stays visible. After a decoder error, this state persists within limits until the operator launches again or stops; there is no automatic jump back to another placement. Generators and shaders start their fade clock with the launch command. Shaders are only compiled in the respective GL context.

Another launch during a fade replaces the outgoing branch with the clip that was launched last. It does **not** take over the intermediate image that has already been mixed; with very fast repetitions, this can jump visibly. No chains of ever more outgoing decoders are created. Stop, removing or moving an involved placement to another layer, source/range changes, quality changes and project changes discard affected transitions. Undo does not start them again. A fade keeps the current layer/master values and blackout.

The existing Loop/OnceHold/OnceClear playback is preserved. Without loop crossfading, the next pass of a trimmed loop starts in its own FFmpeg process up to one second before the current pass ends, so the boundary usually passes without a visible pause. The media speed is not adapted to the BPM.

## Loop crossfade per clip

**Clip → Trim… → LOOP FADE · SEC** enables the crossfade for video or GIF. 0 is off; 0.1–5 seconds are allowed, at most half of the chosen range and only in loop mode. A known Out is required. With **To end of file**, Apply uses the duration read with ffprobe as an explicit Out point. If the duration cannot be read, enter Out manually. The value belongs to the placement, is copied along and is also kept in the excerpt collection editor; the source file stays unchanged.

During playback, the next pass is prepared at In in its own decoder and paused. From Out minus the fade duration, this head runs in parallel with the end of the current pass. The GPU mixes both source images with premultiplied alpha **before** clip/layer effects; these chains run once over the mixed image. Blend mode, A/B, master and blackout keep their order. The two existing source scratch targets are sufficient; in addition, each GL context only needs one head texture. After the fade, the same prepared decoder and frame object becomes active. There is no process restart at this successful loop boundary. New head decoders are prepared during the next pass; neither complete videos nor long frame sequences are buffered.

Pause holds both passes and the mix progress, which is determined by decoded frames. The repetition does not reset the layer's playback revision, effect clock or history. The overlap shortens the repetition period by the fade duration: a 10-second range with a 1-second fade gives about 9 seconds per repetition after the first pass. The existing 30 FPS decoding determines the temporal resolution.

The additional decoder slot stays bounded: **cue Prepare has priority over a loop head that is still paused.** While a cue preparation or clip fade occupies the slot, the clip continues normally without a loop crossfade, and its next pass is prepared as for any trimmed loop. Prepare does not interrupt a loop fade that is already running but reports that the slot is taken. Automatic follow actions wait for this slot until their deadline. Once it is free, a loop head is prepared again. **Show check & diagnostics** shows the current loop status.

Stop and project/source/range/quality changes remove the head. File version changes require launching the clip again. If a head decoder fails, the normal loop path stays active, the error is displayed, and only another launch or range change allows a new attempt. Decoding that is too slow can hold the last valid image; no real-time, 4K or scanout promise. A truncated or damaged file can end earlier despite a known Out; existing images are held or faded.

## Creating and playing cues

To begin with only the clips a column would launch, open [Review column](CLIP_MATRIX.md#review-a-column) and choose **Draft cue…**. This skips protected cells and leaves the new cue unsaved. **Use selected column** in the editor still includes all occupied cells, including protected ones.

1. Open **Edit cue**, enter a name and optionally a note for the operator. **New cue** in the Play tab begins a new draft; **Edit selected / Reload selected** reloads a saved cue and discards the previous field drafts.
2. Choose a clip for each desired layer. **Skip** leaves its running clip untouched. **Use live clips** takes over the current selection; **Use selected column** takes the column selected in the main window. Both actions only edit the draft.
3. Optionally choose a selective look. **Save cue** saves or updates the original cue as one undo step. At most 64 cues, each with one clip on up to eight different layers, names of up to 64 and notes of up to 512 characters.
4. In the **Play** tab, select a cue, press **Prepare** and check the readiness per layer. Unsaved field changes must be saved or reloaded first.
5. **Go** or the MIDI pad assigned with **Learn Go** releases the cue. Immediate starts at once; Beat/Bar waits for the existing grid. All affected clips are launched by one common playback event. The optional look is only applied at the actual start and only takes over its captured numeric values. As usual, a chosen macro value affects its bindings.

**Now** names the cue that was started last. Without a follow action, the next list entry is selected but not prepared or started automatically. Previous/Next only change the selection; ↑/↓ sort the list with undo. **Cancel** discards the preparation and the queued cue. Stop all and a project change do the same. A normal clip/column launch while a cue is queued cancels the entire cue. Stopping a layer also cancels the queued cue; the rest of the running show continues.

Cues use layer/clip IDs, not slot coordinates. Moves within the same layer stay valid. Clips that were deleted, replaced or moved to another layer, changed sources/ranges/quality, changed cue versions and removed look targets invalidate the preparation. A new failed Prepare request never leaves an older cue armed by mistake. Missing references stay visible in saved cues and are not replaced based on equal names.

Before the release and once more at the due grid point, **all** targets and the media readiness are checked. If there is an error, there is no partial start and no partial application of the look. Go is locked during a gesture recording. Normal launches already queued on the cue's layers are removed on release; independent other layers are not affected. Undoing cue configurations restores neither discarded starts nor preparations.

## Cue controls in the main window

In VJ mode, the cue controls are directly below **Program**, even at 1100 × 720. **Now** shows the cue that was started last. With **Next** you choose a saved cue. The selection also applies in **Show → Play**. In a set without cues, **New cue…** opens the editor for the first cue. Under **Lock edits**, **Open Show…** opens the playback view.

**Prepare** prepares the selected cue. The status next to **Next** shows the readiness and, for **Armed** or **Queued**, names the cue concerned. **Go** releases the selected cue as soon as it is prepared and ready. The start follows the launch grid. **Cancel** discards the cue preparation, a queued cue start or the automatic Follow. Running clips and independently queued clip launches are kept. **Blackout** and **F12** switch blackout on or off. The cue actions are also available with **Lock edits**.

**Clip timing** at the bottom right changes the selected video or GIF clip. **Speed ×** sets the manual speed. The buttons **4 beats** and **8 beats** switch a loop to the chosen length in the set tempo with one click. When you change between beat lengths, the clip continues from its current position in the excerpt. The active quick choice is highlighted. Set other lengths under **Beat length**. If the Out point is missing, Fluxelier reads the source duration. The change can be undone. If the clip is part of a prepared cue, that cue needs **Prepare** again. **Lock edits** locks the timing row. [Clip playback](CLIP_PLAYBACK.md#speed-and-beat-length)

Next to it, choose **MIDI Learn… → Learn 4 beats** or **Learn 8 beats** and press a pad or CC button. The button then acts on the loop that is currently selected. Even under **Lock edits**, the learned quick choice follows the selection of a loop with **Set tempo**. Playback continues at the current position. Learning and editing through the timing row are disabled while locked. [MIDI control](MIDI_CONTROL.md#quick-beat-selection)

## Visual cue browser

**Show → Play** shows the cue that was started last under **Now**, the current selection under **Next · Selected** and the saved sequence with notes. Below the list are the posters and the readiness of the layers of the chosen cue. Missing clips and sources appear in the detail view. **Go** in this window requires that the selected cue is also the prepared and ready cue. Another prepared cue stays visible as **Armed**. The existing MIDI command **Cue Go** still addresses the prepared cue.

**Prepare → Preview still** shows the composition as a still image before output mapping. It uses the held first images of the cue clips and, where available, the current images of the Skip layers that keep running. It takes into account the cue look, the effective controls at the time of opening, A/B, opacity, blend and spatial effects. The preview shows a hard cut without a transition, image history or program blackout. Missing current frames are indicated. Changing the selection or a preparation that has become invalid closes the still image.

The private preview copies at most eight small frames into memory. It opens no additional decoders or devices. It uses camera sources that are already running only through their existing image, writes no images to disk and resets neither cue nor playback time.

## Reviewing the next cue

In **Show → Cues → Play**, select a saved cue and choose **Review next cue…**. You can also use **Ctrl+K → Review next cue…** from the desk. Both work with **Lock edits** on, even before Prepare.

![Review button beside Edit selected in Show](images/show-review.webp)

The window follows **Next**. Each row shows the current slot and clip, the cue target and what Go would do. **Start** fills an idle layer. **Switch** replaces the current clip. **Restart** starts the current clip again. **Keep** leaves that layer alone, including its pause and any independent queued launch. **Targets only** hides those unchanged rows.

![Local cue review with a switch, restart, unchanged layer and muted target](images/cue-review.webp)

- The review flags missing placements, missing layers and sources that can start only in the matrix. A different armed or queued cue is named explicitly. **Prepare** still checks the selected cue and its media. Review never prepares or launches anything.
- On a targeted layer, Go clears a pending clip launch. An independent queued launch on an omitted layer can still change its picture. A look can change controls even on a layer whose clip stays in place.
- Visibility warnings reflect the current mute, solo, group controls and zero faders. Blackout and zero Master are shown separately. The review does not predict the final pixels after automation, effects, crossfading or output mapping.
- This is a local view of the saved cue. It refreshes while open, closes when the set changes and does not check remote node readiness. Use **Preview still** or **Rehearse…** to see a prepared cue.

## Automatic cue follow actions

In the **Edit cue** tab under **Automatic follow**: choose **Off** (default), **Next cue** or **Jump to cue**, set the wait and **Seconds / Beats** and save with **Save cue**. Until then, the entire definition remains a draft; it is applied as one undo step. Names, notes, clips, look and follow action belong to the same cue.

A sequence is only activated by the actual start of its originating cue, so with a quantized Go only at the grid point. Next then resolves the following list entry to a fixed cue ID; later reordering does not change this target cue. Jump stores the fixed ID. Next ends at the end of the list; missing targets stay visible and stop the sequence. A deliberate jump to the same cue is possible. Smallest wait: 0.1 seconds or 0.25 beats, at most 86,400 seconds / 65,536 beats.

The target cue is prepared automatically as soon as its layers no longer have a running transition. Only at the deadline are all placements, sources, ranges, quality, cue/look identities and media readiness checked again. The look is applied together with the actual start. The Follow deadline is **not quantized to the launch grid again**. Beats follow the session BPM; seconds stay independent. Sync 1 cancels a running beat Follow. The display **AUTO → target · remaining time** shows the target that is actually reserved, regardless of the cue selected for editing.

If the target cue is not ready at its deadline, the entire sequence is cancelled and the cause is displayed; there is no late automatic start. A delayed owner tick can trigger a cue that is already ready once, but never catches up on several missed cues. The next Follow counts anew from this actual start. Shader readiness keeps the restriction described below: an existing file, no early GPU compilation.

Since 0.36, **Cancel queued** also discards a manually prepared cue including a node time based on it. **Cancel**, **Cancel queued**, Stop, a manual clip/column launch, a manual pause, a new manual Prepare and a project change end the running sequence. Source/cue/look targets that have become invalid and gesture recordings stop it as well. In contrast, a natural OnceClear end is not a manual stop. Undo restores definitions but does not start a discarded sequence. Loading and recovery begin without running countdown/Prepare states. This version has no random targets, end-of-file triggers, repetition counters or remote Follow commands.

## Media budget and readiness

Prepare uses its own decoders and changes neither running decoders nor playheads or the session history. A video/GIF decoder reads the first image at In and holds it paused. Go takes over exactly this decoder and frame object without starting another process. Its native pipe can already contain further decoded bytes; this is not a promise of frame-accurate starts or scanout.

Per layer, there is at most **one active and one additional** decoder. The additional slot is either prepared as a cue, outgoing or taken by a loop head. During a fade, this layer cannot be prepared again. For the eight desktop layers, this means at most eight active and eight additional sources. Images also use this media path. Recently cancelled sources are ended; new native processes wait for the cleanup in progress. From 16 sources still being cleaned up, no further decoder objects are created for the time being; the control timer then only takes over the latest desired state. A batch of cancellations can temporarily exceed this threshold but stays bounded by the existing sources. No preload pool that grows without limit.

A Prepare status binds the original project, layer/clip instance, ResourceId, source path, In/Out/mode, quality as well as file size/modification time. File versions are cache invalidation, not a cryptographic content check. Choose Prepare again after changes. Finished first frames do not prove that the file can be decoded completely.

Generators need no FFmpeg decoder. For shaders, the explicitly labeled status only means that a local source exists; shader/channel validation and the actual GPU compilation take place in the output path. Prepare does not promise GPU readiness here. No media are downloaded, converted or distributed to nodes automatically.

For fades/A/B, the renderer needs three additional RGBA8 targets at the respective output size. They are created per GL context, reused serially between layers, replaced when the size changes and released when inactive. Source, composition and Bloom targets stay separate; the handles are discarded after a context loss. During a fade, two clip/layer chains are needed, which can increase the render load.

## Storage and limits

Schema **24** adds the two group effect chains including bypass. Older sets get two empty, enabled effect chains with the existing group IDs, names and layer assignments. Before schema 12, A/B is off, all layers are Outside, the fade is a cut and the cue list is empty. Before schema 13, loop fade and Follow are off. The development build reads sessions 1–52 and packages 6–52. Newly saved sets and packages need a build with schema 52 support, also on nodes. Effect presets with custom blends use format 3. Node protocol 1 still applies.

Preparation, outgoing sources, due cue starts, loop heads, Follow countdowns and Now/Next are runtime state. Loading, recovery and portable packages start none of this automatically. The new interface uses the shared owner, history and MIDI pickup; regular tests work without physical controllers and without a real LAN.

Stage D adds [media deployment](NODE_DEPLOYMENT.md) from 0.34 and [jointly prepared node cues](NODE_CUES.md) from 0.35. Their Go starts immediately instead of on the local grid; existing follow actions continue locally afterwards. From 0.36, [Timed Go](NODE_TIMING.md) adds monotonic clock measurement and common future node start times. Remote A/B control and frame lock remain open. Eight synthetic 360p sources and two GL surfaces are functional tests, not a promise for eight real 4K videos.
