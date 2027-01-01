# Comparison update · December 31, 2026

**Ultimate VJ is a close match for a Windows operator who wants a free clip mixer. Phosphor VJ is an equally relevant comparison for venues.** It now offers a Windows preview, and its documentation covers multi-computer playback, show transfer and scheduled cues. Resolume remains a paid reference for how operators prepare and repair a show.

This updates the [short comparison](ALTERNATIVES_REVIEW.md), the [individual analyses](ALTERNATIVES_DEEP_DIVE.md) and the [November review](ALTERNATIVES_UPDATE_2026_11.md). The Fluxelier column describes the development tree (schema 52). See [validation](VALIDATION.md) for what has actually been exercised.

## What makes Fluxelier different

Consider a venue with a stage projector and a portrait menu screen. The operator can rehearse a cue for the stage, check that the participating render computers are ready and run the menu on a separate computer with its own local schedule. A disconnected controller can leave the players running.

- A [VJ set](SHOW_PLAYBACK.md) has layers, effects, prepared cues, transitions and an [autopilot](AUTOPILOT.md). A [Presentation set](PRESENTATION.md) has independent feeds, with a schedule for each feed and slide. A set has one mode at a time. Switching modes stops playback.
- A [render node](NETWORK_NODES.md) can receive a verified package and load it stopped on request. The operator can [prepare a cue across nodes](NODE_CUES.md), request a [timed start](NODE_TIMING.md) and optionally [monitor outputs](NODE_MONITORING.md). Starts can be partial or unconfirmed. Displays have no frame lock.
- The [phone remote](REMOTE_CONTROL.md) and [unattended start](UNATTENDED.md) are optional. The application and its own assets are [MIT licensed](../LICENSE). Local playback needs no cloud account.

The combination gives operators a reason to choose Fluxelier. Several products cover individual parts of this workflow. The most useful UI improvement is to show **what will play, where, and what could prevent it** before the operator acts.

## Method and clean room

This review used public product descriptions and manuals. No competing application, source code, preset, shader or artwork was downloaded or reused. The comparisons describe documented workflows. A missing mention leaves a capability unconfirmed. No comparative performance, reliability, market share or hardware ranking was measured.

## Ultimate VJ

