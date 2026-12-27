# Presentation mode · from Fluxelier 0.53

![Presentation set with three feeds](images/presentation-mode.webp)

A set uses either **VJ** or **Presentation**. In Presentation, every matrix row plays its own playlist. A drinks menu, a schedule and advertising can run independently on different nodes, for example.

## Preparing a set and playing it locally

1. In the right-hand inspector, choose **Presentation** under **Set → Mode**. Changing the mode stops playback. The chosen mode is stored with the set.
2. Import images, videos or GIFs into a row and arrange them from left to right in display order. Empty slots are skipped. After the last slide, the row starts again with the first one. The initial eight rows can form eight feeds.
3. Open **Playlists** at the top and choose a feed. The initial **Feed defaults** are eight seconds for still images and 0.75 seconds for the transition. There are [20 transitions](SHOW_PLAYBACK.md#transitions), from a cut to tiles and glitches. The transition duration can be set from 0 to 10 seconds. A **Schedule** limits the feed to weekdays, times and dates. [Schedule](UNATTENDED.md#schedule-for-slides-and-feeds)
4. **Selected slide** sets the advance condition, the duration, the transition *into* this slide and its own **Schedule**. **After duration** counts from the actual start of the slide. **Clip end** waits for the end of the chosen In/Out range or of the file for video and GIF. With a fixed duration, a shorter video holds its last frame until the change. Each change starts after the previous transition at the earliest.
5. **Play from start** starts the chosen row at its first slide. **Play from slide** or a click on a matrix tile starts at that position. **Pause**, **Stop feed** and the status display each apply to the chosen feed. **Open feed output** opens a window for this feed. Each feed can have its own, up to four on one computer, and **▾** next to **Open output** lists them all. F11 toggles full screen there. The program preview follows the selected row.

## Upright screens

Menu boards and information screens often hang upright. Choose the **Screen** of a feed under **Playlists → Feed defaults**:

| Screen | When |
| --- | --- |
| **Landscape** | The usual 16:9 screen |
| **Portrait** | Windows shows this screen upright (Settings → Display → Orientation) |
| **Portrait · turned right** | The screen hangs upright, turned clockwise, but Windows still treats it as landscape |
| **Portrait · turned left** | The same, turned counterclockwise |

![The three upright settings with what Windows shows and how the screen hangs](images/upright-screens.webp)

Clockwise and counterclockwise are meant from the front. If the picture stands on its head, choose the other one.

Each feed has its own setting, so an upright menu board and a landscape screen can run from one computer. The turned variants need no change in Windows and work with render nodes, too. They turn the output only. The preview shows the feed the way the audience sees it.

Upright feeds decode their slides at 9:16, with the same number of pixels as a landscape feed: 1080 × 1920 at 1080p. A landscape slide gets black bars above and below. **Size & position** and **Camera move** use the upright canvas. Recording, the virtual camera, Spout and LED lamps keep their 16:9 picture with the feed in the middle. With [output mapping](OUTPUT_MAPPING.md) on, the canvas and the profiles decide instead, and the choice is locked.

## Playing one feed per node

1. Run Fluxelier 0.53 or later with FFmpeg on the target node. In the Nodes window, explicitly allow it to receive sets and pair the node as usual.
2. Prepare the Presentation set on the controller, select the nodes you want and choose **Stage current set on selected nodes**. Every selected node receives the same verified package with the set and its media library.
3. On each node card, use **Choose a feed for this node** and press **Activate staged set**. The choice binds the node to the stable row ID. If needed, choose an output profile for geometry and color correction. The monitor and full screen are set on the node.
4. Activation opens the set stopped. Select a slide on the node card and press **Play from slide**. From then on the feed runs on the node by itself, even if the controller disconnects. The card shows the current and the next entry. The assignment applies to the activated set in this instance.

To let a computer open the set, place its outputs and play without an operator, see [Running without an operator](UNATTENDED.md).

[Pairing and node output](NETWORK_NODES.md) · [Package deployment and backup](NODE_DEPLOYMENT.md)

## Playback and compatibility

The control owner prepares at most the next slide for each running feed. On the change, it takes over that slide's first frame and decoder. During the transition the old slide occupies this additional slot. Feeds with a single still image keep showing it, single videos restart after their end. If the next slide is still loading at the change point, the feed holds the last frame.

A slide that cannot be decoded, or that shows nothing for 15 seconds, is left out, and the feed goes on with its other slides. The Playlists window names it. After 30 seconds it gets another chance, so a file on a network drive comes back by itself. If no other slide is left, the feed is **Blocked**: it keeps its last picture and tries again every 30 seconds. Choosing a slide by hand tries at once.

The output renders exactly the chosen feed. Clip, layer and master effects are available, and master/blackout act last. Output profiles provide geometry and color correction. Live cameras, generators and shaders remain available as content in the set and are skipped when a playlist runs.

A slide or feed that is outside its schedule is skipped. If nothing is due, the feed is in the state **Scheduled**, shows black and goes on by itself. Schema 19 stores the set mode, the feed defaults and the settings per placed slide, schema 46 the schedules and the screen of a feed. Sessions 1–18 open as VJ sets and keep their existing content. Presentation sets and portable packages open stopped. The logged validation uses generated media, independent local render surfaces and paired loopback nodes. [Validation](VALIDATION.md)

The presentation benchmark measures render and source frame intervals during preloading and simultaneous transitions with 1, 4 and 8 feeds. [Method and results](PERFORMANCE_BENCHMARK.md#presentation)
