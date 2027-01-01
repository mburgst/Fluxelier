# Media library and import

Open **Media** in the top bar to browse alongside the matrix. Drag the divider to see more columns of thumbnails. Double-click the divider to return to the narrow view. Fluxelier remembers the width, the last folder and starred folders on this computer.

## Find a source

- **Files** shows folders first, then supported videos, images, GIFs, APNGs and shaders. Open the folder menu to choose a drive, a pinned location or another folder. The star pins or unpins the current folder. Drop a folder from Explorer here to browse it.
- **Generators** offers built-in visuals, text, color, blank and adjustment clips for VJ sets. Search by name or description, or narrow the list by type.
- **This set** lists reusable sources, including those you have yet to place. Drop files here or choose **Manage → Add files…** to collect them without filling the matrix. Dropping a regular matrix clip here selects its source and keeps the clip in place.

In **Files**, a search looks for all the words in a file or folder name, starting here and continuing into subfolders. The browser sorts numbered names naturally, so *Loop 2* precedes *Loop 10*. It skips hidden and system entries and avoids following folder links. It shows up to 4,000 entries and searches up to 4,000 folders. Narrow the search or open a subfolder if the count says **more than shown**.

In **This set**, enter part of a name or path. Each word can match either field, ignoring case. For example, `stage blue` can match a source named *Blue wash* in a folder named *Stage*. Combine the search with the drop-down beside it.

| Filter | Sources shown |
| --- | --- |
| **All** | All matching sources, with missing originals first. |
| **Missing** | Files Fluxelier could not find or reach at their original paths. A disconnected share can appear here. |
| **Unused** | Sources used by neither a matrix clip nor a [node patch](NODE_PATCHES.md) input. |
| **Copies** | Videos with an assigned playback copy. An assignment alone does not establish that the copy is available or playing. |

Searching and filtering **This set** reuse the latest background check. Press **F5** in the grid or search box to check the original files again, for instance after reconnecting a NAS. The missing-file count covers the whole set even when a search hides some results. In **Files**, **F5** rereads the current folder or search. A disconnected drive can take time to answer. The set check keeps one scan in progress and the latest pending request.

## Blank clips

Use **Add → Blank clip** or **Ctrl+K → Blank clip** to place a transparent source in the first free slot at or after the selected slot. Adding it leaves the current picture running. For a specific position, choose **Media → Generators → Tools** and drag **Blank** into the matrix.

![The Tools filter with a Blank clip selected](images/blank-clip.webp)

Try a background in the first layer and a title above it. Put **Blank** in the next column of the title layer. Leave the slot in the background layer empty. Trigger that column to remove the title while the background continues. A layer transition of zero gives an instant cut. Set a dissolve on the title layer for a fade.

- An empty slot leaves its layer alone on column launch. A Blank clip is a real placement that starts on the usual launch grid. You can rename it, include it in a cue or protect it from column launches.
- The checkerboard marks transparency on the tile. The unprocessed source draws nothing over the layers below. Clip and layer effects and matte blends can change that result.
- Launch the next clip to bring the layer back. Its opacity and mute controls stay where you left them. Use a matching build on every computer playing the set.

## Compare generators

Open **Media → Generators**. **Animated** shows all 28 moving visuals. **Backgrounds** finds the 16 full-frame designs. **Overlays** finds the 12 with transparent areas, marked **Alpha**. **New visuals** shows the seven motion designs below. **Stage** lists the six stage designs. **Gallery** lists the six earlier additions. **Titles** groups text, countdowns and lower thirds. **Tools** contains the color and adjustment clips. Try entering **flower alpha**, **stage beams** or **mountain** in the search field.

Select one or more generators and press the **star** to save favorites on this computer. The star fills when every selected source is a favorite. Press it again to remove those sources. Choose **Favorites** in the filter or use **Ctrl+K → Favorite generators** to recall them. Adding stars leaves the set and Undo history alone.

![Two starred generators in the Stage filter](images/generator-stage.webp)

