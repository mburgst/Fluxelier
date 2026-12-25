# Further tools and user requests for Fluxelier

**Implementation from 0.39:** F01 has been added on the software side: soft edge/blend gamma, RGB/gamma correction, slice fit/fill/stretch and a safe area test pattern. [Usage and limits](OUTPUT_MAPPING.md). Physical projector/multi-computer testing remains open. The following research documents its original comparison state 0.38; F02–F20 remain planned packages.

As of **November 10, 2026**, compared with **Fluxelier 0.38.0**. A continuation of the [first individual analyses](ALTERNATIVES_DEEP_DIVE.md) and the [research on 0.37](ALTERNATIVES_UPDATE_2026_11.md). This round adds **eleven tool analyses** and examines **eleven concrete public discussions** including answers. Free/open-source projects, commercial VJ/media servers and supplementary control tools serve as concept references. No installation or comparative performance measurement of third-party programs, no code/asset migration.

The recommendations and priorities are our own derivation. A ticket first of all proves a reported need, not automatically a reproduced error or a feature that is still missing today. Search indexes were partly older than the original discussions; the detail pages linked below are decisive. Private communities are not covered. The Resolume forum returned 403 again, Vuo's wish list was not accessible and the WATCHOUT manual could not be retrieved; no unproven gaps are derived from this. The WATCHOUT analysis uses the manufacturer page that could be reached.

## Starting point: what we do not have to reinvent

Fluxelier already has clip/layer/master effect chains, color selection, clip posters and excerpts, custom presets, eight macros, XY, numeric modulation and selective looks. A/B, prepared cues, local follow actions, loop fades, output profiles, node deployment, shared media time and small node preview images are available. The basic framework of a media server therefore already exists.

Checked in the source code:

- [ShowModels.cs](../src/Fluxelier.Core/ShowModels.cs): up to 64 cues; follow after seconds/beats. No cue sets, EOF condition or operable list of cue posters.
- [ClipPlayback.cs](../src/Fluxelier.Core/ClipPlayback.cs): In/Out, Loop/OnceHold/OnceClear and loop fade. No general speed, reverse, ping-pong or resume placement option.
- [PerformanceModels.cs](../src/Fluxelier.Core/PerformanceModels.cs): one driver per numeric target, selective numeric look values; no freely combined drivers or nested scenes.
- [MediaResources.cs](../src/Fluxelier.Core/MediaResources.cs): stable resources up to 2,048 entries, but no tags/favorites/proxy variants in the resource model.
- [OutputModels.cs](../src/Fluxelier.Core/OutputModels.cs): stable profiles/slices and quad warp, no soft edges or color correction per output.
- [ShaderChannels.cs](../src/Fluxelier.Desktop/Rendering/ShaderChannels.cs): four local static channels with their own width/height and `iChannelResolution`. This is not yet a general ISF host or a freely programmable image effect.
- [EditHistory.cs](../src/Fluxelier.Core/EditHistory.cs) limits undo to 100 entries; [Recovery.cs](../src/Fluxelier.Desktop/Sessions/Recovery.cs) schedules recovery. A large set therefore does not automatically cause the undo problem of another program described below. Serialization/owner time under load remains worth measuring.

## Eleven additional references

### 1. Chataigne: making control traceable

