# Portable sessions

## Collect a folder

Use **Save ▾ → Collect set folder…** or **Ctrl+K → Collect set folder…** when another computer should open the set directly from a transfer drive or a shared folder. This creates a normal set plus its originals. You do not need to create an archive or extract it onto the laptop.

1. Choose a parent folder. Fluxelier proposes a new subfolder and appends a number if the name is taken. An existing folder is never merged or replaced.
2. **Whole library** includes unplaced sources. **Used in set** keeps only resources used by the matrix and node patch inputs. Repeated placements share one copy. An unavailable or empty original blocks the selection that needs it. Relink it in **Media → This set**, or omit unused entries by choosing **Used in set**.
3. Review the total data and free space. These figures include the set file and the selected original files. Filesystem overhead, concurrent writes and quotas can affect the actual space available. An unknown free-space reading is shown explicitly. Hover over a file to see its source path.
4. Choose **Collect folder**. **Cancel operation** stops a pending copy. Move the entire completed folder, then open **session.mix.json** inside it with **Ctrl+O**. Playback starts stopped.

![Review of a transfer with one missing, unplaced original](images/collect-folder.webp)

The folder uses relative paths under `media/` with resource IDs as filenames to avoid name collisions. Playback copies and local cache paths are omitted. Devices remain local bindings, so check the available hardware on the other computer. Install the same build and any media tools on that computer. For a **.mixpack** archive or node deployment, use the separate workflow below.

The plan freezes a snapshot before inspecting files. Live playback, unsaved edits, history and the current save path stay in the original set. Later changes are outside the copy. A worker checks source sizes and modification times, streams the files once from their original locations, verifies the destination bytes with SHA-256 and publishes a new folder only after the checks pass. An interruption after publication leaves the completed folder in place. The ordinary set and resource limits apply. The archive size limits below apply to packages.

## Export a package

A `.mixpack` transfers a complete session including local media to another computer. Normally saved `.mix.json` sessions still reference files and stay small. A package contains a copy of the entire media library, including unplaced sources. It is an offline transfer format, not an automatic node distribution.

