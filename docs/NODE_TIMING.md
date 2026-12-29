# Starting nodes together

A prepared [group of cues](NODE_CUES.md) can start at one common moment. The control laptop compares its clock with the clocks of the nodes for it. The Windows system time is neither read nor changed. All targets remain the clips that are already prepared; no additional decoders are created.

## Usage

1. Prepare the group on the **Cues** page and wait until all nodes are ready.
2. Next to **Start**, choose **Together in 2 s**, **3 s** or **5 s**, and press **Go**.
3. Fluxelier takes five fresh measurements per node, checks the prepared plan and reserves the same moment on every node in that node's own clock. Only when all of them confirm does it send the release. The chosen time begins after the measurements. No local launch grid is applied in addition.
4. The bar counts down. Afterwards, every card says how many milliseconds after the common moment its node started.
5. **Cancel**, **Cancel queued**, a cancel or stop on the node itself, a changed selection or a disconnect discard starts that are still pending. Clips that have already started are not stopped. A new attempt requires a new **Prepare**.

**⋯ → Compare its clock** measures without a start; the details of a card then show the difference and how sure it is. If a node cannot take part in a common start, the bar says so. It never falls back to an immediate start by itself.

## Measurement and fixed limits

The optional **timing extension 1** uses four timestamps per TLS request: the controller before sending, the node on entry to its control owner, the node after creating the status and the controller after reading the response. Waiting in the client's serial request queue does not count towards the RTT; the waiting time until the node owner and reading the response are conservatively included in the measurement.

With `t1, t2, t3, t4`, the offset node minus controller is estimated as `((t2-t1)+(t3-t4))/2` and the remaining round trip as `(t4-t1)-(t3-t2)`. The measured processing time on the node is subtracted. At least three of five probes must have an RTT of at most 100 ms; slower outliers are discarded. Invalid time sequences/NaN and contradictory offset intervals discard the measurement. The valid probe with the smallest RTT provides the offset. Half of its RTT plus 1 ms forms the uncertainty estimate; 100 ppm of the age are added as a conservative margin. This is not a measured oscillator drift and not a promised physical accuracy.

| Limit | Behavior |
| --- | --- |
| Measurement age up to the target time at most 15 s | Old measurements are not used for new starts. |
| Estimated uncertainty at most 25 ms | Greater uncertainty prevents the common start. |
| Arm at least 750 ms, at most 10 s before the node time | Reservations that are too early, too late or invalid are rejected. |
| Commit at least 250 ms before the node time | Without a timely commit, Arm expires without starting. |
| After Arm, the controller still needs at least 500 ms before the time | The response budget is limited to at most 1 s and to the remaining margin until 500 ms before the time; waiting behind other requests counts as well. |
| Owner tick nominally 16 ms, at most 100 ms late | A time that is processed later ends as Missed. No catching up and no second trigger. |
| At most 16 clock probes per connection | New connections do not take over old measurement IDs or plans. |

The controller freezes participants, layouts, cue versions, measurement ID, uncertainty and the local target time. The node checks the measurement ID from its own connection; Arm and Commit must use exactly the same schedule. The time cannot be shifted later by another measurement. Status and command checks and the actual start check the plan, media, output and recording state. The waiting 16 ms tick only checks the time and flagged owner changes; it does not read the metadata of all prepared files again in every tick. Losing readiness or a monotonic time that runs backwards during Arm/Scheduled discards the time permanently; undo does not revive it.

## Behavior in case of failures

No node starts before the commit. If Arm is rejected, the other reservations are released. If the commit confirmation is missing or a participant fails later, the controller tries to cancel pending times. This remains **best effort**: a time that has already been reached, a lost connection or a blocked owner can prevent a timely cancellation. A successful cancellation is confirmed; unconfirmed commands and cancellations stay **Unconfirmed**. Nodes that have already started still report Started and are not rolled back.

The node discards the preparation of its connection as soon as it processes the disconnect. It cannot detect a network failure before it becomes visible. Arm/Commit therefore does not guarantee a distributed atomic transaction either. There is no automatic reconnection, no repetition of an uncertain commit and no silent late start. After a partial start, check the actual state of all nodes.

**Coordinated start commands are not synchronized video frames.** Timing 1 alone synchronizes the start, not continuous media time. Since 0.37, the separately enabled [media time extension](NODE_MEDIA_TIME.md) adds shared shader/generator/video time and continuous drift correction for a clearly limited cue mode. GPU callbacks and display scanout stay independent, without genlock or frame lock. The displayed deviation measures the start call on the owner, not the first visible frame. Mixed computers/graphics cards/monitors and real network load must be tested on site.

## Ownership and compatibility

Control protocol 1, cue extension 1, schema 14 and preset 2 remain. Timing is only offered after authenticated, pinned pairing; discovery carries no clock probes or tickets. The operating system time is not changed and there is no new dependency. Time measurements, deadlines, Arm/Commit and measurement results are runtime state and are stored neither in the session/recovery nor in the history. Faders/blackout stay live. A local Follow after a successful start no longer belongs to the connection and survives its end.

## Testing

Tests combine deterministic clocks with different origins and real TLS loopback connections. They cover the offset/RTT calculation, asymmetric transit times, outliers, age/uncertainty, wrong probes/versions, separate Arm/Commit phases, stale/undo/cancel states, missed deadlines and lost responses before and after the actual start. Old nodes do not start immediately as a substitute.

The GPU/UI run uses real controls, clock measurements and the owner timer with a generated video: the previous red image stays paused during Scheduled; at the target time the same prepared decoder is taken over and the green target source is checked on preview and output. Cancel queued and a disconnect before the time prevent late starts. Captures document the standard/compact view and the timing diagnostics. These tests do not prove physical LAN or multi-screen synchronization.
