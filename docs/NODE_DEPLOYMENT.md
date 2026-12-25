# Node deployment and media distribution · from 0.34

The control laptop distributes a frozen set with its entire media library to selected paired nodes. Transfer, verification and activation are separate steps. The current output keeps running during transfer and verification. Only an explicitly triggered activation replaces the set on exactly this node and opens it **stopped**.

## Usage

1. On every node, enable **Host & output → Allow session deployment from the paired controller**. This permission is not stored and ends with Stop hosting.
2. Connect with the address/pairing code and certificate pin as before. The controller shows whether the other side supports and permits deployment version 1. Older nodes can still be controlled.
3. Prepare the set on the control laptop, select the targets and choose **Stage current set on selected nodes**. A snapshot is created once as a portable package; up to two transfers run at the same time. It also contains unplaced library media, excerpts, effects, MIDI mappings, cues and output geometry. Later local changes only belong to the next snapshot.
4. Progress and errors are shown per node under **Deployment & output profile**. **Staged … verified** confirms complete reception and package verification. Errors on one target do not activate other targets. **Cancel transfer** ends the running distribution; targets that are already ready stay visible individually. **Discard staged set** withdraws their readiness for activation.
5. Choose the desired output profile or **Full canvas** per node. For a Presentation set, also choose a feed. **Activate staged set** backs up the previous settings and replaces the set, stopped. The existing primary output window keeps its monitor and window state. Additional output windows close when the set changes. Profiles and feeds use stable IDs. Without an open output window, use **Show output** locally.
6. Launch clips or columns in VJ explicitly. For Presentation, use **Play from slide** in the assigned feed. Every node plays its media locally. [Presentation](PRESENTATION.md)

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
