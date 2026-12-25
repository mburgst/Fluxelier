# Visual excerpt editor · from Fluxelier 0.25

Since 0.27, **Create excerpts…** uses the same source preview to collect several new clip placements. The original range editor still edits exactly one clip. [Creating several excerpts](CLIP_EXCERPTS.md).

**Clip → Trim…** opens an independent source preview for videos and GIFs, including YouTube videos that have already been imported locally. It helps to find several sections of the same file. The running output stays unchanged.

From version 0.55.1, the preview and timeline are to the left of the trim and playback settings. In narrow windows, the settings are below. Keyboard focus scrolls the chosen field into view. **Cancel** and **Apply to clip** stay visible at the bottom.

## Choosing an excerpt

1. The preview starts at the existing In point. The timeline searches the **entire source file**, even outside the previous clip excerpt. Gold marks the chosen range. The white line shows the preview position.
2. Move the slider, use the steps **±0.1 s / ±1 s**, or enter a timecode or seconds under **Source position** and press **Go** or Enter.
3. **Set In here** and **Set Out here** take the respective position into the draft. The normal In/Out fields can still be edited directly. **Go to In** shows the beginning; **Before Out** jumps to about one source frame before the end.
4. **To end of file** uses the end of the file; **Use whole video** resets the excerpt. The Out point stays exclusive. At the end-of-file marker, a position shortly before the end is therefore shown, not a nonexistent image after the end.
5. Choose loop or one of the two one-shot modes. Under **Timing**, set the manual speed or, for a loop, **Set tempo**. **Apply to clip** applies range, mode and timing together as one undo step. **Cancel**, Escape or closing the window discards the draft.

The preview shows the **source image without clip/layer/master effects**. The displayed timecode is the requested seek position, not an exact frame timestamp that was read out. The dialog plays no video and has no audio output. When you move quickly, the previous image is dimmed while loading; the status names the new seek position. After an error, the old image is removed.

The timeline only shows and moves the source preview. Apply takes over the settings of the selected clip. A changed In/Out range restarts playback at the In point. Changes to the speed or beat length within the respective timing mode continue at the current playback position. Pause is kept. [Playback and beat length](CLIP_PLAYBACK.md)

## Errors and changes while editing

Ranges that are invalid or outside a known source duration disable Apply. Without a readable duration, manual editing stays possible; the timeline and position buttons stay disabled. An error in the still preview does not prevent valid manual input. Neither the duration query nor the preview downloads tools.

There is at most one range editor in the main interface. If another session is loaded meanwhile, the clip is replaced/moved, its source changes or its range is edited elsewhere, the old draft is not written over it. Clip IDs that stayed the same in a newly loaded session are not sufficient permission to apply.

## Resources and limits

- The existing, separately installed FFmpeg/ffprobe, no new dependencies. Local file/pipe protocols, no URLs, cookies, network downloads or temporary preview files.
- Single images with at most **512 × 288 RGBA**, aspect ratio preserved. Requests in quick succession are combined for 140 ms. At most one decoder works per editor, including cancellation/process cleanup.
- The eight most recently used images in memory, at most 4.5 MiB of RGBA pixel data. This is not a limit for the entire FFmpeg process. The cache belongs only to the open dialog; reopen the dialog after external changes to the source file.
- The latest position wins. Late or cancelled results are neither shown nor cached. Closing cancels the query/decoding, empties the cache and bitmap and waits for the cleanup asynchronously. A single decoding attempt has a time limit of eight seconds.
- To avoid seek errors at GOP/B-frame boundaries, the search starts up to one second before the position and the lead-in is discarded during decoding. The method has been tested with original FFV1, MPEG-4/B-frame and GIF files; it is **no promise of frame or subframe precision** for arbitrary VFR/codec files. Long sources or those that are hard to decode can respond slowly or reach the time limit.
- This is preview scrubbing in the editor. Live scratching, timeline zoom and seamless trimmed loops remain separate extensions.

The timeline position, preview images and cache are runtime state. From schema 21, speed and beat length belong to the clip placement.