1. Select two animated visuals with **Ctrl+click** and choose **Compare…**. You can also use **Ctrl+K → Compare generators…** to start with a pair. With one animated selection, it appears on the left. The other side uses another visible match. If there is only one match, choose a second visual in the right pane or add the first on its own. The comparison button is disabled when the filter has no animated visuals.
2. Use **Back** and **Next** on either side to cycle through the matching animations. With fewer than two matches they cycle through all animations. The lists always offer all 28. **Swap** reverses the pair and its insertion order. **Restart both** resets the two clip clocks together. **Light background** reveals the coverage of transparent patterns. It applies only to the private previews.
3. Check the destination layer and available slots in the footer. Use the button under one picture to add that generator, or **Add both** for the pair in left-to-right order. **Close** leaves the matrix unchanged.

![Two built-in generators running in private previews](images/generator-compare.webp)

A single addition can use a gap of one slot. A pair needs two consecutive free slots at or after the selected position in the same layer. Both placements count as one Undo step. No clip starts automatically. Preview is available under edit lock. If the set, row contents or lock change while you compare, reopen the window before inserting.

### New visuals

| Moon bay | Cube wave | Contours |
| --- | --- | --- |
| ![Moonlight over water](images/motion-moon-bay.webp) | ![Moving towers](images/motion-cube-wave.webp) | ![Topographic lines](images/motion-contours.webp) |
| **Coral maze** | **Bubble rise** | **Pulse bars** |
| ![Salmon paths on teal](images/motion-coral-maze.webp) | ![Iridescent bubbles](images/motion-bubble-rise.webp) | ![Animated columns](images/motion-pulse-bars.webp) |

**Snowfall** is a transparent overlay of falling flakes. **Pulse bars** animates on the clip clock. It does not listen to an audio device.

![Snowfall](images/motion-snowfall.webp)

### Stage and gallery

| Night drive | Sea glass | Chrome pool |
| --- | --- | --- |
| ![Sunset over a neon road](images/stage-night-drive.webp) | ![Turquoise stained glass](images/stage-sea-glass.webp) | ![Silver surface with colored reflections](images/stage-chrome-pool.webp) |
| **Paper rain** | **Signal weave** | **Star flight** |
| ![Colored confetti](images/stage-paper-rain.webp) | ![Braided light waves](images/stage-signal-weave.webp) | ![Trails of stars](images/stage-star-flight.webp) |

Choose **Gallery** to compare earlier designs.

![Selecting two visuals in the gallery](images/generator-browser.webp)

| Hex tide | Silk | Light fan |
| --- | --- | --- |
| ![Emerald and gold tiles](images/gallery-hex-tide.webp) | ![Folds of satin](images/gallery-silk.webp) | ![Moving beams with transparency](images/gallery-light-fan.webp) |
| **Ridgeline** | **Rosette** | **Ink flow** |
| ![Sun over mountains](images/gallery-ridgeline.webp) | ![Transparent geometric flower](images/gallery-rosette.webp) | ![Blue and amber swirls](images/gallery-ink-flow.webp) |

