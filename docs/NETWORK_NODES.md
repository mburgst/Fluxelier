# Control laptop and render nodes

![Three render nodes with their pictures in the Nodes window](images/render-nodes.webp)

A control laptop connects to up to eight render computers. Every node has its own set, media, decoders, graphics card and output, so different screen resolutions are independent of each other. Small control commands and status messages travel over the network. Pictures of the outputs only travel as small previews, and only if the node allows it.

A node plays by itself. Losing the connection neither stops nor starts anything there, and Follow goes on.

## The Nodes window

**Control nodes** shows one card per node. The bar above the cards speaks for all ticked nodes, and its three pages change what the cards offer:

| Page | For the ticked nodes together | On every card |
| --- | --- | --- |
| **Play** | Columns 1–64, master, cancelling queued starts | Layer, clip, **Play**, **Stop** and the opacity of the layer |
| **Cues** | **Prepare**, **Go** at once or together in 2, 3 or 5 seconds, **Cancel** | The cue of this node and how far it is |
| **Send set** | **Send this set** with all its media | Progress, the output or feed of this screen, **Open on this node** |

**Stop all** and **Blackout** stay at the top on every page. Blackout turns the ticked nodes black, and shows them again when all of them are black. Master and opacity work while you move them.

A card shows the output of its node, the open set, the size and frame rate of the output, and what is playing. The word next to the dot names the most important thing first: *Running*, *Blackout*, *No output open*, *Error*, *No answer*. A click on it opens the numbers behind it. The **⋯** menu turns the picture off or makes it smaller, compares the clock and ends the connection.

If a connection breaks, the card says so and offers **Connect again**. That uses the invitation of this card, which only stays in memory while the card exists. Nothing reconnects by itself, and no command is ever repeated.

**This computer** offers the computer in front of you as a node. **Start** opens the TCP port (45777 by default, IPv4). **Stop** closes it and makes the invitation invalid. A new name counts as soon as you press Enter. A normal start of Fluxelier never opens the port.

## Connecting a node

1. On the render computer, open **Nodes → This computer** and choose **Start**. If it has several addresses, choose the one in the network of the control laptop. **Copy invitation** puts the address and the key into the clipboard.
2. On the control laptop, open **Nodes → Add a node**, paste the invitation and choose **Connect**.

**Copy pairing code** copies only the key. The address then comes from the list of computers that were found in the network, or you type it. The search runs while **Add a node** is open; **Keep searching this network** turns it off. It never connects anything by itself.

The invitation is a key to the render computer. Give it only to the person who controls the show. Windows firewall rules are not changed automatically.

Under **The controller may also**, the node decides whether it can be found in the network, whether it shares a small picture and whether it accepts sets. The last two turn themselves off when hosting stops.

A node accepts one controller at a time. Local MIDI control stays local.

## Example: 1080p on the left, 4K in the middle, 1080p on the right

```powershell
.\Fluxelier.Node.exe --name "Left screen"
.\Fluxelier.Node.exe --name "Middle 4K" --port 45779
.\Fluxelier.Node.exe --name "Right screen" --no-discovery
# The same mode with the normal executable:
.\Fluxelier.exe --node --name "Left screen"
```

Names may contain 1–96 characters. Ports: 1024–65535. Invalid options show a dialog and open no host. Several instances on one computer need different ports; each has its own invitation. Names, addresses and pairing data are not stored in sets. `--no-discovery` keeps the computer out of the search, and the invitation still works.

**Fluxelier.Node.exe** starts hosting and a local output window and opens **This computer**. The mixer stays available for the set and its media; this is not a headless service. Without arguments, the computer name is the name of the node.

