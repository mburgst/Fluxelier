# Node previews and status monitoring · 0.38

The control UI shows the state of paired nodes and, optionally, small images of a selected output window. Desktop and node use the same renderer. Schema 14, preset 2 and control protocol 1 stay unchanged; the optional monitor extension has version 1.

## Usage

1. On the node, enable **Allow output preview images for the paired controller** under **Nodes → Host & output**. The permission is off at startup and reset when hosting stops; it is not stored.
2. On the control laptop, connect the node explicitly with invitation and certificate pin as before. The node card shows status and diagnostic data even without images.
3. Enable **Preview images** and choose the desired output window. If exactly one window exists at the first detection, it is preselected. Up to four local outputs can be chosen; one image stream is requested per node.
4. The default is **160 × 90 · 1 fps**, optionally **320 × 180 · 2 fps**. The image contains composition, effects, output profile/slices, master and blackout. The aspect ratio is preserved with black borders where needed.

Requests pause on the host tab or while the Nodes window is minimized. After three seconds, a remaining image is dimmed and marked **STALE IMAGE**. A closed or replaced output is never silently rebound to another window instance. Choose the output again after reopening it. Withdrawing the permission deletes the image and stops the requests; granting it again does not switch images back on automatically. After an image channel error, enable **Preview images** again. There is no automatic control reconnection or repetition of commands.

## Status and measurements

- Connection, age of the last control status response and RTT of the last request. Mere transfer chunk confirmations and preview images do not refresh status values. The RTT covers the network and node processing, without the local queue.
- Per output: dimensions, frames, FPS, age of the last render callback, CPU callback median/p95, effect passes and a shortened error message.
- Up to eight native decoders: layer/clip, frames, pause/end/error and the waiting time for the FFmpeg pipe. The time to first frame is additionally in the status protocol.
- Up to 60 local samples per selected output with the FPS range and the highest CPU p95. Changing the selection or layout resets the history. No persistent telemetry.

Status priority: offline, control response older than 3 s, output closed, renderer/decoder error, no output frames or none for more than 2 s, media clock in holdover, tracking phase error above 100 ms or decoder offset above 250 ms, and finally fewer than 20 FPS while the output is running. Blackout is a normal state. Clock details stay in the existing shared media time display. The thresholds are operating hints, not performance guarantees.

## Connection and resources

Monitor and control use separate TLS connections on the same port. Both check the same certificate pin and invitation key. In addition, a monitor ticket that is not stored binds the image channel to exactly the current control connection. At most one image channel per controller. Old or foreign tickets and a wrong order, version, layout, output or size are rejected. The monitor accepts no control commands. A control disconnect also ends its image channel; image channel errors stop neither control nor local playback.

A current host/layout check precedes every capture. Engine work runs on the UI control owner; waiting for GL asynchronously does not block it. The project, output configuration, profile, test pattern, permission generation and window instance are checked before and after the capture. Outdated or cancelled images are discarded. One pending capture per surface with a 750 ms deadline, one request per client and a request deadline of 2 s including its own queue. Independently of the UI, the server limits the rate to at most 1 or 2 images/s. After 60 s without requests, the channel expires; enabling it again starts a new image channel.

The GL callback finally draws the composition that has already been mixed into a small context-local texture. No new decoders, playback/undo changes or GL calls on the network thread. The framebuffer/texture is reused at the same size and released in a following render callback after five seconds without a capture, as well as on deinitialization. A context loss discards pending captures. UI bitmaps are released when replaced, switched off or closed.

Transport: bounded RGB24 in JSON/Base64, about 56 KiB per small and 225 KiB per large image plus metadata/TLS. At most about 56 or 450 KiB/s per node. Responses are limited to 256 KiB, requests to 2 KiB and exact sizes. No new image codec, no package and no storage of received images.

## Limits and testing

This is a reduced second presentation of the GPU composition, not a desktop screenshot and not proof of the actual display output. Fine pixel or calibration patterns can differ. Even the small GPU readback takes time; CPU callback values include this work but measure neither GPU nor display latency. No Full HD streaming, sound, remote desktop, automatic process restart or automatic troubleshooting.

Offline tests use pinned TLS loopback connections, blocked captures, permission/layout changes, old tickets and faulty frames. GPU/UI tests cover generated videos/shaders, mapping, orientation, effects/master/blackout, resource release, both image sizes, compact operation and preserved paused decoders. A physical LAN with several computers, several displays under load, 4K media and long continuous operation are not proven.
