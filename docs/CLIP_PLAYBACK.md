# Video excerpts and playback

Since 0.32: **LOOP FADE · SEC** in the trim editor crossfades a prepared next pass with the end of the current range. 0 is off, 0.1–5 seconds are possible, up to half of the range length. To end of file is resolved to a measured explicit Out for this. The additional decoder slot is shared with cue Prepare and clip fades; while it is taken, the normal loop runs. Details on the period length, pause, errors and budget: [Show / loop crossfade](SHOW_PLAYBACK.md).

Several clip placements may use the same video file. The media library still holds one shared resource; **every placement has its own In/Out points, playback mode, effects and blend modes**. No new video file is created. This also works with YouTube videos that have already been imported locally and with GIF files.

## Usage

Since 0.25, the same editor offers an independent source image preview, a timeline, timecode search and **Set In/Out here**. Details: [visual excerpt editor](CLIP_TIMELINE.md). The following time fields and playback modes remain.

1. Import a video or place it from the media library. For further sections, place the clip again with Copy/Paste or use the same resource once more. Inserting goes to the right within the chosen layer; at most 64 clips, no overflow into other layers.
2. Select the clip and open **Trim…** in the clip inspector. The same command is in the **•••** menu in the clip header.
3. Enter **In** and **Out**: seconds (`72.5` or `72,5`), `mm:ss` or `hh:mm:ss.mmm`. In is inclusive, Out is exclusive. **To end of file** uses the actual end of the file. **Use whole video** resets the boundaries.
4. **Loop** repeats the excerpt. **One-shot · hold last frame** holds the last image after one pass. **One-shot · clear layer** removes the running source after the end; the layers below become visible. Other layers stay untouched.
5. **Apply to clip** applies the settings together. A changed In/Out range or a change between **Manual speed** and **Set tempo** restarts playback at the In point. Changing the speed or beat length within the respective mode continues at the current playback position. The paused state is kept. **Cancel** discards the input.

Example: the same demoscene film is in the grid three times. Clip A plays `00:10–00:25` as a loop, clip B `01:40–02:05` as a one-shot with a held image and clip C `04:00–04:08` as a one-shot that clears the layer afterwards. Changes to B change neither A/C nor the source file.

When the editor opens, the duration is read with the separately installed ffprobe. Boundaries known to be invalid are rejected before they are applied. Without a readable duration, manual input is possible; an empty or invalid media range reports an error during decoding. There is no silent fallback to the whole video. Maximum time value: 168 hours.

Tile and clip preview images come from the respective excerpt. The library preview remains a preview of the unchanged resource. The clip header shows a clip that has finished and is being held as **ENDED**; **Retrigger** starts again at the In point. The last video image stays, time-dependent effect chains may continue.

## Speed and beat length

