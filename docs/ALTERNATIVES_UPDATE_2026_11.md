# Further concept review and public user requests · November 10, 2026

**Continuation against 0.38:** [Eleven additional tools, eleven reviewed discussions and twenty work packages](ALTERNATIVES_WORKFLOWS_AND_REQUESTS.md). Contains show control, media versions/proxies, cue sets, loop end actions, feedback and operating rights. The original round below is kept as a comparison against 0.37; node monitoring has been implemented in the meantime.

A supplement to the [individual analysis of 18 alternatives](ALTERNATIVES_DEEP_DIVE.md), now checked against Fluxelier 0.37.
This round goes deeper into 13 products/projects and adds HeavyM and NestDrop as references. Free, commercial
and open-source tools are considered as sources of ideas. Public manufacturer documentation and
original discussions were read, no third-party programs were tested completely in practice and no code was migrated.
An open ticket does not prove that a function is missing today; answers and concrete release notes count.
Manufacturers' performance statements are not adopted as our own measurements. No claim to cover all requests
in private Discords, closed forums or pages that could not be reached.

## New and deeper findings

| Reference | Documented approach | Meaning for Fluxelier / current gap |
|---|---|---|
| Millumin / MilluNode | Local and remote outputs appear in the same workflow; the node output can be observed with a selectable monitoring quality. Media are local, autonomous playback is intended. The page still calls the product a beta. [Manufacturer](https://www.millumin.com/millunode/) | After deployment and shared media time, a real node image preview brings more benefit than further pure status fields. Prioritize small, limited preview images and a separate display of connection, media readiness and output state. |
| TouchDesigner | Movie File In distinguishes sequential playback from an explicit index/timecode. Diagnostics cover current images, queues, drops, CPU decoding and GPU upload. [Documentation](https://docs.derivative.ca/Movie_File_In_TOP) | 0.37 binds continuous media time to existing decoders. Next step: limited history curves for clock errors and frame lag, later explicit transport/timecode adapters. CPU time stays explicitly separate from display latency. |
| Resolume | Multi-computer operation through external protocols is described, including the difference between playhead synchronization and synchronous frame output. [Outputs](https://resolume.com/support/en/lots-of-outputs) | Supports the separation between shared media timing and genlock. Panorama additionally needs edge blending, output color correction and practical monitor/GPU tests; 0.37 promises no identical scanout. |
| VDMX | OSCQuery can publish parameters with types, browse external address spaces and create matching controls; bidirectional behavior also depends on the other side. [OSCQuery](https://docs.vidvox.net/vdmx/vdmx_oscquery) | Use existing stable ControlTarget addresses as the basis of an optional, documented OSC/OSCQuery adapter. Make reading/learning/feedback visible, never extend external OSC messages to deployment/file rights. |
| MadMapper | Mesh/Bezier geometry, soft edges, cue transitions, calendar control and image folder playback are documented. [Functions](https://madmapper.com/madmapper/features) | Compared with our quad slices, mainly blend edges, gamma/color correction per output and free masks are missing. First solve the frequent two-projector cases properly; 3D/scanner/DMX systems later and separately. |
| Isadora | Blind Mode allows editing inactive scenes while the output is running; Background Scenes and separate fade-in/out times supplement cues. [Show Control](https://troikatronix.com/isadora/cueing-show-control/) | Clip audition already exists. A complete cue draft with its own preview and explicit Apply/Prepare would be the fitting extension. Permanently running background layers need clear exceptions for cue Go. |
| Synesthesia | Presets can change scene/meta/media parts separately; favorites and playlists combine a scene and preset. Controls have Lock/Default/Random and groups; the master brightness stays outside looks. [Presets](https://app.synesthesia.live/docs/manual/presets.html), [Controls](https://app.synesthesia.live/docs/manual/controls.html) | Selective looks exist. Protected parameter groups, controlled randomizing with undo and direct favorite slots would be useful. Randomness must not affect opacity/blackout or network commands without being asked. |
| cables.gl | Standalone works offline with local assets; the patch export contains ops and assets, the HTML export provides a ZIP that can be distributed. [Standalone](https://cables.gl/docs/6_2_standalone/0_general/general), [Export](https://cables.gl/docs/6_2_standalone/4_exporting/exporting) | Extend reproducible portable shows and stored version/compatibility information. Embedding a complete web/node editor would be a separate part of the product; for now declarative shader controls and safe local packages. |
| UltimateVJ | The current alpha documentation describes a target-bound source selection with shader search, categories and rendered previews. The earlier library/collection interface is explicitly not part of the current console. [Current library page](https://ultimatevj.com/docs/using-ultimate-vj/library-and-collections/) | Correction of our earlier classification: stored collections do not mean a currently visible library function. For us, search filters/favorites remain sensible; clip inspection, preview and live launch should stay distinguishable. |
| TiXL / Tooll3 | A concrete open feature entry asks for a letterbox with an aspect ratio; see the ticket below. | Small fit/fill/stretch/aspect ratio presets with a visible safe area are more practical than an immediate universal graph editor. |
| vimix | Users discuss final shader chains, remotely controlled outputs and several input devices; answers partly show improvements that have already been published. Details below. | Our clip/layer/master chains cover part of it. Freely programmable input effects and separate output chains are missing; device identity and uniform actions stay central. |
| HeavyM, new | Sequences distinguish the edited from the played state. The autopilot can change after a time/beats or the end of the first/last source and skip draft sequences. [Sequences](https://help.heavym.net/hc/en-us/articles/9172868530066-Module-1-the-Sequences) | Follow Next/Jump exists locally. Sensible: disabled draft cues, EOF-based follow actions, remaining time and explicitly defined first/last medium rules. Shared node sequences only with coordinated Prepare and an identity-bound deadline. |
| NestDrop, new | Preset thumbnails, live preview, name search, colored favorites and several queue windows. Spout connects the output with other apps; MIDI/OSC belong to different editions. [Manufacturer](https://nestimmersion.ca/nestdrop.php) | Quick visual favorites and cue queues are UX ideas that can be implemented independently. Spout would be a valuable Windows integration but needs its own native license/interop check. No adoption of the Milkdrop presets and no assumption that every function is free. |

## Concrete public requests and their actual state

1. **Final shader/output effect chains:** vimix #169, opened on May 7, 2025, open when accessed. Requested are
   several final shaders per display and addressable uniforms, among other things for special panorama outputs.
   [Original ticket](https://github.com/brunoherbelin/vimix/issues/169). For Fluxelier: first output color correction,
   then limited output FX; the final master/blackout must stay last. A source shader is not yet an
   effect with an image input. Do not confuse this gap with our existing shader import.

2. **Letterbox with a direct aspect ratio:** TiXL #1161, September 7, 2026; open, project status In progress,
   milestone v4.4 when accessed. The ticket text contains no further specification.
   [Original ticket](https://github.com/tixl3d/tixl/issues/1161). For us: 16:9/4:3/1:1/9:16 plus custom,
   fit/fill/stretch, a preview of the crop and uniform rules for image, video and shader.

3. **Start/stop streams by OSC/CLI:** vimix #170, May 17, 2025; formally open. On November 9, 2025, however, the
   maintainer describes a beta implementation of OSC and command line start and safe resource ownership.
   [Original discussion](https://github.com/brunoherbelin/vimix/issues/170). So there is no evidence that it is missing today!
   The transferable idea: explicit states and shared actions for UI, controller and CLI; errors/stop must
   not reuse outdated handles. For us, an unattended installation mode would be a separate opt-in.

4. **Several controllers and stable assignment:** vimix #219, September 20, 2026. A reported mapping crash,
   then support for two gamepads; according to the maintainer, fixed in 0.9.2 and closed on October 4.
   [Original discussion](https://github.com/brunoherbelin/vimix/issues/219). Not an open deficit. For Fluxelier:
   further extend device profiles/port identity, visible conflicts and reconnect pickup; then really test
   two physical AKAI devices. No claim that synthetic tests replace hardware tests.

5. **Adopting markers from editing programs:** an Isadora discussion on timecode/markers, taken up again on August 19,
   2024; a Python-based solution is described as work in progress. This proves demand and an
   approach, not a verified gap in the current release.
   [Original discussion](https://community.troikatronix.com/topic/2770/logged-timecode-markers/19?lang=en-US).
   Very suitable for our demoscene/screensaver workflow: first load simple CSV markers into the existing
   excerpt draft, check the ranges, then insert all clips atomically to the right. XMP later and separately.

6. **Resume from the last position:** a current VDMX forum index contains this topic again, detailed access was
   not reliably possible. An official tutorial has documented the function since April 15, 2014.
   [Official guide](https://vdmx.vidvox.net/tutorials/setting-a-movie-to-resume-last-playback-position).
   This is therefore explicitly no evidence of a missing VDMX feature. For Fluxelier, a placement option
   Restart/Resume would make sense; bookmark and decoder ownership must stay separate, loading must never trigger autoplay.

Access to the Resolume forum returned 403; no list of supposedly missing functions is derived from this.
VDMX forum headings on presets or OSC alone are not sufficient to judge a gap either.

## Recommended next work packages

The order is our assessment based on benefit, existing connection points and limitable risk, not a
manufacturer's recommendation. Only shared media time/drift correction and the related diagnostics are **implemented in 0.37**.
Update 0.38: the first package has been implemented as [limited node monitoring](NODE_MONITORING.md) (two small image qualities, host permission, a separate TLS channel, status/decoder diagnostics and 60 samples). A physical LAN/multi-screen load test remains open. The other packages below are examined proposals, not yet implemented capabilities.

| Priority | Package | Concrete acceptance / connection |
|---|---|---|
| 1 | Node monitoring and health | Opt-in preview image with a pixel/FPS/byte budget, the latest image wins, timeout visible. GL capture only in the callback; the transfer does not block live control. Display clock and decoder problems separately. |
| 1 | Completing panorama | Soft edge, gamma/color correction per profile, safe area/fit presets; keep the OutputMapping draft, undo and the final blackout order. Two synthetic overlapping outputs plus on-site calibration. |
| 1 | Clip markers and batch excerpts | CSV import with time format/range validation, named markers, preview; the existing excerpt draft, at most 64 slots, one atomic insert without spill/live seek. |
| 1 | Faster library operation | Add media tags, favorites and recently used to the existing name/file/origin search and type filters; keep selection, preview and launch separate. Do not duplicate resources and do not remove stored multiple placements. |
| 2 | Shared node follow actions | Shared media time as the deadline; the next Prepare with an all-ready barrier, one start decision. Missing readiness cancels instead of starting late; the same limited decoder pool. |
| 2 | Loop crossfade under shared time | Incoming head and loop phase on the same clock, handover without a decoder restart. No third decoder instance; tests at loop boundaries and with competing cue Prepare. |
| 2 | OSC/OSCQuery and operator panel | Stable typed addresses, observable values, feedback without loops, explicit hosting; the existing Execute/pickup/takeover path. No open remote file system. |
| 2 | Cue drafts, EOF follow, resume | Own preview, disabled drafts, clear remaining time, source end modes. Runtime bookmarks without revival through undo/load. Shared time only supports explicitly defined semantics. |
| 2 | Declarative shader controls / limited ISF | Numeric/choice/color metadata, preview and atomic GL validation. Only a documented subset; budget multipass/feedback separately. No automatic license adoption of third-party shaders. |
| 3 | Live inputs / Spout / recording | Separate resource/interop/license check, disconnect/format change tests, bounded capture and backpressure. Do not assume NDI to be a dependency that can automatically be shipped with open source. |
| 3 | Installation mode | Explicit start configuration, fixed show/output IDs, calendar and watchdog; no silent change of the normal stopped project start and no automatic repetition of unconfirmed network commands. |

Audio analysis could later fit as a pure control source but means no audio output and is not part of
this assignment. Complete 3D/node editors, universal plugin hosts and complex DMX/PJLink would greatly
extend the scope and dependencies; they remain separate decisions. We adopt workflows and ideas,
not third-party assets, preset collections or implementations.
