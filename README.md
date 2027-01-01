# Fluxelier

**[Build on Windows](#getting-started)** · [Project page](https://mburgst.github.io/projects/fluxelier/) · [All projects](https://mburgst.github.io/)

[![Build](https://github.com/mburgst/Fluxelier/actions/workflows/build.yml/badge.svg)](https://github.com/mburgst/Fluxelier/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

**A live visual mixer for Windows, for the stage and for the screens around it.** Launch clips from a matrix, mix up to eight layers, process them with effects and send the result to projectors, LED lamps or other computers. The same application plays scheduled slides and videos on the screens at the bar or in the foyer. Written in C# with .NET 10, Avalonia and OpenGL, without a game engine.

![Main window with the clip matrix, the live program and the inspector](docs/images/vj-mode.webp)

**What sets it apart**

- **One program for stage and screens.** The visuals behind the DJ and the drinks menu at the bar use the same media, outputs and computers.
- **It can run without an operator.** The autopilot mixes in time with the music, slides follow a schedule, and an optional Windows sign-in task can reopen a set and its outputs.
- **It grows with the venue.** Up to eight render computers play their own part and keep playing when the control laptop is gone.
- **It is yours.** Open source, no account, no subscription and no internet connection. Sets and media stay on your computers.

**Contents:** [Getting started](#getting-started) · [Main window](#main-window) · [VJ mode](#vj-mode) · [Presentation mode](#presentation-mode) · [Node patches](#node-patches) · [Show and cues](#show-and-cues) · [Perform](#perform) · [Outputs](#outputs-and-mapping) · [Without an operator](#without-an-operator) · [Remote control](#phone-remote-control) · [Render nodes](#render-nodes) · [Development](#development)

<details><summary>Animated example · Combining two visual layers</summary>

![Combining two visual layers (illustration)](https://mburgst.github.io/images/Fluxelier-demo.gif)

</details>


## Features

| Area | What you get |
| --- | --- |
| **Matrix and layers** | Up to 8 layers with up to 64 clips each, a blend mode per clip, solo and mute, 55 transition choices including Cut and Random, A/B groups, launches in time with the set tempo |
| **Sources** | Video including Hap, GIF and APNG animations, images, animated text, gradients, generators, live cameras, Spout, GLSL, ISF and Shadertoy shaders, YouTube import |
| **Effects** | 86 effects and filters for clips, layers, groups and the master, an isolated effect demo, plus local cutouts and depth estimation with ONNX |
| **Node patches** | Wire sources, effects and mixers freely and launch the result as a clip |
| **Show** | Prepare and Live workspaces, readiness overview, cues with Prepare/Go and Follow, rehearsal, recovery, edit lock |
| **Autopilot** | Changes the clips by itself, on the beat, after a time or at the end of a clip |
| **Presentation** | One playlist per row with timing, transitions and a schedule for weekdays, times and dates, on landscape and upright screens |
| **Unattended** | Opens a set at the start, places the outputs on their screens, plays, and restarts after a crash |
| **Control** | MIDI and key learn with pickup, [13 built-in controller profiles](docs/MIDI_CONTROL.md), phone remote control, OSC/OSCQuery, tempo from a MIDI clock or from the music, macros, LFOs and sound levels |
| **Output** | Multiple windows, slices, warping and curves, soft edges, color correction, Spout, virtual camera, LED lamps over DDP and Art-Net, MP4, ProRes 422 and transparent ProRes 4444 MOV recording |
| **Network** | Render nodes with pinned TLS, set deployment and shared media time |

The [full description](docs/FEATURES.md) covers every feature, how to use it and the known limits. All documents are listed in the [documentation index](docs/README.md).

## Requirements

- Windows 10 or 11, x64, with a current graphics driver. The virtual camera needs Windows 11.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build, otherwise the .NET 10 Runtime
- [Visual C++ Redistributable x64](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist) for MIDI, hand detection and depth effects
- FFmpeg for video, GIF, APNG and cameras. The script below installs it locally.

## Getting started

```powershell
git clone https://github.com/mburgst/Fluxelier.git
cd Fluxelier
dotnet restore --locked-mode
./scripts/Install-Ffmpeg.ps1
dotnet run --project src/Fluxelier.Desktop
```

Or open `Fluxelier.slnx` in Visual Studio and choose `Fluxelier.Desktop` as the startup project.

The FFmpeg installer downloads an LGPL build and verifies its checksum and license. The application itself never downloads anything at startup. For the YouTube import, also run `./scripts/Install-YoutubeTools.ps1` ([details](docs/YOUTUBE_IMPORT.md)).

**First steps.** Fluxelier starts with a demo set.

1. Click tiles in different rows. Each row plays one clip, and all rows are mixed into **Program** at the top right.
2. Open **Media → Files** and drag a video, image, GIF, APNG or shader onto a tile. Try **Generators** for built-in animations, titles and colors.
3. Select a clip and change its **Blend** mode in the inspector, or open **Effects** and add one.
4. Press **Open output** and move the window to the projector. **F11** toggles full screen, **F12** blacks out the picture. **● Rec** above the preview records the mix as a video.
5. Press **Autopilot** below the matrix and let Fluxelier change the clips.
6. Start your own set with **Open ▾ → New empty set** and save it with **Ctrl+S**. **Save ▾ → Export portable package…** writes the set and all its media into one file for another computer. For a folder you can open directly, choose [Collect set folder…](docs/SESSION_PACKAGES.md#collect-a-folder) and compare the size of the whole library with just the sources used in the set.

### Set up your computer

- Press **Ctrl+K**, open [Video decoding](docs/VIDEO_DECODING.md) and enable **Prefer D3D11** to try hardware decoding on Windows. The window shows the path used by each playing clip. Leaving it off keeps the existing playback settings.
- Search for [Controller profiles](docs/MIDI_CONTROL.md) to check the required MIDI port, pad layout or fader assignment before the show. MIDImix and Midi Fighter Twister use configurable input layouts.
- [Collapse a layer group](docs/LAYER_GROUPS.md#collapse-groups-in-the-matrix) to see more of the matrix. Its summary still shows pending starts and playback.
- To clear a title or a logo at the next column change, place a [Blank clip](docs/MEDIA_LIBRARY.md#blank-clips) in that column. Leaving the slot empty keeps the current picture.
- Open **Add → ISF or GLSL shader…** to bring in a [local fragment](docs/LOCAL_SHADERS.md). A fragment can generate a picture or filter the layers below it. Its supported controls appear in the inspector.

## Main window

| Part | What it is for |
| --- | --- |
| **Toolbar** (top) | **Fluxelier ▾** with command search, remote control, unattended start and diagnostics, undo, **Open ▾**, **Save ▾**, **Add**, **Media**, **Show**, **Perform**, **Nodes**, **Lock edits**, **Booth view** and **Open output** |
| **Matrix** (center) | Rows are layers, columns are launch slots. A click launches a tile, a right-click shows its actions. Click **▶ 01**, **▶ 02** … to launch a column. Right-click a column button to [review it](docs/CLIP_MATRIX.md#review-a-column) first. |
| **Layer controls** | **M** mutes, **S** solos, **■** stops and **FX** opens the layer effects. Drag the bar below these buttons to adjust opacity. The [Solo count](docs/LAYER_GROUPS.md#clear-all-solos) above the rows clears all layer and group solos. |
| **Program** (top right) | The live mix and its frame rate. **Workspaces** switches layouts, **● Rec** records the mix and **•••** offers recording formats, still images and scopes. |
| **Live controls** | The current and next cue with **Prepare** and **Go**, the master fader, **Blackout** and **Stop all** |
| **Inspector** (right) | Choose **Clip** to preview or trim, **Effects** to edit a chain, **Macros** for live controls, **Media** to browse sources, **Audio** for sound input, **MIDI** for devices and mappings, or **Set** for mode, quality and layer settings. Drag the divider to widen the panel. |
| **Bottom bar** | Tempo with **Tap**, launch grid, **Autopilot**, clip speed and beat length |

Open [**Workspaces**](docs/SHOW_PREPARATION.md#workspaces) in the **Program** header or under **Fluxelier ▾**. **Prepare** opens a wider Media tab for finding clips. **Live** hides the inspector and makes the tiles compact. Save your own layout in either slot on this computer. Switching layouts leaves playback and **Lock edits** alone.

**Lock edits** protects the set during a show while launches, faders and cues keep working. To enter an exact fader value, double-click the number or focus the bar and press **Enter**. A stationary first click leaves the live level unchanged.

**Media → Generators** includes 28 animated visuals. Filter for **Backgrounds** or **Overlays**, or start with **New visuals**. Select your favorites and press the star to keep them handy on this computer. Select two and choose [Compare…](docs/MEDIA_LIBRARY.md#compare-generators) to see them side by side before adding either one. **Back** and **Next** cycle through the matching visuals. **Swap** changes the order before adding both. Use **Light background** to see how much of a lower layer will show through.

When preparing several videos from a NAS, [review playback copies](docs/MEDIA_LIBRARY.md#review-a-batch) to check local storage before encoding. Before a live change, [Review next cue…](docs/SHOW_PLAYBACK.md#reviewing-the-next-cue) shows which layers will start, switch, restart or keep playing.

Right-click a generator in the matrix and choose [Save generator look…](docs/MEDIA_LIBRARY.md#generator-looks) to reuse its design and clip effects in another set. In that set, choose **Media → Generators → Open look…** and review the result before you add it.

**Media → This set** lists every source, including ones outside the matrix. Type part of a name or folder and choose **Missing**, **Unused** or **Copies** to narrow the list. Press **F5** in the search field or grid after reconnecting a drive. **Find them…** lets you review proposed replacements before applying them. A local playback copy still needs its original for verification.

![Media folders beside the live matrix](docs/images/media-browser.webp)

[Matrix](docs/CLIP_MATRIX.md) · [Tempo and launch grid](docs/TRANSPORT.md) · [Media library](docs/MEDIA_LIBRARY.md) · [Live inputs](docs/LIVE_INPUTS.md)

## Two modes

Every set is either a **VJ** or a **Presentation** set. Switch under **Set → Mode** in the inspector. Switching stops playback.

| | VJ | Presentation |
| --- | --- | --- |
| **A row is** | a layer in a shared mix | an independent playlist, called a *feed* |
| **You see** | all layers composited into one picture | exactly one feed per output |
| **Clips start** | by hand, by MIDI, on the beat or through cues | one after another, by time or at the end of a video |
| **Typical use** | concert, club, theater | drinks menu, schedule, advertising, foyer screens |

### VJ mode

VJ mode is the default. Each layer plays one clip at a time, and layer 1 is at the bottom of the picture.

```text
Source → Clip effects → Layer effects → Blend mode and opacity ─┐
                                              other layers ─────┤
                                                                ├→ A/B groups → Master effects → Master fader → Blackout → Outputs
```

- **Find your place.** Press **Ctrl+Shift+F** to see [all clip banks](docs/CLIP_MATRIX.md#matrix-overview). Jump to the next active or queued clip without starting it or changing the APC bank. Hold **Ctrl** as you drop a selection to copy it.
- **Titles.** Give a [Text clip](docs/MEDIA_LIBRARY.md#animated-titles) a one-time entrance or a looping bounce. Copy its style to a second title and keep the new wording.
- **Launching.** Click a tile, press a MIDI pad or a key, or launch a column. Clips can also run only while you hold them, or start and stop with the same press. With the launch grid set to **Next beat** or **Next bar**, launches wait for that point of the tempo clock. The tempo comes from **Tap**, the BPM field, the MIDI clock of a DJ program or the [music itself](docs/AUDIO.md#tempo-from-the-music).
- **Mixing.** Set the opacity per layer and one of 26 blend modes per clip. Use an [alpha or luma matte](docs/BLENDING.md#matte-modes) to show a picture through a moving shape. Each layer has its own [transition](docs/SHOW_PLAYBACK.md#transitions). Search by name or description, or pick a family such as Motion. Two groups, A and B, can be crossfaded as a whole.
- **Autopilot.** It changes the clips of all layers by itself, on the beat or at the end of a clip. A launch by hand always wins. Layers can have a pace of their own, and single clips can be left out.
- **Clip playback.** In and out points, loop, one-shot, reverse, ping-pong, speed or a fixed length in beats, loop crossfades and keyframes.
- **Effects.** Each clip, layer, group and the master has its own chain. **Learn** maps a control to MIDI, **Drive** connects it to a macro or an LFO. An **adjustment clip** applies its effects to everything below its layer.

Choose **+ Effect → Try first** to [preview effects](docs/EFFECTS.md#try-an-effect) on a separate generator. Search for a control such as **ring depth** to find **Polar warp**. Compare the original with the effect, then choose **Add effect** to apply it. **Ctrl+K → Try clip effects…** opens the same preview for a selected clip.

Expand an effect and try [Mix blend](docs/EFFECTS.md#mix-an-effect-with-its-input). For example, choose **Screen** to brighten a dark scene with a blurred copy of itself. Use **Mix** to fade the glow in.

![Effect chain of a clip in the inspector](docs/images/effects.webp)

[Autopilot](docs/AUTOPILOT.md) · [Clip playback](docs/CLIP_PLAYBACK.md) · [Effects](docs/EFFECTS.md) · [Blend modes](docs/BLENDING.md) · [MIDI](docs/MIDI_CONTROL.md)

### Presentation mode

In Presentation mode every row is a feed that plays its images, videos and animations from left to right and then starts again. The feeds run independently, so one computer can show the drinks menu while another one shows the schedule.

![Presentation set with three feeds](docs/images/presentation-mode.webp)

1. Choose **Presentation** under **Set → Mode** and place the slides of one feed next to each other in a row.
2. Open **Playlists**. **Whole feed** sets whether the screen hangs upright, how long pictures stay and how they change. **This slide** overrides this for single slides. A **Schedule** limits a slide or the whole feed to weekdays, times and dates. Every change counts at once.
3. Use **Check time…** to see which slides are eligible at a local date and time. This checks schedules without launching anything. File availability and monitor connections need separate checks.
4. **Play** starts a feed. **Open its screen** shows it in a window of its own, up to four on this computer.
5. To run feeds on other computers, send the set to [render nodes](#render-nodes) and choose one feed per node. They keep playing when the control laptop is disconnected.

![Playlist settings of a feed](docs/images/playlists.webp)

[Presentation mode](docs/PRESENTATION.md) · [Schedule](docs/UNATTENDED.md#schedule-for-slides-and-feeds)

## Node patches

A node patch is a small effect graph on a single tile. Use it when a linear effect chain is not enough, for example to key one video, recolor a second one, mix both and let the result glow.

![Node patch with two sources, three effects and a mixer](docs/images/node-patch.webp)

- Right-click an empty tile and choose **New node patch…**.
- **Input** nodes provide a file or a generator, **Effect** nodes process the picture, **Mix** nodes combine up to eight inputs with their own level and blend mode. **Layer Output** hands the result to the layer.
- Click an output and then an input to connect them. The preview on the right runs separately from the show and can also display the signal of a single node.
- **Apply patch** puts it into the matrix. From then on it launches like any other clip, including by keyboard shortcut and MIDI.

[Node patches](docs/NODE_PATCHES.md)

## Show and cues

A cue stores which clip starts on which layer, optionally with a look for the faders and effect values.

![Show window with A/B groups and the cue list](docs/images/show.webp)

- **Prepare** loads the first frame of every clip in the background. **Go** then starts all of them together.
- **Rehearse…** plays the transition in a separate preview. **Follow** starts the next cue automatically after seconds or beats.
- The left side assigns layers to group A or B for the crossfader and sets a fade time per layer.
- Open [**Readiness**](docs/SHOW_PREPARATION.md#show-readiness) in the footer to review the show without starting a scan. Choose **Check media now** to find missing files and range problems. **Next cue → Test next cue** checks the selected cue locally without putting it on air.
- If the application closes unexpectedly, it offers to [restore the set](docs/SHOW_PREPARATION.md#recovery) on the next start. **Save ▾ → Recovery options…** shows the last snapshot and lets you choose an interval from 5 to 300 seconds.

[Show](docs/SHOW_PLAYBACK.md) · [Show preparation](docs/SHOW_PREPARATION.md)

## Perform

**Perform** moves many values with one control. Each of the eight macros can move up to 16 targets, and an XY pad plays two macros at once. LFOs run in beats or seconds, **Looks** recall stored values and **Morph** blends between two looks. The **Audio** tab has 12 signals for macros. Try **Kick** for bass drum hits or **Onset** for sudden attacks. **Routed** shows every assignment and **Drive macros** lets you pause them together.

![Perform window with macros and the XY pad](docs/images/perform.webp)

[Perform](docs/PERFORMANCE_CONTROLS.md) · [Beat effects](docs/BEAT_EFFECTS.md)

## Outputs and mapping

Without further setup, **Open output** shows the whole mix in one window. For several screens or a projection surface, use **Output profiles & mapping…** under **▾** next to **Open output**.

![Two slices on one screen with the right slice following a group](docs/images/output-mapping.webp)

- The **canvas** is the shared picture, for example 5760 × 1080 for three screens.
- A **profile** describes one screen or projector: its resolution, the layers it shows and its color correction.
- A **slice** takes part of the canvas and places it in the profile. Drag its four corners to fit a projection surface, and add a [grid of up to 24 × 24 points](docs/OUTPUT_MAPPING.md#curved-surfaces) for pillars and domes. Soft edges blend overlapping projectors.
- In VJ mode, **Split L/R** places two copies side by side. Give the right slice a different layer, a group that follows membership changes, or the whole Program. Switch to **Preview live** to see the mix.
- **Presets…** saves the screen layout and calibration for another set. Review the new layout and local inputs before applying it. [Slice inputs and output presets](docs/OUTPUT_MAPPING.md#choose-an-input-per-slice)

Up to four profiles can be open as windows on one computer. The mix can also leave through Spout or as a virtual camera, for example for Teams, light up [LED strips and matrices](docs/LED_LAMPS.md) with WLED or Art-Net, or be recorded at up to 1080p and 60 frames per second. **Program → ••• → Recording format…** estimates space per hour. Use MP4 for optional sound or ProRes 422 MOV for video editing. Choose [ProRes 4444](docs/RECORDING.md) to record a title or transparent overlay in VJ mode. Stop adjustment clips, bypass Master and A/B bus effects and use a compatible A/B transition such as Dissolve.

[Output mapping](docs/OUTPUT_MAPPING.md) · [Spout](docs/SPOUT_DEPTH.md) · [Virtual camera](docs/VIRTUAL_CAMERA.md) · [LED lamps](docs/LED_LAMPS.md) · [Recording](docs/RECORDING.md)

## Without an operator

**Unattended start…** under **Fluxelier ▾** remembers a set, the open outputs and what should play. From then on, Fluxelier opens the set at every start, moves the outputs to their screens and plays: the autopilot, a cue list or all feeds with their schedules. It can start with Windows, waits for screens and network drives that appear later, and starts again after a crash.

![Setup of the unattended start](docs/images/unattended.webp)

[Running without an operator](docs/UNATTENDED.md)

## Phone remote control

**Phone remote control…** under **Fluxelier ▾** shows a code for the camera of a phone. The phone then launches clips, moves faders and runs cues or feeds in its browser, without an app. Commands are signed with a key that only the scanned code contains, and nothing leaves your network.

![Clips, mix and feeds on a phone](docs/images/remote-phone.webp)

[Phone remote control](docs/REMOTE_CONTROL.md)

## Render nodes

A render node is another computer that runs Fluxelier and plays its own output. A control laptop launches clips and cues on up to eight nodes over the network. Only commands and status are transmitted, no video: every node decodes and renders the media itself.

> *Node patches* and *render nodes* are unrelated. A node patch is an effect graph on a tile. A render node is a computer.

![Three render nodes with their pictures in the Nodes window](docs/images/render-nodes.webp)

1. **On each render computer**, open **Nodes → This computer**, choose **Start** and copy the invitation. `Fluxelier.Node.exe` does the first part by itself. There you also decide whether the laptop may see a small picture of the output and send sets.
2. **On the control laptop**, open **Nodes → Add a node**, paste the invitation and choose **Connect**.
3. **Send set** transfers the open set with all its media while the nodes keep playing. **Open on this node** then switches over, stopped, with the output or feed that you choose for this screen.
4. **Play** starts columns or single clips, with master and blackout for all ticked nodes. **Cues** prepares a cue on each node and requests an immediate or timed start. Check the result for each node. A start can be partial or unconfirmed. **Keep media in step** corrects small differences in playback speed without locking the displays to the same frame.

If the connection drops, the nodes keep playing. **Connect again** on the card brings it back; nothing is repeated by itself. Fluxelier does not provide frame lock between computers.

![A render node while its controller is connected](docs/images/render-node-host.webp)

[Render nodes](docs/NETWORK_NODES.md) · [Sending sets](docs/NODE_DEPLOYMENT.md) · [Cues on nodes](docs/NODE_CUES.md) · [Common start](docs/NODE_TIMING.md) · [Keeping media in step](docs/NODE_MEDIA_TIME.md) · [Pictures and status](docs/NODE_MONITORING.md)

## Keyboard

Press **F1** to [search shortcuts](docs/CLIP_MATRIX.md#keyboard-reference) by action, key or the name of a mapped clip. **Learned only** shows your set's keyboard assignments.

| Key | Action |
| --- | --- |
| **F12** | Toggle blackout from the mixer, output and most tool windows. |
| **F11** / **Esc** | Enter or leave full screen in an output window |
| **Arrow keys**, **Enter** or **Space** | Move between tiles and launch the focused tile |
| **1** … **8** | Launch the columns in view |
| **Q** … **I** | Launch the clips of the selected layer, with the row of keys below the digits |
| **Ctrl+K** | Search commands, cues and recent sets |
| **Ctrl+M** | Start or finish mapping controls directly in the window |
| **Media grid** | **Ctrl+A** selects files, **Enter** adds the selection and **Space** previews one source |
| **Ctrl+Shift+F** | Browse all banks in the [matrix overview](docs/CLIP_MATRIX.md#matrix-overview). |
| **Ctrl+F** | Find clips by name, type, group or source path. In **Media → This set**, right-click a source and choose [Find placements…](docs/MEDIA_LIBRARY.md#find-placements) to locate its clips and patch inputs. |
| **Ctrl+Space** | [Pause local VJ clips](docs/TRANSPORT.md#pause-clips-together) and cancel queued starts and Follow. Press again to resume just that group. |
| **F9** / **F8** | Start or stop a recording, save a still image |
| **Ctrl+S** / **Ctrl+O** / **Ctrl+N** | Save, open or start a new set |
| **Ctrl+Z** / **Ctrl+Y** | Undo or redo. Running clips keep playing. |
| **Alt+1** … **Alt+8** | Launch a node patch with this shortcut |

## Development

Use [layer groups](docs/LAYER_GROUPS.md) to fade a stack of layers together, nest the titles inside the stage mix or send the whole group to side A or B of the crossfader. A clip can [stay out of column launches](docs/SHOW_PREPARATION.md#column-launch-protection) while the rest of its layer responds. Set up to 16 [cue points](docs/CLIP_PLAYBACK.md) for a clip, or let the [autopilot](docs/AUTOPILOT.md) move on after a chosen number of passes.

Open **Layer groups → FX** to process several layers together. In **Layer routing**, **Use group layers** copies all the current members to an output profile. With edits locked, **Stop all** waits for confirmation for five seconds. Blackout stays immediate.

The development build writes **set schema 52**. Update the desktop and render nodes together before saving a set with this build. Keep a copy in the older format if you still need it. The last packaged release and the development branch have different capabilities.

| Project | Purpose |
| --- | --- |
| `src/Fluxelier.Core` | Mixing logic, sets, cues and undo, independent of UI, MIDI and FFmpeg |
| `src/Fluxelier.Media` | Decoders, live inputs, import, Spout, LED lamps and ONNX models |
| `src/Fluxelier.Midi` | MIDI devices and controller profiles |
| `src/Fluxelier.Network` | Node protocol, phone remote control, OSC, discovery and clock alignment |
| `src/Fluxelier.Desktop` | Avalonia interface and OpenGL renderer, grouped into folders by feature |
| `src/Fluxelier.Node` | Lightweight launcher for a render node |
| `src/Fluxelier.DemoAssets` | Generates the bundled demo media |
| `native/` | C++ sources of the Spout bridge and the virtual camera |

```powershell
./scripts/Verify.ps1        # build, unit tests and media tests
./scripts/Verify.ps1 -Gpu   # also runs the GPU and UI suite and briefly opens test windows
```

GitHub Actions builds every push to `main` on Windows and runs the unit tests, the media tests and the GPU and UI suite with software rendering. On your own computer, the GPU suite needs an interactive Windows session and enough screen space. It is tested at 1920 × 1080 pixels. `scripts/Publish-Release.ps1` creates versioned packages ([process](docs/RELEASES.md)).

The project used to be called **VideoMixer**. The data folder (`%LOCALAPPDATA%\VideoMixer`), environment variables (`VIDEOMIXER_*`) and protocol identifiers keep the old name so that existing sets, media and nodes continue to work.

Further reading: [implementation plan](docs/IMPLEMENTATION_PLAN.md) · [validation log](docs/VALIDATION.md) · [performance measurements](docs/PERFORMANCE_BENCHMARK.md)

## License

The project's own code, generators and demo media are available under the [MIT License](LICENSE). Libraries, models and native components keep their own licenses, see the [third-party notices](THIRD_PARTY_NOTICES.md). The same applies to imported media and shaders.

## Related projects

- [BounceMe](https://github.com/mburgst/BounceMe) — Turn waves into lookup tables.
- [Lightelier](https://github.com/mburgst/Lightelier) — Lighting control software.