In the VJ main window, **Clip timing** changes these values directly for the selected placement. In the **Trim…** dialog, you can edit the values together with the In/Out points. [Clip timing and cues in the main window](SHOW_PLAYBACK.md#cue-controls-in-the-main-window)

- In the development build, **Manual speed** controls the playback of videos and GIFs per placement with **Speed ×** between 0.25× and 4×. The control affects loops and one-shots. **Apply to clip** and undoing a pure speed change keep the running decoder and frame object.
- **Set tempo** fits a VJ loop to a **Loop length · beats** of 1 to 128. At 120 BPM, a three-second excerpt runs over four beats in two seconds (1.5×) or over eight beats in four seconds (0.75×). **To end of file** uses the measured source duration as Out for this. If the duration is missing, Out can be entered directly.
- The beat loop follows the set tempo live. With a new beat length or a BPM change, the position in the excerpt is kept. If you change from eight to four beats halfway through, the remaining section takes two beats. The decoder and a prepared loop head stay active during the change. Pause holds the position. The chosen launch grid applies to the clip launch. From then on, the clip has its own pass counter.
- **Set tempo** uses a cut at the loop boundary. The next pass is prepared as early as possible in the existing additional decoder slot. If the slot is taken or images are late, the decoder holds the last image if necessary and catches up to the current phase. If a UI update is late, the current period applies. Whether every source image can be shown depends on the tempo, codec and hardware.
- In **Presentation**, a video plays once per slide at its manual speed. With **Clip end**, the change follows the actual end. In VJ sets, **Set tempo** is also available with prepared local cues and ordinary timed node cues. **Shared media time** requires clips with manual speed.

## Persistence and runtime

**Cue points…** in the clip menu stores up to 16 source times per video or GIF placement. Choose **Edit times…** in the inspector to enter seconds or a time such as `00:01:02.500`. Save all edits together. One Undo restores the previous times. Compact controls let you switch between pads **1–8** and **9–16**.

![Editing the 16 source times of one clip](images/clip-cue-points.webp)

**Jump** seeks to the stored time in the running clip. The action keeps the paused state and uses the existing decoder and its frame object. The following loop starts at the stored In again. The jump is available in VJ mode for a running clip without an active fade or shared node media time. Clip boundaries and timing are kept. A trim outside stored cue points removes the affected points in the same undo step.

In **Trim… → Direction**, **Reverse** plays a known range backwards. **Ping-pong** alternates between forwards and backwards at the ends of the loop. Both work with manual speed and the same decoder. Reverse playback buffers short sections. Depending on the media, delays can occur at section boundaries.

**Beat Looper…** repeats a part of the selected running beat loop over one, two or four beats. **Leave looper** returns to the phase of the full loop, which keeps running. The temporary loop applies to the current playback. Enabling and releasing it moves the existing FFmpeg process to the respective source position.

**Clip keyframes…** stores up to eight curves for the strength of a clip effect, named numeric controls such as position or zoom, and the manual playback speed. Each curve can have two to eight points with linear or smooth interpolation. For video and GIF, enter source times within an explicit In/Out range. For generators, images and shaders, the seconds since the start count. The speed curve applies in manual mode. An active macro or LFO driver takes precedence on the respective effect control.

In **Media → This set**, right-click selected videos and open **Playback copy**. Generate small, Hap or Hap Q copies, or choose an existing file for a single video. Check that it contains the same cut. Fluxelier compares duration, frame rate and aspect ratio. Assignments take effect at the next launch.

Automatically fitted clips can use valid copies at up to 1080p. At **4K · source detail**, only generated copies marked full-size qualify. Clips with explicit framing always read the original. Keep both files accessible, including originals on network shares. If either file is missing or changed, Fluxelier tries the original. Portable packages contain the original and omit the local copy. [Playback copies and storage](MEDIA_LIBRARY.md#playback-copies)

Since 0.27, **Create excerpts…** collects several named ranges including their playback mode in a list, where they can be edited and inserted together to the right of the original clip. One undo step, a shared source file, independent clips/effect IDs; the original clip is not restarted. [Collection editor](CLIP_EXCERPTS.md).

Since session schema **8**, `ClipPlayback` is stored per clip. Schema **13** added the loop fade. Schema **21** stores the manual speed and the optional beat length. Schema **22** adds cue points, playback direction, keyframe curves and local proxy assignments. Schema 28 adds placing file media at their original size. Schema 29 adds visual camera moves, schema 30 their loop mode and schema 31 the option **Ease in/out**. Schema 32 adds separate acceleration and braking times, schema 33 the two hold times for ping-pong. Schema 34 stores the optional return duration and schema 35 the separate acceleration and braking times of the return. Schema 36 adds a separate return path with an optional sine movement. In older moves, the camera follows the outward path on the way back. Schema 37 stores the waypoints per direction. Schema 38 adds smooth curves per direction. Schema 39 stores the smoothing strength for both directions. Schema 40 adds individual strengths for single waypoints per direction. Schema 41 stores separate strengths for approach and departure. Schema 42 adds the direction of both grips per waypoint and direction of travel. Schema 43 stores the optional coupling of the angles. Schema 44 adds the coupling to equal grip length. Schema 45 stores the length ratio for proportionally coupled grips. Schema 47 adds cue points five through eight and distinguishes full-size playback copies. Schema 48 expands the cue points to 16. The development build reads sessions 1–51 and packages 6–51. Before schema 21, 1× without a beat length applies. Before schema 8, video and GIF clips get the complete source range as a loop. Newly saved files and receiving nodes need a build that supports the stored schema. **Save session as** can preserve the older original. A `.mixpack` contains the complete shared source file.

Editing marks the session as changed and has undo/redo. The existing save/exit dialog remains responsible. Range changes keep the clip, layer, decoder and frame object identity. On the FFmpeg path, the native process restarts to seek. Compatible Hap playback can read individual frames directly. Undo changes no unrelated live faders and does not start stopped clips again. The natural end of a one-shot creates neither edit history nor a new unsaved mark. Queued launches for the next clip are kept; late decoder completions cannot stop a clip that has been started anew.

The media pool is only queried by the control owner. Decoder threads change neither the engine nor GL. `OnceClear` is confirmed with stable layer/clip IDs and the current playback revision. Both output surfaces use the same decoded frames.

## Limits of this version

- Standard FFmpeg playback targets 30 FPS. Direct Hap playback uses the movie's frame rate. Actual throughput depends on the drive and hardware. Timing controls offer no guarantee of subframe precision or frame-accurate external synchronization. Reverse and ping-pong need a known range.
- Complete manual loops use the continuous decoder path. Trimmed manual loops seek anew for every pass and prepare it before the current one ends. After a successful blend boundary, the prepared loop crossfade takes over the next decoder directly.
- One active clip per layer has one decoder; since 0.31/0.32, one additional decoder for cue Prepare, a clip fade or a loop head can be added. Several simultaneous excerpts of the same video share the file but not a decoder instance. No proof for several high-resolution films or long-term operation.
- A one-shot source ends with the video range; generators, images and shaders get no artificial video duration. Audio stays disabled.

The FFmpeg path uses accurate seeking during decoding. Time and filter boundaries limit the section. See [FFmpeg: input/output options `-ss` and `-t`](https://ffmpeg.org/ffmpeg.html#Main-options).

Since 0.25, live decoders, tile posters and the timeline share one seek plan: up to one second of lead-in, then a presentation time trim with an exclusive Out and normalized timestamps before scaling and frame rate adaptation. This corrects observed jumps into the following scene for very short B-frame excerpts directly before a cut. The lead-in can increase the seek effort; the limits mentioned for seamless loops and arbitrary codecs remain.

A loop that needs a new FFmpeg process per pass starts it up to one second before the boundary. This applies to trimmed, reversed and ping-pong loops without a crossfade. In [measurements](PERFORMANCE_BENCHMARK.md#trimmed-loops-with-a-prepared-pass), the pause at the boundary disappeared. If the clip has no Out point, the first boundary can still pause briefly, because the length is not known yet. A source that decodes slowly or a computer under full load can also still hold the last image.
