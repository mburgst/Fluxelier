# Show preparation

Before a gig, use the [Prepare workspace](#workspaces) to collect media, [check the show](#show-readiness) and rehearse the opening cue. When you need more space for the matrix, switch to **Live**. Either layout works while clips are playing.

## Workspaces

Click the **Workspaces** icon in the **Program** header. The top line describes the current view. Each row shows a saved layout on this computer.

![Workspaces menu showing the current layout and the Prepare and Live slots with Save and Reset](images/workspaces.webp)

| Choose a row to use it | Default layout |
| --- | --- |
| **Prepare** | Opens the inspector on **Media** at a preferred width of 520 px with normal tiles. |
| **Live** | Hides the inspector and switches to compact tiles. Reopening the inspector shows **Clip**. |

To keep a different layout, drag the inspector divider, select a tab and choose the tile size. Hide the inspector if you want to recall it that way. Click **Save** beside the slot you want to replace. For example, save **Live** with **Macros** visible to keep your performance controls in reach.

**Reset** restores the default for that slot and leaves the current view in place. Select the row to use the default. You can also use **Fluxelier ▾ → Workspaces** or press **Ctrl+K** and search for `workspace` to use, save or reset either layout.

The window adapts the inspector width to the available space. Saved layouts belong to this computer and stay out of sets, packages and Undo. If the settings file cannot be saved, the change lasts until you quit. Switching layouts leaves playback, **Lock edits** and **Booth view** unchanged. The **Prepare** workspace does not prepare a cue, and **Live** does not launch one.

## Confirm Stop all under edit lock

With **Lock edits** on, the toolbar's **Stop all** and **Ctrl+K → Stop all layers** open a five-second confirmation. Choose **Stop all now** to stop playback. **Keep playing**, **Esc**, changing sets, unlocking, losing focus or simply waiting cancels the request. Repeating the original button cannot confirm it. Blackout remains available while the question is open.

![Stop confirmation with separate keep playing and stop actions](images/stop-confirmation.webp)

An unlocked desk stops immediately. Individual layer stops, controller messages, remote commands and automatic stops keep their usual behavior. The confirmation is local to this window.

## Recovery

After changes, the desktop/node interface writes a separate snapshot to `%LOCALAPPDATA%/VideoMixer/Recovery` on the next free heartbeat and then at most every 20 seconds. Every running instance has a random file and an exclusively held ownership file. At most 16 snapshots are kept, each at most 6 MiB including the project of up to 4 MiB. A full storage shows a visible hint; old, unsaved or damaged files are not removed automatically. No snapshot for an unchanged project, no historical version archive and no copy of the media.

At startup, available snapshots are offered; **Save ▾ → Recovery…** opens the list again later. Other running instances are left out. **Restore selected** checks the content, asks about changes in the current session if necessary and opens the restored project **stopped, as an unsaved project without a target file**. The exclusively held ownership file is transferred to the current instance; the existing persistent snapshot is kept without a gap in deletion or writing. Restore therefore also works when the recovery storage is completely full. The next Save asks for a target. An outdated list entry is rejected; faulty files are kept for a deliberate decision. **Delete selected snapshot** explicitly removes only the chosen recovery snapshot. **Keep for later** does not change it.

A successful save without changes in the meantime, a confirmed project change or closing normally after Save/Discard only removes the snapshot of the own instance. Cancel keeps it. Clips do not resume automatically, no new network connections are made and uncertain node commands are not repeated. Recovery never overwrites the original session file. Snapshot files contain local media paths and project values, but no runtime decoder data, API keys or pairing invitations. A power failure right before the next snapshot can lose the most recent changes; atomic replacement is no guarantee against every hardware fault.

## Show readiness

Click **Readiness** in the footer, choose **Fluxelier ▾ → Show readiness…** or press **Ctrl+K** and search for `readiness`. The **Overview** opens without scanning the library, starting a cue, connecting to a node or repeating a command.

![Show readiness overview with reports for media, local outputs and render nodes](images/readiness.webp)

With output mapping enabled in VJ mode, **Outputs** also flags visible slices with missing sources or empty groups. A fresh check offers **Show slice…** to select the affected profile and slice. Finish any open mapping draft before following that link. Hidden slices and Presentation feeds skip these VJ checks.

Hover over **Readiness** to see a summary for each group. The footer shows the most urgent state. An error takes precedence over a warning, and a recent report for one output cannot clear an unknown status elsewhere.

| State | How to read it |
| --- | --- |
| **Error** (×) | A check failed or a source or output reports a problem. Open the affected group for details. |
| **Review** (!) | Check whether the condition is intentional. For example, Blackout may be on or the master fader may be at zero. |
| **Unverified** (?) | Information is missing, still arriving or out of date. Wait for the report or run the relevant check. |
| **Checked** | The available report shows no issue for that item. Verify the picture at the venue before the show. |
| **Unused** | The item is outside the current setup. |

**Media** combines the last explicit library check with current errors from active clips and patches. Choose **View report** for details. If the set changes, run **Check media now** again. A report that matches the set can still miss a file that has changed on disk since the check.

**Outputs** reports on the open windows. Look for an unexpected display, a minimized window, competing full-screen windows on one display, a test pattern or a mapping draft. Missing profiles, disabled slices and render errors can explain a blank picture. With edits unlocked, **Output mapping…** opens the [mapping editor](OUTPUT_MAPPING.md). Recent rendering alone cannot confirm that a projector is receiving the signal.

**Render nodes** uses the last control reply from each paired computer, including those outside group controls. A stale reply or a disconnected node leaves playback unverified. A recent preview image cannot confirm the last command. A current reply can flag a stopped or slow output, Blackout, or a render or decoder error. Choose **Open nodes** to inspect the [node controls](NETWORK_NODES.md). The overview itself sends no requests and leaves preview sharing unchanged.

The footer summarizes these three groups. Test the next cue separately, even when the overview says **No issues reported**.

## Show check & diagnostics

**Fluxelier ▾ → Show check & diagnostics…** opens the same window on **Media** and starts the library check. From any page, choose **Check media now** to start a check or **Cancel check** to stop one. The check runs on a snapshot of the whole library, including sources outside the matrix.

- Missing files and missing FFmpeg or ffprobe.
- Image and video metadata, shader source rules and local bundle resources.
- In and Out points or posters beyond the reported end of the file.
- Sources above 1080p or 60 fps that warrant a test on the show computer.

This check reads metadata and resources. A full playback test and shader compilation require separate steps. Findings can take you to the matrix tile, trim editor, poster selector or file relinking dialog. For devices and tools, you can explicitly open a local input preview or system information. Repairs follow the usual edit lock and undo rules. Run the check again after editing the set or restoring files.

For VJ columns, the check counts the file decoders of the node patches that the column launch requests together. A file at several inputs of the same patch counts once, the same file on two layers counts twice. Generators need no file decoder. Protected layers and empty slots do not take part in the column launch. If the column exceeds the limit of eight decoders, the buttons lead directly to the tiles involved. The live diagnostics show the current use, including patches launched separately.

**Next cue.** Select the next cue in **Show** and choose **Test next cue**. Fluxelier checks up to eight targets one at a time. It decodes the first available video or GIF frame at the In point, loads still images and compiles shaders on a private GL surface. Missing placements, looks and camera sources that cannot be prepared appear at the affected target. Use **Cancel test** or close the window to end the check. A changed selection, a set edit or file changes detected during the test invalidate the result.

The cue test covers the start of each source on this computer. **Prepare** and **Go** remain separate actions. Rehearse the full transition on the intended hardware, including the effects and outputs. Use the separate workflows for [live inputs](LIVE_INPUTS.md) and [cues across nodes](NODE_CUES.md).

**Diagnostics** shows frame rate, effect passes, decoder state and the median and 95th percentile of up to 120 recent CPU render callbacks. Callback times include uploads and driver waits. GPU execution time, display latency and dropped frames require other measurements. Time to the first published frame includes cleanup after a start or range change. Pipe wait measures the last frame read, excluding deliberate pacing. Paused and finished decoders retain their last values. Prepared, outgoing and loop sources are counted separately from decoders still closing.

## Library preview and posters

In **Media → This set**, select a single file source and press **Space** or choose **Preview…**. This private preview plays the complete source without creating a matrix slot. Use **Add** or **Enter** to place it afterwards. A [clip preview](PERFORMANCE_PREVIEW.md) from the matrix uses the placement's frozen look and offers **Go live**.

**Clip → Poster…** shows the same bounded source timeline as the excerpt editor. A frame within the existing In/Out range can be used as the tile poster with **Use displayed frame**. Apply waits for the result that is actually displayed. **Use automatic poster** removes the setting. Cancel discards it. One undo step, no new media copy, no live seek and no change to other placements. Newly chosen excerpts start without an explicit poster; range changes remove a poster time that is no longer valid, and undo restores both.

Drafts follow the same clip within its layer and become invalid after a project, source, range or poster change and when moving to another layer. The dialog also checks the file size and modification time. Thumbnail keys contain the source, size, modification time, range and poster time; changed files are extracted again. No content hash for changes with an identical size/time and no promise of frame accuracy; the end of the file remains an approximate preceding source frame. The time is stored, no bitmap in the session.

## Column launch protection

Use **Skip this clip in columns** for a single placement, or select several clips in one row and use **Skip selected clips in columns**. The tile shows **⊘**. For example, protect the spare title in column 3 so launching that column leaves the current title running. You can still trigger the spare directly, use it in a cue or include it in a per-layer autopilot plan. Search **Ctrl+K** for clip protection to toggle it.

Protecting a queued column target cancels just that target. A pending direct launch or a start on a different clip survives. Undo restores the setting without replaying the cancelled start. Layer protection takes priority over each clip's setting.

**Set → Selected layer → Protect from column launches** protects the selected layer. The matrix marks it with **COLUMN PROTECTED**. Column launches through the UI, MIDI or node control skip this layer; single clip launches, stop and faders stay usable. Enabling it only discards **column** launches of this layer that are already queued, not single clip launches queued independently. Undo does not restore discarded launches.

## Storage and connection to stage B

Schema **10** introduced `ClipDefinition.PosterSeconds` and `LayerState.IgnoreColumnLaunch`. Older files get automatic posters and unprotected layers. Schema **48** adds `ClipDefinition.IgnoreColumnLaunch`. Older clips remain eligible. Workspaces live in `UserSettings`. The application keeps the last media report in memory for the current set. Neither changes the set format.

The [performance controls](PERFORMANCE_CONTROLS.md) use the existing target addresses.

| Target | Stable address | Rule |
| --- | --- | --- |
| Effect parameter | `ControlTarget(Action=EffectParameter, EffectId, ParameterKey)` | A null key remains the legacy Amount; validate keys and values with `EffectParameters`. |
| Effect mix/bypass | `ControlTarget(Action, EffectId)` | Effect ID, never the inspector selection or chain index. |
| Layer opacity | `ControlTarget(LayerOpacity, LayerId)` | The layer stays addressed across moves/bank changes. |
| Master opacity | `ControlTarget(MasterOpacity)` | Bound to the project; no implicit adoption into a new session. |

Macro and modulation drafts revalidate the original project and target instances. Edits go through history. Live controls use `Execute` or `ApplyMidi` with pickup. Missing targets stay visible and never reconnect by name. Slot-based clip triggers remain separate from parameter addresses.