[Walz Media's pricing page](https://ultimatevj.com/pricing/) describes free use including paid shows, without an account, license key or watermark. The rendering engine is proprietary. The Windows 0.1.6 build needs Windows 10 or later on x86-64 and a physical Vulkan 1.3 GPU. The macOS edition has different features.

### What it covers

| Workflow | Ultimate VJ for Windows 0.1.6 | Fluxelier development build |
| --- | --- | --- |
| [Arrange and launch clips](https://ultimatevj.com/docs/windows/mixing-and-effects/) | Multi-selection within a row, column launch, six timing choices, held and toggle triggers, sequencing by time, beats or loop count | [Selection and rightward insertion](CLIP_MATRIX.md), column launch, held and toggle starts. Autopilot by time, beats or clip end, including whole columns. |
| [Mix layers](https://ultimatevj.com/docs/windows/mixing-and-effects/) | Nested groups, 52 clip transitions, four A/B curves, 24 layer blend modes | Nested [group effects](LAYER_GROUPS.md), one-step A/B and Outside routing for whole groups, 55 searchable choices (53 transitions plus Cut and Random), four A/B curves, timed fades in beats and 26 blend modes including alpha and luma mattes. |
| [Blend an effect with its input](https://ultimatevj.com/docs/windows/mixing-and-effects/) | 14 effect blend modes and up to 64 effects per stack | [24 color modes](EFFECTS.md#mix-an-effect-with-its-input) per effect, including patch nodes. Up to 16 effects per chain. |
| [Build sources](https://ultimatevj.com/docs/windows/media-and-shaders/) | Text animation, color, adjustment clips, generated visuals, custom ISF, GLSL and HLSL | [Media](MEDIA_LIBRARY.md) brings folders, generators and set sources beside the matrix. [Animated titles](MEDIA_LIBRARY.md#animated-titles), lower thirds, countdowns, color gradients, adjustment clips, [node patches](NODE_PATCHES.md) and [single-pass ISF and GLSL](LOCAL_SHADERS.md). |
| [Play video](https://ultimatevj.com/docs/windows/media-and-shaders/) | GPU paths for DXV3, several Hap variants and ProRes. Hardware decode for H.264, HEVC and AV1 with fallbacks. | [D3D11](VIDEO_DECODING.md) for eligible H.264, HEVC and AV1 on Windows with software fallback on startup. Compatible Hap, Hap Alpha and Hap Q movies can use compressed textures. |
| [Perform and control](https://ultimatevj.com/features/) | Keyboard and MIDI learning, 18 recognized controllers, OSC, local REST, WebSocket and MCP. Audio playback and analysis. | Direct key and MIDI assignment with **Ctrl+M**, [thirteen controller profiles](MIDI_CONTROL.md), [phone control](REMOTE_CONTROL.md), OSC, MIDI clock and [sound analysis](AUDIO.md). File audio playback is outside the product scope. |
| [Map and share video](https://ultimatevj.com/docs/windows/outputs-spout-ndi-recording/) | Independent outputs, warp up to 24 × 24, edge blending, Spout2, NDI and Art-Net | [Mapping](OUTPUT_MAPPING.md) with up to 24 × 24 points, polygon masks, per-slice routing, reusable profile presets, color correction and soft edges. Spout, virtual camera, Art-Net and DDP for [LEDs](LED_LAMPS.md). |
| [Move a show](https://ultimatevj.com/docs/windows/sets-storage-and-troubleshooting/) | Folder search, relinking, portable collection and autosave | Review relinking suggestions, [collect a folder](SESSION_PACKAGES.md#collect-a-folder), create a [portable package](SESSION_PACKAGES.md) and [deploy to a node](NODE_DEPLOYMENT.md). |

### Matrix and controller update · January 1, 2027

- The [feature overview](https://ultimatevj.com/features/) describes collapsed layer groups. In Fluxelier, [folding a group](LAYER_GROUPS.md#collapse-groups-in-the-matrix) keeps running, paused and queued counts visible. The view preserves individual nested choices.
- The [Windows guide](https://ultimatevj.com/docs/windows/mixing-and-effects/) describes column launches and excluded cells. Fluxelier's [column review](CLIP_MATRIX.md#review-a-column) shows which pending starts would be kept, replaced or cleared. It can transfer eligible targets into a new local cue draft.
- The [media guide](https://ultimatevj.com/docs/windows/media-and-shaders/) describes Blank Clip and adjustment use. Fluxelier separates a transparent [Blank clip](MEDIA_LIBRARY.md#blank-clips) for clearing a layer from the **Layers below** adjustment source that processes the underlying mix.
- The [Windows controller guide](https://ultimatevj.com/docs/windows/audio-control-and-api/) lists MIDImix and Midi Fighter Twister among 18 supported devices. Our two new [input profiles](MIDI_CONTROL.md#controllers-and-mapping-files) use configurable layouts based on manufacturer documentation. They send no LED messages. The total is now 13 profiles. Actual port names, matching controller settings and physical behavior need hardware checks.

### Preparing the venue copy and the next cue

The [Windows storage guide](https://ultimatevj.com/docs/windows/sets-storage-and-troubleshooting/) describes collecting a set with verified assets. Fluxelier now creates a directly openable folder with a choice of the whole library or only the sources in use. The operator can see which files are missing, compare required space and keep unused media on the NAS. Creating [playback copies](MEDIA_LIBRARY.md#review-a-batch) is separate. This operation keeps the original paths and uses a local cache.

The [Windows quickstart](https://ultimatevj.com/docs/windows/quickstart/) covers private clip audition before a live change. Fluxelier also offers a [local cue review](SHOW_PLAYBACK.md#reviewing-the-next-cue) across layers. It identifies restarts, retained clips and hidden targets. Readiness on other computers still needs a separate node check.

The [Windows manual](https://ultimatevj.com/docs/windows/) lists 28 built-in shaders. Fluxelier now has 28 original animated pictures. Equal counts do not establish equivalent behavior or performance. The latest seven use independently designed scenes and overlays. No third-party presets, shader files, source code or assets were consulted.

### Finding visuals and controlling a live mix

This pass uses the public Windows 0.1.6 manual only. The visual designs, GLSL, signal processing and interface are independent Fluxelier work.

| Task | Documented in Ultimate VJ | Fluxelier development build |
| --- | --- | --- |
| Find a generated background | The [Windows guide](https://ultimatevj.com/docs/windows/) lists 28 built-in shaders. | [28 animated generators](MEDIA_LIBRARY.md#compare-generators) including 12 alpha overlays, searchable descriptions, local favorites and a side-by-side comparison on a dark or light backing. Titles and tools are counted separately. |
| Reuse a visual in a second show | The [media guide](https://ultimatevj.com/docs/windows/media-and-shaders/) describes saving custom shader parameters and animations. | A [generator look](MEDIA_LIBRARY.md#generator-looks) transfers a built-in animation, title or gradient with its supported clip effects. It opens stopped, with optional private comparison of the source and processed picture. These are independent file formats. |
| React to a sound | The [sound guide](https://ultimatevj.com/docs/windows/audio-control-and-api/) covers three broad frequency ranges for modulation and seven signals for opacity. | [Audio](AUDIO.md) exposes the eleven existing levels plus an Onset detector to the eight macros. Link a macro to layer opacity or other supported controls. This uses the existing capture and macro path. |
| Isolate and restore parts of the mix | The [mixing guide](https://ultimatevj.com/docs/windows/mixing-and-effects/) describes solo on nested groups. | Layer and group solos were already available. The [Solo indicator](LAYER_GROUPS.md#clear-all-solos) names the active switches and can clear them together. Rows identify a mute or a zero fader on a parent group. |

### Trying effects, recording and recovering a set

The Windows manual for Ultimate VJ 0.1.6 was the source for this comparison. The implementations, controls, test patterns and shader math are original to Fluxelier. No competitor source, media or binaries were used.

| Operator task | Documented in Ultimate VJ | Available in Fluxelier |
| --- | --- | --- |
| Explore a visual | [Mixing and effects](https://ultimatevj.com/docs/windows/mixing-and-effects/) describes movement, radial effects, stippling and block displacement. | [Try first](EFFECTS.md#try-an-effect) uses a separate animated generator. Find Auto scroll, Polar warp, Camera shake, Stipple or Block shuffle by name, control or choice. These are independent interpretations of the techniques. |
| Record for editing | [Recording](https://ultimatevj.com/docs/windows/outputs-spout-ndi-recording/) lists video-only ProRes 422 and 4444. | [ProRes 422 and 4444 MOV](RECORDING.md#choosing-a-format) use the existing FFmpeg installation and 8-bit Program source. The 4444 option records alpha for VJ mixes without Master effects, A/B bus effects, active adjustment clips or seven A/B transitions that need opaque video. |
| Limit lost work | [Set storage](https://ultimatevj.com/docs/windows/sets-storage-and-troubleshooting/) describes adjustable recovery snapshots every 5–300 seconds. | [Recovery options](SHOW_PREPARATION.md#recovery) offers this range, a last-write status and a manual snapshot. Separate instance leases keep two desks from sharing a recovery file. |

### Decoding, device setup and local fragments

The [Windows media guide](https://ultimatevj.com/docs/windows/media-and-shaders/) lists hardware decoding and multiple shader languages. Fluxelier can now show which playback path delivered a picture for each source and isolate software retries or errors during a rehearsal. Local GLSL fragments with one color output can reuse the existing inspector and portable controls. HLSL, additional input textures and multi-pass rendering remain outside this import.

The [product overview](https://ultimatevj.com/features/) describes device recognition. Our controller guide shows which port or layout a particular model needs, including input-only profiles. Counts alone say little about the controls and LED feedback available on each model. Check the [per-device setup](MIDI_CONTROL.md) before relying on it in a show.

### Titles and large sets

The [Windows media guide](https://ultimatevj.com/docs/windows/media-and-shaders/) describes growing, shrinking and bouncing text with duration, scale and repetition controls. Fluxelier already offered several title motions. We added these three to Text clips and chose a return movement for loops. An operator can also reuse the style across names and captions without replacing their words.

The [Windows mixing guide](https://ultimatevj.com/docs/windows/mixing-and-effects/) describes banks and dragging several clips within a row. Fluxelier already supported both. Our [overview](CLIP_MATRIX.md#matrix-overview) addresses a live mixing problem specific to our controls. Operators can check the next launch far from the visible columns while their APC pads keep addressing the current bank. Holding Ctrl on drop duplicates a selection, with one Undo for the entire change.

### Changes for the operator

- On a live desk, a nested group can already be split between both sides of the crossfader. [Route all layers](LAYER_GROUPS.md#route-a-whole-group) shows the counts before applying one change. Undo restores the previous split.
- A [Mix blend](EFFECTS.md#mix-an-effect-with-its-input) choice uses the existing Fluxelier color operations. The card identifies the mode even when folded. Saving a chain keeps the choice for another show.
- At high mesh density, adjacent handles can be hard to hit. [Choose a row and column](OUTPUT_MAPPING.md#find-and-adjust-a-single-point) and use the keyboard to correct or reset one point without moving a neighbor.

### What Fluxelier has and its pages do not mention

The Ultimate VJ pages reviewed describe multiple mapped outputs and in-clip cue points. We could not verify an equivalent to independent scheduled slide feeds, a prepared show cue across render computers or deployment with separate activation.

There are firmer statements for four features. The [vendor's comparison](https://ultimatevj.com/compare/resolume/) explicitly marks direct camera and capture-card input, MIDI clock input, effect-stack presets and output slice masks as unavailable in the Windows build. Fluxelier supports [DirectShow inputs](LIVE_INPUTS.md), [MIDI clock](TRANSPORT.md), [chain presets](PRESET_LIBRARY.md) and [slice masks](OUTPUT_MAPPING.md). These observations apply to the stated version only.

### Windows 0.1.6 follow-up

The [Windows quickstart](https://ultimatevj.com/docs/windows/quickstart/) lists a global pause shortcut and F1 help. The [media guide](https://ultimatevj.com/docs/windows/media-and-shaders/) lists animated PNGs with transparency. We used those operator needs to design independent controls in Fluxelier.

- **Pause and resume.** [Pause clips](TRANSPORT.md#pause-clips-together) tracks which local clips it paused and shows a count. An individual pause, retrigger or stop takes priority. Shared timelines and live inputs stay independent.
- **Transparent overlays.** [Animated PNGs](MEDIA_LIBRARY.md#animated-png) use the existing FFmpeg path and package validation. The file extension distinguishes them from still PNGs.
- **Find actions and media.** The [keyboard reference](CLIP_MATRIX.md#keyboard-reference) searches learned destinations. [Find placements](MEDIA_LIBRARY.md#find-placements) follows a selected source to every matrix placement, including patch inputs. This is useful when the original is on a disconnected drive.

### Group effects, mattes and output routing

The public [Windows mixing guide](https://ultimatevj.com/docs/windows/mixing-and-effects/) describes shared group effects and masking. Fluxelier now has an independent rack on each named layer group, including nested groups. Separate alpha and brightness mattes can cut holes in a submix without erasing the stage behind it. The [Windows output guide](https://ultimatevj.com/docs/windows/outputs-spout-ndi-recording/) describes different sources per slice. In Fluxelier, **Use group layers** takes a snapshot of the membership for an entire profile. In VJ mode a slice can also follow a layer or a live group, inherit the profile or use Program. Mapping presets travel separately from the set, retaining local inputs by position. The transition counts describe catalog entries. They do not establish visual equivalence between products. The local confirmation on a locked desk is a separate operator safeguard.

The [mixing guide](https://ultimatevj.com/docs/windows/mixing-and-effects/) describes per-clip column protection, up to 16 cue points, loop-count advancement and nested groups. Fluxelier now covers those workflows independently. Protecting a clip cancels only a queued column start targeting it. The [16 cue points](CLIP_PLAYBACK.md) belong to each placement. [Autopilot](AUTOPILOT.md) counts directional passes on a layer. [Layer groups](LAYER_GROUPS.md) mix up to three levels separately within each A/B route. These choices describe Fluxelier behavior. The comparison uses public product documentation only.

### What we take from it as an idea

Show the next action in context. In the matrix this means a clear distinction between selecting a clip and launching it. The development build already lets operators drag media into the matrix, assign controls in place, edit effect cards, and adjust A/B fades. Before adding more transition names, test whether an operator can find a source, audition it privately and deliberately take it live on a small laptop display.

The remaining codec gap needs measurements on actual graphics cards and storage. [Playback copies](MEDIA_LIBRARY.md) can trade disk space for lower decoding work. A Hap copy can be a poor choice on a space-limited laptop or a slow share. DXV GPU decoding remains open. This comparison proposes no paid dependencies, external control servers, NDI runtime or Ableton Link integration.

## Other tools in this round

| Reference | What matters for Fluxelier |
| --- | --- |
| **Phosphor VJ** · [platforms](https://phosphorvj.com/download/) and [mapping](https://phosphorvj.com/free-projection-mapping-software/) | Free, GPL, with a Windows 10/11 preview. It combines clips, projection and LED mapping. Multiple mapping arrangements can fade into one another. A future mapping comparison should let the operator check a draft privately before changing a projector. |
| **Phosphor VJ** · [show operation](https://phosphorvj.com/docs/shows/) and [network sessions](https://phosphorvj.com/docs/video-out/) | Its manual documents cue groups, daily and calendar triggers, login startup, recovery, phone control, following another computer and sending shows. The desktop account is optional. For Fluxelier, distinguish package arrival, stopped activation, readiness and actual playback in every node view. |
| **[Resolume](https://resolume.com/software/avenue-arena)** · [Media Manager](https://resolume.com/support/en/media-manager) and [Autopilot](https://resolume.com/support/en/autopilot) | Its media workflow reviews related files after a move and shows the size before collection. Its sequencing includes shuffle without repeats. Keep manual launch priority and make storage costs visible early. |
| **[Screenly](https://www.screenly.io/docs/scheduling/overview/how-scheduling-works/)** · [schedule feedback](https://www.screenly.io/releases/screenly/26.7.0/playlist-schedule-rules/) | Screens evaluate rules on their local clock. Plain language and warnings expose impossible schedules. In Fluxelier, evaluate the feed and slide rules together. |
| **[WLED](https://kno.wled.ge/interfaces/ddp/)** | A DDP receiver can put the Program image on lamps without a separate console. Treat device placement, orientation and loss of signal as setup checks. |
| **[OneManVJ](https://deejei.tokyo/onemanvj)** | The emphasis is on identifying a song and playing matching visuals. The free edition recognizes up to five registered tracks. This is a more specialized workflow. |

## Result of this round

The development build now covers parts of all four workflows.

1. **Find usable media on a laptop.** [The media tab](MEDIA_LIBRARY.md) filters by missing originals, unused sources or assigned playback copies. Name and path searches run against the set in memory. The placement search includes patch inputs. The batch review estimates Hap storage and separates new encodes from existing links.
2. **Rehearse a schedule.** [Check time](UNATTENDED.md) shows eligible slides per feed and explains gaps for a chosen local date and time. It shares the playback rules and leaves the clocks, decoders and live outputs alone.
3. **Check a cue before Go.** [Show readiness](SHOW_PREPARATION.md#show-readiness) distinguishes stale node reports from reported errors and shows media and output issues without launching a cue, reconnecting or replaying a command. The operator can test the next cue locally. Review next cue identifies the local layers that will keep playing. The [participating nodes](NODE_CUES.md) have a separate status view.
4. **Recall a workspace on this computer.** [Prepare and Live](SHOW_PREPARATION.md#workspaces) remember the inspector tab, width, visibility and tile size. Operators can switch while playing, keep edits locked and use booth dimming independently. The set stays unchanged.

[Implementation plan](IMPLEMENTATION_PLAN.md) · [Test status and open hardware checks](VALIDATION.md)
