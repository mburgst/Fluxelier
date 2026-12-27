# Show preparation · Fluxelier 0.29

Stage A from the comparison of alternatives: recovery, media check, runtime diagnostics, library preview, custom posters and protection from column launches. Original code on top of the existing components; no third-party implementations or new packages.

## Recovery

After changes, the desktop/node interface writes a separate snapshot to `%LOCALAPPDATA%/VideoMixer/Recovery` on the next free heartbeat and then at most every 20 seconds. Every running instance has a random file and an exclusively held ownership file. At most 16 snapshots are kept, each at most 6 MiB including the project of up to 4 MiB. A full storage shows a visible hint; old, unsaved or damaged files are not removed automatically. No snapshot for an unchanged project, no historical version archive and no copy of the media.

At startup, available snapshots are offered; **Save ▾ → Recovery…** opens the list again later. Other running instances are left out. **Restore selected** checks the content, asks about changes in the current session if necessary and opens the restored project **stopped, as an unsaved project without a target file**. The exclusively held ownership file is transferred to the current instance; the existing persistent snapshot is kept without a gap in deletion or writing. Restore therefore also works when the recovery storage is completely full. The next Save asks for a target. An outdated list entry is rejected; faulty files are kept for a deliberate decision. **Delete selected snapshot** explicitly removes only the chosen recovery snapshot. **Keep for later** does not change it.

A successful save without changes in the meantime, a confirmed project change or closing normally after Save/Discard only removes the snapshot of the own instance. Cancel keeps it. Clips do not resume automatically, no new network connections are made and uncertain node commands are not repeated. Recovery never overwrites the original session file. Snapshot files contain local media paths and project values, but no runtime decoder data, API keys or pairing invitations. A power failure right before the next snapshot can lose the most recent changes; atomic replacement is no guarantee against every hardware fault.

## Show check & diagnostics

**Fluxelier ▾ → Show check & diagnostics…** checks an independent snapshot of the entire media library including unplaced sources:

- missing local files and missing FFmpeg/ffprobe;
- image/video metadata, shader source rules and local bundle resources;
- In points outside the reported source duration, Out points that are too long and posters behind the end of the file;
- hints about sources above 1080p or 60 fps that should be tested with the actual hardware.

**Check media now** checks metadata and files. Findings offer matching actions to relink, open the matrix tile, trim or choose a poster. For devices and tools, the actions open the local input preview or system info. The repairs use the existing dialogs and their rules for applying, undo and locking. Run the check again after changing the set.

For VJ columns, the check counts the file decoders of the node patches that the column launch requests together. A file at several inputs of the same patch counts once, the same file on two layers counts twice. Generators need no file decoder. Protected layers and empty slots do not take part in the column launch. If the column exceeds the limit of eight decoders, the buttons lead directly to the tiles involved. The live diagnostics show the current use, including patches launched separately.

**Test next cue** explicitly checks the next cue chosen in **Show → Play**. For at most eight targets, one after another, Fluxelier checks the first decodable video or GIF frame at the In point, loads images and compiles shaders in its own small GL surface. Missing placements, looks and camera sources that cannot be prepared are shown at the affected target. Camera captures and node tests have their own workflows. **Cancel test** or closing ends the local check. Changes to the cue and project as well as file changes detected during the check invalidate the result. Test, **Prepare** and **Go** are separate steps. The evaluation covers the source start and shader compilation on this computer. Complete playback, the effect chain and the output are checked during the show rehearsal.

The live diagnostics show FPS, FX passes, median/p95 of the last up to 120 CPU render callbacks per visible render surface and the state of active media decoders. The time to the first published frame covers the start or range change including serial cleanup time. The last pipe wait measures the reading of one frame, without intentional playback pacing. Paused or finished decoders keep their last measured value. CPU callbacks also include uploads/driver waits; this is **not GPU time, not proof of display latency and not a dropped frame counter**. From 0.31, [Show](SHOW_PLAYBACK.md) adds a bounded pool of prepared/outgoing sources and clip fades. The diagnostics count additional sources and those still being cleaned up separately.

## Library preview and posters

Mark exactly one source in **Media library** and choose **Preview source…**. The preview creates no matrix slot, needs no live effects and plays the complete source in its own MediaPool. Go live is not offered here. If needed, place it afterwards with Insert selected as before. Clips keep the separate, placement-specific **Preview…** with a frozen look and an explicit Go live.

**Clip → Poster…** shows the same bounded source timeline as the excerpt editor. A frame within the existing In/Out range can be used as the tile poster with **Use displayed frame**. Apply waits for the result that is actually displayed. **Use automatic poster** removes the setting. Cancel discards it. One undo step, no new media copy, no live seek and no change to other placements. Newly chosen excerpts start without an explicit poster; range changes remove a poster time that is no longer valid, and undo restores both.

Drafts follow the same clip within its layer and become invalid after a project, source, range or poster change and when moving to another layer. The dialog also checks the file size and modification time. Thumbnail keys contain the source, size, modification time, range and poster time; changed files are extracted again. No content hash for changes with an identical size/time and no promise of frame accuracy; the end of the file remains an approximate preceding source frame. The time is stored, no bitmap in the session.

## Column launch protection

**Set → Selected layer → Protect from column launches** protects the selected layer. The matrix marks it with **COLUMN PROTECTED**. Column launches through the UI, MIDI or node control skip this layer; single clip launches, stop and faders stay usable. Enabling it only discards **column** launches of this layer that are already queued, not single clip launches queued independently. Undo does not restore discarded launches.

## Storage and connection to stage B

Schema **10** adds `ClipDefinition.PosterSeconds` and `LayerState.IgnoreColumnLaunch`. Sessions 1–9 and packages with schema 6–9 can still be read; new packages use schema 10. Old files get automatic posters and unprotected layers. Newly saved sessions need 0.29+. Preset format 2, media resources, the protocol version and existing IDs stay unchanged.

The minimal target model for stage B is defined on the existing addresses without introducing a second control path:

| Target | Stable address | Rule |
| --- | --- | --- |
| Effect parameter | `ControlTarget(Action=EffectParameter, EffectId, ParameterKey)` | A null key remains the legacy Amount; validate keys and values with `EffectParameters`. |
| Effect mix/bypass | `ControlTarget(Action, EffectId)` | Effect ID, never the inspector selection or chain index. |
| Layer opacity | `ControlTarget(LayerOpacity, LayerId)` | The layer stays addressed across moves/bank changes. |
| Master opacity | `ControlTarget(MasterOpacity)` | Bound to the project; no implicit adoption into a new session. |

New macro/modulation drafts must additionally revalidate the original project and target instances. Edit gestures go through the history APIs, live/MIDI through Execute/ApplyMidi and pickup. Missing targets become visibly invalid; no automatic reassignment by name. Existing slot-based clip triggers are not a parameter address. Numeric base values, effective modulated values and ownership are only added in stage B; 0.29 does not introduce macros or general modulators yet.
