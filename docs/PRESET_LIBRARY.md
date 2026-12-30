# Effect preset library · 0.26

**Effects → ••• → Browse library…** opens the library for the chosen clip, layer or master chain. The previous quick selection and the direct `.vfx.json` file commands stay available.

## Finding and comparing

- Search by name, tags and included effects; with several search words, all of them have to occur. For example, `soft bloom` finds the preset **Soft glow**.
- Filters **All presets**, **Included**, **My presets**, **Favorites** and **Archived**. Favorites come first, then alphabetically.
- Two animated GPU views show the same selectable demo generator before and after the chain. The renderer takes into account the order, named parameters, Amount, Wet/Dry, stage and chain bypass including multi-pass bloom.
- This preview uses its own engines, clock and media management on the UI owner. It starts no live clips and edits no session. It shows a demo generator, not the chosen video or the current master mix. Both views render separately; their frames are not guaranteed to be synchronous.
- The effect order below shows the bypass state, Amount and Wet/Dry per stage. From 0.55.1, this list scrolls separately. The demo selection, favorite and management actions stay visible. **Close**, **Append** and **Replace** are in the fixed footer with buttons 44 DIP high.

## Your own presets

**Save current…** copies the current target chain when you click. In the following dialog, assign a name (1–128 characters) and up to eight tags separated by commas (at most 32 characters each). MIDI changes while the name dialog is open do not alter this snapshot. Every save creates a new personal preset with its own library ID.

**Edit details…** changes the name and tags of a personal preset. **Archive** hides it; in the **Archived** filter, **Restore** brings it back. Archived presets can be viewed and exported but only applied after they have been restored. Built-in recipes can be marked as favorites and exported; they are not renamed or archived. To derive your own recipe, apply the chain, edit it and save it as a new preset.

**Import…** reads `.vfx.json` (formats 1–3) and stores an independent library copy. **Export…** writes the format and effect values of the chosen preset; library tags, favorites, IDs and archive status stay local. No external file is removed when archiving. An empty effect stack is permitted; Replace with this preset empties the target chain.

## Applying and saving

**Replace** replaces the target chain including the chain bypass. **Append** adds stages at the end and keeps existing IDs, MIDI mappings and the chain bypass. Every application is one undo step and creates independent effect IDs. At most 16 stages per chain; if there is not enough room, nothing is changed. The interface binds to the original project and the specific target list. A newly loaded project with identical IDs or a replaced target cannot be edited by accident. A valid parameter change in progress is kept with Append and replaced by the preset with a deliberate Replace.

Library actions save immediately to `%LOCALAPPDATA%\VideoMixer\effect-presets\library.json`. The existing data path is still named VideoMixer for compatibility reasons. Merely opening the library writes nothing. Library format 1 can contain format 3 presets with custom effect blends. Once you save one, an older build may be unable to open the library. Sessions and `.mixpack` include the applied chains. The personal library stays on this computer. Before changing computers, export individual presets or back up the closed library file. Library changes are not part of the session undo and trigger no session save prompt.

The library is limited to 128 personal entries including the archive and to 4 MiB. Validation, a temporary file and atomic replacement protect completed files. A write lock and a file fingerprint detect competing Fluxelier instances: in case of a conflict, use **Reload** and repeat the action; no automatic merging or silent overwriting. Damaged or oversized files block personal write actions until a successful reload; built-in presets stay available. No automatic repair or deletion. Closing cancels file operations that have not been published yet; library saves that have already been completed are kept.

## Limits and testing

The animated previews create two additional small GL contexts; no statement about performance with several 4K sources. There is no preview of your own media yet, no preset automation, no automatic catalog synchronization between nodes and no permanent deletion of the archive in the UI. All content and code of this extension are original MIT work, without new packages or native tools.

Offline tests check persistence, independent copies, search, metadata, archive, limits, cancellation, damaged files, competing writers and `.vfx.json` compatibility. GPU/UI tests use original video fixtures, actual control actions and pixel samples: two isolated render views, an unchanged paused live decoder, Replace/Append/undo, capacity limits and targets that have become invalid. Native file pickers and physical touch/controller operation are not proven by automation.
