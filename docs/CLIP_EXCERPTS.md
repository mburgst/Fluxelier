# Multiple excerpts and scene detection · Fluxelier 0.44

**Clip → Excerpts…** or **••• → Create excerpts…** opens a collection editor for videos and GIFs. This also applies to locally imported YouTube videos. You can prepare several scenes of a demoscene production as separate clips, for example, without importing or cutting the file several times.

## Suggesting scenes automatically

1. Choose **Detect scenes** in the excerpt editor. Fluxelier checks the entire local source, including the areas before and after the In/Out of the original clip. **Scene options…** sets the sensitivity and minimum length. The default minimum length is one second. **Exclude dissolves from loops** is enabled by default. If you are only looking for hard cuts, you can switch the option off.
2. After the scan, select a row. The names of the suggestions start with the scene number, which stays visible in the matrix even when source titles are shortened. The preview on the left shows the source image at the In point. **Go to In**, **Before Out** and the timeline help to check the edges. Time and playback mode can be changed. **Update excerpt** stores the changes in the draft. **Merge next** joins two adjacent entries.
3. The checkboxes determine which drafts **Insert excerpts** inserts together. If a block of results does not fit into the available area, this block starts without check marks. Repeated scans add new time ranges. Identical In/Out pairs that already exist are skipped.

For a detected dissolve, the suggestion for the outgoing subject ends before the transition. The suggestion for the following subject starts after the transition. With several detected subjects, the scan can also exclude a fade from or to black at the beginning or end. The safety margin can leave out additional frames at the edge of a scene. Stable sections below the chosen minimum length are left out. A visible gap remains between such suggestions in their In/Out times. **Merge next** requires adjacent ranges.

The scan processes local image data with one FFmpeg decoder. `scdet` checks hard cuts at up to 320 × 180 pixels. The dissolve detection compares RGB images of 32 × 18 pixels at 8 Hz across several time distances. It considers movement before and after a change as well as the mix of both subjects in the middle. Time limit ten minutes, at most 256 suggestions. A cancellation discards the scan result. The source preview is released for the scan and becomes available again afterwards. [FFmpeg scene detection](https://ffmpeg.org/ffmpeg-filters.html#scdet)

The direct YouTube import supports up to 61 minutes. After the import, the local copy can be analyzed like any other video file, provided the scan stays within the time budget. [YouTube import](YOUTUBE_IMPORT.md)

For an unchanged YouTube import, **Use YouTube chapters** adopts the chapter times and titles as editable In/Out suggestions. These times come from the provider and can lie in the middle of a dissolve. If the chapters are already stored in the local import description, the editor works offline. For older imports, the button can explicitly retrieve the metadata again. The video file is reused. A single, unchanged whole-video suggestion from an image scan without matches is replaced by the chapters. Your own drafts are kept.

## Importing CSV markers

**Import CSV…** appends the ranges of a local UTF-8 file to the draft in file order. The header row needs `In` and `Out`. `Name` is optional. The column order and upper/lower case do not matter. The times refer to the entire source file and are rounded to milliseconds. Enter seconds or `hh:mm:ss.mmm`. With a semicolon as the column separator, you can use decimal commas.

```csv
Name,In,Out
Opening,0.250,00:00:04.500
"Main, part 1",4.500,12.750
```

Select an entry to check the source image and the range. Name, In/Out and playback can be stored in the draft with **Update excerpt**. The check marks determine which ranges **Insert excerpts** inserts together as one undo step. If the new block does not fit into the layer, it starts without check marks.

The import requires a known source duration. Every row needs a valid range within the duration. For an invalid data row, the editor names the first error and keeps the previous list. Up to 256 KiB are permitted per file. The shared draft holds up to 256 ranges.

## Usage

1. Select the original clip and open **Create excerpts…**. The familiar source image preview, the entire source timeline and the In/Out and playback fields are on the left. The running output stays unchanged.
2. Define a range with **Set In here / Set Out here** or the time fields. Choose **Loop**, **One-shot · hold** or **One-shot · clear**, enter a name on the right and press **Add excerpt**. The list receives an independent draft; the session is still unchanged.
3. Collect further ranges. Every entry shows the name, time range and playback mode. Overlapping or repeated ranges are explicitly allowed. The editor continues numbering automatically suggested names; these can be changed.
4. Select a list entry to view and edit it on the left. **Update excerpt** applies changes to this entry. As long as fields have been changed, the editor prevents you from accidentally switching to another entry or inserting the old list. **Discard edits** restores the previous state of the fields. **New range** ends the selection of an unchanged entry and prepares an additional excerpt.
5. **↑ / ↓** change the insertion order; **Remove** only removes the chosen draft. The session and source file stay untouched.
6. **Insert excerpts** inserts the marked entries to the right of the original clip in its layer. Occupied slots move to the right. One common undo step removes the new placements again. Redo keeps their IDs. **Cancel**, Escape or closing the window discards the list and cancels the source preview and scan.

The original clip is not trimmed, renamed, stopped or restarted when inserting. The new clips are selected but not played automatically. The original clip and all excerpts refer to the same media resource. The files are neither duplicated nor cut. Save/exit treat the inserted clips like any other session change.

## Capacity, source and effects

The editor shows the capacity actually available **to the right of the original clip**. Free slots to its left do not help if slot 64 is already occupied on the right. At most 64 clips per layer; there is no overflow into other layers. If there is not enough room or the target is invalid, the entire batch is rejected. Empty slots can be filled according to the existing matrix behavior; banks of eight are added automatically when needed.

New clips get their own clip and effect IDs. The blend mode, pad color, effect chain including bypass and named values as well as origin and attribution are copied independently when the editor opens. Later live effect changes do not alter this prepared look. MIDI mappings of the clip are not duplicated; existing mappings of neighboring clips that move still follow these clips. Shared layer and master effects then apply as usual.

The draft belongs to the original project, the original layer and the specific original clip instance. If the original clip moves within this layer, it is tracked by its identity: excerpts are inserted to the right of its current position. Loading another session, replacing/deleting the clip, moving it to another layer or relinking the source blocks the insertion. A new session with the same IDs is not sufficient. A change to the range of the original clip does not affect the ranges that were deliberately collected separately.

For scene detection and the CSV import, Fluxelier checks the size and modification time of the source file before and after loading the suggestions and before inserting. If the source changes, the insertion is blocked and the editor must be opened again.

## Limits

- The list exists until it is inserted or closed. Similar subjects, strong movement, flashes and plain fades in or out can lead to missing or additional suggestions. A clip with a matching subject at the In and Out points can still have a visible jump in motion when looping. Both points can be checked and edited in the source preview.
- Inclusive In and exclusive Out boundaries, the source time format and the duration check correspond to the [excerpt editor](CLIP_TIMELINE.md). Without a readable duration, manual input is possible; the decoder reports invalid media ranges later. Source images are no promise of frame accuracy.
- The preview cache and decoder belong to the dialog. Both ways into the editor share a lock until the preview cleanup has finished. No live seeking, no video export and no audio output.
- Stored excerpts are ordinary clip placements with `ClipPlayback`. A `.mixpack` contains the complete shared source file.

The tests use original color video fixtures and programmatic UI events. They check real source/live pixel values, preserved decoder/frame identity, drafts, reorder/update/discard/cancel, atomic capacity errors, outdated targets, session round trip and undo/redo. No claim about physical touch/controller operation or performance with several 4K sources.
