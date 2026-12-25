# Control laptop and render nodes · 0.38

![Card of a connected render node in the control view](images/render-nodes.webp)

Since 0.38, [node monitoring](NODE_MONITORING.md) adds ongoing status diagnostics and small opt-in previews of a selected output. The image channel has its own pinned TLS connection, belongs exclusively to the current controller and needs separate host permission. Images contain output mapping, master and blackout; this is not desktop capture and not video transmission with guaranteed latency.

Since 0.37, the optional [media time extension 1](NODE_MEDIA_TIME.md) adds shared continuous media time and bounded drift correction for explicitly started node cues. It does not change the operating system clock, the session file or local playback after a disconnect. Follow, loop crossfades and the global beat/transition phase are excluded in this mode.

From 0.31, the node executable also uses the shared show/fade/A-B/cue path, from 0.32 including loop crossfades and locally started cue sequences. The network contract stays at version 1: the optional deployment extension 1 has added media and set transfer since 0.34. Since 0.35, cue extension 1 adds shared Prepare/Ready/Go commands. Since 0.36, timing extension 1 adds clock measurement and coordinated future cue starts. Remote A/B, a shared beat phase and frame lock are still missing. Existing remote clip launches use the locally stored fade duration; the node prepares cues locally. A manual remote clip launch or stop cancels a running cue sequence through the same engine path. Losing the connection does not stop local playback or Follow.

This is an additional mode next to local operation: a control laptop connects to up to eight render computers. Every node has its own session, media, decoders, GPU and output, so different screen resolutions are independent of each other. Small control commands and status messages are transmitted, no video images.

## Already implemented

- **Fluxelier.Node.exe** starts hosting and a local output window and shows **Host & output** with the instance name and IP/TCP port. The mixer stays available for managing the session and media; this is not a headless service. Without arguments, the computer name serves as the instance name. **Apply name** changes the name even while hosting, without changing playback or layout IDs.
- **Nodes → Host & output** also starts or stops hosting in the normal app. Default port: TCP 45777, IPv4. A normal start of **Fluxelier.exe** does not enable hosting. Only opening the Nodes window begins a local discovery search; **Search LAN automatically** turns it off.
- **Nodes → Control nodes → Find & pair a node** searches for running, visible nodes on the LAN. Selecting one takes over its IP and port. Alternatively, enter the IP/hostname and TCP port manually. Then paste the **Pairing code** copied on the node and choose **Connect**. A complete `vmix://` invitation is still accepted and also contains the address and port.
- Discovery never connects nodes automatically. Several paired nodes can be selected; group commands go to the selected targets in parallel. Each response is evaluated individually: a failed node does not prevent the responses of the others.
- Per node: layer/clip selection by name, launching a single clip, stopping a layer and its opacity. For the group: columns 1–64, Stop all, Blackout/Show, cancelling queued launches and master opacity. Controls in the node window take effect with **Apply**; the local controls can still be used directly.
- Status about once per second: session, running clips, master, blackout, launch grid, queue, decoder quality, output window size in pixels, FPS and playback errors. Since 0.38, a separate opt-in image channel adds small remote previews to the node cards. The preview in the main window still belongs to the local computer.
- Even without hosting, **Host & output** offers a local screen selection, full screen and re-reading the monitors. F11/Esc still work in the output window. Since 0.33, output mapping supports custom canvas aspect ratios, slices and profiles.
- Losing the connection neither stops nor starts local playback. There is no automatic reconnection and no repetition of unconfirmed commands. Reconnecting shows the current state without launching clips again.

## Example: 1080p on the left, 4K in the middle, 1080p on the right

```powershell
.\Fluxelier.Node.exe --name "Left screen"
.\Fluxelier.Node.exe --name "Middle 4K" --port 45779
.\Fluxelier.Node.exe --name "Right screen" --no-discovery
# The same mode with the normal executable:
.\Fluxelier.exe --node --name "Left screen"
```

Names may contain 1–96 characters without control characters. CLI ports: 1024–65535. Invalid options show a dialog and open no host. Several instances on one computer need different TCP ports; each has its own instance ID and invitation. Names, endpoints and pairing data are currently not stored in sessions. `--no-discovery` keeps manual pairing available.

