# Fluxelier in detail

The complete feature set, how to use it and the known limits. For a short introduction, see the [README](../README.md).

An independent open source VJ project for the Innovation Day on **6 November 2026**. Windows first, C#/.NET 10 and Avalonia. No game engine, no audio output. Established workflows such as the clip matrix and layer mixing serve as orientation; design, code and demo shaders are original.

**Fluxelier** has been the chosen provisional product name since version 0.18 (previously VideoMixer). The interface, Windows executable and release packages carry this name. The solution, projects and namespaces have also been called Fluxelier since December 2026. The `VIDEOMIXER_*` configuration, existing data paths and file formats remain compatible; existing sessions and media do not need to be renamed or moved. [Naming decision](NAME_IDEAS.md).

## Getting started

**Development build · set schema 52.** The toolbar opens **Media**, **Show**, **Perform** and **Nodes**. Widen the inspector by dragging its divider. **Ctrl+M** lets you pick a control and assign a key or MIDI input in place. Press **Enter** on a focused value bar to type an exact value. Double-clicking its number opens the same editor without first moving the fader. [Controller setup](MIDI_CONTROL.md)

**Matrix.** [Fold nested groups](LAYER_GROUPS.md#collapse-groups-in-the-matrix) to keep playback status in one row. [Review a column](CLIP_MATRIX.md#review-a-column) to see protected cells, pending changes and hidden layers. Transfer eligible targets to an unsaved cue draft. A [Blank clip](MEDIA_LIBRARY.md#blank-clips) lets a column or cue switch a layer to transparency without changing its fader. Use matching builds on machines that need to render this new source.

**Live controls.** Use **Ctrl+Space** or the footer to [pause local VJ clips together](TRANSPORT.md#pause-clips-together). Pausing cancels queued starts and Follow. Resume leaves individually paused, relaunched and stopped layers alone. Press **F1** to [search shortcuts and learned keys](CLIP_MATRIX.md#keyboard-reference) by action or clip name.

**Workspaces.** Use the **Workspaces** button in the **Program** header to switch between **Prepare** (a wider Media tab and normal tiles) and **Live** (hidden inspector and compact tiles). Each slot saves the inspector tab, width, visibility and tile size on this computer. **Reset** restores the slot's defaults for the next switch. Playback, **Lock edits** and **Booth view** stay as they are. [Save and recall layouts](SHOW_PREPARATION.md#workspaces)

**Preparing a show.** Browse folders and generators beside the matrix. [Animated PNG](MEDIA_LIBRARY.md#animated-png) supports transparency, scrubbing and playback with the `.apng` extension. Ordinary `.png` files stay still. Under **Media → This set**, search by name or path and filter by missing originals, unused sources or assigned playback copies. **F5** in the source grid or search box checks the files again. The copy filter shows assignments, which still require matching file versions. Compatible Hap, Hap Alpha and Hap Q movies can use packed textures. Performance depends on storage and graphics hardware. [Media browser and copies](MEDIA_LIBRARY.md)

**Checking a schedule.** In Presentation mode, choose **Playlists → Check time…**. Enter a local date and time to see the eligible slides and the next possible opening of a waiting feed. This view does not change the system clock or start playback. [Schedules](UNATTENDED.md)

**Local setup.** Find [Video decoding](VIDEO_DECODING.md) with **Ctrl+K** to try D3D11 for new H.264, HEVC and AV1 players and inspect software fallbacks. [Controller profiles](MIDI_CONTROL.md) shows the ports, setup and controls of thirteen built-in layouts, including configurable inputs for Akai MIDImix and Midi Fighter Twister. Import [ISF and local GLSL fragments](LOCAL_SHADERS.md) as generators, adjustment clips or effects.

Schema 52 saves [Text clip movement](MEDIA_LIBRARY.md#animated-titles) with adjustable duration, scale and looping. Copy a title style while keeping each caption or swap the colors of a gradient. **Ctrl+Shift+F** opens the [matrix overview](CLIP_MATRIX.md#matrix-overview) for all 64 columns. [Ctrl-drag](CLIP_MATRIX.md#copy-while-dragging) duplicates a selection in one edit.

Schema 51 saves the [blend of each effect with its input](EFFECTS.md#mix-an-effect-with-its-input). Choose from 24 color modes in effect cards and patch nodes. Older sets use Normal. **Layer groups → Edit** routes all current members to A, B or Outside in [one undoable edit](LAYER_GROUPS.md#route-a-whole-group).

Schema 50 adds [slice inputs and output presets](OUTPUT_MAPPING.md#choose-an-input-per-slice). In VJ mode a slice can follow the profile, take Program, or follow a layer or nested group by ID. Older slices follow their profiles. The separate `.output.json` preset files transfer screen geometry and matching between sets.

Schema 49 stores [effects on nested groups](LAYER_GROUPS.md#effects-across-several-layers) and [alpha and luma mattes](BLENDING.md#matte-modes). Older groups open with empty, enabled chains. The mapping editor can [select the members of a group](OUTPUT_MAPPING.md#route-a-group-of-layers) for a profile. [Confirm Stop all](SHOW_PREPARATION.md#confirm-stop-all-under-edit-lock) protects the live desk when edits are locked.

Schema 48 adds [nested layer groups](LAYER_GROUPS.md), [per-clip column protection](SHOW_PREPARATION.md#column-launch-protection), [16 cue points](CLIP_PLAYBACK.md) and [pass counts](AUTOPILOT.md). Sessions 1–47 and packages 6–47 still open. Existing cue positions keep their numbers. Older sets start with no nested groups and no individually protected clips.

Schema 47 adds title styling and motion, color fills, eight cue points, additional transitions, crossfade settings, sound and custom modulation, relative MIDI encodings and full-size playback copy flags. Older sets open with migration defaults. Update both application and nodes before sharing newly saved sets.

**Windows version 0.73.0.** The shared ZIP for **Fluxelier.exe** and **Fluxelier.Node.exe** is located at `artifacts/releases/Fluxelier-0.73.0-win-x64.zip`. The virtual Windows 11 camera is included in the package. Both executables need a separately installed **.NET 10 Runtime for Windows x64**. [Release builds and verification](RELEASES.md)

**Running a show.** A compact matrix, Program with cue controls and scopes, a moving cue rehearsal, Go after the current loop and 16 cue points per video or GIF clip. Add text, countdowns and lower thirds under **Media → Generators** and edit them in **Clip**. The effect chain adds alpha contours, directional and radial blur, freeze and beat stutter, directional particles, RGB/luma curves, masked 3D LUTs and your own ISF or GLSL filters. Slices support free polygon masks. [Show](SHOW_PLAYBACK.md) · [Effects](EFFECTS.md) · [Output mapping](OUTPUT_MAPPING.md)

The **Audio** tab listens to a sound input or to everything the computer plays. Eleven level and frequency signals plus Onset can move macros. The Routed page lists assignments. Pausing **Drive macros** leaves tempo tracking and recording available. [Sound input](AUDIO.md) **MIDI → OSC…** offers OSC and OSCQuery for companion software on the same Windows computer. [Local control](PERFORMANCE_CONTROLS.md#osc)

The clip transport adds reverse, ping-pong and a temporary beat looper. Clip keyframes control effects and manual speed ramps. Local video proxies can be explicitly assigned to an original source. [Clip playback](CLIP_PLAYBACK.md)

**From source:** you need the .NET 10 SDK.

In the development build, the VJ program preview gives local outputs priority when several layers are visible and long frame intervals start to accumulate there. Meanwhile, the preview targets 30 FPS. It returns to its regular rate after recovery. The tooltip of the FPS counter shows the throttling. [Method and results](PERFORMANCE_BENCHMARK.md#adaptive-program-preview)

In the development build, **New node patch…** on a VJ tile creates a custom signal path with up to eight sources. Inputs, effects and mix nodes can be wired freely, checked separately in the preview and launched in the grid by keyboard or MIDI. [Node patches in the grid](NODE_PATCHES.md)

```powershell
dotnet run --project src/Fluxelier.Desktop
```

Alternatively, open `Fluxelier.slnx` in a Visual Studio version that supports .NET 10 and choose `Fluxelier.Desktop` as the startup project.

For a fresh copy:

```powershell
dotnet restore --locked-mode
./scripts/Install-Ffmpeg.ps1
dotnet run --project src/Fluxelier.Desktop
```

The FFmpeg installer explicitly downloads an LGPL build from BtbN, verifies its SHA256 and its build and license information, and stores the origin in `tools/ffmpeg/origin.json`. Nothing is downloaded when the app starts. Alternatively, point `VIDEOMIXER_FFMPEG` to your own `ffmpeg.exe`. FFmpeg stays outside the Git repository and is not published with the application automatically.

For the optional YouTube import, also provide Python 3.11+ and Node.js 22+ and run `./scripts/Install-YoutubeTools.ps1`. The installer uses an isolated environment in `tools/youtube/`, pinned package versions and SHA256 verification; no changes to global Python packages and no downloads when the app starts. See [YouTube import](YOUTUBE_IMPORT.md).

## Feature overview

- **Autopilot.** **Autopilot** below the matrix changes the clips of all layers by itself: after beats, after a time or at the end of a clip, in shuffled, random or fixed order, per layer or for whole columns. A launch by hand always wins. Each row counts down to its next clip. [Autopilot](AUTOPILOT.md)
- **Schedule.** Slides and whole feeds can be limited to weekdays, times and dates. [Schedule](UNATTENDED.md#schedule-for-slides-and-feeds)
- **Unattended start.** Fluxelier opens a set at every start, puts the outputs on their screens and plays. It can start with Windows and starts again after a crash. While an output is open, Windows keeps the screens on. [Running without an operator](UNATTENDED.md)
- **Phone remote control.** A phone scans a code and controls clips, faders, cues and feeds in its browser, inside your network and with signed commands. [Phone remote control](REMOTE_CONTROL.md)
- **LED lamps.** Strips and matrices with WLED or an Art-Net controller show a part of Program. [LED lamps](LED_LAMPS.md)
- **Several feeds on one computer.** Every feed can have its own output window. **▾** next to **Open output** lists them. [Presentation mode](PRESENTATION.md)
- **Upright screens.** Each feed can be portrait, also on a screen that Windows treats as landscape. [Upright screens](PRESENTATION.md#upright-screens)
- **Curved mapping.** Up to 24 × 24 points bend a slice around a pillar or a dome. **Show draft on outputs** lets a projector follow every change while you align it. [Curved surfaces](OUTPUT_MAPPING.md#curved-surfaces)
- **55 transition choices** for layers and playlists. Filter by family or search names and descriptions, then use the arrow keys and Enter. [Transitions](SHOW_PLAYBACK.md#transitions)
- **Adjustment clips.** **New adjustment clip** in the menu of an empty tile creates a clip whose effects change everything below its layer. [Adjustment clips](EFFECTS.md#adjustment-clips)
- **Start behavior and solo.** Clips play when launched, run while they are held, or start and stop with the same press. **S** isolates layers. The [Solo button](LAYER_GROUPS.md#clear-all-solos) counts and releases active layer and group solos, including under edit lock. [How a clip starts](CLIP_MATRIX.md#how-a-clip-starts)
- **Keys as controllers.** **1** to **8** launch columns, the row below launches the clips of the selected layer, and every MIDI Learn accepts a key as well. [Keys](MIDI_CONTROL.md#keys-of-the-computer)
- **Command search.** **Ctrl+K** finds commands, cues and recent sets by any part of their name, in any order.

- **Spout input and output.** Under **Inputs ▾ → Spout I/O…**, place external senders as VJ clips or send Program with effects, master fader and blackout over Spout in 720p/1080p. [Usage and limits](SPOUT_DEPTH.md#spout-input-and-output-on-windows)
- **Virtual camera.** Under **▾ next to Open output → Virtual camera output…**, provide the program mix as **Fluxelier (Windows Virtual Camera)** to Windows 11 applications such as Teams. The one-time approval of the integrated camera component is started from Fluxelier. [Usage and requirements](VIRTUAL_CAMERA.md)
- **Depth Mask.** Under **Model depth**, softly cut out the foreground or background based on the relative depth map. The depth threshold, the transition and the side that stays visible are adjustable. [Depth mask](SPOUT_DEPTH.md#cutting-out-the-foreground-or-background)
- **Model-based depth.** **Depth Fog**, **Depth Focus** and **Depth Map** use locally estimated relative depth in clip, layer and master effects. [Depth effects](SPOUT_DEPTH.md#model-based-depth-effects)

- **VHS Glitch.** Short tracking dropouts with a vertical image jump, dark signal bands and bright noise lines. **VHS Tracking Intro** combines VHS, VHS Glitch and CRT. Four more presets cover tube monitors, color fringes, pixel tears and rhythmic image jumps. [Retro and glitch presets](EFFECTS.md#retro-and-glitch-presets)

- **Luma Mesh.** Turns image brightness into a 3D relief, as a wireframe or a filled surface. **Strength**, **Grid density**, **Height** and **Tilt** control both modes. [Luma Mesh](EFFECTS.md#luma-mesh)

- **Pixel Sorting.** Sorts connected bright areas horizontally or vertically into streaks. **Strength**, **Brightness threshold** and **Max streak length** shape the look. [Pixel Sorting](EFFECTS.md#pixel-sorting)
- **Retro Palette.** Limits colors to EGA, C64 PAL, ZX Spectrum, CGA, Amstrad CPC, Game Boy or Sega Master System. You can generate your own palettes with up to 32 colors from an image file or the current effect input and transfer them individually or as a package. The original and the palette image can be zoomed in sync and panned with the mouse. Dithering method, strength and cell size can be adjusted directly in the preview. [Retro Palette](EFFECTS.md#retro-palette)

- **Slit Scan.** Vertical or horizontal strips show different moments from the last two seconds. **Strength** sets the amount, **Direction** the axis and direction in time, and **Time span** the length of time. [Slit Scan](EFFECTS.md#slit-scan)

- **Light Leak and Tilt-Shift.** Light Leak puts a warm light leak over the image and can follow the session beat. Tilt-Shift softens the surroundings of a focus band that can be moved in X/Y, rotated and adjusted in width. Both have a **Strength** control. [Effects and controls](EFFECTS.md#light-leak-and-tilt-shift)

- **Manual camera matching.** **Camera matching** under **Inputs ▾ → Windows video input…** adjusts white balance, exposure and black point for the selected input. The preview shows the draft. **Apply** transfers the values to all placements of the same device in the mix. [Camera matching per input](LIVE_INPUTS.md#camera-matching-per-input)
- **Automatic camera matching.** **Auto match…** matches selected cameras to a reference input. **Measure** creates a suggestion for white balance, exposure and black point from short image samples. Compare the previews and accept the suggestion with **Apply**. [Automatic camera matching](LIVE_INPUTS.md#automatic-camera-matching)
- **Camera profiles.** **Profiles…** stores a manual match under a name in the local library. An automatic suggestion can be saved per target camera with **Save profile…**. Profiles load the four control values into the preview of the selected input and are available in other sets as well. [Camera profiles](LIVE_INPUTS.md#reusable-camera-profiles)
- **Transferring camera profiles.** **Export…** saves the selected profile as `.camera.json`. **Import…** stores the copy in the local library for the currently selected input, even if that input has a different device ID. [Camera profile files](LIVE_INPUTS.md#transferring-camera-profiles-as-a-file)
- **Camera profile packages.** Under **Packages** you export several profiles as `.camerapack.json`. During import you can choose a local input for each source camera or skip the group. [Camera profile packages](LIVE_INPUTS.md#transferring-several-camera-profiles-as-a-package)
- **Remembered input assignments.** **Remember assignments** stores the chosen local targets when a package is imported. On another import from the same origin you can accept or change the suggested inputs. [Remembering assignments](LIVE_INPUTS.md#remembering-assignments-for-the-package-import)
- **Managing camera assignments.** **Inputs ▾ → Windows video input… → Assignments…** shows stored assignments for future camera profile imports. You can edit the source name and local input or delete individual assignments. [Managing camera assignments](LIVE_INPUTS.md#managing-camera-assignments)

- **Selective HSL color correction.** **HSL Color Mixer** adjusts hue, saturation and lightness in eight color ranges with soft transitions. **Skin-tone protection** attenuates corrections in warm tones from red to yellow-orange. [HSL color correction](EFFECTS.md#selective-color-correction-with-hsl)

- **Lens looks.** Vintage Glass combines a slight edge blur, a vignette and color fringes. Anamorphic Streaks turns bright spots into cool horizontal light streaks. Both are available as an effect and as a preset with one **Strength** control for the whole look. [Lens looks](EFFECTS.md#lens-looks)
- **Black and white, vignette and film grain.** **Film look** offers weighted RGB channels for black and white, **Film grain** lets you set the size, color and motion of the grain. **Silver print** combines both stages. The vignette has its own controls for center, radius and soft transition. [Photo effects](EFFECTS.md#black-and-white-vignette-and-film-grain)

- **Photo looks and halation.** Golden Hour, Matte Editorial and Bleach Bypass are available as effects and as presets. One **Strength** control each blends in the complete look. Halation adds a red-orange fringe around bright edges and uses the same two reduced GPU targets as Bloom. [Effects and controls](EFFECTS.md#photo-looks-and-halation)

- **Presentation.** With **Set → Mode → Presentation**, every matrix row becomes its own playlist. Images, videos and GIFs run from left to right and repeat the row. Slides change after a duration or at the end of the clip, with one of 55 transition choices. During node deployment, each target instance is assigned a feed that keeps running locally after it starts. [Usage and node assignment](PRESENTATION.md)
- **Presentation performance.** Fluxelier staggers preloading by feed. With ANGLE on Windows, it distributes the regular presentation render jobs across groups of up to four output surfaces. For each surface, the next regular handoff waits until the previous Avalonia render pass has finished. On Windows, every active video or GIF decoder reads and paces its frames on its own thread. Simple media transitions blend both sources in one pass. On supported Windows graphics contexts, Fluxelier updates local video textures directly through Direct3D 11 and reuses matching textures after a clip change. The load test measures source frame and render intervals during playback, transitions and preloading for 1, 4 and 8 Full HD feeds. [Benchmark](PERFORMANCE_BENCHMARK.md#presentation)

- **Hand cutout.** The webcam preset detects a hand locally and builds a filled shape mask from 21 hand landmarks. The rest of the camera clip stays transparent. The effect runs with bundled models and needs the Microsoft Visual C++ Redistributable for x64. [Effects](EFFECTS.md#hand-cutout)

- **Gradient map and Frame difference.** Map shadows, midtones and highlights to three freely chosen colors, or output changes between frames as a motion mask. **Motion cutout + hands** adds the locally detected, filled hand shape to the camera foreground. Keep the background clear for about 1.35 seconds at the start. For video and GIF files, the stage captures a fixed reference frame at the start. Local person detection stabilizes the mask on the unchanged source image and helps to filter out reflections. Footage from a fixed camera with a clear background at the In point works well. **Copper dusk** and **Glacier ink** are two color palettes for Gradient map. [Effects](EFFECTS.md#gradient-map-and-frame-difference)
- **Matrix search.** **Find clips…** or **Ctrl+F** searches placed clips across all layers and up to slot 64. Combine clip, layer, group, type, source and file path terms. From **Media → This set**, [find placements](MEDIA_LIBRARY.md#find-placements) of one or more sources, including node patch inputs. **Show in matrix** scrolls to the selected clip without launching it. [Clip matrix](CLIP_MATRIX.md#finding-clips)

- **Small windows and touch.** Checkboxes align the box vertically even with multi-line labels. Dropdown entries and important dialog actions are 44 logical pixels high. The revised editing and import dialogs keep their main actions visible while scrolling. **« / »** next to the matrix scrollbar moves the view by eight columns. **Blackout** and **Stop all** have larger buttons with more spacing.

- **Color groups in the matrix.** Use **New group…** to draw a rectangle directly in the matrix or click individual clips across several layers. Then set a name and color. **Groups…** opens the management view including column groups. Clip groups follow their members when these are moved. All groups are saved with the set and in the portable package. [Color groups](CLIP_MATRIX.md#color-groups)

- **Horizontally scrolling clip matrix.** The bar below the tiles scrolls continuously across all existing columns. Layer names stay on the left, opacity faders on the right. **+ 8 slots** extends the matrix up to 64 slots per layer. The visible range and the active APC bank have separate indicators. [Clip matrix](CLIP_MATRIX.md)

- **Performance edit lock.** **Lock edits** above the matrix blocks changes to the set, clips, effects, cues, output profiles and MIDI mappings. Editing imports in progress are cancelled. Clip launches, faders, cue Prepare/Go and blackout stay available, also through their existing MIDI mappings. Empty and occupied matrix tiles keep the same height regardless of poster images. [Running a show](SHOW_PLAYBACK.md#performance-edit-lock)
- **YouTube for one-hour videos.** The direct import accepts up to 61 minutes to leave room for a short intro and outro. The excerpt editor can turn published YouTube chapters into editable In/Out suggestions for the matrix. [Import and limits](YOUTUBE_IMPORT.md)
- **Live controls in VJ mode.** Below **Program**, Fluxelier shows **Now**, **Next**, the cue readiness and **Prepare**, **Go**, **Cancel** and **Blackout**. **Clip timing** sets the speed or beat length of the selected clip directly. **4 beats** and **8 beats** switch a loop to that length with one click. The main window and **Show** share the same cue selection. [Using the main window](SHOW_PLAYBACK.md#cue-controls-in-the-main-window)
- **Visual cue browser.** **Show → Selected cue** shows Now, the selected next cue, cue notes, clip posters and the readiness per layer. After **Prepare**, **Preview still** opens a separate still preview of the composition. **Go** in the browser starts the selected, prepared cue. [Cue browser](SHOW_PLAYBACK.md#visual-cue-browser)

- **Live inputs:** **Inputs ▾ → Windows video input…** lists Windows video sources, shows the source image on click and places a matrix clip. Suitable USB webcams, HDMI grabbers and the OBS Virtual Camera appear through DirectShow. Placements of the same device share one capture. The output mixes the image with clip and layer effects, blend modes and blackout. [Usage, devices and limits](LIVE_INPUTS.md).

- **Trails, Echo and Feedback:** three effects with bounded GPU image memory. Trails lets bright traces fade out, Echo mixes in an earlier frame at adjustable intervals, and Feedback returns the last result with zoom, rotation and drift. The effect library contains **Light trails**, **Step echo** and **Spiral feedback**. [Usage and limits](EFFECTS.md).

- **Automatic scene detection.** **Clip → Excerpts… → Detect scenes** analyzes hard cuts and soft dissolves in the local footage. The suggested loops end before detected dissolves and resume after them. The ranges can be checked in the preview, edited and inserted as separate matrix clips. [Usage and limits](CLIP_EXCERPTS.md)
- **CSV markers for excerpts.** **Clip → Excerpts… → Import CSV…** loads In/Out ranges with optional names into the draft. The ranges can be checked in the source preview, edited and inserted together with one undo step. [CSV format and usage](CLIP_EXCERPTS.md#importing-csv-markers)

- **Retro package:** CRT with tube curvature and phosphor mask, VHS with moving tracking stripes, 1-bit dithering with two adjustable colors, film grain and Film Look with curve, tint and weighted black and white. Seven new presets including **Pixelize**, **Cool slide**, **Faded negative** and **Silver print**. In the effect search, **Pixelize** also finds the effect **Pixelate**. [Effects and presets](EFFECTS.md).

- **Working in dark rooms:** graphite surfaces, a warm text color and sparse amber accents. The matrix labels live, pause, mute and queued launches with text. Arrow keys move the visible focus, Enter or Space launches the focused tile. **Booth view** at the top dims the program preview and the matrix images of this instance. Image output, node monitoring and playback continue independently. **F12** in the main window toggles blackout. [Workflow comparison and development priorities](WORKFLOW_REVIEW_2026_11_18.md).

- **Panorama and screen matching:** soft edges left/right/top/bottom with blend gamma, RGB gain and color gamma per output profile. Stretch/Fit/Fill per slice, a safe area test pattern and a template for two projectors overlapping by 20 %. Draft/Apply/Undo keeps running decoders; the desktop, node output and node preview use the same correction. **▾ next to Open output → Output profiles & mapping… → Screen matching**. Real projector calibration is still required; no HDR or black level compensation. [Usage and limits](OUTPUT_MAPPING.md).

- **Pictures and status of the nodes:** every card in the Nodes window shows a small picture of the output of its node (320×180 twice a second, or 160×90 once), as soon as the node allows it. One word names what needs attention first, and a click on it opens FPS, render and decoder errors, answer times and CPU times. The picture contains mapping, effects, master and blackout and travels over a pinned connection of its own. No desktop capture. [Usage and limits](NODE_MONITORING.md).

- **Keeping media in step on several nodes:** after a common start, video/GIF, shaders and generators of a cue follow the same time. Ongoing clock measurements apply bounded corrections without time jumps; decoders hold or drop frames without an additional process. A disconnect lets playback continue locally. Clips need Follow, Loop fade and Set tempo off; global beat and transition time stay local, no genlock. [Usage and limits](NODE_MEDIA_TIME.md).
- **Further concept research:** eleven more show, media and control tools and eleven public discussions were compared with Fluxelier 0.38. Twenty prioritized follow-up packages cover cue sets, end-of-loop actions, parameter diagnostics, proxies, feedback and operating rights, among others; F01 is implemented in software in 0.39, the other packages remain planned. [New research and work packages](ALTERNATIVES_WORKFLOWS_AND_REQUESTS.md), [previous round](ALTERNATIVES_UPDATE_2026_11.md).

- **Starting nodes together:** Fluxelier measures the clock of each node five times. All nodes first confirm a common moment in 2, 3 or 5 seconds; only then does the release follow. A countdown and the actual deviation per node. Outdated measurements and missed moments are rejected; no late start and no immediate start instead. [Usage and limits](NODE_TIMING.md).

- **Cues on several nodes:** choose one cue per node, prepare the group and start it once everyone is ready. First media frames are held until Go; a final check prevents starts on changed sets. Every card says whether its node started; nothing is repeated by itself. No frame synchronization. [Usage and limits](NODE_CUES.md).

- **Sending sets to the nodes:** pack the open set with its media once and send it to the ticked nodes, two at a time, with progress and a hash check per node. The nodes keep playing; only **Open on this node** switches over, stopped, saves the previous set and optionally selects an output profile or feed. Requires permission on the node; 2 GiB limit. [Usage, backup and limits](NODE_DEPLOYMENT.md).

- **Stage D – outputs & mapping:** a shared virtual canvas, up to eight output profiles with eight sortable slices each, crops, rotation/mirroring, a projective four-point warp and [curves](OUTPUT_MAPPING.md#curved-surfaces) for pillars and domes. Profiles show all or selected layers; up to four local output windows with their own monitor choice. An editor with draggable corners, Draft/Apply/Undo and grid/color test patterns. A template for 1080p / 4K / 1080p. **▾ next to Open output → Output profiles & mapping…**. Desktop and node read the same profiles from the set; deployment transfers geometry and correction. Shared media time is available separately, frame lock remains open. [Usage, resolutions and limits](OUTPUT_MAPPING.md).

- **Stage C – show:** named A/B groups with their own MIDI-learnable crossfader and Outside layers; a cut or a fade of up to ten seconds per layer. Clip and layer effects and both clip blends stay active, master/blackout act last.
- **Group FX.** Choose **Group A** or **Group B** in the **Effects** tab. Each chain processes its finished group mix before the crossfader and has its own bypass. [Group effects](SHOW_PLAYBACK.md#editing-group-effects)
- **Cues with Prepare/Go and Follow:** up to 64 named launch groups with stable clip IDs, a note and an optional selective look. Separate Play/Edit views, readiness per layer and one common start command on the chosen grid. Optionally, Next/Jump starts after a wait in seconds or beats; without Follow the next cue stays manual. Missing readiness at the start time stops the sequence.
- **Bounded media preparation:** prepare the first frame at In in a separate paused decoder and take it over on Go without restarting the decoder. At most one additional prepared or outgoing source per layer; quick changes do not accumulate further fade branches. Shader Prepare only confirms the local source, not the GPU compilation. Loop crossfades for video/GIF and automatic cue follow actions in seconds or beats are available. Cue Prepare shares the extra decoder with the loop head; while a cue is prepared, only the normal loop stays active. [Usage, render order and limits](SHOW_PLAYBACK.md).

- **Stage B – Perform:** eight named macros with fixed parameter targets and individual, invertible ranges, MIDI learn and an XY pad. **Perform** above the matrix or **Drive** on an effect control opens the new control surface.
- **General numeric modulation:** sine, triangle, sawtooth, square, random steps and a smooth random drift in beats or seconds. Base values and effective values stay separate; manual takeover and **Resume driver** make it visible who is in control. Also for layer and master opacity, with preserved MIDI pickup and undo.
- **Selective looks and look morphing:** capture chosen values and recall them together. In the Perform tab, **Morph** blends the common values of two looks continuously with an on-screen or MIDI fader. The automatic transition from A to B over four beats can be started with a MIDI button, even while the Perform window is closed. The set stores the chosen pair and the mappings. [Usage](PERFORMANCE_CONTROLS.md#look-morphing).
- **Gesture looper:** record a macro over 4/8/16 beats and repeat it from the next bar. [Usage and data format](PERFORMANCE_CONTROLS.md#gesture-looper).

- **Stage A – preparing a show:** separate automatic recovery snapshots with restoration after an unexpected exit; **Save ▾ → Recovery…**. Restored sets start stopped and are saved to a newly chosen file. [Recovery options](SHOW_PREPARATION.md#recovery) shows snapshot status and lets you choose 5–300 seconds or save a snapshot immediately.
- **Show readiness.** The **Readiness** button in the footer and **Fluxelier ▾ → Show readiness…** open the overview without starting a media scan. Review the last media check, local outputs and render nodes. A stale node report leaves playback unverified. Opening this view never starts a cue, reconnects a node or replays a command. [Read the overview](SHOW_PREPARATION.md#show-readiness)
- **Media and cue checks.** Use **Check media now** from any page. **Fluxelier ▾ → Show check & diagnostics…** opens **Media** and starts the same check. Use findings to reveal a tile, trim a clip or relink a file. **Next cue → Test next cue** checks the selected cue locally, including first frames at the In points and shader compilation in a private GL surface. **Prepare** and **Go** remain separate actions. **Diagnostics** shows live CPU callback and decoder timings. [Usage and limits](SHOW_PREPARATION.md#show-check--diagnostics)
- **Reproducible performance test.** `scripts/Measure-Performance.ps1` measures 1, 4 and 8 Full HD video layers across two mapped output windows. `-TraceHandoffs` records GL phases, fence signals, texture handoff, new output frames and, on Windows 11, the passive compositor clock. DirectComposition and WinUI can take over finished GPU images directly in the render thread. D3D11 fences protect write and read access. Compatible outputs share the image mix on the GPU and keep their own color correction and geometry. `-IndependentSnapshots` tests separate output textures. `-LegacyFenceHandoff`, `-LegacyGlSubmission`, `-KeyedTextureOutput` and `-NativeAnimationClock` enable the respective comparison paths. [Benchmark and render path](PERFORMANCE_BENCHMARK.md#fence-waiting-time-and-image-takeover-with-separate-full-hd-compositions)
- **Library preview and custom clip posters:** **Space** on a single source in **Media** plays sources without a matrix slot; **Clip → Poster…** chooses a custom preview image per video/GIF placement, with undo and without a live seek.
- **Protecting layers from column launches:** **Set → Protect from column launches** keeps the layer's running clip; individual clips and faders stay controllable. Stored since schema 10. [Usage and limits](SHOW_PREPARATION.md).

- **Previewing a clip:** **Clip → Preview…** opens private playback with pause/restart and an effect comparison for videos, GIFs, images, generators and supported shaders. Live output and decoders stay independent. **Go live** launches the original clip on the chosen launch grid; the preview position is not transferred. The preview is shown on black with a frozen look, without other layers or live blending. [Usage and limits](PERFORMANCE_PREVIEW.md).
- **Beat pulse and Beat motion:** BPM-synchronous brightness/transparency as well as zoom, rotation and X/Y movement. Sine/triangle/gate, six beat divisions, phase and gate width; clip/layer/master, MIDI learn, undo and four new beat presets. General numeric LFOs are also available in the Perform area. [Usage](BEAT_EFFECTS.md).
- **Broad comparison of alternatives:** free, commercial and open source tools as sources of ideas; an independent implementation without migrated code. The [short comparison](ALTERNATIVES_REVIEW.md) and [18 individual analyses with 21 prioritized work packages](ALTERNATIVES_DEEP_DIVE.md) distinguish documented concepts, existing capabilities and future development: recovery/media readiness, macros/modulation, looks, transitions, cues, mapping and nodes. This is documentation research, not a hands-on comparison of the other programs.

- **Collecting several video excerpts:** **Clip → Excerpts…** opens the source timeline with an editable list. Name, In/Out and loop/one-shot mode per entry; update, reorder and remove before inserting. Insert them together to the right of the original clip in the same layer, with one undo step and without restarting live playback. The source file stays shared, effects and IDs are independent. [Usage and limits](CLIP_EXCERPTS.md).

- **Preset library:** store effect chains permanently, edit names/tags, search, mark favorites and archive reversibly. **Effects → ••• → Browse library…** shows separate original and preset previews on demo generators without changing running clips. Replace/Append apply in one undo step; `.vfx.json` import/export stays compatible. Protection against concurrent writes and effect targets that have become invalid. [Usage, storage location and limits](PRESET_LIBRARY.md).

- **Visual excerpt editor:** source image preview, timeline, timecode search, steps of ±0.1/±1 second and Set In/Out here. The entire local source can be searched independently of the live output. Bounded cache and cancellation of old requests; Apply only affects the chosen clip, Cancel discards the draft. Also for GIFs and locally imported YouTube videos. [Usage and limits](CLIP_TIMELINE.md).

- **Bloom and glow presets:** a soft glow with strength, brightness threshold, transition and radius for a clip, layer or master. Four GPU passes with reused, bounded intermediate images; bypass and zero strength skip this work. Soft glow and Neon halo extend the preset catalog. Expanded parameters stay open when effects are reordered. [Usage and SDR limits](BLOOM.md).

- **Shape masks and color picker:** a new Shape mask effect with rectangle/ellipse, position, size, rotation, soft edges and inversion. Chroma Key has a color dialog with hex/RGB, color fields and an eyedropper on the input image in front of the effect stage. Changes start as a draft, Apply takes over the color as one undo step. Effect search and Reset simplify longer chains. [Usage and limits](MASKS_COLOR.md).
- **UI corrections:** the matrix scrollbar has a fixed area with distance to the layer faders; column headers and clips are aligned. The compact save dialog shows the session name and file, separate actions and supports Enter/Escape.
- [**Try first**](EFFECTS.md#try-an-effect) previews an effect on an isolated Prism generator. Search by effect, category, control or choice. The original and the processed view share one visible demo surface. The five new choices are Auto scroll, Polar warp, Camera shake, Stipple and Block shuffle.
- **86 effects and filters**, including Fluid warp, Image / text mask, Color Curves, 3D LUT, Motion Particles and ISF or GLSL import. **Color Replace** replaces a color picked with the eyedropper, with adjustable tolerance and a soft transition. Named numeric parameters have their own MIDI targets. Parameter changes can be undone and stay independent in preset and clip copies. [Color replacement](MASKS_COLOR.md#selective-color-replacement) · [Effect parameters](EFFECT_PARAMETERS.md)
- **Displacement.** A local image or an animated generator serves as the distortion map. **Strength** sets the offset. The map is stored in the set and in presets. [Displacement](EFFECTS.md#displacement)
- **Video excerpts per clip:** place the same video file several times and set separate In/Out times and **Loop**, **One-shot · hold last frame** or **One-shot · clear layer** for each placement. Also for locally imported YouTube videos and GIFs. **Clip → Trim…** or **••• → Trim & playback…** opens the editor. Time fields accept seconds and timecodes; previews show the excerpt. With undo/redo and persistence in sessions and packages. Trimmed loops prepare the next pass before the boundary. A seamless transition is still not guaranteed. [Usage and limits](CLIP_PLAYBACK.md).
- **Clip speed and beat length.** The control **Clip → Trim… → Timing → Manual speed** sets each video/GIF placement between 0.25× and 4×. With **Set tempo**, a VJ excerpt runs over four or eight beats, for example. Changes to the beat length and BPM keep the current position in the running beat loop. [Usage and limits](CLIP_PLAYBACK.md#speed-and-beat-length)
- **Effect research.** References on keying, masks, feedback, particles and depth effects. [Research and implementation plan](EFFECT_RESEARCH.md)

- **Named render nodes:** `Fluxelier.Node.exe --name "Left screen"` starts hosting and an output and shows the address. The name can be changed while it runs; `--port` and `--no-discovery` are optional. A copied invitation connects the control laptop over TLS with a pinned certificate; computers in the same network are found by themselves, and a lost connection comes back with one click. Discovery uses UDP 45778, control uses TCP 45777 by default. Details: [node setup](NETWORK_NODES.md).
- **Alignment:** centered button content, vertically aligned inputs and labels, even form columns and clearer effect preset actions. Matrix faders keep their full width; node faders show percentages on the same line as the action.

- **Blend per clip:** the selector in the Clip tab only edits the chosen placement. 26 modes including Alpha matte, Luma matte, Screen, Overlay, Soft/Hard light, Difference, Dodge/Burn and Hue/Saturation/Color/Luminosity. Changes take effect immediately, can be undone and are saved with the session. Old layer modes are migrated on load. [Modes, behavior and migration](BLENDING.md).
- A tidy clip inspector with a fixed name, source preview and playback status; a blend description, clip actions in the three-dot menu and collapsible pad/MIDI settings. **Set** groups layer actions, generator/demo content and the global media quality. Smaller windows reduce the preview height in favor of the controls.
- **Save / Ctrl+S** updates the current session file; **Save session as…** asks for a new target. When closing with unsaved changes: Save / Discard / Cancel.

- An original light ribbon icon for the executable, taskbar and windows. The main window shows the Fluxelier wordmark next to a narrow amber bar. [Icon, origin and prompt](BRANDING.md). [Naming decision](NAME_IDEAS.md).
- Versioned Windows x64 releases with a runnable `Fluxelier.exe`, ZIP, SHA256 checksum and file manifest. A native runtime check before the app starts; no bundled .NET runtime and no SDK. **Fluxelier ▾ → System info…** shows the version, runtime, graphics device, media tools and hints when FFmpeg is missing.

- **Recording and still images.** **● Rec** or **F9** records Program at 720p or 1080p, 30 or 60 fps. MP4 supports optional input sound and prefers working hardware encoders. ProRes 422 and 4444 MOV use a CPU encoder for video only. Use 4444 for straight alpha in a VJ mix with a compatible A/B transition and without Master or A/B bus effects or active adjustment clips. The format chooser estimates the space per hour. **F8** saves a PNG file. [Recording](RECORDING.md)
- **Tempo from a MIDI clock.** The tempo can follow a DJ program, drum machine or sequencer, including Start, Stop and song position. [MIDI clock](TRANSPORT.md#tempo-from-a-midi-clock)
- **Sound input.** Microphones, line inputs and the sound of the computer run in the background and drive macros, tempo and recordings. [Sound input](AUDIO.md)
- **Open ▾** lists the last eight sets and starts an empty set or the demo set. The list belongs to the computer and not to the set. **F1** shows all keyboard shortcuts.

- [Collect set folder](SESSION_PACKAGES.md#collect-a-folder) shows storage needs and missing originals before copying. Take the whole library or keep only sources used in the set, including node patch inputs. Open the copy directly with **Ctrl+O**.
- [Review next cue](SHOW_PLAYBACK.md#reviewing-the-next-cue) lists local switches, starts, restarts and layers that play on. Check hidden targets and queued changes without starting a decoder.
- **Portable session packages.** **Save ▾ → Export portable package…** copies the whole media library into a `.mixpack` file, including unplaced sources, effects, MIDI mappings and shader textures. **Open** opens the set stopped. When saving as a normal session, Fluxelier puts the package media into the companion folder `<Setname>.media`. [Guide and limits](SESSION_PACKAGES.md).

- Optional LAN operation: **Nodes** connects a control laptop with up to eight render computers. Single clips, column launches, layer/master opacity, blackout and stop can be controlled remotely. The interface shows playback and output status per node. Media and geometry can be deployed as a package. Coordinated cue starts and shared media time are optional. [Setup and limits](NETWORK_NODES.md).
- Amber controls with bright handles, percentages for master/layers and an interaction area at least 36 pixels high. **Nodes → This computer** contains a local screen selection with full screen.

- 1–8 dynamic layers, eight by default. The matrix starts with eight clip slots per layer and grows on insertion or with **+ 8 slots** to up to **64 slots per layer**. Imports stay in the chosen layer.
- Drag and drop of single clips or selected groups within a layer and between layers; multi-file import directly onto tiles or layers.
- Undo/redo for clip and effect editing; copy, paste and delete clip groups and rename clips/layers.
- One active clip per layer; layer 1 is at the bottom, subsequent layers sit above it.
- [28 animated GPU generators](MEDIA_LIBRARY.md#compare-generators) including the eight starter visuals, HUD Scanner and nineteen additions. Save local favorites and filter 16 backgrounds or 12 transparent overlays. Compare two private previews and insert either one or both. The media grid searches by name and description and marks alpha overlays.
- [Generator looks](MEDIA_LIBRARY.md#generator-looks) transfer a built-in animation, title or color clip with its supported effects in one `.visual.json` file. Review the settings and preview privately before adding the clip.
- Preview images directly in the clip tiles, separate type badges and a selection mode for touch. 24 original demo files as MP4, GIF, PNG, JPEG, BMP, WebP and GLSL; together with the generators, 32 unique sources in the starter layout.
- A media library with up to 2,048 sources, search, source filters, multi-selection, shared preview images and drag and drop into the matrix. File imports with progress and cancel.
- Media details with codec, resolution, frame rate and duration; relink individual sources or search a folder for missing files, review the matches and apply them together. With undo/redo.
- Import single YouTube videos through the link dialog or by dropping a link: download, silent MP4 conversion up to 720p/1080p at 30 FPS, progress/cancel, local reuse and preserved origin.
- Shadertoy import with separate fields for Image and Common and automatic detection of existing local copies based on the URL. New sources can be imported as GLSL/API JSON or through the optional API with your own app key. GPU validation, origin and preview images belong to both paths. Manual GLSL import supports four local static image textures with filter/repeat/flip and portable `.vmshader` packages. [Details and limits](SHADERTOY_IMPORT.md)
- Local MP4/MOV/MKV/WebM/AVI, PNG/JPEG/BMP/WebP, animated GIFs, bounded GLSL mainImage shaders and `.vmshader` packages with embedded image textures.
- Opacity, mute, stop, pause/resume, restart by clicking the clip again, 26 blend modes stored per clip, master and blackout.
- BPM, tap tempo, beat display and clip launches immediately, on the next beat or on the next bar of four; shared column launches, visible queued launches and MIDI learn for the transport controls.
- Ordered GPU effect chains for clips, layers and master with strength, mix, bypass, copy and MIDI learn.
- Six combinable effect presets; save and load your own chains as versioned `.vfx.json` files.
- GPU preview and a separate 16:9 output window with its own GPU composition; the same decoders and the same clock.
- MIDI learn, an automatic APC Mini MK2 layout and stored mappings; configurable pad colors.
- Optional MIDI value pickup for faders/knobs, a direction indicator, mapping management with search, value ranges, inversion and undo/redo; bank changes through MIDI learn.
- Versioned JSON sessions with layers, clips, effect chains, parameters, pad colors and MIDI mappings; relative media paths and migration of old sessions.

## Usage

1. The demo runs as soon as the app starts. A click on an occupied clip starts it from the beginning, immediately or queued depending on the launch grid. The default is **Immediate**. A right-click selects it for editing. **Pause/Resume** in the Clip tab is only active for the selected running clip and holds its playback including its time-dependent effects.
2. Drag files directly onto a tile or use **Import media**. Several files are inserted to the right from the target slot; occupied target slots move on. Dropping onto the layer header appends behind the last occupied slot. Source files are neither moved nor copied, only referenced.
3. **Add generator** creates a generator in an empty slot. **Clear slot** removes the reference from the session, not the source file.
4. Add layers with **+ Layer**. **Remove layer** removes a selected empty layer; at least one remains.
5. **Open output** opens the output. Move it to the desired monitor; **F11** toggles full screen, **Esc** leaves full screen there. In the main window, **F12** toggles blackout. **Esc** cancels a drag or cut in progress.
6. **Save ▾ → Save session** and **Open ▾ → Open set or package…**, or **Ctrl+S/Ctrl+O**, save and load sessions. **Export portable package…** additionally copies all library media for transfer to other computers; open a `.mixpack` through **Open ▾** as well. Closing or replacing an edited session asks whether to save it.

The interface is in English. The horizontal bar appears with more than eight slots and moves column headers and tiles together. The layers scroll vertically, the sidebar has its own scroll area. The program preview grows with the window height up to its maximum size.

## Beat and column launches

The bar below the matrix holds **BPM** (30–300), **Tap**, **Sync 1**, the launch grid, the autopilot and the editing buttons, on one line at a window width of 1920 DIP. The number of queued launches is shown in **Cancel queued**.

- **Immediate** starts at once; **Next beat** on the next beat; **Next bar · 4 beats** at the next start of a bar of four. **Every 2 beats**, **Every 2 bars** and **Every 4 bars** are available as well. The setting applies equally to clip clicks, columns and MIDI. Changing to Immediate launches clips that are already queued at once.
- **Tap** estimates the tempo from two to eight rhythmic presses and aligns the beat phase. **Sync 1** makes the current moment beat 1; running clips keep playing, queued launches wait for the next boundary of the chosen grid. The beat display also runs while clips are stopped.
- **▶ 01 … ▶ 64** above the matrix launches the occupied cells of that column together. Empty cells let the clips already running there continue. A new column request replaces the previous queue.
- At most one clip waits per layer. The tile shows **QUEUED** and an amber border; APC pads show the same status. The next requested clip replaces the queued one in this layer. **Cancel queued** discards all queued launches and leaves the current output unchanged.
- **Stop** and **Stop all** act immediately and delete the affected queued launches. When a clip moves within the same layer, its queued launch follows it; deleting it or moving it to another layer discards the launch. Undo therefore never starts discarded clips later.

In the MIDI tab, Tap, BPM, column launch, cancel and Sync 1 can be learned. A learned column launch binds the selected absolute column. BPM controls map their absolute value range to 30–300 BPM.

Quantization controls the **time of the launch command**. With ordinary clip launches, FFmpeg then opens the source asynchronously. Prepared cues can take over decoders that already hold a frame. **Set tempo** controls the loop duration per clip. Shared node media time is a separate operating mode. [Transport controls](TRANSPORT.md)

## Selecting and arranging clips

- **Click:** launch a clip. **Right-click:** select without launching and open a menu with the actions of this slot. **Shift+F10** or the menu key opens it for the focused tile.
- **Ctrl-click:** add or remove single clips from the selection. **Shift-click:** select a range; Ctrl+Shift extends the existing selection. The selection stays within one layer.
- **Select** in the matrix bar activates the touch selection mode: tapping marks clips without launching them; tapping again removes the mark. Drag a marked tile to move the group. Alternatively use **Cut → tap the target → Move here**. Switch **Selecting ✓** off again to launch by tapping. In normal play mode, a swipe scrolls the matrix.
- **Ctrl+A** on a focused clip tile selects all clips of this layer. **← / →** move the focus to the neighboring tile and bring it into view if needed.
- Dragging a marked tile inserts the whole selection in its existing order from the target slot. Clips that were not selected contiguously become a contiguous group at the target. Gaps at the original positions remain.
- Occupied target slots are pushed to the right; nothing is overwritten. If there is not enough room up to the **64th slot**, the entire operation is rejected without partial changes. Large groups of files also stay completely in the chosen layer; they never wrap to the next one.
- The horizontal bar is for free navigation. **‹ / ›** next to the APC bank choose the previous or next group of eight and jump to it. While dragging, hover briefly over a bank arrow to reach a target there. Alternatively use **Cut → choose the target → Move here** or **Ctrl+X / Ctrl+V** on a focused tile. Clips are only moved once they have been pasted successfully. **Esc** discards the cut.
- **Copy → choose the target → Paste** or **Ctrl+C / Ctrl+V** copies a group in its slot order. Every paste gets its own clip and effect IDs; source files are referenced jointly, effect parameters are copied independently. MIDI mappings are not copied. You can paste repeatedly.
- **Delete** in the matrix bar or **Del** on a focused tile removes the selected group from the session. Source files are kept. **Undo** restores the group.
- **Clip → ••• → Rename clip** renames the selected content, **Set → Rename layer** the layer. **F2** on a tile opens clip renaming.
- A running clip stays active without a decoder restart when it moves within its layer. When it moves to another layer, it is stopped at its source; the target layer is not started automatically. Layer effects stay with their layer, clip effects move along.
- Your own learned launch and clip effect mappings follow moved clips. The APC default profile addresses the eight positions of the chosen APC bank. Launch mappings learned on originally empty slots address the respective slot number.

Multi-file imports keep the order supplied by the file dialog or by drag and drop and leave the imported group selected. Unsupported or missing files are skipped with a message. Folders are not imported recursively. The tiles show **VIDEO / IMAGE / GIF / SHADER / GENERATOR** independently of LIVE/PAUSED. The origin badges **YOUTUBE** and **SHADERTOY** mark imported sources. [Shadertoy import](#local-shaders)

The tiles show cached **still images of the source**, without clip or layer effects. Videos and GIFs get a representative image from the first twelve frames; generators and local shaders are rendered at second 2. This spares the running output the load of many parallel tile videos. File changes are detected every two seconds; errors appear in the tile tooltip. Source, name and type stay recognizable even without a preview image.

## Media library

Use **Media → Files** to browse a folder or **Generators** to add editable sources in VJ mode. **This set** includes sources that have no clip in the matrix. Drop files here or choose **Manage → Add files…** to collect them without launching them. The set references the original paths.

- Search by source name or path. Combine the search with **Missing**, **Unused** or **Copies**. Press **F5** in the grid or search box after reconnecting a drive. A copy badge indicates an assignment. The next launch checks whether the original and the copy still match their recorded versions.
- Click a source and use **Ctrl** or **Shift** to select several. **Space** previews one source. **Enter** or **Add** places the current selection in the selected layer. Drag to a particular slot to choose the insertion point. Each placement gets independent controls and effects. Insertion stays in one layer and fails as a whole if there is no room.
- Right-click a source for **Details…** or **Relink…**. The first shows metadata and attribution. The second chooses a replacement of the same kind for all placements while preserving their IDs, effects and controls. For multiple missing files, **Find them…** scans a chosen folder. Review name matches before applying them together. An ambiguous name needs a manual choice. Cancelling leaves the set untouched.
- For videos, the **Playback copy** menu offers Hap, Hap Q or a smaller copy. [Review a batch](MEDIA_LIBRARY.md#review-a-batch) before encoding to check drive space, new work, linked copies and skipped Hap sources. A verified batch is one undo step. Finished files stay on disk after Undo. **Manage** also has commands for unused sources. Removing references leaves originals on disk.

Search, filter and selection stay local to the panel. The set stores its source library, including unused entries. [Browser controls, file checks and copy limits](MEDIA_LIBRARY.md)

## File import and cancellation

Files are checked for existence and a supported extension in the background. The status line shows the progress; **Cancel operation** in the main window cancels the preparation. Valid entries are only applied together once the preparation is complete. After a cancellation or if the session changed in the meantime, nothing is added. Individual unsupported or missing files are skipped with a message as before. One import or media operation runs at a time; at most 64 files directly into the matrix or 2,048 into the library per import.

Cancellation is evaluated between the file checks. A slow file system access can therefore take until it returns. The check is not a full codec or integrity test; decoding or shader errors are shown with the preview image or during playback. Drop a folder onto a matrix slot to place its supported files.

## Importing from YouTube

**Add → From YouTube…** imports into the selected layer. **Media → This set → Manage → Add from YouTube…** collects a source without placing it. Alternatively, drag a YouTube link as text onto a tile, a layer header or the library; the dialog takes over the link and target. Watch, youtu.be, Shorts, Embed and Live links to videos that have already ended are supported. Playlist and tracking parameters are removed; only the single video is ever imported.

Choose 720p or 1080p in the dialog and press **Import video**. Download and conversion report their progress in the main or library window; **Cancel operation** cancels. The result is a local MP4 file (MPEG-4 Part 2, 30 FPS, no audio, no upscaling). The chosen quality is an upper limit; the live decoder quality remains separately adjustable. The title, canonical YouTube link, channel and reported license are kept. A license stated by the provider does not replace your own rights check.

The file is only added as a source/clip after it has been fully verified, without an automatic start. Matrix imports insert to the right, push occupied tiles along and never spill into other layers. A full layer is rejected before the download. Import and placement can be undone; completed files are kept for redo and other sessions.

Files are stored permanently in `%LOCALAPPDATA%/VideoMixer/Media/YouTube`. Repeated imports of the same video ID and quality use a matching verified local copy, even without contacting YouTube again. Do not delete them on your own while sessions refer to them; when you change computers, take the media along or use **Relink**. Broken copies are not overwritten; a new import creates a new copy. Details: [storage, limits and tests](YOUTUBE_IMPORT.md).

Each operation supports one finished video of up to 61 minutes, a download of up to 2 GiB and a converted file of just under 4 GiB. Platform and network errors are shown and leave the session unchanged. Only import media that you are allowed to download. Shadertoy has its own import dialog. [Import limits](YOUTUBE_IMPORT.md)

## Undo and redo

**Undo / Redo** are at the top of the window. Keyboard: **Ctrl+Z**, **Ctrl+Y** or **Ctrl+Shift+Z**. The tooltip names the next step. Up to 100 editing steps stay in memory; loading a session clears the history. Invalid operations or those without effect create no entry.

Covered are import/placement, moving, deleting, adding or removing banks/layers, renaming, pad colors, MIDI learn as well as effect structure, presets, bypass and manual effect controls. Consecutive changes of the same effect control are merged; releasing the mouse, touch or key ends the gesture. A pause of one second also starts a new step.

Launch/Stop/Pause, tempo/launch grid/queued launches, live opacity, mute, blackout, bank navigation, media quality and incoming MIDI parameters are not undo steps. Undoing a rearrangement preserves current opacities, blackout, decoders and the running clip clock. A clip that was deleted or moved between layers is **not started automatically** when it is restored. Undo/Redo is temporarily locked during a drag, import or file dialog. Details: [editing model](EDITING.md).

## Original demo media

The starter layout contains **32 unique sources**, each exactly once. Four prepared rows show eight **Generators**, eight **Motion** clips, eight **Stills** and eight **Shaders**. The other four layers stay empty. Only the first generator runs right away; media are launched by clicking them. This explicit starter template does not change the rule that normal imports stay in the chosen layer.

The media package comprises five four-second MP4 loops, three GIF animations, four PNGs, two JPEGs, one BMP, one lossless WebP and eight local GLSL shaders. **Woven waves**, **Radar sweep**, **Diamond bloom**, **Cyan blueprint** and **Petal glass** are among the new ones. PNG/WebP images and two shaders provide transparent overlays. All files are in [samples/demos](../samples/demos), were created for this project and are available under the MIT license. No external downloads required.

**Add missing demo media here** in the Set tab only adds demo files whose source is **not placed anywhere in the grid yet**. Another click creates no duplicates and no undo step. This way, deleted demo placements can be added again; a mere library reference does not prevent the placement. Missing clips are inserted in manifest order from the chosen slot, existing ones are pushed to the right. If there is not enough room up to slot 64, the entire operation is rejected. Undo/Redo is available; no clip starts automatically.

Deliberate repeated placement through the library, a file drop or Copy/Paste remains possible. Sessions that are already saved are not cleaned up automatically, because repetitions may carry their own effects or mappings there. The unique template appears at the next app start. If the media package is missing or invalid, the app starts with the eight unique generators and a hint. The current session format in the development build is schema 52.

To regenerate the media package reproducibly with the FFmpeg that is already installed:

```powershell
./scripts/Generate-Demos.ps1
```

## Effect chains

The fixed signal order is: **source → clip effects → layer effects → layer mix → master effects → master opacity / blackout**. Within each chain, the order can be chosen freely, from top to bottom.

- **Clip:** right-click a clip, then **Effects → Clip** or **Clip → Add clip effects / Clip effects**. The chain belongs to the selected slot content and is applied when this clip starts. You can prepare an inactive clip without launching it.
- **Layer:** **FX** on the left of the matrix or **Effects → Layer**. This chain affects every clip that runs on this layer, in addition to the clip's own effects.
- **Master:** **Master FX** or **Effects → Master**. The chain changes the finished mix of all layers live.
- **+ Add…** opens the effect search. After **+ Add**, the inspector shows the new stage and focuses its first control. **•••** on the stage contains **Move up**, **Move down**, **Clone**, **Reset** and **Remove effect**. A chain can contain up to 16 stages, including several of the same type.
- **Amount** adjusts the effect parameter, **Wet / dry** the mix of input and result of the respective stage. The tooltip explains the parameter; for gain, contrast, saturation, hue rotation, zoom and rotation, 50 % is neutral.
- The checkmark on an effect bypasses only this stage. **Chain on** switches the whole chosen chain and stays visible while scrolling. **Copy chain** and **Paste chain** in the upper **•••** menu copy a chain between clips, layers and master. **Paste chain** replaces the target chain with independent copies.
- **Learn** next to Amount/Wet-Dry and **Learn on/off** allow MIDI mappings. Reordering keeps these mappings, removing an effect cleans them up. Copies get new IDs and no old MIDI mappings.

**Prismatic shards** offsets slanted image segments. **Offset** controls the movement and returns to the original image at 0 %. **Shard size** and **Color fringe** are under **Parameters**. On the Offset control, **Learn** connects a MIDI control. Under **Drive**, an **LFO** with **Clock → Beats**, **Cycle → 1**, **From → 0** and **To → 0.8** creates one pulse per beat. **Light rays** pulls rays out of highlights. **Image to particles** breaks the image into colored dots. The three effect types need Fluxelier 0.54.0 or later. [Parameters and GPU paths](EFFECTS.md#prismatic-shards-light-rays-and-image-to-particles)

**Contour lines** draws contours along equal brightness. **Density**, **Line width**, **Scan strength** and **Scan rate** are under **Parameters**. **Beat multi-echo** staggers up to three earlier frames at the chosen beat distance. In **Image to particles → Parameters**, **Link strength** adds the particle lines and **Link reach** sets their reach. These stages and settings are available from 0.55.0. [Controls and timing](EFFECTS.md#contour-lines-beat-multi-echo-and-particle-lines)

**Fluid warp** deforms the image with **Strength**, **Structure size** and **Speed**. **Image / text mask** uses the alpha or brightness mask of a local PNG that is stored with the set and the preset. **Relief light** creates directional highlights and shadows. **HUD Scanner** is available under **Set → Add content** as a transparent generator with a beat pulse. [Usage and controls](EFFECTS.md#fluid-warp-image--text-mask-relief-light-and-hud-scanner)

The upper **•••** menu offers recipes under **Presets**, including retro looks, glow, beat presets and time-based effects. **Browse library…** opens the searchable library with tags, favorites and an isolated demo preview. **Replace** replaces the current chain, **Append** adds stages at the end. Appending keeps existing effect IDs, MIDI mappings and the chain bypass. The chain holds at most 16 stages. **Save…** stores order, parameters and bypass as `.vfx.json`. **Load…** replaces the chain and creates its own effect IDs. Changes to session chains can be undone. The preset library saves separately.

Included: Desaturate, Invert, Brightness, Contrast, Saturation, Hue shift, Pixelate, Blur, Mirror, Zoom, Rotate, Kaleidoscope, Vignette, Posterize, Threshold, RGB shift, Edge detect, Strobe, **Chromatic aberration, Halftone, Scanlines, Sepia, Solarize, Sharpen, Twirl and Wave distortion**. Your own shaders can still be imported as sources; custom effect plugins remain open. Named multi-parameters, keying, transform, shape mask, Bloom and beat effects extend the original catalog. The [effect catalog and further feasible extensions](EFFECTS.md) explain parameters, multi-pass effects, keying and feedback.

Changes to a clip or layer chain that is already active take effect immediately. A clip change replaces the clip chain; layer and master chains remain. Master effects keep running even while individual layers are paused. Details on extending the system: [effect architecture](EFFECTS.md).

## Media quality and sessions

**Clip → Camera move…** opens the visual camera move editor. Set the start and end framing directly in the source image, choose a straight or sine path and play the move before applying it. Under **Loop** you can hold at the end (**Once**), jump to the start (**Restart**) or travel back to the start (**Ping-pong**). For a straight outward move with a sine-shaped return, choose **Straight** for **Outward** and **Sine wave** for **Return** under **Path**. Wave height and the number of oscillations can be set per direction. **Use outward path** adopts the path of the outward move. Under **Edit in source → Outward points** or **Return points**, you place waypoints directly in the source image. Drag a point to shape the path. Under **Waypoint joins**, **Smooth** leads the camera through the points in a soft curve. **Strength · %** sets the smoothing per direction from 0 to 100 %, even for shared waypoints. Small values give tight curves, large values wider arcs. An empty return field adopts the strength of the outward move. Select a waypoint in the source image to change only its curve in the chosen direction under **Point … strength · %**. An empty point field adopts the strength of the direction again. **Before · %** and **After · %** separately determine how tightly the camera enters this point and how widely it leaves. Empty side fields adopt the point strength. With **Smooth** you can drag the same values in the source image. The round grip controls the approach, the square one the departure. The further you drag it away from the waypoint, the wider the arc becomes. Turn the round grip to the side the camera should come from, and the square one towards the desired departure direction. **Link grip angles** couples the angles for the chosen waypoint and direction of travel. When you turn one grip, the other follows with an offset of 180°. Under **Grip lengths** you can set both grips individually (**Independent**), couple them at the same length (**Equal**) or lock their current ratio (**Proportional**). If **Before** and **After** are at 20 % and 60 %, extending the first grip to 30 % takes the second one to 90 %. The preview shows the change while you drag. Lengths and angles can be coupled separately per point for the outward and return move. A double-click restores the automatic angle, for the pair if the grips are coupled. The preview shows both paths and the moving framing. **Ease in/out** lets the camera brake and accelerate gently at both turning points. The rows **Outward** and **Return** set the travel time, acceleration time, braking time and hold time for each direction. **Accelerate · s** and **Brake · s** also adjust the return move while the preview is running. Empty return fields adopt the respective acceleration and braking times of the outward move. [Camera move editor](EFFECT_PARAMETERS.md#visual-camera-move-editor)

**Clip → Size & position… → Use original pixel size** shows images, videos and GIFs at their input resolution. At 100 %, one source pixel occupies one canvas pixel. X and Y move the image from the center in pixels. This lets you choose a Full HD crop from a 4K video or place a small logo at its original size. The single clip preview adopts the canvas aspect ratio. When mapping is off, the placement uses a logical canvas of 1920 × 1080. [Original size and position](EFFECT_PARAMETERS.md#original-size-and-position-per-clip)

**Set → Decode quality** sets the quality for automatically fitted file clips to 360p, 720p, 1080p or **4K · source detail**, each at 30 FPS. In 4K, a first active clip effect **Transform** can pull a Full HD crop directly from the 4K image. **Mode**, **Decode quality** and **Output profiles & mapping…** stay visible while scrolling. A quality change restarts the decoders of the active, automatically fitted file clips and preserves their paused state. Higher quality increases CPU load, memory use and the data transfer to the GPU. [Camera moves](EFFECT_PARAMETERS.md#camera-move-across-an-image-or-video)

Sessions store media and shader paths relative to the session file as long as they are on the same drive. To move a project, copy its folder including the media in the same folder structure. Files are not collected automatically. Sessions of versions 1–51 are converted to **schema 52** when loaded. Versions 1–3 get shared source references and keep their clip and effect IDs; existing schema 4 resources are kept. Version 1 additionally migrates layer desaturation and the related MIDI mapping. The media library stored since schema 4, including unplaced sources, is preserved. Schema 5 added BPM and launch grid; schema 6 adds MIDI value pickup and MIDI bank targets. Schema 7 stores blend modes per clip; when older sessions are loaded, the previous layer mode is transferred to all clips present there. Missing transport values become 120 BPM/Immediate, missing pickup stays off. Schema 8 adds individual In/Out times and playback modes per clip; older files use full loops. Schema 9 adds named effect parameters and stable MIDI parameter addresses. Schema 10 adds poster times per clip and column launch protection per layer. Schema 11 adds performance macros, XY, numeric drivers, manual takeovers, looks and one gesture curve. Schema 12 adds A/B groups, layer routing, clip fade durations and cues. Schema 13 adds loop fade durations per clip and cue follow actions. Schema 14 adds the canvas, output profiles, slices and warp geometry. Schema 15 adds soft edge and color calibration per output profile and Stretch/Fit/Fill per slice; older profiles get neutral values and keep their geometry. Schema 16 adds live inputs with a device ID and leaves these sources stopped when a set is opened.

Schema 17 stores the matrix column groups, schema 18 the area and clip groups. Schema 19 stores the set mode and playlist settings. Sets before schema 19 open in VJ mode and keep existing groups. Schema 20 adds camera matching per device ID. Older sets load with neutral correction values. Schema 21 adds the clip speed and beat length. Older clips stay at 1×. Schema 22 additionally stores cue points, title generators and polygon masks. Schema 23 stores local Spout bindings and opens such clips stopped. Schema 24 adds the two A/B effect chains and their bypass. Schema 25 stores the chosen look morphing pair. Schema 26 adds 4K file media quality, schema 27 the node patches and schema 28 placement at original size. Schema 29 stores visually drawn camera moves. Schema 30 adds their loop mode and schema 31 the optional gentle acceleration and braking. Schema 32 stores the acceleration and braking time. Schema 33 adds the hold time for the start and end framing. Schema 34 stores the optional return duration and schema 35 the acceleration and braking time of the return. Schema 36 adds the optional separate return path. Schema 37 stores the waypoints of each direction. Schema 38 adds smooth curves per direction. Schema 39 stores the smoothing strengths per direction. Schema 40 adds individual strengths per waypoint and direction. Schema 41 stores separate values before and after each point. Schema 42 stores the optional grip angles per side and direction of travel. Schema 43 adds their coupling per waypoint and direction. Schema 44 stores the coupling to equal grip length. Schema 45 adds the optional length ratio per point and direction. Older clips keep their previous fit. Schema 46 adds autopilot, triggers, schedules and curved output slices. Schema 47 extends titles, cue points, fades, modulation, MIDI and playback copies. Newly saved sessions and packages need schema 52 support on all computers. Packages with animated PNGs require a build that recognizes `.apng`. **Save session as…** stores the updated session under a new file name and keeps the original file. Playback position, pause, beat phase, tap history, queued launches, detected hardware positions and multi-selection are runtime state.

For older sessions with more than 64 slots, only unused slots at the end are trimmed. Clips or launch mappings beyond slot 64 lead to a clear rejection; they are never deleted silently. Rearrange such sessions with the previous version first.

## MIDI

Connect the controllers and choose **Refresh** in the MIDI area. Both devices can be used at the same time. If a port is occupied, close other MIDI applications.

**APC Mini MK2:** hardware columns 1–8 correspond to the layers. The eight pad rows correspond to the slots of the chosen APC bank, starting with the top row. Bank changes update the pad layout and move the matrix view to the chosen group. The horizontal scrollbar only moves the view. Faders 1–8 control layer opacity, fader 9 the master. The eight lower track buttons stop the respective layer immediately, including queued launches. Occupied pads glow dimly in their clip color, running pads brighter and queued pads temporarily in bright amber. The official Akai protocol including its introduction message is used.

**LPD8 MK2 / your own mappings:** select a slot/layer, click **Learn pad**, **Learn fader** in the MIDI tab, **Learn** in the effect editor or **Learn** at the master, and then move or press the hardware element. The learning movement only creates the mapping. A learned mapping takes precedence over the APC default profile. Mappings are separated by device name, message type, channel and number and are saved with the session. CC controls on switch functions trigger once when they cross 50 % instead of toggling again with every message.

**Pick up faders / knobs** in the MIDI tab prevents value jumps with absolute CC controls: first reach or cross the current software value, then the value follows the hardware. The last input shows the waiting state, direction of movement and target position. This applies to APC faders and learned opacity, effect, wet/dry and BPM controls. Changes by mouse, another controller, a preset or undo require another pickup on the next input. **Refresh** and loading a session discard known hardware positions. Direct value takeover remains the default; the pickup setting is saved with the session. Pads and switch functions still respond directly.

**Manage mappings…** opens the management view with a search for device, control element or target and eight entries per page. The selection shows the layer/clip/effect or global target. For continuous CC controls, set **MIN %**, **MAX %** and **Invert direction** and press **Apply range**. Percentages refer to the normalized target value; for BPM, 0–100 % corresponds to the range 30–300 BPM. If the current target value is outside the chosen range, pickup waits with an explanation. **Remove selected** only removes the learned mapping; an existing APC default target becomes active again. Editing and removing support undo/redo and do not change live values. The undo buttons use the shared editing history.

**MIDI…** on a numeric effect control opens the learned mappings for exactly this parameter. The list shows the pickup state per input and can still be viewed under **Lock edits**. [Usage](MIDI_CONTROL.md#usage)

**Learn controls… → Learn bank ‹ / ›** learns buttons for the previous or next bank of eight. The selection stops at the first and last existing bank. Running and queued clips are kept. A bank function learned on an APC element replaces its default function for this message.

**Clip timing → MIDI Learn…** assigns the quick choices **4 beats** and **8 beats** to a pad or CC button. The stored mappings follow the loop that is currently selected. Under **Lock edits**, the learned buttons can still be used for **Set tempo** loops. [Beat quick choices](MIDI_CONTROL.md#quick-beat-selection)

Relative encoders, automatic device reconnection and portable MIDI profile files remain open. Devices with identical names cannot be addressed separately yet. Technical contract: [MIDI control](MIDI_CONTROL.md).

## Local shaders

`samples/pulse.frag` is an original example that can be imported directly. Contract:

```glsl
void mainImage(out vec4 color, in vec2 fragCoord)
```

`iTime` and `iResolution` are provided; in addition a virtual 60 Hz counter `iFrame`, constant `iTimeDelta`/`iFrameRate` and `iMouse = vec4(0)`. No `#version` header of your own, no repeated uniform declaration, no `main()`, no `iChannel` inputs in plain `.frag`/`.glsl` files; local image channels need the `.vmshader` package described below. Compiler errors appear in the status bar and in the log. Active shaders are reloaded automatically after a file change (checked in the background about every 400 ms), also after a compiler error has been fixed. A faulty shader is hidden until it is corrected. If the file cannot be reached, for example because a network share is offline, a running shader keeps its picture. This is **not a complete Shadertoy runtime**.

**Import link ▾ → Shadertoy…** or the library imports single-pass shaders with optional Common code. **Manual source · no API key** detects a matching local copy while you enter the URL and can reuse it offline. **Copy from Chrome…** opens the shader in the installed Chrome. There, first copy Image and then Common, if present. Fluxelier automatically moves on to the optional Common step and fills the fields. Pasting manually and loading GLSL or JSON are also available. **Local copy / API (optional)** offers retrieval with your own app key. Every import is compiled on the GPU before it is inserted and gets a local cache and its origin.

Since 0.14, up to four local PNG/JPEG/BMP/WebP images can be chosen under **Textures · iChannel0–3**, with Nearest/Linear, Repeat/Clamp and Flip Y. They are prepared at up to 512 pixels and stored together with code, origin and attribution in a portable `.vmshader` file. Buffers, feedback, animated inputs and API/JSON channel imports are still missing. [Texture channels and file format](SHADER_TEXTURES.md). Online retrieval has not been tested live here yet because no key is set up; offline import and the GPU path are tested. [Setup and exact scope](SHADERTOY_IMPORT.md).

## Testing

During development, targeted tests for the affected features are enough. The complete suite runs for bundled releases. [Build process](RELEASES.md#build-process)

```powershell
./scripts/Verify.ps1        # build, unit tests and media integration tests
./scripts/Verify.ps1 -Gpu   # also tests real GPU output; briefly opens test windows
./scripts/Audit-Dependencies.ps1
```

The GPU test generates its own test media in `artifacts/`, reads rendered pixels back and checks preview and output, master/blackout, pause, shader reloading, the effect catalog, presets and session round trips. The suite also covers synthetic live inputs, time-based effects, scene detection, file imports, undo/redo and the media library. Results and layout images are stored in `artifacts/`. Native GPU surfaces can be empty in UI captures. The run needs an interactive Windows session with a GPU and uses its own test media.

The new transport functions are also covered by the GPU/UI suite: queued launches, unchanged output until release, cancel/stop, columns across bank boundaries, the real UI timer and session round trip. Layout images: `artifacts/transport-queued.png` and `artifacts/transport-compact.png`.

The MIDI extension tests synthetic input through the actual app handlers, pickup with pixel comparison, learning, mapping search/pages, value ranges/inversion, remove/undo and bank changes. Layout images: `artifacts/midi-mappings.png` and `artifacts/midi-pickup.png`. No USB devices are addressed; physical controllers still need to be tested separately.

## Known limits

- File videos are decoded on the CPU at 30 FPS, with a selectable set resolution up to 3840 × 2160 or the original resolution per clip. The GPU composition uses the window or canvas resolution. The 4K check covers synthetic image detail. Proof of performance for several simultaneous 4K videos is still outstanding.
- By default, images are fitted into the chosen media resolution with transparent borders. In original mode, limits of 16,384 pixels per edge, 35.4 MP per source and the GPU's texture limit apply. In **4K · source detail**, up to 3840 × 2160 pixels of a UHD image file stay available for the first active clip effect **Transform**.
- Preview and output render separately. Identical mapped output windows can draw one GPU image together. A recording contains Program without output mapping. Offline export of a set and frame lock between monitors are open.
- Live scrubbing, detecting the first beat of a bar in music, sending a MIDI clock and frame-accurate starts remain open. The timeline in the trim editor controls the source preview. VJ loops with **Set tempo** follow the set BPM. Reverse and ping-pong playback are available for media with a known range. [Clip playback](CLIP_PLAYBACK.md)
- Single YouTube videos and limited single-pass Shadertoy imports are available; Shadertoy buffers/feedback and API/JSON channel imports, playlists, a queue for multiple links and resumable downloads are still open. Audio is not output.
- Portable project packages, relative paths and relinking are available. Opt-in package deployment distributes the set and media to nodes; incremental transfers and automatic resumption are missing.
- Effect chains cost additional GPU passes. The editor shows their number. Fine pixel-dependent details can differ between preview and output. Numeric macros/modulators, selective looks, named multi-parameters and a searchable preset library with a demo preview are available.
- The MIDI protocol and mapping are tested automatically. Real USB controllers and a physical second monitor must be tested separately.
- The phone remote control, LED lamps, upright screens, curved mapping and the unattended start are tested with generated pictures on a single computer. Real phones, LED controllers, projectors and the sign-in to Windows still need to be tested. [Test status](VALIDATION.md)
- CPU/GPU load, driver changes and long-term stability still need to be measured before live use.

Logs: `%LOCALAPPDATA%/VideoMixer/session.log`.

On Windows, Fluxelier prefers the Avalonia DXGI swap chain with direct GPU texture handoff. `VIDEOMIXER_COMPOSITION_BACKEND` sets a preferred path for the next start (`dxgi`, `dcomp` or `winui`). Avalonia can fall back to a compatible path if the platform lacks support. [Output benchmark](PERFORMANCE_BENCHMARK.md#avalonia-render-phase-after-the-image-takeover)

On Windows 11, DXGI uses a high-resolution render clock with compatible 60 Hz display modes. `VIDEOMIXER_DXGI_CLOCK=native` selects the native DXGI clock on the next start. [Clock comparison](PERFORMANCE_BENCHMARK.md#even-dxgi-render-pacing-at-60-hz)

## Further development

The [implementation plan](IMPLEMENTATION_PLAN.md) describes the order, architecture decisions and acceptance criteria. The [validation log](VALIDATION.md) contains documented results and open hardware tests. The [license overview](../THIRD_PARTY_NOTICES.md) and [package inventory](dependencies.csv) document dependencies.

The project's own code, generators and demo media: **MIT**. User media and third-party shaders keep their own rights.
