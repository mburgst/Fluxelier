# Presentation mode · from Fluxelier 0.53

![Presentation set with three feeds](images/presentation-mode.webp)

A set uses either **VJ** or **Presentation**. In Presentation, every matrix row plays its own playlist. A drinks menu, a schedule and advertising can run independently on different nodes, for example.

## Preparing a set and playing it locally

1. In the right-hand inspector, choose **Presentation** under **Set → Mode**. Changing the mode stops playback. The chosen mode is stored with the set.
2. Import images, videos or GIFs into a row and arrange them from left to right in display order. Empty slots are skipped. After the last slide, the row starts again with the first one. The initial eight rows can form eight feeds.
3. Open **Playlists** at the top and choose a feed. The initial **Feed defaults** are eight seconds for still images and 0.75 seconds for the transition. **Cut**, **Dissolve**, **Soft wipe** and **Push** are available. The transition duration can be set from 0 to 10 seconds.
4. **Selected slide** sets the advance condition, the duration and the transition *into* this slide. **After duration** counts from the actual start of the slide. **Clip end** waits for the end of the chosen In/Out range or of the file for video and GIF. With a fixed duration, a shorter video holds its last frame until the change. Each change starts after the previous transition at the earliest.
5. **Play from start** starts the chosen row at its first slide. **Play from slide** or a click on a matrix tile starts at that position. **Pause**, **Stop feed** and the status display each apply to the chosen feed. **Open feed output** puts this feed on the local primary output window. F11 toggles full screen there. The program preview follows the selected row.

## Playing one feed per node

1. Run Fluxelier 0.53 or later with FFmpeg on the target node. In the Nodes window, explicitly allow it to receive sets and pair the node as usual.
2. Prepare the Presentation set on the controller, select the nodes you want and choose **Stage current set on selected nodes**. Every selected node receives the same verified package with the set and its media library.
3. On each node card, use **Choose a feed for this node** and press **Activate staged set**. The choice binds the node to the stable row ID. If needed, choose an output profile for geometry and color correction. The monitor and full screen are set on the node.
4. Activation opens the set stopped. Select a slide on the node card and press **Play from slide**. From then on the feed runs on the node by itself, even if the controller disconnects. The card shows the current and the next entry. The assignment applies to the activated set in this instance.

[Pairing and node output](NETWORK_NODES.md) · [Package deployment and backup](NODE_DEPLOYMENT.md)

## Playback and compatibility

The control owner prepares at most the next slide for each running feed. On the change, it takes over that slide's first frame and decoder. During the transition the old slide occupies this additional slot. Feeds with a single still image keep showing it, single videos restart after their end. If the next slide is still loading at the change point, the feed holds the last frame. Decoding errors or a wait of 15 seconds lead to **Blocked**. Explicitly choosing a slide starts the next attempt.

The output renders exactly the chosen feed. Clip, layer and master effects are available, and master/blackout act last. Output profiles provide geometry and color correction. Live cameras, generators and shaders remain available as content in the set and are skipped when a playlist runs.

Schema 19 stores the set mode, the feed defaults and the settings per placed slide. Sessions 1–18 open as VJ sets and keep their existing content. Presentation sets and portable packages open stopped. The logged validation uses generated media, independent local render surfaces and paired loopback nodes. [Validation](VALIDATION.md)

The presentation benchmark measures render and source frame intervals during preloading and simultaneous transitions with 1, 4 and 8 feeds. [Method and results](PERFORMANCE_BENCHMARK.md#presentation)