1. Provide the same app version on all computers and set up FFmpeg separately on every render computer. Open the desired session on every node and check its media.
2. On every render computer, choose the connected screen under **Nodes → Host & output** and use **Show output**. The screen determines the output area. The set selects the file media quality separately, up to 3840 × 2160 at 30 FPS. Generators and shaders are calculated at the render resolution. [4K file sources and camera moves](EFFECT_PARAMETERS.md#camera-move-across-an-image-or-video)
3. Assign a name such as "Left", "Middle" or "Right" and choose **Start hosting**, or use the node executable. Select the matching LAN address in **Network interface**; 127.0.0.1 only works on the same computer. Windows firewall rules are not changed automatically.
4. Use **Copy pairing code** and transfer the code to the control laptop. It contains the access key and the certificate pin and should only be given to the intended operators. On the control laptop, select the node that was found or enter the IP manually, paste the code and choose **Connect**. Alternatively, use **Copy invitation**. Repeat this for the other nodes.
5. Choose the targets with the checkboxes. **▶ 02** then launches the second column on each of them. The content of this column may differ per node. The layer and clip of a single node can also be chosen separately.
6. **Disconnect** ends the control connection but keeps the output running. **Stop hosting** on the node ends its listener and revokes the invitation. Closing the Nodes window keeps locally enabled hosting active; quitting the app ends it.

A node accepts one controller at a time. Several control surfaces with ownership handover are not implemented yet. Existing local MIDI control stays local; forwarding controller mappings to remote nodes will follow later.

## Coordinated starts

Since 0.36, **Timed Go** adds fresh monotonic clock measurements, a shared future arm/commit time, a countdown and the confirmed deviation at the owner. The operating system time is left untouched. Outdated or uncertain measurements and missed deadlines are rejected; partial starts remain possible if something fails. [Usage, thresholds and limits](NODE_TIMING.md).

## Jointly prepared cues

Since 0.35, every node card offers a cue selection. **Prepare selected cues** holds the sources ready on all selected nodes; **Go prepared cues** checks the whole group once more and starts the unchanged plans immediately. No local beat grid, no frame synchronization and no distributed atomic commit. Partial starts and unconfirmed responses stay visible and are never repeated automatically. [Usage and ownership contract](NODE_CUES.md).

## Providing media

Since 0.34, the controller can transfer sets and media with [node deployment](NODE_DEPLOYMENT.md), verify them and activate them separately. Otherwise, media must already be accessible on the respective node. Session and media can be copied with the same relative folder structure. Normal file paths to a shared storage are also possible if every render computer can access it. Resolve different drive mappings with the existing relinking if needed. **Media library → Missing only** helps to find missing sources.

Deployment only writes to its own generated cache paths; no arbitrary remote paths and no program starts. A shared storage is not a download cache: its availability and read rate affect every decoder. Media stored locally decouple playback from the storage network; manual copies remain possible in addition to the verified package transfer.

## Independent and panorama

**Independent:** separate content or a separate composition per screen. The implementation in 0.12 is the first controllable step towards it. Portable media packages and separately prepared cue assignments are available; permanently named controller groups remain open.

**Panorama:** since 0.33, a shared canvas, local profile selection, source rectangles and a projective four-point warp are available. [Outputs & mapping](OUTPUT_MAPPING.md) applies to desktop and node alike. Three 16:9 screens of the same size can get equal logical thirds, even if the middle one has more pixels. Alternatively, profiles can use their own layers. Geometry travels with the set/package and is assigned to a monitor locally on every computer; since 0.34, deployment can transfer the profiles together with the media and select a profile on activation. Edge blending has been available per output profile since schema 15. A profile resolution does not change the Windows display mode.

A panorama additionally needs a common content version and time base. Status and further steps:

1. Extend the existing package distribution with deduplicated content, delta transfers and cache management. Fully verified packages are already activated separately.
2. Since 0.35: cue preparation with feedback from all intended nodes. Changes to the session or targets invalidate old preparations; a final joint check precedes the single Go.
3. Since 0.36: clock alignment with RTT/offset/uncertainty measurement and a common future start time for prepared decoders. Since 0.37: optional shared shader/video time and continuous drift correction. Missing readiness and deadlines that are too late are visibly rejected; a shared Follow/loop crossfade phase and display genlock remain open.
4. Test the canvas/slice geometry, which has been deployable as a package since 0.34, with test patterns, different DPI/resolutions and real material on several computers. So far, the network status only shows the primary local output window.

**Current group starts are not frame-synchronous.** Ordinary clip and column launches follow the local Immediate/Beat/Bar grid. Prepared node cues start at once with an immediate Go, or at the aligned future time with Timed Go, and take over their decoders; neither synchronizes frames. The same BPM alone synchronizes neither beat phase nor video frames. Genlock, frame lock, automatic failover output and a gapless panorama are not promised.

## Technical limits and life cycle

Discovery uses IPv4 multicast **239.255.77.77:45778/UDP**, TTL 1, on active IPv4 interfaces. A host answers search requests by unicast with the protocol version, request nonce, instance ID, name and TCP port. The target address is taken from the UDP sender. Neither the access key nor the certificate pin is announced publicly; names and discovery responses are unconfirmed hints, not a trust decision. Only the separately copied pin verifies the TLS endpoint before the key is sent. Background: [.NET multicast membership](https://learn.microsoft.com/en-us/dotnet/api/system.net.sockets.udpclient.joinmulticastgroup?view=net-10.0).

Automatic searches run about every 6 seconds while the control tab is visible; a single search takes at most 1.2 seconds after sending. At most 64 addresses, 256 response packets per search and 1024 bytes per packet. Response packets are never larger than requests, and the host limits how often it responds. Several network interfaces can show the same node under several addresses. While searching, entries expire after 15 seconds without a response; there is no persistent device list, no subnet or port scan, and no automatic pairing or reconnection. Closing the Nodes window ends the search and the controller connections, but not hosting that was explicitly enabled.

Discovery requires a local network that allows multicast; client isolation, VPNs, VLAN boundaries or firewalls can prevent it. Manual IP connections only need the chosen TCP port and the pairing code. **Allow LAN discovery** and **Refresh addresses** are available on the node; after a change of the active network adapters, switch discovery off and on so that the memberships are set up again. Firewall rules are not created automatically. IPv6 discovery is not implemented yet.

Since 0.15, complete sessions including media can be [exported as `.mixpack` and opened locally](SESSION_PACKAGES.md); since 0.33 they also contain output profiles and panorama crops. This allows a manual transfer to every render computer, for example by USB or a file share. The packages contain no node invitations; hosting/connection and monitor selection still take place on the target computer. Since 0.34, authenticated node deployment complements this manual path. Frame synchronization remains open.

`Fluxelier.Network` is a separate C# library that references Core and only uses existing .NET libraries. TCP with TLS 1.2/1.3, a random 256-bit access key and SHA256 pinning of the certificate generated at every hosting start. Invitation and key are not stored in sessions or log files. No certificate authority is installed, no HTTPS proxy and no cloud. Windows needs a temporary key container for Schannel; the certificate object manages it without `PersistKeySet`. Background: [Microsoft's SslStream notes](https://learn.microsoft.com/en-us/dotnet/core/extensions/sslstream-troubleshooting).

The protocol has its own version 1; the session format is schema 14. Authentication precedes every access to the engine. Message lengths, concurrently accepted connections and waiting times are bounded. Sequence numbers prevent the same message from being executed again within a connection. A timeout can mean that a command already took effect but its confirmation is missing; it is therefore not repeated automatically.

A layout token changes with structural changes and session changes. Commands with an old token are rejected and receive a current snapshot. Single clips are addressed by stable layer/clip IDs. All engine accesses run on the UI/control owner; network threads never call GL. A connection error becomes visible as an offline state. The current state is an explicitly paired LAN prototype, not a headless Windows service; transfer and activation are triggered explicitly.

## Testing

Automated tests use real TLS sockets over loopback with two independent engine instances and no external computers. Covered: pin/key, exclusive controller, rejected oversized frames and sequence repetitions, old layouts, identity-based clips, the local launch grid, parallel targets, reconnecting without a retrigger and shutting down the host without stopping playback. The GPU test pairs the actual Nodes window with the actual app dispatcher and checks master, column launch and blackout on preview and output.

Physical networks, three computers/monitors, mixed 4K/1080p outputs, packet loss, long-term operation and panorama must be tested separately. UI captures: `artifacts/nodes-control.png`, `artifacts/nodes-host.png` and `artifacts/faders-matrix.png`.
