# Cues on several nodes

A control laptop can prepare an existing cue on each of **1–8 paired nodes** and start the group. Every node may use a different cue and a different output profile. The video/GIF ranges, clip fades and optional looks remain part of the local cue. There is no additional stored group configuration.

## Usage

1. Create the cues in the **Show** window and open the set on the nodes, or [send it](NODE_DEPLOYMENT.md). Open the output on every node.
2. Open **Nodes → Control nodes → Cues** and tick the nodes that take part. Choose the cue on every card. If a node has exactly one, it is chosen already.
3. **Prepare** loads the cues. The outputs do not change. Every card shows how far its node is, or why it cannot take part. Videos, images and GIFs hold their first frame.
4. **Go** becomes available once all nodes are ready. **Start: At once** sends the start immediately; the other choices give all nodes [one common moment](NODE_TIMING.md). Go checks the whole group again. If one node is not ready, nothing starts.
5. Every node starts independently of its own launch grid and takes over the prepared decoder. A look only takes effect at the start; follow actions then continue locally.
6. **Cancel**, a changed selection of nodes or a disconnect only release the preparation. Clips that are already running are kept. A preparation lasts two minutes.

## Errors and limits

**This is not a distributed atomic transaction and not frame synchronization.** After the final group check, a node can fail or be changed locally while others already accept the start. Every card therefore says whether its node started, and the bar says so when only some of them did. *Not confirmed* means that Go may have been executed. There is no repetition, no automatic reconnection, no rollback and no stop of other nodes. Check the actual state before preparing again.

Readiness means: valid prepared targets, an available first media frame or generator/shader source, and an open output without a currently reported error. As with a local Prepare, shaders are only compiled on the output. Ready guarantees neither error-free shader compilation nor trouble-free decoding of the entire video. A start at once has no common moment. Starting together adds clock alignment and a future time; there is still no genlock, scanout or Follow synchronization. The local timelines can drift apart.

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