1. Install the same version on all computers and set up FFmpeg on every render computer. Open the set there and check its media, or send it from the control laptop.
2. On every render computer, choose the screen under **This computer → Output of this computer** and use **Show output**. The screen determines the size of the output. The set decides about the media quality separately, up to 3840 × 2160. [4K file sources and camera moves](EFFECT_PARAMETERS.md#camera-move-across-an-image-or-video)
3. Connect the nodes as described above.
4. Tick the nodes that take part. **▶ 02** then starts the second column on each of them. The content of this column may differ per node.
5. **Disconnect** in the menu of a card ends the connection and leaves the output running. Closing the Nodes window keeps hosting active; closing Fluxelier ends it.

## Cues on several nodes

On the **Cues** page, every card offers the cues of its node. **Prepare** loads them on all ticked nodes without a change on the outputs. **Go** checks the whole group once more and starts it, either at once or together at a common moment. [Prepared cues](NODE_CUES.md) · [Common start](NODE_TIMING.md) · [Keeping media in step](NODE_MEDIA_TIME.md)

This is neither frame synchronization nor a distributed transaction. If something fails in between, some nodes can have started and others not. The cards show it, and nothing is repeated by itself.

## Providing media

The **Send set** page transfers the open set with its media, checks it and lets you open it per node. [Sending sets](NODE_DEPLOYMENT.md) Otherwise, media must already be accessible on the respective node. Session and media can be copied with the same relative folder structure. Normal file paths to a shared storage are also possible if every render computer can access it. Resolve different drive mappings with the existing relinking if needed. **Find them…** in the Media tab helps with missing files.

Deployment only writes to its own generated cache paths; no arbitrary remote paths and no program starts. A shared storage is not a download cache: its availability and read rate affect every decoder. Media stored locally decouple playback from the storage network; manual copies remain possible in addition to the verified package transfer.

## Independent and panorama

**Independent:** separate content or a separate composition per screen. The implementation in 0.12 is the first controllable step towards it. Portable media packages and separately prepared cue assignments are available; permanently named controller groups remain open.

**Panorama:** since 0.33, a shared canvas, local profile selection, source rectangles and a projective four-point warp are available. [Outputs & mapping](OUTPUT_MAPPING.md) applies to desktop and node alike. Three 16:9 screens of the same size can get equal logical thirds, even if the middle one has more pixels. Alternatively, profiles can use their own layers. Geometry travels with the set/package and is assigned to a monitor locally on every computer; since 0.34, deployment can transfer the profiles together with the media and select a profile on activation. Edge blending has been available per output profile since schema 15. A profile resolution does not change the Windows display mode.

A panorama additionally needs a common content version and time base. Status and further steps:

1. Extend the existing package distribution with deduplicated content, delta transfers and cache management. Fully verified packages are already activated separately.
2. Since 0.35: cue preparation with feedback from all intended nodes. Changes to the session or targets invalidate old preparations; a final joint check precedes the single Go.
3. Since 0.36: clock alignment with RTT/offset/uncertainty measurement and a common future start time for prepared decoders. Since 0.37: optional shared shader/video time and continuous drift correction. Missing readiness and deadlines that are too late are visibly rejected; a shared Follow/loop crossfade phase and display genlock remain open.
4. Test the canvas/slice geometry, which has been deployable as a package since 0.34, with test patterns, different DPI/resolutions and real material on several computers. So far, the network status only shows the primary local output window.

**Current group starts are not frame-synchronous.** Ordinary clip and column launches follow the local Immediate/Beat/Bar grid. Prepared node cues start at once, or together at a common moment, and take over their decoders; neither synchronizes frames. The same BPM alone synchronizes neither beat phase nor video frames. Genlock, frame lock, automatic failover output and a gapless panorama are not promised.

## Technical limits and life cycle

Discovery uses IPv4 multicast **239.255.77.77:45778/UDP**, TTL 1, on active IPv4 interfaces. A host answers search requests by unicast with the protocol version, request nonce, instance ID, name and TCP port. The target address is taken from the UDP sender. Neither the access key nor the certificate pin is announced publicly; names and discovery responses are unconfirmed hints, not a trust decision. Only the separately copied pin verifies the TLS endpoint before the key is sent. Background: [.NET multicast membership](https://learn.microsoft.com/en-us/dotnet/api/system.net.sockets.udpclient.joinmulticastgroup?view=net-10.0).

Automatic searches run about every 6 seconds while the control tab is visible; a single search takes at most 1.2 seconds after sending. At most 64 addresses, 256 response packets per search and 1024 bytes per packet. Response packets are never larger than requests, and the host limits how often it responds. Several network interfaces can show the same node under several addresses. While searching, entries expire after 15 seconds without a response; there is no persistent device list, no subnet or port scan, and no automatic pairing or reconnection. Closing the Nodes window ends the search and the controller connections, but not hosting that was explicitly enabled.

Discovery requires a local network that allows multicast; client isolation, VPNs, VLAN boundaries or firewalls can prevent it. Manual IP connections only need the chosen TCP port and the pairing code. The node decides under **Find this computer in the network** whether it answers; after a change of the active network adapters, switch discovery off and on so that the memberships are set up again. Firewall rules are not created automatically. IPv6 discovery is not implemented yet.

Since 0.15, complete sessions including media can be [exported as `.mixpack` and opened locally](SESSION_PACKAGES.md); since 0.33 they also contain output profiles and panorama crops. This allows a manual transfer to every render computer, for example by USB or a file share. The packages contain no node invitations; hosting/connection and monitor selection still take place on the target computer. Since 0.34, authenticated node deployment complements this manual path. Frame synchronization remains open.

`Fluxelier.Network` is a separate C# library that references Core and only uses existing .NET libraries. TCP with TLS 1.2/1.3, a random 256-bit access key and SHA256 pinning of the certificate generated at every hosting start. Invitation and key are not stored in sessions or log files. No certificate authority is installed, no HTTPS proxy and no cloud. Windows needs a temporary key container for Schannel; the certificate object manages it without `PersistKeySet`. Background: [Microsoft's SslStream notes](https://learn.microsoft.com/en-us/dotnet/core/extensions/sslstream-troubleshooting).

The protocol has its own version 1; the session format is schema 14. Authentication precedes every access to the engine. Message lengths, concurrently accepted connections and waiting times are bounded. Sequence numbers prevent the same message from being executed again within a connection. A timeout can mean that a command already took effect but its confirmation is missing; it is therefore not repeated automatically.

A layout token changes with structural changes and session changes. Commands with an old token are rejected and receive a current snapshot. Single clips are addressed by stable layer/clip IDs. All engine accesses run on the UI/control owner; network threads never call GL. A connection error becomes visible as an offline state. The current state is an explicitly paired LAN prototype, not a headless Windows service; transfer and activation are triggered explicitly.

## Testing

Automated tests use real TLS sockets over loopback with two independent engine instances and no external computers. Covered: pin/key, exclusive controller, rejected oversized frames and sequence repetitions, old layouts, identity-based clips, the local launch grid, parallel targets, reconnecting without a retrigger and shutting down the host without stopping playback. The GPU test pairs the actual Nodes window with the actual app dispatcher and checks master, column launch and blackout on preview and output.

Physical networks, three computers/monitors, mixed 4K/1080p outputs, packet loss, long-term operation and panorama must be tested separately. UI captures: `artifacts/nodes-control.png`, `artifacts/nodes-host.png` and `artifacts/faders-matrix.png`.
