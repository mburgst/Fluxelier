# Alternatives and common direction

**Update December 27, 2026:** [What makes Fluxelier different, a detailed look at Ultimate VJ and what has been built since](ALTERNATIVES_UPDATE_2026_12.md).

**Continuation of November 10, comparison against 0.38:** [Further tools, public user requests and prioritized work packages](ALTERNATIVES_WORKFLOWS_AND_REQUESTS.md). The original assessment below remains historical; current capabilities are in the README and implementation plan.

As of November 9, 2026. The starting point is the [shared research](https://chatgpt.com/share/6af19e15-9fd0-83eb-8e55-bb39b50d4e6e); the following statements about functions were checked against public manufacturer/project documentation. Free, open-source and commercial tools are equally relevant as sources of ideas. **No direct code migration, no third-party shaders, templates or assets.** Fluxelier implements suitable concepts independently in its existing C#/Avalonia/GL architecture.

This is a documentation comparison, not a practical performance or stability test of the other programs. A free full version, a limited free version and a demo are different offers. Manufacturer information can change. The column "For Fluxelier" is our assessment, not a claim of an existing function.

The deeper [individual analysis of 18 tools](ALTERNATIVES_DEEP_DIVE.md) contains documented functions, concrete improvements for Fluxelier, a sensible first scope and limits for each tool. It adds 21 work packages with dependencies and acceptance criteria. **The stage planning there refines the order:** recovery, media readiness and frequent UI improvements are implemented before or alongside macros/modulation; then follow transitions, cues and the output/node extension. For EWOCvj2, the documentation stays incomplete.

## What distinguishes the tools

| Tool / offer | Documented focus | Interesting for Fluxelier |
| --- | --- | --- |
| [UltimateVJ](https://ultimatevj.com/pricing/) · free program, not open source | Clip/layer/master effects, modulation, mapping; the current installation documentation names Apple Silicon/macOS 26 and 0.4.7 Alpha. [Installation](https://ultimatevj.com/docs/install/) | Separate preview/live, animate parameters, clearly distinguish trigger and playback behavior. [Transport](https://ultimatevj.com/docs/using-ultimate-vj/clips-and-transport/), [Animation](https://ultimatevj.com/docs/effects/animation-and-modulation/) |
| [Phosphor](https://phosphorfx.com/compare/) · open source | Clip banks, quantized launches, A/B groups, modulators, custom control surfaces, mapping and show control | A common parameter/address model for MIDI, macros, automation and cues; groups with their own mix. |
| [Ghost Arcade](https://ghostarcade.live/) · free desktop editions, separate paid iOS edition | Two decks, crossfader, touch/XY effects, preview, warping and multi-screen operation | A performance page with a few large controls in addition to the precise inspector. |
| [SynapseRack](https://synapserack.com/en/) · free demo and paid versions | Demo with four layers/two groups without a time limit/watermark; a combination of mixer, nodes, signals and custom panels | Flexible control assignment and reusable effect groups; a patch view can be added later. |
| [Splode Lab Live](https://splodelab.com/) · free beta | Decks with clips, shaders, MilkDrop/JavaScript and live sources; modulation and video exchange | Uniform source operation and declarative motion recipes. Third-party script/shader runtimes are separate integration projects. |
| [vimix](https://brunoherbelin.github.io/vimix/) · open source | Direct spatial editing of geometry/opacity, several outputs, recording and network video | Transform/mask handles directly in the preview image; clear output assignment. |
| [EWOCvj2](https://github.com/paleajed/EWOCvj2) · open source, beta | Classic video mixer; the project documents FFmpeg/FFGL integration and desktop builds | A further mixer reference. The documentation viewed is not sufficient for detailed promises about functions/maturity. |
| [TiXL / Tooll3](https://tixl.app/) · open source | Visual nodes, keyframes, automation, shaders and selective snapshots; current [documentation](https://help.tixl.app/) with a Windows focus and Linux preview | Reusable, typed operators, look morphing and visible signal paths. No replacement of our renderer by its engine. |
| [cables.gl](https://cables.gl/standalone) · free/open source | Visual patches for interactive graphics; offline standalone for Windows, macOS and Linux | Modular generator construction and controlled interaction; later an optional patch editor. |
| [Hydra](https://hydra.ojack.xyz/docs/) · free/open source | Browser-based video synthesis with transformation, modulation, feedback and live coding | Original feedback/trail effects and quickly combined generators. No adoption of third-party patches. |
| [TouchDesigner NonCommercial](https://derivative.ca/product/touchdesigner-non-commercial/77) · free for non-commercial use, 1280×1280 limit; paid versions | Visual operators and interactive real-time processing | Control signals, sensor/live sources and explicit processing paths. The free plan would not be an unrestricted product component. |
| [Resolume Avenue/Arena](https://resolume.com/software/avenue-arena) · commercial with a trial version | Performance mixer, BPM, MIDI/OSC, live sources; Arena additionally mapping/edge blending | Clip/layer operation, smooth transitions, routing and projection. Original design; inserting to the right without distributing downwards remains the Fluxelier contract. |
| [VDMX](https://docs.vidvox.net/vdmx/vdmx_plugins) · commercial alternative | Freely composed controls, previews, LFO, cue list, step sequencer, data recording | Macros, XY areas, MIDI diagnostics and time-controlled parameters through stable addresses. |
| [MadMapper](https://madmapper.com/madmapper/features) · commercial alternative | Mesh warping, masks, edge blending, test patterns, cues, several projectors and light control | An output editor with slices, calibration and a safe preview; geometry belongs to the output, not to every clip. |
| [Millumin](https://www.millumin.com/v5/index.php) · purchase/rental, 30-day trial | Sequencer plus timeline, silent editing, multi-screen routing, mapping and the separate player MilluNode | Prepared scenes, cue transitions, independent editing and media provision for nodes. |
| [Synesthesia](https://synesthesia.live/) · commercial; unlimited [trial version with watermark](https://synesthesia.live/pricing) | Generative scenes, audio analysis, shader import and video exchange | Scene macros, curated original generators and optionally pure audio analysis as a control source; audio output stays excluded. |
| [Isadora](https://troikatronix.com/isadora/multi-projector-setups-blending-and-routing/) · commercial alternative with a demo | Stage routing, several displays, keystone and blended projections | Visible output/screen assignment and a venue configuration that can be checked in advance. |
| [GrandVJ](https://vj.arkaos.com/grandvj/about) · commercial alternative | A/B with independent preview, browser preview, synth/mixer mode and MIDI feedback | Preparing from the library, held triggers and group transitions. [Official details](https://vj.arkaos.com/grandvj/detailed-features) |

When accessed, some UltimateVJ marketing pages contained older version/integration information than the current documentation; the Collections documentation marks itself as a development state. No concrete interface compatibility or performance promise for Fluxelier is derived from this. GrandVJ could meanwhile be reached through the official VJ page; the pages contain different release states and historical formats. The functional concepts are documented, current complete platform/format compatibility was not tested in practice.

## Implemented in 0.28

1. **Independent clip preview:** view video, GIF, image, generator and supported shaders in advance. Its own engine/decoder/GL surface, pause and restart, switch off stored clip/layer/master effects for comparison. Opens a separate modeless window; live control stays available. An explicit "Go live" follows the launch grid. [Contract and usage](PERFORMANCE_PREVIEW.md).
2. **Beat pulse:** animate brightness or alpha with a sine, triangle or gate. Six cycles from ¼ to eight beats, phase, gate width, depth and wet/dry. All three effect levels and named MIDI parameters are supported.
3. **Beat motion:** zoom, rotation, horizontal or vertical movement on the same beat clock and with the same time controls. Four new original recipes: Beat breathe, Beat gate, Beat zoom and Beat sway. [Parameters and limits](BEAT_EFFECTS.md).

The existing resource/preset libraries, excerpt collection, transport-independent trim preview, clip blend modes, flexible effect chains, touch matrix and pinned nodes form the common foundation. New functions are not packed into the main window as unconnected mini applications.

## Extension catalog from the first comparison

The following catalog keeps the original 15 areas. The numbers are no longer a binding implementation order: the priorities, dependencies and stages of the [deeper analysis](ALTERNATIVES_DEEP_DIVE.md) are authoritative. No promise that these functions are already included. The effort is relative: M = several affected components, L = a separate architecture/test section.

| Area | Extension | Connection to existing code / acceptance criterion | Effort |
| --- | --- | --- | --- |
| 1 | General parameter modulation: LFO, min/max, phase, step sequencer, envelopes | Stable EffectId/ParameterKey; immutable stored drivers, temporarily calculated values. The manual base and MIDI pickup are kept; preview and output use the same clock. Plan the schema/preset migration separately. The new beat effects do not replace this generic driver yet. | L |
| 2 | Performance macros and XY pads | Several existing parameter addresses with individual ranges; one gesture/undo step, MIDI learn through the same core path, stale targets visible. Large, freely named controls in a separate performance view. | M |
| 3 | Layer groups and A/B crossfader | Stable group IDs, separate intermediate images, blend/alpha tests. Eight APC layer faders stay layer faders; the master stays fader 9. The crossfader can additionally be assigned freely. No limitation to two layers. | L |
| 4 | Clip transitions and trigger modes | Time/beat duration, cut/fade, normal/toggle/hold. Two decoders only during limited transitions; ownership of the Note-On/Off pairs and Stop/undo must be unambiguous. | L |
| 5 | Cue list, scenes, follow actions / autopilot | Atomic start groups from stable clip IDs; preview, manual Go, delay/beat targets and cancellation. After Stop, deletion or a project change, old queued launches are not revived. | L |
| 6 | Output slices and panorama | A shared virtual canvas, separate render sections/resolutions; local test patterns and independent outputs remain possible. Routing/geometry per node output, not copied per clip. | L |
| 7 | Mapping and calibration | Four-point warp first, then mesh, image/Bezier masks, edge blending; preview/apply, an output processor that can be bypassed and a final blackout. | L |
| 8 | Media provision and prepared node cues | Content hashes, explicit transfer, atomic publishing, space/cancellation check. Display readiness/acknowledgement and clock deviation. Command scheduling is not frame synchronization. | L |
| 9 | Feedback, trails, further generators, text | Limited context-local image memory, explicit reset, resize/pause/context loss tests. License-compliant texts/fonts, original demo content. | M–L |
| 10 | Spout and camera/capture sources | Windows GPU sharing and device selection as explicitly activated sources; missing senders/devices must not block the live output. Package/SDK audit before integration. | L |
| 11 | ISF and extended shaders | An own format adapter, declared parameters/pass graphs, memory limits, compile before commit. Feedback/multi-pass separately; no silent channel downloads. | L |
| 12 | Tempo/control integration | MIDI Clock, OSC and, if applicable, Link with a clean change of the clock master; network input opt-in, address/packet limits. License/dependency check of every actual integration. | M–L |
| 13 | Audio analysis without output | Optionally an explicitly chosen input, levels/bands as control signals, no audio output. Without a device, manual BPM/MIDI paths keep working. | M |
| 14 | Show recovery, recording and diagnostics | Atomic recovery snapshots separate from an explicit save; video recording with a limited queue and visible drops instead of blocking the renderer. Hardware decoders only after measuring a real multi-video load. | L |
| 15 | Visual patch editor | Builds on the typed parameter/operator graph; an additional authoring view, live performance must stay usable without knowledge of nodes. | L |

NDI, DMX/Art-Net, timecode and tracking remain possible integrations but are not automatically approved as permitted new product dependencies by this research. The SDK/package terms actually used and technical tests are decisive. In particular, a "free SDK" does not mean "open source". This concerns the later implementation choice, not the selection of sources of ideas.
