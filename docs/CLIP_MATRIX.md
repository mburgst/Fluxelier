# Clip matrix

## Keyboard reference

Press **F1** in the main window to see built-in shortcuts and the keys learned in this set. Type part of a key, an action or a mapped clip name. Words can be in any order. **Learned only** limits the list to your keyboard mappings. Mappings to reserved keys are marked unavailable. When a learned key also occupies a default launch position, the learned action wins.

![Keyboard reference showing a learned clip launch and a cue shortcut](images/shortcuts.webp)

Press **Ctrl+F** inside the reference to focus the search. **Esc** clears a filter first, then closes the window. Narrow windows put the shortcut sections in a single column. While operating the mixer, focus a matrix tile to use launch keys. In the Media grid, **Space** previews a selected source.

## Behavior

The matrix starts with eight slots and supports up to eight layers. The horizontal bar below the clips moves tiles and column headers continuously. Layer headers stay on the left, opacity faders on the right. Import and **+ 8 slots** can create more columns for all layers at once, up to slot 64. Import and move insert the selected clips contiguously into the chosen layer from the target slot. Existing clips are pushed further right on a collision. Gaps outside the affected area are kept. If there is not enough capacity, the entire operation is rejected.

The starter template contains the eight starter generators and each of the 24 demo files exactly once. Additional visuals are available under [Media → Generators](MEDIA_LIBRARY.md#compare-generators). The four prepared categories Generators/Motion/Stills/Shaders are an explicit template for a new session, not an automatic import overflow. `InsertMissingSources` is a separate, optional core path for the demo button: it compares by source type and normalized path across all layers, then atomically inserts the missing sources into exactly one target layer. Normal importing and copying does not use this filter. A demo click without effect changes neither the selection nor the history or live state.

Older sessions with more than 64 slots are only trimmed if neither clips nor launch mappings use the removed area. Otherwise, loading fails with an explanation without changing the file or the current session.

Tiles are 104 logical pixels high, and 74 with **Compact**. **Select** allows multi-selection by tapping without a launch; for a tile that is already marked, deselecting is delayed until release so that a group drag stays possible. In play mode, a swipe scrolls the matrix. Cut/Move here can also be used without dragging. Native touch operation still needs to be validated on a device.

The arrow keys move the focus to the neighboring tile. When a tile outside the view is reached, the matrix makes it visible. In play mode, **Enter** or **Space** launch the focused tile on the chosen grid; in selection mode they change its mark. A right-click, **Shift+F10** or the **menu key** opens the menu of a tile if editing is unlocked. For a clip it offers launch, preview, trim, size and position, effects, MIDI learn, rename and the clipboard, for an empty slot import, media library, a new node patch and paste. **Esc** closes the menu and returns the focus to the tile. The focus frame, selection check and labeled playback status are visible independently. **Booth view** in the main window dims the tile images. **F12** toggles blackout.

The core operations `InsertClips` and `MoveClips` first plan on an independent slot list. Invalid or stale IDs, capacity errors or a missing layer cause no partial mutation and no change event. `MoveClips(..., preview: true)` serves the drop preview. The order of the selection is determined by the original slots, not by the order of Ctrl-clicks.

After the mutation, active slots are resolved by the clip ID that was running before. Within a layer, the clip instance, clock, PlaybackRevision, pause and decoder stay unchanged. Removing a clip from a layer ends its playback there; another layer is not started automatically. Layer effects and opacity stay with the layer.

Custom launch mappings on occupied slots are moved to the new location by the previous clip ID after a rearrangement. Mappings on slots that were empty before stay bound to their position. Clip effect mappings keep the effect ID and receive the new layer ID. The APC default profile and the pad LEDs use the eight positions of the chosen APC bank. The visible slots and the APC bank are displayed separately.

The column headers launch the occupied cells of an absolute column. Empty cells and [protected clips or layers](SHOW_PREPARATION.md#column-launch-protection) leave the current picture on their row alone. Use [layer groups](LAYER_GROUPS.md) to mix layers together independently of the column buttons. Clip and column launches follow the global beat/bar grid. Queued clips show QUEUED and an amber border. When a clip moves within the same layer, the queued launch follows its ID; when it is deleted or changes layers, the launch is dropped permanently. The toolbar below the matrix fits on one line at 1920 DIP and on two at 1100 DIP. The scroll bar and the bank buttons only appear once a layer has more than eight slots. [Transport controls](TRANSPORT.md)

## How a clip starts

**Clip → Start, pad color & MIDI → Start** and the menu of a tile (**Start ▸**) offer three ways. The tile menu applies the choice to all selected clips.

| Start | Behavior |
| --- | --- |
| **Plays when launched** | The normal launch. A second click starts the clip from the beginning. |
| **Runs while held** | The clip runs as long as the mouse button, finger, key or pad is down. It starts and stops at once, without the launch grid. The tile says **HOLD**. |
| **Press on, press off** | A second press stops the clip. The tile says **ON/OFF**. |

The choice applies to clicks, keys, MIDI pads and the phone. Columns, cues and the autopilot always start the clip normally. A held clip cannot be dragged, so that a finger that slips does not move it. Use **Select** or the clipboard for that.

## Solo

**S** on a layer limits the mix to soloed layers and branches. Several layers can be in solo together. Hidden layers keep running. Check the row status for a solo, a muted group or a group fader at zero. Use the [Solo count](LAYER_GROUPS.md#clear-all-solos) above the rows to release every solo in one action. **M** still mutes a single layer. Solo is available in VJ mode and can be mapped with **Learn solo layer**.

## Matrix overview

Press **Ctrl+Shift+F**, search for **Matrix overview** with **Ctrl+K** or open it from the Matrix menu. With several banks you can also click the **View** range below the matrix. A learned shortcut takes priority. You can look around with the performance edit lock on.

![Matrix overview showing bank eight, a paused clip, a live clip and a queued start](images/matrix-overview.webp)

- The small maps show up to eight banks of eight columns. Choose a bank or press **1–8** to inspect it. The numbers in the grid refer to columns in the set. Arrow keys move between slots, including across bank boundaries.
- **Active** cycles through running and paused clips, even on hidden layers. **Queued** locates pending launches on the grid. Both move the focus in the overview. **Esc** leaves the matrix as it was.
- Choose an occupied or empty slot to select it in the main window. To scroll without selecting a slot, use **View** followed by the column range. Neither action launches a clip or changes the controller assignment.
- Use **Assign APC to bank** when the pads should follow the bank you are inspecting. Check the bank number on the button before pressing it.

## Review a column

Right-click an enabled **▶** column button or select a tile and press **Ctrl+K → Review column…**. In the [overview](#matrix-overview), click any column number, including a column with no launch targets. The review works under edit lock. **Left** and **Right** step through columns. **Page Up** and **Page Down** move by eight. **Home** and **End** jump to the first and last column. Browsing leaves the main view, selection, APC bank and playback alone.

![Review of a column with a protected layer and a pending start in an empty slot](images/column-review.webp)

Read **Action** alongside the current picture and the candidate. A muted layer can still switch clips. A folded group still participates. The display describes local commands and current visibility switches. It does not open inputs, check media readiness or predict the final mix.

| Cell | Current playback | Pending clip launch |
| --- | --- | --- |
| Eligible clip | Starts, switches or restarts on the launch grid | Replaced on the grid, or cleared on an immediate launch |
| Protected clip or layer | Keeps playing | Stays queued |
| Empty on an unprotected layer | Keeps playing | Cleared if this column launches another clip |
| [Blank clip](MEDIA_LIBRARY.md#blank-clips) | Starts a transparent clip | Same as any eligible clip |

With no eligible targets the entire column has no effect. **Changes only** includes empty cells that would clear a pending launch. A warning identifies when a column launch would cancel a queued cue or its automatic follow.

**Draft cue…** opens the [Show editor](SHOW_PLAYBACK.md#creating-and-playing-cues) with the eligible targets. Protected and empty cells stay out. A live input or patch among the targets prevents drafting the whole column. Save or reload pending Show edits before creating another draft. **Save cue** records one undoable change. Cues refer to the chosen clips by ID. They keep those targets after a change to column protection or a move within the layer. Skipped layers keep their pending launches when the cue runs.

For a more compact view, [collapse a group](LAYER_GROUPS.md#collapse-groups-in-the-matrix) and inspect its activity on the summary row.

## Copy while dragging

Drag one clip or a selection from one row. The destination shows **MOVE** or **COPY**. Hold **Ctrl** when dropping to copy. You can change your mind until you release the pointer. **INSERT** marks a drop from outside the matrix. To reach another layer, hold the drag near the top or bottom of the visible rows.

![Copying a selection to another layer](images/matrix-copy-drag.webp)

Copies share the media and have independent clip and effect IDs. Occupied slots shift right. If the selection no longer matches the source or the row would overflow 64 slots, the whole drop is declined. **Ctrl+Z** undoes a successful drop in one step.

## Finding clips

**Find clips…** below the matrix or **Ctrl+F** opens the search across all occupied slots in the set. Combine words from the clip, layer, column group, area or clip group with a type, generator, library name or original file path. For example, `intro blue apng` can match an animation named *Blue wash* in a folder named *Intro*. Results include the layer, absolute slot and matching sources. Hover over the row to check the file path.

Use **↑** and **↓** while typing. Press **Enter** or double-click a result to select it in the matrix. [Find placements…](MEDIA_LIBRARY.md#find-placements) limits the search to selected sources, including inputs to node patches.

**Show in matrix** scrolls to the placement and selects it. Playback and the APC bank are kept. The search also works under the performance edit lock. While the dialog is open, **Esc** closes the search and **F12** toggles blackout. Clips that have moved are found by their ID on confirmation. Matches from a replaced set and clips that have since been removed are rejected.

The search is inspired by the filtering of the [VDMX Media Bin](https://docs.vidvox.net/vdmx/vdmx_plugins#media-bin) and by the navigation to matches in the [TouchDesigner Search Dialog](https://derivative.ca/UserGuide/SearchReplace_Dialog).

## Color groups

**Creating them directly in the matrix.** Open **New group…** at the top right and choose a selection mode.

- **Draw area** shows a frame while you drag. Start on a visible tile and drag to the opposite corner. Both corner cells can be empty. On release, the editor opens with the chosen rows and columns.
- **Pick clips** collects individual clips from any layers. A click adds a clip, another click removes it from the selection. The selection is kept while scrolling. **Name group…** opens the editor with the chosen clips.

During the selection, clip launches through the matrix are suspended. **Cancel** or **Esc** discards the selection. The performance edit lock and changes to the matrix structure end the selection mode. In the editor, choose a name and color and press **Add group**. Creating a group is stored as one undo step.

**Managing groups in the editor.**

1. **Groups…** above the layer names opens the editor. Choose **Column groups**, **Area groups** or **Clip groups** at the top right and begin a draft with **New group**.
2. Enter a name of up to 64 characters. Choose a color tile or enter a six-digit RGB hex value such as `#7996B5`.
3. For **Column groups**, enter the first and last column. For **Area groups**, also choose the first and last layer. Numbering starts at 1. Both boundaries belong to the group. The markings can include free cells. **+ 8 slots** creates more columns if needed.
4. For **Clip groups**, click the desired clips in the list. A second click removes them. The list allows clips from several layers with any gaps. It contains free clips and the existing members of the edited group.
5. **Add group** applies the draft. Edit the entry with **Save group** or remove it with **Remove group**. A click on the strip of a column group opens its entry directly.
6. **Save** or **Ctrl+S** stores the groups with the set. **Export portable package…** includes them in the `.mixpack`.

Column groups mark contiguous columns across all layers. Their strip scrolls with the column headers. The name starts at the left edge of the visible part.

Area groups draw a named frame around fixed rows and columns. The view clips the frame at the edge of the visible matrix. The tile height stays uniform. When a layer is removed, the coordinates stay anchored in the remaining grid. Boundaries that extend beyond it are shortened. A rectangle that lies completely outside is dropped. Undo restores the original boundaries together with the layer.

Clip groups show a colored label on their member tiles. It follows the clip ID, even when the clip changes layers. Copies start without group membership. Deleting or replacing a clip removes its membership. Once the last member is gone, the group is removed. Undo restores the memberships together with the original clips.

A column can belong to at most one column group, a cell to at most one area group and a clip to at most one clip group. Different group types can mark the same cell.

Creating, changing and removing are one undo step each. **Cancel** discards open input. The performance edit lock blocks group changes. Creating and editing groups affect neither running playback nor the APC layout.

## Responsibilities

- `Core/ClipArrangement.cs`: placement, capacity planning, growing slots, MIDI/playback mapping.
- `Core/ClipSelection.cs`: multi-selection within a layer, range/toggle, stable IDs.
- `Core/MatrixColumnGroup.cs`, `Core/MatrixAreaGroup.cs`, `Core/MatrixClipGroup.cs` and `Desktop/Matrix/MatrixGroups.cs` manage stored colors, column ranges, rectangles and members and their display in the matrix.
- `Core/ClipEditing.cs`: independent group copies, atomic group deletion and naming.
- `Core/EditHistory.cs` and `Desktop/Editing.cs`: undo/redo without restarting playback, UI clipboard, naming dialogs and preset file dialogs. See [EDITING.md](EDITING.md).
- `Core/ClipPresentation.cs`: source type and separate origin badge.
- `Desktop/Matrix/ClipMatrix.cs`: horizontal matrix navigation, APC bank, pointer threshold, drag data, drop targets, Cut/Move here and batch import.
- `Media/MediaImport.cs`: local file type detection and ordered import preparation with error messages per file.
- `Core/MediaResources.cs`: deduplicated sources and new, independent placements; `Desktop/Library/MediaLibrary.cs` / `MediaLibraryWindow.cs`: library window, group drops, progress and cancellation.
- `Media/ThumbnailExtractor.cs`: bounded FFmpeg still decoding, transparent borders and cancellation.
- `Desktop/Library/ThumbnailCache.cs`: a cache for up to 128 images, shared by source and file state, with two parallel jobs. The file state of visible sources is read in the background so that slow or lost network shares never block the interface. In, Out and the poster time form separate cache entries where needed. Finished images and errors are reported to the interface in batches.
- `Desktop/Rendering/ShaderThumbnails.cs`: GPU stills for generators and local shaders, at most one image per render callback, its own reusable 160×90 framebuffer.
- `Media/DemoLibrary.cs` and `Desktop/Library/DemoMedia.cs`: manifest validation for 24 original files, a unique starter template and inserting only missing demo sources into a chosen layer; no automatic media launch.
- `Core/ProjectStorage.cs` reads sessions 1–18 and packages 6–18. Schema 18 keeps existing column groups and stores area and clip groups with stable IDs.

Internal drag and drop uses a process-local, typed Avalonia data format with the project identity, layer and clip IDs. External files use `DataFormat.File`; paths are copied before the asynchronous import. The native data transfer is not used after the end of the drop event. The import only writes session references, never the original files.

The integration follows the [Avalonia 12 notes on drag and drop](https://docs.avaloniaui.net/docs/how-to/drag-and-drop-how-to): keep the PointerPressed arguments for the delayed start of the drag, let the framework release the transfer and set DragEffects at the target. No new packages were needed.

## Bank navigation

The media library with its own resource IDs, source metadata, search and shared thumbnails is available. Every placement creates an independent clip instance; rearranging still moves the same instance. Groups from the library can be inserted into exactly one layer by copy drop. Importing a source and placing it are separate steps, each of which can be undone. Details: [MEDIA_LIBRARY.md](MEDIA_LIBRARY.md). Single YouTube videos and, since 0.13, limited Shadertoy Image/Common links can be imported; see [SHADERTOY_IMPORT.md](SHADERTOY_IMPORT.md).

Undo/redo for whole arrangement operations, copy/paste, group deletion and library drops are implemented. The bank arrows, keyboard, drag hover or learned MIDI buttons choose the APC bank and jump to its group of eight. The free scroll position belongs to the view. The number of slots and the APC bank belong to the session.
## Compact operation

**Compact** shows lower clip tiles. Clip names can wrap to two lines at word boundaries. The tooltip shows the full name. **Hide inspector** puts Program and the cue controls above the matrix so that the clip columns use the full width. While the Clip tab is hidden, the name and slot of the current tile are shown below the set name. **View** shows the visible columns. **APC** shows the bank range of the controller.