The visuals are local GPU generators. They also work inside [node patches](NODE_PATCHES.md) and as [displacement maps](EFFECTS.md#displacement). They need no extra media files. Use a matching build on machines that open sets using these generator names. The eight starter slots stay as before.

## Generator looks

A look is a portable copy of one built-in generator with its appearance. For example, save a lower third with your font choice, title motion and clip effects, then use it in another set.

1. In a VJ set, right-click the generator in the matrix and choose **Save generator look…**. Save the `.visual.json` file in a local or shared folder.
2. Select a destination in the other set. Choose **Media → Generators → Open look…** or **Ctrl+K → Open generator look…**. Review the generator, blend mode, effects, destination layer and slot.
3. Choose **Preview** to try it privately. Use **Bypass FX** to compare the original generator and **Light background** to inspect transparency. **Stop** ends the preview. Preview switches leave the saved design unchanged. Strobe stays off in the preview and a warning identifies files that include it.
4. Choose **Add to matrix** for a new stopped clip in the next free slot, or **Close** to leave the set untouched. Undo removes the placement in one step. Review still works when editing is locked or the layer is full.

![Reviewing a saved generator before placing it](images/generator-look.webp)

The version 1 file holds a clip name, built-in source, pad color, blend, title or fill settings and up to 16 supported clip effects with their authored values and bypass switches. Font families must be available locally. Launch settings, mappings, keyframes, layer or group effects and playback state stay in the set. Imported clips and effects get new identities. To transfer an entire show use a [portable package](SESSION_PACKAGES.md).

Only self-contained designs can be saved. External media, scripts, live sources, adjustment clips, patches, model effects, masks with images, displacement maps, LUTs and custom palettes are outside this format. Files larger than 64 KiB are rejected. Opening a file on a slow share does not run on the control thread. A change to the project, target slots or edit lock invalidates pending placement.

## Find placements

In **Media → This set**, select one or more sources, right-click and choose **Find placements…**. You can also use **Ctrl+K** with those sources selected. See which layers, slots and node patches use them before replacing a file. A patch using several selected sources appears once. Its row names the selected inputs.

![Three placements of two sources, including a patch that uses both](images/source-placements.webp)

Type to narrow the results. Use **↑** or **↓** and **Enter** to reveal a clip. Selecting it leaves playback and the APC bank untouched, even under **Lock edits**. Search reads the current set in memory, so a missing original can still be located in the matrix. Confirming a match checks the set and the current source references again.

## Animated titles

Select a **Text** clip and choose a motion in its inspector. Set **Size** for the full title, then choose the smaller scale from 10% to 100% of that size.

| Motion | First frame | At the end of the movement |
| --- | --- | --- |
| Scale up | Start scale | Full size |
| Scale down | Full size | End scale |
| Bounce | Start scale | Full size after two smaller rebounds |

**Duration** sets the time for one direction from 0.1 to 30 seconds. The title holds its final size. Enable **Loop** to return smoothly over the same time and repeat. For example, a two-second movement loops every four seconds. Pausing the clip freezes the motion. Restarting it starts the movement again.

| Text clip | Color clip |
| --- | --- |
| ![Title inspector showing duration, scale and loop](images/title-motion.webp) | ![Gradient inspector showing the two color stops](images/color-stops.webp) |

**Copy style** and **Paste style** transfer appearance, position and compatible motion while keeping the destination text, subtitle and countdown time. Lower thirds and countdowns keep their own motion if they cannot play the copied one. **Reset** restores the default title style and keeps the words and time. On a **Linear** or **Round** color clip, **Swap stops** exchanges the two colors in one edit.

## Animated PNG

Import an animation with the **.apng** extension. **.png** continues to mean a still image. Animated PNGs use the same timing and trim controls as GIFs, including loop and play-once modes. Fluxelier controls repeat behavior and keeps the alpha channel. Scrub in Trim to check a transparent overlay before launching it.

If FFmpeg does not report a duration, Fluxelier can sum available frame delays for animations up to 64 MiB and 512 frames. Duration may remain unknown for larger files or incomplete timing data. Loops use a new FFmpeg pass at the boundary, so short loops on slow storage can show a delay. Use an updated build on every node before deploying a package containing APNGs. APNG support itself requires no new set fields.

## Preview, select and place

Hover over a video with a known duration, then move across the picture to preview up to eight sampled moments. For a separate [preview](PERFORMANCE_PREVIEW.md), select one source and press **Space** or choose **Preview…** where available. Browsing does not activate a live input. An explicit camera preview can open its device.

| Action | How to do it |
| --- | --- |
| Clear the search or move into the grid | Press **Esc** in the search box to clear it, or **↓** to focus the grid. |
| Navigate the grid | In **This set** and **Generators**, press **Down** in the search box to apply your search immediately and enter the results. Use the arrow keys, **Home**, **End**, **Page Up** or **Page Down**. In **Files**, press **Backspace** to go up one folder. |
| Select several sources | **Ctrl+click** toggles a tile. **Shift+click** or **Shift+arrow** selects a range. **Ctrl+A** selects all sources in the current results and leaves folders out. |
| Place sources | Use **Add** or **Enter** for the selection in browser order. Double-click a single source to place it. **Enter** on a folder opens it. |
| Choose an exact destination | Drag the selection to a matrix slot. Occupied clips move to the right in that layer. |
| Import a folder | Drag the folder to a slot or right-click it and choose **Add all files in it**. This includes supported files directly in the folder and skips subfolders. |

**Add** looks for consecutive free slots at or after the selected slot. To choose files directly for the selected slot, press **Ctrl+I**. A layer holds up to 64 clips. A placement that would exceed capacity fails as a whole. Adding clips leaves playback alone. While the source grid has focus, pressing letters or digits does not trigger learned controls, clips or columns.

Filtering drops hidden items from the selection. Switching between **Files**, **Generators** and **This set** clears the search and selection. Check the selection count before adding or removing items. In **This set**, right-click to remove selected unused sources. **Manage → Remove … unused** covers the entire set, including filtered-out items. Removing sources leaves the files on disk and supports Undo.

## Playback copies

Before converting every file, try [D3D11 video decoding](VIDEO_DECODING.md) with a representative mix. It can play compatible originals without making additional files.

**For a set on a NAS**, keep the original paths reachable. Fluxelier checks both files against their recorded sizes and modification times. If either check fails, the next launch tries the original. A local playback copy cannot replace an offline original. For a self-contained transfer, [collect a folder](SESSION_PACKAGES.md#collect-a-folder) to open the copy directly, or [export a portable package](SESSION_PACKAGES.md) for a single archive. Both include originals and omit playback copies and their paths.

### Creating video proxies

In **Media → This set**, select one or more videos, right-click and open **Playback copy**. To process every video in the set, use **Manage → Playback copies of all videos**. Creating copies needs FFmpeg and ffprobe. The Hap options also require an FFmpeg build with the Hap encoder.

| Option | Suitable for | What Fluxelier creates |
| --- | --- | --- |
| **Make a small copy** | Slow drives or limited storage | Up to 1280 × 720, with every frame independently encoded. Even-sized 8-bit YUV 4:2:0 material uses MPEG-4 in MP4. Other formats use FFV1 in Matroska, which can exceed the original file size. |
| **Make a Hap copy** | Frequent jumps, reverse playback and layering on a fast drive | A constant-rate MOV up to 3840 × 2160 with compressed textures. |
| **Make a Hap Q copy** | Fine gradients where more storage is available | A MOV with the same size limit and twice the texture data per opaque frame as Hap. |

The limits turn with portrait footage. Encoding does not enlarge smaller sources and leaves out sound. Both Hap options use Hap Alpha for recognized alpha formats. Fluxelier skips recognized Hap originals when making Hap copies. For one video, **Choose a file…** lets you assign an existing alternate. Verify the cut yourself. Fluxelier compares duration, frame rate and aspect ratio.

Generated copies use `%LOCALAPPDATA%\VideoMixer\Media\Proxies` on this computer, even when the set lives on a NAS.

### Review a batch

When you select more than one video, Fluxelier inspects the originals before starting the encoder. The review opens if there are new copies to make. Check the destination, the total running time and size of the inputs to convert, and how much space is available. The listed time is the video duration. Encoding speed depends on the computer and the source drive.

![Playback copy review with two encodes, a linked copy and a Hap original](images/copy-plan.webp)

- The totals exclude matching linked copies and, for Hap jobs, recognized Hap originals. A superseded file remains on disk for Undo.
- Hap and Hap Q estimates use the fitted dimensions, frame count and texture format before compression. Compression and file overhead vary. Small copies use variable-rate codecs, so the review shows **Variable** and leaves **Free after** unknown.
- The batch must leave 2 GiB free when space is known. A variable-size job checks this reserve before each file. If free space is unavailable, check the destination manually. The estimate does not reserve space.
- Choose **Make copies** to proceed. **Cancel** or **Escape** leaves the cache and set untouched. Select fewer videos to reduce the batch. A single video keeps its direct workflow.

**Cancel operation** stops preparation. Fluxelier applies verified assignments together in one undo step. Completed files remain available for redo.

- Changes take effect at the next launch. Automatically fitted clips can use small or manually chosen copies up to 1080p. At **4K · source detail**, only generated copies marked full-size qualify. Clips with explicit framing use the original.
- **Play the original again** removes the assignment and leaves the copy on disk. **Delete all copies on this computer…** asks for confirmation and affects the shared copy folder across sets. File deletion cannot be undone. Files in use may remain.
- The VJ renderer can upload compressed textures from compatible Hap, Hap Alpha and Hap Q MOV files. The direct path requires a compatible video track, timing and orientation. Other layouts and playback modes can use FFmpeg. Performance depends on the drive, video and graphics hardware.

## Media details and relinking

Right-click a single file in **This set** and choose **Details…** for stream information or **Show in Explorer** for its folder. Video inspection reads the first picture stream with ffprobe. It checks metadata and cannot detect every damaged frame. Shader inspection checks the source contract. Preview or playback compiles it on the GPU.

1. If a share has returned at the same path, press **F5**. **Find them…** also clears missing badges for files it finds at their original paths. After a decoder error, launch the clip again.
2. If files moved, use **Find them…** beside the missing-file count or **Manage → Find missing files…**. Choose a folder. The search matches complete file names, skips inaccessible folders and reparse points, and stops without a partial result above 20,000 files. It searches up to 64 levels deep.
3. Review both paths before choosing **Apply selected**. Ambiguous matches and conflicting destinations stay blocked. For a single replacement or a renamed file, right-click its source and choose **Relink…**.

Fluxelier checks the selected replacements for existence, media type and readable metadata or shader source. A match by name does not prove identical content. Applying updates all affected placements in one undo step and clears their old playback-copy assignments. Clip IDs, effects, names, pad colors and MIDI mappings stay intact. Affected active sources reopen, paused sources retain their pause and stopped clips stay stopped. Relinking leaves the original files untouched.

## Resources and placements

Each set stores up to 2,048 sources, including unplaced ones. Windows file references of the same type share a source when their resolved paths differ only in case or slash direction. Each placement has its own identity, effects, playback and pad color. Placing the same source again creates a fresh clip. Use the [matrix clipboard](CLIP_MATRIX.md) to copy an existing clip with its effects.

Local imports check the files in the background. The status line reports skipped entries. Cancelling before the edit leaves the set unchanged. A blocked file operation can delay cancellation until the operating system returns.

The matrix and browser share `ThumbnailCache`. It runs up to two poster jobs at once and evicts old, offscreen entries when the cache grows beyond 192. The browser requests the rows in view and one extra row on each side. Hover previews use a separate cache of up to 24 video strips.

**Manage** also offers [YouTube](YOUTUBE_IMPORT.md) and [Shadertoy](SHADERTOY_IMPORT.md) imports. A [`.vmshader` bundle](SHADER_TEXTURES.md) keeps its embedded images and attribution. Drop [local ISF or GLSL fragments](LOCAL_SHADERS.md) into the matrix to create generator or adjustment clips with the shader stored in the set.

## Persistence

Schema 4 introduced reusable sources. Loading earlier sessions builds the resource list from the clips. Set files store relative paths where possible and keep unplaced sources. The set JSON limit is 4 MiB. Schema 47 distinguishes full-size playback copies. Older assignments keep the small-copy rules. The current build writes schema 52 and reads sessions 1–52 and packages 6–52. Save a separate copy before sharing a set with older installations.
