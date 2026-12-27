# Sending a set to the nodes

The control laptop sends the open set with all its media to the ticked nodes. Sending, checking and opening are separate steps. The nodes keep playing during the first two. Only **Open on this node** replaces the set on exactly this node, and opens it **stopped**.

## Usage

1. On every node, turn on **Nodes → This computer → Send a set and its media to this computer**. This is not stored and ends when hosting stops.
2. On the control laptop, open the set, then **Nodes → Send set**. Tick the nodes and choose **Send this set**. The set is packed once as a portable package, also with media that no clip uses yet, excerpts, effects, MIDI mappings, cues and output geometry. Up to two transfers run at the same time. Later changes only belong to the next transfer.
3. Every card shows its progress, or why it cannot receive a set. A problem on one node does not concern the others. **Cancel** ends the running transfer; nodes that already have the set keep it until you open or discard it.
4. On every card, choose what this screen shows: **The whole picture** or one of the output profiles. For a Presentation set, also choose its feed.
5. **Open on this node** saves the previous set as a copy and opens the new one, stopped. The output window keeps its monitor and its state. Additional output windows close. If no output is open, use **Show output** there.
6. Start clips or columns on the **Play** page. For Presentation, choose a slide there and press **Play**. Every node plays its media locally. [Presentation](PRESENTATION.md)

If the set, layout or controlled values on the node have changed since the state that was displayed last, activation is rejected. The response updates the view; only another deliberate click activates the reviewed state. Local import, file, save or recovery dialogs prevent the takeover. After a lost connection, an activation may already have taken place: check the node and pair again. Unconfirmed commands are never repeated automatically.

## Storage and backup

The node only writes below `%LOCALAPPDATA%/VideoMixer/NodeDeployments`; the path is also shown in the host panel:

- `Incoming/.transfer-<random ID>/set.mixpack`: its own temporary transfer file. Cancel, errors, a disconnect and the end of hosting only remove this job.
- `Packages/set-<random ID>/`: the fully validated, atomically published set including local media. Completed folders are kept even after Discard/disconnect; existing sets or backups may use these sources.
- `Backups/before-<time>-<random ID>.mix.json`: the previous settings including unsaved changes, with stopped clips. Open it again with **Open ▾ → Open set or package…**. The backup contains source references, not a second copy of all original media. These must be kept.

A stale or cancelled activation can leave behind a backup that was already written completely. Finished packages and backups are not deleted automatically. Cache management, quotas and delta/hash reuse across several deployments will follow later. Receiving and unpacking needs additional free storage. The sender cleans up its own temporary package folder after the distribution.

## Protocol and limits

- Control protocol 1 with an optional **deployment extension version 1**. The capability check takes place after authenticated, pinned pairing. New packages use session schema 19 and need Fluxelier 0.53 or later on the receiving node. Nodes that support Presentation report the selectable feeds of a verified Presentation package. Definitions of video inputs travel with the set. The node only opens the devices after an explicit local launch. [Live inputs](LIVE_INPUTS.md)
- At most a **2 GiB archive**, at most 2 GiB minus 32 MiB of media data per export/import, 2,048 files and a 4 MiB session. Blocks of up to 64 KiB, strictly consecutive offsets and a connection-bound transfer ID. No automatic retries, resumption or adoption of an old transfer ID after pairing again.
- SHA256 of the entire archive and an inner hash check for the session and all media; the existing package verification guards against unexpected entries, type errors, path traversal and symlinks. Remote names do not control local paths. No URL downloads, installations or remote process starts; original files are kept.
- Verification runs in the background; status and live control can continue between transfer blocks. Block responses do not contain the entire clip matrix every time. At most one job is being received or ready per connection. The sender has a verification budget of ten minutes, individual deployment requests take at most 45 seconds. Activation including the backup is a separate, serialized command.
- Changes to the size or timestamp of the provided sources prevent activation. Published cache files must be treated as immutable. The final project/revision check and the engine takeover happen together on the UI/control owner. No new decoders are started before that.
- **Verified** confirms package integrity and local availability, not complete decoding, shader compilation or preloading of first frames. FFmpeg still has to be set up separately on every computer. Rights and attributions of imported sources are preserved.

Since 0.35, [jointly prepared node cues](NODE_CUES.md) can be used after activation. Still open: a deduplicated content cache/delta transfers, cache management, a continuous media time base/frame synchronization and remote monitor management. [Clock alignment and scheduled cue starts](NODE_TIMING.md) have been available since 0.36. Tests only use loopback and generated files; they do not prove a physical LAN data rate or 4K performance with several computers.