Schema 52 saves the movement, scale, duration and loop choice for [animated titles](MEDIA_LIBRARY.md#animated-titles). Older titles keep their motion. Schema 51 stores per-effect color blending and supports 24 × 24 grids. Schema 50 stores per-slice inputs. The set carries the applied geometry and input IDs. Separate output preset files are optional and stay outside the package. Schema 49 stores nested group effects and matte blends. Schema 48 introduced [layer groups](LAYER_GROUPS.md), per-clip column protection, up to 16 clip cue points and autopilot pass counts. This build opens packages from schema 6 through 52. Update the desktop and all participating nodes together before deploying newly saved sets. Keep an older copy if you need to open the set on an earlier installation.

## Usage

1. Choose **Save ▾ → Export portable package…** and specify the target file. **Save session…** or **Ctrl+S** saves a normal session as before.
2. The export copies the files with a progress display. The existing **Cancel operation** button also cancels package operations. Live control and playback remain possible during the preparation. Relink missing sources in the media library beforehand or remove unused entries.
3. Copy the finished `.mixpack` file to the target computer. Set up Fluxelier there and, for videos/images/GIFs, FFmpeg separately; the package contains no programs.
4. Open it with **Open ▾ → Open set or package…** or **Ctrl+O**. Fluxelier checks the package and copies the media into a separate local folder. Only then, if there are unsaved changes, the familiar **Save / Discard / Cancel** choice appears. With **Cancel**, the current session including playback is kept.
5. After the switch, all clips are stopped. Launch clips deliberately and choose the output locally. With the next **Save** or **Save session as…**, choose a session path. Since 0.51.6, Fluxelier copies the package media in use, including unplaced library entries, into the companion folder `<set name>.media` next to the `.mix.json`. Take both along when moving the set.

## Preserved data

Node patches store the graph, the editor positions and the optional shortcut in the set. Their inputs use the existing resource IDs. A package takes over referenced files together with the media library and opens patch tiles stopped. [Node patches](NODE_PATCHES.md)

Since 0.34, [node deployment](NODE_DEPLOYMENT.md) uses the same package validation for authenticated transfer. A smaller budget of 2 GiB and separate check/activation apply there; manual export/open remains available.

- Schema 21 stores the clip speed and optional beat length per video/GIF placement. Schema 22 adds clip cue points, title generators and polygon masks for slices. Schema 23 stores local Spout bindings. Schema 24 stores the two A/B effect chains and their bypass. Schema 25 adds the chosen look morphing pair. Schema 26 adds the 4K file media quality, schema 27 the node patches and schema 28 the original size with scaling and position per clip. Schema 29 adds the visual camera path with both framings, duration and wave parameters. Schema 30 adds the loop mode of the camera move and schema 31 its option **Ease in/out**. Schema 32 stores the two related times. Schema 33 adds the hold times at both turning points and schema 34 the optional return duration. Schema 35 adds optional acceleration and braking times for the return. Schema 36 stores the optional return path including wave height and number of oscillations. Schema 37 adds the waypoints for the outward and return moves. Schema 38 stores the curves through the waypoints of each direction. Schema 39 adds the smoothing strength per direction. Schema 40 stores optional point strengths for the outward and return moves. Schema 41 adds the smoothing before and after every waypoint in the direction of travel. Schema 42 stores an optional grip angle for both sides. Schema 43 adds the coupling of the angles per waypoint and direction of travel. Schema 44 adds the coupling to equal lengths. Schema 45 stores the proportional coupling including the ratio for grips shortened to zero. Newly exported packages need a build with schema 45 support, also on receiving nodes. [Clip playback](CLIP_PLAYBACK.md) · [Spout](SPOUT_DEPTH.md) · [Group effects](SHOW_PLAYBACK.md#editing-group-effects) · [Look morphing](PERFORMANCE_CONTROLS.md#look-morphing)
- Schema 19 stores the set mode as well as feed and slide settings. [Presentation](PRESENTATION.md)
- Schema 17 stores the column groups of the matrix. Schema 18 adds named, colored range groups with fixed rectangles and clip groups with stable member IDs. [Color groups](CLIP_MATRIX.md#color-groups)

- Schema 15 adds RGB/gamma correction, soft edges/blend gamma and slice stretch/fit/fill. Schema 16 adds clip definitions for local video inputs. A live input contains the local device identifier and, after loading, only starts on an explicit local launch. [Live inputs](LIVE_INPUTS.md)

- Schema 14 preserves the canvas, profiles, stable profile/slice IDs, layer selection, source rectangles and projective warp geometry. Monitor assignment, open windows and test patterns stay local. On every target computer, choose the desired profile under Outputs & mapping; there is no automatic deployment or frame sync.

- Layer, clip, resource and effect IDs, arrangement of up to 64 slots per layer, effect chains/order, parameters, pad colors, MIDI mappings, the pickup setting, tempo and launch grid.
- Performance macros including bindings, the XY pair, numeric LFOs, manual takeovers, selective looks and the stored gesture curve. The curve does not start automatically after an import; a running recording/playback and modulation phases are not part of a package.
- Schema 12 preserves A/B group IDs/names, the crossfader, layer routing and fade durations as well as cues with clip/look references. Schema 13 adds loop fade durations per placement and cue follow actions including stable jump targets. Prepared decoders, fading branches, loop heads, countdowns and queued cue starts are neither transferred nor started automatically.
- Library entries even without a placement; sources deliberately placed several times share the same file in the package. Different resources with identical file contents stay separate so that their identities are preserved.
- Local videos, images, GIFs, GLSL files and `.vmshader` including embedded image textures. YouTube videos and Shadertoy shaders that have already been imported are copied from the local cache; no link is retrieved during the transfer.
- Existing origin and attribution fields in the session and shader bundles as well as unchanged source files. Separate license/companion files that are not stored in the sources are not collected automatically. Third-party content you import keeps its licenses.

The export copies a snapshot on the control owner before the first background step. It changes neither running decoders/clip objects nor source paths, history, the save path or the unsaved status. Changes during the export belong to the next snapshot. Runtime data such as queued launches, physical MIDI positions, pause/time and node invitations are not transferred. Opening replaces the entire session and resets the edit history, like a normal session change.

## Format and publishing

Format version 1 is a ZIP with `manifest.json`, `session.mix.json` and `media/<Ressourcen-ID>.<Endung>`. The development build reads set schemas 6–52 in packages and migrates older ones to schema 52. Packages before schema 19 open as VJ sets. Existing column, range and clip groups are adopted. File-based media are streamed and copied unchanged. Live inputs are included as definitions in the session. The manifest contains the length and SHA256 of every file and of the session. Checksums detect damage.

Limits: 2,048 media files, 8 GiB per file, 32 GiB of media data in total, a 4 MiB session, a 1 MiB manifest and a 1 MiB ZIP directory. ZIP64 is supported. The directory size and number of entries are checked before the ZIP entry list is built; copy operations also check the length actually read. Only exactly expected paths derived from resource IDs are extracted. Duplicate/additional/missing entries, symbolic links, foreign paths, a wrong combination of type and extension, versions and checksums lead to an abort.

The export writes to its own temporary file next to the target and only replaces the target after it has been completed. The import writes to `%LOCALAPPDATA%/VideoMixer/Packages/.partial-<ID>` and only publishes a new `set-<ID>` folder after a complete check. A cancellation/error before publishing only removes its own temporary file or staging folder. Packages/cache folders that have already been completed are kept, even if the session switch is cancelled afterwards. A cancellation after publishing can therefore leave these finished data behind.

Every opening creates its own local copy. Saving with package media copies in the background and publishes the session with relative paths after the complete media copies. Running clips keep their sources. Further saves to the same target use the existing copies. Other media stay ordinary file references. Complete copies can be left behind after a late cancellation. There is no automatic cache cleanup. Older sessions can still refer to the package cache. Plan for additional media copies on the disk for the import, the export and the first save from a package.

## Testing and next steps

Offline tests check the transfer with removed originals, unplaced resources, multiple placements, equal contents with different IDs, preserved effects/MIDI, frozen snapshots, damaged/manipulated archives, size limits and cancellation without a damaged export target. The GPU/UI test only uses generated fixtures and checks media playback on the preview and output as well as the save prompt. Details and results are in [VALIDATION.md](VALIDATION.md).

Archive export and import still lack a free-space preview, partial selection, transfer resumption and automatic cache cleanup. [Node deployment](NODE_DEPLOYMENT.md) is a separate, authenticated operation. No proof for several physical computers, large 4K media or maximum package sizes. Existing decoder/shader limits also apply to package media; the package check does not replace a complete decoding or GPU compilation check of every content.
