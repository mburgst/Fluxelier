# Independent clip preview · 0.28

**Preview…** in the clip inspector opens a separate window while the main window stays usable. To select another clip without launching it, use the existing Select mode. Launching directly by clicking a tile still works as usual.

The preview supports generators, images, videos, GIFs and the existing local GLSL/Shadertoy import formats. YouTube clips are local videos once imported. File clips that are fitted automatically use their own decoder at 360p quality. With **Use original pixel size**, the preview decoder reads the original resolution. For this, the preview adopts the logical canvas size, crop and aspect ratio when it opens. With active output mapping, it renders this view within a pixel budget of 640 × 360 pixels. Video/GIF In/Out and Loop/OnceHold/OnceClear are taken from the chosen placement.

**Pause/Resume**, **Restart preview** and **Include saved effects** only affect the preview. The effect comparison respects the stored bypass of the clip, layer and master chains. The preview sits on black, blended normally at full opacity; other layers, the clip blend against their content, live master/layer faders and blackout are not represented here. The actual program view remains authoritative for those. Beat effects follow a separate preview clock with the frozen BPM.

**Go live** launches the current original clip at its In point through the existing launch and quantization path. It does not adopt the preview position that is currently visible. Settings are frozen when the window opens; opening Preview again shows the current state. Go live uses the original settings at that moment. The action is blocked after a project, clip or source change; moves within the same layer follow the original instance. Moves across layers and replaced clips are invalid.

## Resources and ownership

- `ClipAudition` binds to the original project, layer, clip and source identity, copies look and playback with independent IDs and creates its own engine. It never touches live frame or decoder objects.
- Both engines are only operated by the UI/control owner. Only an explicit Go live may send a command to the live engine. The preview creates no session history and no dirty flag.
- One preview window at a time. Before a new instance opens, the previous one is closed and its `MediaPool.DisposeAsync` is awaited, including decoders that were already replaced. Close stops the timer and engine, cancels media work and releases GL resources through the context life cycle.
- Natural end-of-file events in the preview are only processed in the private engine. Errors stay visible in the preview window; there are no automatic tool downloads.
- The snapshot copies settings, not the source file. External file changes remain visible, as with other local sources. Do not think of it as frozen media bytes.

This is a cue/audition analogy for silent visuals. It is not a second live deck, not a crossfader and not a background preload for seamless decoder handover. The trim timeline remains the separate tool for scrubbing and drafting In/Out.
