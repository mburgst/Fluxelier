# Editing and history · 0.10

## Contract

The history contains at most 100 editing steps and is not part of the session file. New edits discard the redo branch; failed operations and pure live control do not. Loading and demo initialization empty the history. Core methods stay synchronous and are called by the single UI/control owner.

Tempo, launch grid, Tap, Sync and queued launches belong to live control and create no undo steps. Queued launches follow stable clip IDs within the same layer. Deleting, changing layers and Stop discard them; undo does not restore discarded launch requests. Queueing changes neither running decoders nor PlaybackRevision. See [TRANSPORT.md](TRANSPORT.md).

Since 0.10, MIDI value ranges/inversion and removing a mapping are atomic editing steps. They keep current parameters and playback but discard known hardware positions and switch states so that pickup is required again after an undo. The global pickup setting is a stored live setting without an undo step. The management window uses the same undo/redo history and the same import/drag locks as the main window. See [MIDI_CONTROL.md](MIDI_CONTROL.md).

Since 0.6, an arrangement snapshot also covers the resource list. Importing sources and removing unused sources are separate undo steps. Inserting from the library does not change the resources; undoing the placement keeps them for later use. A direct matrix import registers sources and clips in one common step. Source IDs are persistent; the runtime clipboard can receive new resource references when pasting into another session.

Since 0.7, relinking is a separate atomic path command. It changes all placements of the affected resources but keeps their actual clip/effect objects. Undo/redo only writes the previous/new paths and does not overwrite live values that have changed in the meantime. The media pool captures the start path separately and only renews affected active decoders; this restarts their media position from the beginning but keeps pause and the layer clock. Stopped clips stay stopped. Choosing a file with an unchanged path creates no history step.

`Core/EditHistory.cs` specifically stores arrangements, effect chains and changed values. Arrangements contain copies of the slot lists but the same layer/clip instances. No complete projects are serialized and no video/image data are copied. When restoring, the clip ID that is currently running is looked up again within the same layer. If it still exists there, clock, pause and PlaybackRevision stay unchanged. Active clips that were removed, stopped or moved across layers are not restarted. The media pool therefore keeps its decoder instance as long as the source stays the same.

Effect structure steps keep existing effect objects and IDs. Removed MIDI mappings are restored by undo, redo uses the same IDs created at that time. Live parameter changes to objects that are kept survive pure arrangement/structure steps. Manual Amount/Mix/Bypass changes go through `EditEffect`; `Execute` remains for launch/stop and live/MIDI parameters without history. On undo, manual effect values are explicitly set to their previous value, even if a MIDI control has changed the same parameter in the meantime.

Control steps of the same parameter are merged as long as less than one second lies between two changes. `EndEditGroup` separates gestures on release; discrete structural actions, undo and redo separate as well. The clip blend mode, pad color, naming and MIDI learn are separate steps. Master/layer opacity, mute, blackout, pause, bank navigation, media quality and the session name are deliberately not editing steps of this history.

## Clip clipboard

When copying, `Core/ClipEditing.cs` creates independent snapshots of the marked clips in their original slot order. Every paste duplicates the clip and effect IDs again. Name, blend mode, pad color, origin and attribution are kept; source files stay references to the same files. No copy takes over MIDI mappings. Later changes to the original do not affect the clipboard. Pasting uses the same atomic planning of 64 slots as import/drag; no distribution to other layers.

Group deletion checks all IDs before the mutation. Stale selections are rejected completely. Undo restores references and related effect mappings but no earlier playback. The clipboard is internal to the application and can be used repeatedly, even after loading another session; native file paths are not written to the Windows clipboard.

## Effect presets

`Core/EffectPresets.cs` contains eight original recipes (since 0.24 including Soft glow and Neon halo) and an independent file format (version 2, `.vfx.json`; version 1 can still be read). It only contains the name, order, effect type, Amount, Mix, Enabled, named parameters and chain bypass; no clip/effect IDs, paths or MIDI mappings. Every application creates new IDs. Replace, including the chain bypass, is a single undo step; Append keeps the existing chain with its IDs and bypass. The 16-stage limit is checked before every change.

Files are limited to 256 KiB. Unknown versions/types, invalid numbers and chains that are too long are rejected. The export creates a snapshot before the first await and only replaces the target file after a temporary file has been written successfully. The UI import binds to the project and target address before the file dialog; a target that has disappeared or a project that has changed meanwhile is not modified.

## Testing and next steps

Since 0.26, **Browse library…** adds a persistent personal library with tags, favorites, an archive and an isolated GPU demo preview. Library actions are independent of session undo and the dirty state; Replace/Append keep the existing editing contract. [PRESET_LIBRARY.md](PRESET_LIBRARY.md).

Unit/media tests check the history limit, branching, no partial changes, independent copies, preset files, MIDI IDs, bypass, preserved live values and the real decoder identity on undo/redo. GPU tests compare images after preset/undo and rearrange/undo, as well as both output surfaces and the UI commands for copy/paste/delete.

Physical mouse/touch gestures of the new commands, operating file dialogs and a persistently stored history remain open. The shared media/resource library has been available since 0.6. The effect editor uses a single outer scroll area; presets can be collapsed so that the active stages keep their space.
