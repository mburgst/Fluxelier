# Jointly prepared node cues · since 0.35

Since 0.36, [Timed Go with clock alignment](NODE_TIMING.md) adds an explicitly chosen future start time. The following still describes the immediate **Go prepared cues**.

Since 0.37, Timed Go can additionally enable [shared media time and continuous drift correction](NODE_MEDIA_TIME.md). This is a separate extension with its own readiness and identity checks; cue 1 alone still does not change any running timelines.

A control laptop can prepare an existing cue on each of **1–8 paired nodes** and start the group explicitly. Every node may use a different cue and a different output profile. The existing video/GIF ranges, clip fades and optional looks remain part of the local cue. There is no additional stored group configuration and no schema change.

## Usage

1. Create the cues in the **Show** window and open the set on the nodes, or transfer and activate it with [node deployment](NODE_DEPLOYMENT.md). Open the output window on every node. Desktop and node need 0.35 or later for this feature.
2. Under **Nodes → Control nodes**, explicitly establish pinned connections and tick the participants. Choose the desired cue under **Group cue** on every node card. If there is exactly one cue, it is chosen; several cues require a selection. Equal names do not replace IDs.
3. **Prepare selected cues** freezes the connections, node/layout/cue IDs and a shared ticket. The current output keeps running. Each node shows Preparing, Ready or a reason for rejection. Videos, images and GIFs hold their first frame; the existing bounded media slots are reused.
4. **Go prepared cues** only becomes available once all participants are ready. The click queries the whole group again. If one participant is not ready, no Go is sent. If a preparation is invalid, the rest of the group is released. A node that is temporarily still loading keeps the preparation intact.
5. After a successful final group check, the Go requests are sent in parallel. Every node checks its original plan once more on its control owner and starts **immediately**, independent of the local beat/bar launch grid. The prepared decoder is taken over. A look only takes effect at the actual start; existing follow actions continue locally afterwards.
6. **Cancel preparation**, a changed selection of participants or a disconnect only release the corresponding preparation. Clips that are already running and their opacity are kept. After a completed attempt, a new preparation must be triggered explicitly.

## Errors and limits

**This is not a distributed atomic transaction and not frame synchronization.** After the final group check, a node can fail or be changed locally while others already accept the start. The UI therefore shows **Started**, **Rejected** or **Unconfirmed** per node and a clear partial start notice for a mixed result. Unconfirmed means that Go may have been executed. There is no repetition, no automatic reconnection, no rollback and no stop of other nodes. Check the actual state before preparing again.

Readiness means: valid prepared targets, an available first media frame or generator/shader source, and an open output without a currently reported error. As with a local Prepare, shaders are only compiled on the output. Ready guarantees neither error-free shader compilation nor trouble-free decoding of the entire video. An immediate Go has no shared start deadline. Timed Go adds clock alignment and a future time; there is still no genlock, scanout or Follow synchronization. The local timelines can drift apart.

A local preparation in progress, a follow action, queued launches or a gesture recording block a remote Prepare; they are not taken over. A local start/pause/stop, layout or project change, or cue/source/range/quality/look identities that have become invalid void the ticket. Undo does not revive it either. Because of the layout token, remote preparations are stricter than local ones: even a move within the same layer requires preparing the group again. Ordinary fader and blackout changes stay live and are not rolled back. Invalid sources stay blocked until Cancel or another Prepare; the controller ends an open preparation at its next check after two minutes at the latest.

## Technical contract

- Optional **cue extension 1** on the authenticated, pinned control protocol 1. A cue catalog with at most 64 stable IDs, bounded names, the number of layers and a Follow hint; no cue content in the untrusted discovery. Old nodes can still be controlled normally but do not offer Prepare.
- `CuePrepare`, `CueCheck`, `CueGo` and `CueCancel` carry the ticket, cue ID, extension version and layout. Cancel may cross an old layout for cleanup but needs the matching ticket/cue pair. Unknown tickets or versions do not change an existing preparation.
- One connection-bound plan on the control owner. After a disconnect, its own preparation is released before a new controller is accepted. A plan that has since been replaced locally and a follow action started after a successful Go no longer belong to this connection.
- Local cue and media budgets stay unchanged: at most one additional decoder per layer, shared with the loop head and fade. No second media engine in parallel, no GL work on network threads. File versions and media readiness are checked by the existing MediaPool.
- All request/response sequences stay serialized and bounded. Go is attempted at most once per group; no repetition after an uncertain response. No tickets, pairing data, readiness or runtime phases in session/undo/recovery. Schema 14 and preset 2 stay unchanged.

## Testing

Offline tests use two real TLS loopback nodes: all ready, missing frames, closed or faulty output, stale layout/cue/project, edit/undo, manual pause/stop/queue, foreign tickets, local preparation, expiring groups, rejection at the final commit, disconnect, partial start after the barrier and a lost Go response. Successful follow actions stay active after a disconnect.

The GPU/UI test connects the real Nodes window with the real app dispatcher. A generated video stays red and paused while a green excerpt is prepared; Go takes over the same native frame and decoder object and shows green pixels on preview and output. Cancel and disconnect only clean up prepared media. Standard and compact window views are captured. This does not test physical LAN latency or performance with several computers or 4K.