**Documented:** the free open-source control hub connects numerous protocols. The project documentation describes state machines, temporal sequences, variable interpolation, custom dashboards, a parameter history named Detective and recording/playing input data with Parrot. [Project](https://benjamin.kuperberg.fr/chataigne/en), [Function description](https://github.com/benkuper/Chataigne/blob/master/README.md).

**For us:** make visible for a control: stored value, current effective value, responsible driver and manual takeover. A limited diagnostic history helps to explain unexpected movements. A MIDI rehearsal mode could play previously recorded control data on an isolated engine to test a show setup without connected controllers.

**First scope:** a detail view per stable ControlTarget, a limited history of 60 seconds, clear buttons for takeover/release. Later rehearsal recording exclusively in a separate simulation; no repetition of old node commands. Protocol adapters should use the same actions. No second universal patch editor needed.

### 2. ossia score: connecting timing and events

**Documented:** the nonlinear timeline combines temporally planned sequences with state-like branches. Cues can capture selected parameter values or specifically update existing cue values from the current state; external inputs can trigger cues. [Nonlinear sequences](https://ossia.io/score-docs/quick-start/non-linear-timelines.html), [Cues](https://ossia.io/score-docs/cues.html).

**For us:** add well-defined conditions to follow: the end of a certain clip, all relevant one-shots finished or an explicit external trigger. A graphical state machine would be possible later; at first, understandable selection lists and a preview of the next target are enough.

**First scope:** stable target IDs, visible condition/remaining time and one decision per owner tick. A missing input device does not mean a fulfilled trigger. Shared node sequences still need Prepare/Ready/deadline and must not start late if readiness is missed.

### 3. QLab: leaving loops musically

**Documented:** for audio/video cues, Devamp waits until the end of the running loop or section, then ends the repetition and can start a following cue. Arm/Disarm are independent cue actions; these functions need a license. [Devamp](https://qlab.app/docs/v5/other-cues/devamp-cues/), [Arm/Disarm](https://qlab.app/docs/v5/other-cues/arm-and-disarm-cues/).

**For us:** a button **"Continue after this round"** makes more sense for demoscene parts and screensaver loops than just a fixed deadline in seconds. In addition, cue drafts could be disabled without deleting them. This supplements our existing Prepare/Go and differs from a quantized launch on the next beat.

**First scope:** at first local video/GIF cues with an explicitly defined end mark. The next cue has to be ready in time; otherwise cancel visibly. Cancellation, stop and manual launches delete the job. Loop fade, one-shot end and shared node time each need explicit semantics, no silent approximation.

### 4. TouchOSC: mapping as a visible table

**Documented:** a sortable overview shows configured MIDI/OSC/local/gamepad messages, exports CSV and jumps to the respective control. Sending, receiving and re-sending received values are separate; feedback is off by default because of possible loops. [Mapping and diagnostics](https://hexler.net/touchosc/manual/editor-interface), [MIDI messages](https://hexler.net/touchosc/manual/editor-messages-midi).

**For us:** display APC/LPD8 mappings as a searchable table and as a device image. The physical position, channel/CC/note, target name, pickup direction and conflict should be visible together. Colors and labels belong to confirmed states, not just to the pad pressed last.

**First scope:** extend the existing MIDI management by a target search, conflict filter and labeled APC/LPD8 view. Do not evaluate feedback as input again. The matrix stays touch-friendly; a hardware-like representation is an additional view, not a change of its layer orientation.

### 5. Bitfocus Companion: small control surfaces for a specific show

**Documented:** Companion offers virtual web buttons, status feedback, several devices, several actions per button, delays and separate press/release actions. Hardware is not required; the project describes itself as free and open source. [Product and range of functions](https://bitfocus.io/companion).

**For us:** a tidy performance panel with eight macros, XY, cue buttons, master and blackout. For many uses, this screen is sufficient instead of the entire matrix. An optional adapter to Companion would be more valuable than our own Stream Deck driver for every model.

**First scope:** locally configurable pages with stable action/parameter targets. Later an explicitly activated remote adapter with status feedback. When a button is pressed, targets/values are resolved once on the owner; an action sequence must not switch to a new selection halfway through. Local atomic actions and confirmed single commands to several nodes remain different guarantees.

### 6. PIXERA: edit protection and output analysis

**Documented:** clip/layer/timeline locks protect against edits while playback and inspection remain possible. The Buffer Inspector offers a histogram, waveform, statistics and color analysis. Multi-user explicitly differs from several render clients and has its own reconciliation workflow. [Locks](https://help.pixera.one/en_US/timeline-/clip-timeline-layer-lock), [Buffer Inspector](https://help.pixera.one/en_US/livetab/buffer-inspector), [Multi-user](https://help.pixera.one/en_US/multiuser-and-backup/multi-user-setup).

**For us:** a **performance mode** prevents unintended moving, deleting and importing but leaves launch, faders, blackout and inspection available. A small image analyzer could show clipping, black areas and different output colors faster.

**First scope:** at first a local edit lock with a clear display and coverage of the keyboard/drag paths. The histogram separately as diagnostics with a limited capture; no replacement for a colorimeter. Several equal controllers are a later architecture project; do not simply open today's exclusive node connection.

### 7. SMODE: feedback effects and deliberate media preparation

**Documented:** Feedback combines the current image with the previous result and allows further modifiers in this feedback loop. The transcoding offers In/Out, size/fit options and a frame rate reinterpretation. [Feedback](https://doc.smode.io/reference/elements/compositing/2d/2dLayer/modifier/blur/feedback/index.html), [Transcoding](https://doc.smode.io/userGuide/tutorialsAndHow-Tos/creatingAndCompositing/createAndComposite/2dCompositing/transcoding/transcode-a-video-file/index.html).

**For us:** trails, echo and controlled feedback extend the visual language considerably. In addition, a visible import/optimization queue with cost/resolution information and cancellation is worthwhile. SMODE's container/codec names are not a specification for our importer; codec, container and decoder path must stay separate for us.

**First scope:** an original limited feedback effect with decay, transform and reset, a fixed VRAM budget per instance/scope and defined behavior for bypass, clip change, pause and context loss. It needs a persistent image history and therefore cannot simply use the serially shared bloom scratch. Do not present a frame rate reinterpretation as a lossless speed change.

### 8. Disguise: media versions, proxies and reusable arrangements

**Documented:** the content management distinguishes versions, preview proxies and the replacement of individual frame ranges. Missing or wrong media versions are marked. Looks are reusable layer arrangements with selected exposed parameters; they cannot be nested. [Media management](https://help.disguise.one/designer/content-management/content-management-overview), [Looks](https://help.disguise.one/designer/timeline-tracks-transports/looks).

**For us:** assign an original, proxy and verified version to a stable resource. The control laptop can use small proxies, nodes the intended originals. A change dialog shows affected placements and In/Out conflicts. Later multi-layer arrangements as a new category in addition to our previous numeric looks.

**First scope:** checksum, profile and dimensions per variant; prepare and apply a variant explicitly. Do not overwrite an active file, do not switch a new version live merely because of its file name. Portable packages and nodes have to detect mix-ups between original and proxy. Scene templates at first without recursion, with independent instance values and explicit updating of shared definitions.

### 9. WATCHOUT: separating roles and media readiness

**Documented:** the manufacturer distinguishes the Producer as the UI, the Director for show data/synchronization, the Runner for output and the Asset Manager for media. The Asset Manager can run separately and optimize media before distribution. [Manufacturer description](https://www.dataton.com/watchout).

**For us:** understand control, render node and media storage as independent tasks, even if they live in the same program at first. See centrally on the laptop which node already has which resource in which version. Media preparation and show activation stay separate steps.

**First scope:** make deployment readiness visible at the resource level; later only transfer missing immutable content. Central storage is optional, local verified copies remain sensible for playback. Manufacturer statements about unlimited resolution/synchronicity are no proof of a target for Fluxelier. Our 8.3 MP canvas limit and the real decoder budgets stay until we have our own measurements.

### 10. Magic Music Visuals: small signal operations and visual cue lists

**Documented:** playlists have an order, transitions, automatic advance and MIDI/OSC operation. The edited scene and live scene can stay separate. Parameter modifiers include Smooth, Peak, Step and Threshold, among others. [Manual](https://magicmusicvisuals.com/downloads/Magic_UsersGuide.html).

**For us:** smooth control movements, quantize values and trigger thresholds with hysteresis. A composite driver could later add/multiply a macro base value and rhythmic modulation in a controlled way. A readable cue browser with an image, note and Now/Next would be directly helpful in live operation.

**First scope:** a few typed mathematical operations in a single responsible driver; limits and neutral value visible. Do not circumvent the existing one-driver rule with several competing write accesses. Randomness with a seed and a deliberate Apply, without automatically including master/blackout or network actions. Concrete current requests follow below.

### 11. OBS Studio: checking the complete mix in advance

**Documented:** Studio Mode shows the edited scene separately from the program image and only takes it over with a transition. Several transition types and quick transitions with their own duration are documented. [Studio Mode](https://obsproject.com/kb/obs-studio-overview#studio-mode).

**For us:** being able to view a complete upcoming cue mix including blending/A/B/FX while Program stays unchanged. The existing clip audition is a basis for this but no replacement. A later silent recorder or a Spout connection to OBS would supplement the product sensibly.

**First scope:** a deliberately started cue rehearsal with its own engine/media/GL budget and a clear separation of Prepare and Go. Do not automatically render a second complete mix for every cue. A recording additionally needs a limited encode queue, a disk-full abort and finalization; today's small node monitor image is not a recording source in full quality.

## Eleven public requests and problem reports with a checked state

### W1 — Several playlists without a black interruption

**Magic, October 24, 2026.** Requested are several cue/playlist sets, image tiles and additional transitions. The decisive point is preparing another set while the current one continues. On **November 2**, the administrator considers an implementation after 3.0; this is not a confirmed delivery. [Original discussion](https://magicmusicvisuals.com/forums/viewtopic.php?t=3595).

**Transferable:** cue sets as a collection of references within an open Fluxelier project. Changing the browser changes no live IDs or decoders. A seamless show change across projects would be a further, considerably larger undertaking. Do not automatically duplicate the same resources or replace the current set while browsing.

### W2 — Several influences on one parameter

**Magic, October 10, 2026.** The user wants to combine an iteration index and frequency-dependent values. On **November 2**, the administrator considers additional expression variables; a second source would be more complicated. No confirmed implementation. [Original discussion](https://magicmusicvisuals.com/forums/viewtopic.php?t=3586).

**Transferable:** a composite driver that is evaluated deterministically. Example: `base value + macro × LFO`, then limit. This extends our one-driver model without letting two owners write to the same target value. Audio analysis is not a requirement for this and is still a separate product decision.

### W3 — Preserving image sizes in shaders

**Magic, September 29, 2026.** Reported are cropped/resampled image inputs, especially with atlases and 360° material. Important: on **October 4**, the user corrects his first statement; a Resolution module **after** the shader improves certain cases. The administrator names exposed IMPORTED file parameters as a possible later improvement. [Original discussion](https://magicmusicvisuals.com/forums/viewtopic.php?t=3583).

**Transferable:** show the render size, source size and data texture size separately. Fluxelier's four static shader channels already provide their own texture dimensions. In a future ISF/image input contract, atlases and LUTs must not be fitted unnoticed like ordinary videos. Tests with deliberately unequal aspect ratios, a nearest filter and small non-square textures.

### W4 — Visual color selection instead of individual float values

**Magic, September 15, 2026.** Requested is a visual RGB/RGBA palette for ISF parameters. The discussion read contains no confirmation or fix by the manufacturer. [Original discussion](https://magicmusicvisuals.com/forums/viewtopic.php?t=3576).

**Partly available in Fluxelier:** RGB/hex color selection and an effect input picker. A sensible extension: shared stored palettes, recently used colors, alpha only for suitable parameters and later the same operation for declared shader colors. No second color dialog per plugin.

### W5 — Disconnecting a device must not trigger an action

**ossia #2224, August 19, 2026.** An external trigger could fire with a disconnected device. The ticket is **closed**; on **October 16**, the maintainer reports **"fixed in 3.9"**. The search index had still shown an open state. [Original ticket](https://github.com/ossia/score/issues/2224).

**No claim that ossia currently lacks a feature.** For Fluxelier, it is a concrete regression test: a lost device is "not available", neither a zero value nor a falling edge nor a cue Go. A reconnect rearms pickup and releases no old note/Go events. The existing node no-replay rules remain the basis.

### W6 — Recovery must not increasingly block live operation

**ossia #2264, September 8, 2026, open when accessed.** Described is a backup effort that grows with the undo history and causes UI blocking. The measurements come from the author of the ticket, not from our tests. [Original ticket](https://github.com/ossia/score/issues/2264).

**Solved differently in Fluxelier:** a limited undo history and separate recovery snapshots. We should still measure a large set under many edits: snapshot creation/serialization, owner reaction time and recovery file size. A limited file format alone does not guarantee a short UI pause. First measure, then serialize an immutable snapshot in the background if necessary.

### W7 — Capabilities exist but cannot be found

**ossia #2227, August 20, 2026, open when accessed.** A user cannot tell from the documentation whether several videos can be mixed. The maintainer confirms GPU mixing on **August 21**, while still limiting network streaming in his answer. [Original discussion](https://github.com/ossia/score/issues/2227).

**No missing mixing function!** For Fluxelier: small comprehensible example scenes and a display of capabilities for source, decoder, shader and node. "Import a YouTube file", "LAN image preview", "receive a live stream" and "record Program" must stay named as different functions.

### W8 — Opening projects for version comparison and assisted editing

**Chataigne #328, June 17, 2026.** Requested are MCP editing and project files that can be compared well. **Closed as not planned** for Chataigne 1 on **October 1**; the maintainer names MCP as a possible later topic for Chataigne 2. Not a promise that has been delivered. [Original ticket](https://github.com/benkuper/Chataigne/issues/328).

**Transferable:** first a semantic project comparison and structured change drafts: "these four clips receive the same effect chain". Later an optional adapter can create such drafts. Do not take the existing session format apart immediately; keep IDs, version checks, one undo transaction and explicit Apply. No AI layer that starts live, loads media or executes network commands without being asked.

### W9 — The control view has to match the actual device

**Companion #4577, October 30, 2026, open when accessed.** Requested are larger or suitably proportioned buttons in the editor/emulator. A maintainer refers to model-related grid views in 5.2; the user then specifies his presentation/emulator needs. So this is no evidence that a device-specific representation is generally missing. [Original discussion](https://github.com/bitfocus/companion/issues/4577).

**Transferable:** separate touch/performance view and hardware mapping view. For the APC Mini MK2 and LPD8 MK2, clear labels, banking and fader reference; the universal UI does not have to shrink to the physical pad proportions. Layout tests with small windows and high DPI, then real hardware operation.

### W10 — Limited editing rights instead of all or nothing

**Companion #4584, November 1, 2026, open when accessed.** Requested are free editable pages while the rest of a configuration stays protected. One post suggests a second instance as an interim solution; the author considers this cumbersome for changing events. No documented built-in completion. [Original discussion](https://github.com/bitfocus/companion/issues/4584).

**Transferable:** first a local edit lock; later roles for viewing, performing and editing as well as released panel pages. Local protection against operating errors is not authentication. A remote panel needs a rights check at the owner/API, not just hidden buttons. The existing node pairing key must not receive unrestricted editor rights through this.

### W11 — Action sequences have to work with matching values

**Companion #4595, November 6, 2026, open and marked as a bug.** The author reports delayed local variables in action sequences. On **November 9**, his original case can no longer be reproduced after a restart; however, he provides a similar case and a sequential interim solution. The thread contains no finally confirmed cause. [Original discussion](https://github.com/bitfocus/companion/issues/4595).

**Transferable:** a trigger captures a consistent set of targets and values. Later steps use these or explicitly re-read values, never a random mix of both. Make missing targets and cancelled sequences visible. Tests with a simultaneous slider edit, target change and disconnect; do not present remote multi-node actions as a distributed transaction.

## Prioritized work packages

All of the following points are **proposals, not delivered features**. The effort is relative: **S** = limited interface/model addition, **M** = several components, **L** = a new runtime/renderer/protocol contract. These are no time commitments. Persistent additions need a deliberately planned schema migration; the current schema 14 is not changed by this research.

| ID | Priority / effort | Package | First verifiable scope |
|---|---|---|---|
| F01 | 1 / M | Completing panorama | Soft edge/gamma and simple color correction per output; fit/fill/stretch and safe area. Two overlapping synthetic outputs plus real calibration; master/blackout stay last. Connection to stage D. |
| F02 | 1 / M | Cue browser and cue sets | Image/list display, sections, notes, disabled drafts, Now/Next. Only references to existing clips; selection/reordering without a decoder restart. Create the thumbnail deliberately from a rehearsal, do not start it live. |
| F03 | 1 / M–L | EOF/loop end actions | "Continue after this round", the end of a selected source, clear rules for the first/last medium. Timely Prepare check, one start per tick, no late catching up. Begin locally. |
| F04 | 1 / S–M | Performance mode | Lock moving/deleting/import/mapping edits; launch, faders and blackout available. Check mouse, touch, keyboard and drag alike. |
| F05 | 1 / M | Parameter and mapping inspector | Authored/effective/driver/pickup visible, jump to the responsible mapping, limited history. No render callback writes history or UI values back. |
| F06 | 1 / M | Library and markers | First tags/favorites/recent; then CSV markers into the existing excerpt draft. Check all ranges before the atomic insert, 64-slot limit, no spill or live seek. |
| F07 | 2 / L | Media preparation, proxies and versions | A cancellable queue, original unchanged, variant with hash/profile. Explicit exchange; range/attribution check and separate node readiness. No startup downloads. |
| F08 | 2 / L | Extended clip transport | Restart/resume first, then speed, reverse and ping-pong with their own decoder strategy. Specify the paused state, In/Out, quantization and media clock separately. No promise of frame accuracy without a suitable path. |
| F09 | 2 / M–L | Feedback and temporal effects | Trails/echo with their own limited image history, decay/transform/reset. No sharing of persistent history between effect instances; context loss/bypass/clip change tests. |
| F10 | 2 / L | Shader controls and limited ISF | Numeric/choice/color metadata and clear source/image FX contracts. Preserve source/render sizes, package resources; keep rejecting unsupported buffers/feedback atomically. |
| F11 | 2 / M–L | Morphing, palettes and composite drivers | First stored palettes and an A/B morph of numeric looks; then add/multiply/smooth/step in one responsible driver. Missing targets stay missing; do not interpolate discrete values numerically. |
| F12 | 2 / M | Diagnostics and rehearsal | Phase/frame distance history, a limited histogram, input/output events and an isolated MIDI rehearsal run. Measure capture costs; do not derive GPU/display latency from CPU times. |
| F13 | 2 / L | OSC/OSCQuery and performance panel | Stable typed addresses, observable values, feedback without loops. First local, then opt-in authenticated panel access or Companion integration. Legacy OSC and pinned node control stay separate trust areas. |
| F14 | 2 / L | Live sources and app exchange | Spout and camera/capture as separate stages; test format changes, sender loss, reconnect and GPU interop. Native license/architecture check before choosing packages. |
| F15 | 3 / L | Viewing the complete cue mix in advance | A limited rehearsal of its own with blending/FX/A/B, clearly separated from Program. Do not secretly multiply existing prepared decoders for a second full mix. |
| F16 | 3 / L | Silent Program recording | Explicit start, limited capture/encoding, frame drops visible, finalize the file on error/stop. Do not upscale node thumbnails and present them as a native recording. |
| F17 | 3 / L | Reusable scene building blocks | Several layers plus exposed macros as a separate type. At first without recursion, a stable separation of definition/instance and controlled version adoption. Existing numeric looks stay compatible. |
| F18 | 3 / M–L | Project comparison and change drafts | A semantic diff by stable IDs, a preview of affected clips/FX/outputs; atomic Apply/undo. An optional assisted editor can use the same API later. |
| F19 | 3 / L | Installation mode | Explicit start configuration, calendar, diagnostics export and a defined fallback to a locally running show. A normal project start stays stopped; no automatic replay of network commands with uncertain confirmation. |
| F20 | 3 / L | Observers, collaboration and backup system | At first pure observer rights/status; only later editing areas, conflicts, control handover and a backup output. No second writing control connection without a new ownership concept. |

## The order I recommend for Fluxelier

1. **Complete stage D:** F01 as well as real multi-computer/multi-screen tests for the existing node path. The shared follow actions and loop fades under shared media time that have already been planned keep their own decoder/timing contract; they do not disappear behind new ideas.
2. **Operation in live use:** F04/F05, then F02. This strengthens touch and AKAI operation and makes existing functions usable faster.
3. **Video excerpts and show flow:** F06/F03. This fits directly with the demoscene/YouTube excerpts from the original use case.
4. **Creative extension:** F09 and the manageable first part of F11, then F10. First small effects of our own, then a general shader contract.
5. **Media and integrations:** F07/F13/F14. Define resource/security/license contracts beforehand; C#/.NET remains the starting point, a new language or game engine is not needed for this.

Additional small generators such as text/countdown, image sequence, gradient/palette fields and simple particles are plausible but not an automatic consequence of the requests above. They should be introduced with comprehensible presets of our own, a source preview and the ability to be packaged. A 3D/XR stage simulation, complete node editor, universal plugin host, HDR production pipeline and automatic audio analysis are larger independent undertakings. The research gives no reason for an audio output path.

## Scope and test strategy

The attractive combination for Fluxelier is: **a matrix for spontaneous playing, cue sets for prepared shows, a common parameter/effect path and the same renderer for local use and nodes**. These interfaces should use the same resources and stable IDs. Introducing a second project model for every mode would make operation, undo and media ownership unnecessarily contradictory.

For a later implementation, the existing working agreements apply: independent MIT code, checked compatible packages, no adoption of third-party presets/assets, no lockfile drift, unchanged playback for pure edits, GL only in the callback. New persistent data are migrated; existing session/node guarantees are not reinterpreted retroactively. Every implementation step receives suitable core/protocol/media/GPU tests and a new tested desktop/node release.

**This change is exclusively research and planning.** No new app function, dependency, schema change or version number; release 0.38.0 stays unchanged. Local document references and claimed connection points were checked. The existing tests are neither replaced by literature research nor used as proof for proposed functions.
