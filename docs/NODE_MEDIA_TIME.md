# Shared media time and drift correction · 0.37

The controller can start prepared node cues on a shared, continuous media time. This is an
optional media time extension 1 on top of the authenticated, pinned control protocol 1, cue 1 and timing 1.
Session schema 14 and preset 2 do not change. No additional packages or native tools are needed.

## Usage

1. Update the desktop and participating nodes to 0.37+, pair them and choose a cue per node.
2. Media must be available locally; the existing package deployment can distribute them beforehand. For identical
   content, use the same files, excerpts and loop settings. Different content is allowed as well.
3. **Prepare selected cues**, switch on **Shared media time** and use **Timed Go** with a lead time of 2/3/5 seconds.
   All participants must support timing and media time. There is no silent substitute start without shared time.
4. Keep the Nodes window open. It continues measuring and shows Tracking, Holdover or Local per node, media seconds,
   correction rate, last measured phase error, decoder frame offset, measurement age and number of corrections.
5. **Release shared time** ends running time bindings. Image decoders, the current position and playback are kept.
   **Cancel preparation** still concerns pending starts. A new shared start needs a new Prepare/Go.

## What runs on shared time

- Every cue has a fixed origin in the controller's monotonic clock. Every node translates it into its own monotonic
  clock with its freshly estimated offset. Media time begins with the time that has elapsed since this moment,
  including a permitted small delay of the owner tick.
- All target layers on a node share the same `MediaTimeline`. Generators, shaders/iTime and time-based
  incoming clip/layer effects read this time. For video/GIF it denotes the time played since the cue started;
  In/Out and Loop/OnceHold/OnceClear are kept per placement.
- The existing FFmpeg path produces 30 fps frames. Frames that are too early wait, late frames are skipped.
  A finished one-shot also publishes its last image while catching up. Trimmed loops keep a
  continuous frame count across their process passes. There is no additional decoder, no seek per measurement
  and no growing frame queue. The existing budget for prepared and outgoing sources remains.
- Images themselves are static; their time-based clip/layer effects can use the shared time.

## Control, limits and ownership

The controller waits at least two seconds between measurement rounds; the UI poll of one second can extend this.
A round takes five four-timestamp probes per participating node. As before, at least three valid probes are required,
with an RTT of at most 100 ms, an estimated uncertainty of at most 25 ms and an age of at most 15 s. Bad measurements
do not change the time. Starts that have been confirmed are never sent again.

The correction is, in essence, `rate = 1 + clamp(phaseError / 4s, -0.02, +0.02)`; below 2 ms the nominal rate
is used. An immutable anchor holds the current time without a jump. The playback rate stays between 0.98×
and 1.02×. Errors above 500 ms release the time binding instead of causing a visible jump. This is bounded control,
not a promise that every network or decoder disturbance can be compensated.

Updates are bound to the original connection, layout, cue ID and ticket. The node probe must be known, fresh and
unused; accepted updates consume their probe. Old tickets can neither change new cues nor
restore a released time binding. The UI keeps older running groups up to date even during a new
preparation; as soon as a node takes over a new cue, the old ticket binding ends.

Without a usable update, the node shows **Holdover** after five seconds and initially continues at the last rate.
After 15 seconds, with a clock running backwards, at the end of the connection or after an explicit release, it continues locally at the nominal rate.
Manual playback actions, pause, structural/project changes, a changed cue/source/range/quality identity or
decoder errors release the group on this node. File versions are checked at most every 500 ms and on updates.
Faders/blackout do not change the binding. Undo/redo and new network connections never reactivate it.
When all OnceClear targets have finished, the binding is released as well; OnceHold keeps its final frame.

Engine work and control run exclusively on the control owner. Decoders only read immutable time anchors;
GL stays in the context callbacks. Measurements change neither the session history nor PlaybackRevision.

## Deliberately limited initial scope

**No genlock and no guarantee of identical scanout frames.** Different GPUs, monitors, decoder latencies and
frame rates remain relevant. The decoder offset measures published CPU frames, not GPU/display latency.
The same time does not automatically make arbitrary shaders with random or external inputs deterministic.

Shared media time accepts cues with Follow switched off and video/GIF targets with manual speed and loop fade switched off. The manual speed scales the source position on the shared clock on all nodes.
Normal Timed Go and local operation also support Follow, loop fade and **Set tempo**. Shared Follow chains and
the transition phase need a separate extension of the ownership/decoder contract. Global beat/LFO/gesture time,
master effects, outgoing clips and transition progress stay local. Synchronized pause/seek/reverse during playback,
external SMPTE/LTC time, continuous automatic rejoining and device genlock are not implemented.

## Testing

Deterministic monotonic clocks check different offsets and ±1000 ppm clock drift over a simulated two minutes,
continuous time, bounded rate, convergence and release. TLS loopback checks capability barriers, tickets/probes,
missing updates, cancellation, local intervention, edit/undo and that nothing resumes automatically.
Generated video/GIF fixtures check holding/dropping, trimmed loops, final one-shot images, decoder identity and cleanup.
The GPU/UI suite starts through real node controls and checks ongoing updates as well as shader/video pixels in
preview and output, compact operation, explicit release and disconnect. Real LAN, long-term, multi-monitor and
4K load tests are still needed on site. See the [validation log](VALIDATION.md).
