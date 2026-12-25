# Individual analysis of the VJ, visual and mapping tools

**Latest continuation against 0.38:** [Further show/media tools and public user requests](ALTERNATIVES_WORKFLOWS_AND_REQUESTS.md) adds eleven references with a current source code comparison and twenty prioritized work packages.

**Update November 10, 2026:** [Deeper review against Fluxelier 0.37 and public user requests](ALTERNATIVES_UPDATE_2026_11.md) adds HeavyM/NestDrop, corrects the classification of the current UltimateVJ library and contains prioritized follow-up tasks. The starting point below remains a historical comparison against 0.28; stages implemented in the meantime are in the implementation plan.

As of **November 9, 2026**, comparison basis **Fluxelier 0.28.0**. This study goes deeper than [ALTERNATIVES_REVIEW.md](ALTERNATIVES_REVIEW.md). It examines free, partly free and commercial programs as sources of concepts. It is about independent functions and workflows, not about migrating code, shaders, assets or UI.

## Scope and significance

Public manuals, project documentation, manufacturers' function pages and individual change logs were evaluated. The programs were **not installed or measured in a practical comparison**. A documented feature proves neither its reliability nor our ability to reach the stated performance. Details can also describe a development state that is not yet part of the download.

18 tools are classified individually. For 17 of them, there are concrete, documentable concepts; for EWOCvj2, considerable documentation gaps remain. When accessed now, the shared ChatGPT link only provides a shell, no conversation content that can be evaluated. The study therefore uses the previous tool catalog and independently researched primary sources. GrandVJ could meanwhile be considered in more detail through the official VJ page.

**Reading key:** "Documented" describes the other product. "For Fluxelier" is our own product decision. "Sensible first scope" describes planned work, not a function that has already been delivered. The sources are directly next to the documented statements. Prices and version numbers are not selection criteria; workflow, benefit and technical compatibility are more important.

## Our starting point

Fluxelier already has a strong foundation: eight dynamic layers with up to 64 placements per layer, independent clip settings and excerpts, 24 blend modes, 33 ordered effects on clip/layer/master, named parameters, MIDI learn/pickup, resource and effect preset libraries, quantized launches, isolated clip preview and explicitly paired render nodes.

The largest gaps are **transitions and media preparation**, **common parameter control**, **complete looks/cues**, **output geometry** and **operational safety**. More individual effects alone do not close these gaps. The two beat effects are not yet a general modulation architecture. Clip audition shows an isolated source with frozen effects on black; it is not a preview of the complete running mix. Nodes do not have media distribution, panorama geometry or frame synchronization yet.

## 1. UltimateVJ — parameter animation and safe project work

**Documented:** numeric parameters can be driven by waveforms, clip position, envelopes or audio. Manual base values and temporarily calculated values stay separate; unavailable drivers have defined fallbacks. The library combines search, type filters, favorites, recently triggered clips and collections. This library page is explicitly marked as development documentation. [Animation](https://ultimatevj.com/docs/effects/animation-and-modulation/), [Library/Collections](https://ultimatevj.com/docs/using-ultimate-vj/library-and-collections/).

The storage documentation describes atomic files, periodic recovery, ownership marks to distinguish running instances and a restoration that does not silently overwrite the original show file. Different preset types separate the show, look and output setup. [Sets and storage](https://ultimatevj.com/docs/files/sets-presets-and-storage/).

**For Fluxelier:** the most important concept is a clear answer to "Who is controlling this value right now?". Every suitable control should display the base value, effective value, driver and manual takeover. Switching off the animation restores the base value. A search filter must renumber neither clip IDs nor the APC mapping. Recovery deserves its own entry at the next start, separate from deliberate saving.

**Sensible first scope:** an LFO for existing numeric effect parameters; a display "Manual / LFO / taken over", min/max, a beat/seconds clock. In addition, a limited, atomic recovery file per session/instance. Favorites and collections belong to resources or an explicitly chosen placement, not accidentally to both.

**Limits:** no automatic network connections after loading. No endlessly growing recent list. The described development features are no promise about the current UltimateVJ binary. Priority for us: **very high**.

## 2. Phosphor — uniform operation and installation use

**Documented:** one list/learn workflow applies to controls, buttons, pads and clips. Mappings show their source and allow inversion/range limits. Custom control surfaces can influence several parameters together; modulation, quantized launches, trigger types and controller feedback are described. [MIDI workflow](https://phosphorfx.com/guides/midi-controller-vj/).

The installation guide describes exported shows, locked operation, autopilot, recovery snapshots, a watchdog and phone control. The mapping guide describes surfaces, mesh, masks, edge blending and output color correction. These are manufacturer statements; the installation/mapping guides in particular refer to Macs, so general platform advertising does not serve as proof of identical Windows functions. [Installation](https://phosphorfx.com/guides/installation-that-runs-itself/), [Mapping](https://phosphorfx.com/guides/projection-mapping/).

**For Fluxelier:** our existing MIDI paths should become visible as a uniform UI concept: a small mapping display at the control, direct editing and a separate monitor for incoming messages and waiting pickup. A performance page can be built from existing parameter addresses. For permanent operation, recovery and a deliberately activated play-only mode are valuable.

**Sensible first scope:** pinnable controls, eight nameable macros, a mapping display and a show preflight. Later an explicit installation profile with a defined start project and outputs.

**Limits:** a watchdog and resumption are a separate operating mode; they must not secretly trigger local playback or node commands again. Phone access stays authenticated and opt-in. No reason for accounts or mandatory cloud use. Priority: **operation high, installation automation later**.

## 3. Ghost Arcade — macros, decks and realistic performance diagnostics

**Documented:** the macro documentation describes eight global controls with several target parameters, individual ranges and fixed target bindings. Missing targets become visible. A parameter has a unique macro responsibility. At the same time, the manual names limits: macros currently control numeric effect parameters there, not all layer and instrument values in general. [Macros and snapshots](https://ghostarcade.live/docs/macros-snapshots).

The performance documentation distinguishes hardware-accelerated standard codecs, HAP paths and fallbacks. It deals with limited preparation of clips and different loads for cold/warm launches, column launches and interrupted transitions. The product description adds decks, a crossfader, touch operation and mapping. [Performance](https://ghostarcade.live/docs/performance), [Product](https://ghostarcade.live/).

**For Fluxelier:** eight macros for the eight LPD8 knobs are particularly suitable. "Energy" could change bloom, saturation and motion strength with different ranges. Targets must not follow the random inspector selection. In addition, the UI should show whether a clip is prepared and which part of the image path is slow.

**Sensible first scope:** a macro list with target names, ranges, inverted mapping and missing targets; a static base value plus clearly regulated live control. Media status at first "not prepared / being prepared / ready / error", coupled to the source, range and quality level.

**Limits:** hardware decoding is not a synonym for HAP and not an automatic solution to all stutters. We need measurements of the complete path up to the visible image. Stage simulators and 3D venue models would currently have much less benefit. Priority: **very high**.

## 4. SynapseRack — making connections understandable, improving loops

**Documented:** mixer, nodes, groups and custom panels connect image processing with control signals. The MIDI learn mode marks assignable elements; a pad grid can be learned through four corner points. The manual also names pitfalls: devices are not distinguished in certain mappings, and a very low note velocity can stay below the button threshold. [Product](https://synapserack.com/en/), [MIDI mapping](https://synapserack.com/en/docs/midi-mapping/).

Crossfade Loop overlaps the end and beginning of a video. The duration is fixed at ten percent of the clip length; the setting is reused as a material property. The manual names a possible overlap that is not yet prepared if activated too early. [Crossfade Loop](https://synapserack.com/en/docs/crossfade-loop/).

**For Fluxelier:** the visual learn mode is a good improvement, while we should keep our device identity, pickup and note gate rules. Even more valuable for the YouTube/demoscene excerpts is an optionally smoothed loop. For us, it has to belong to the **placement with its In/Out**, so that two excerpts of the same file stay independent.

**Sensible first scope:** a loop crossfade with an adjustable duration and its own preview, limited by the excerpt length and decoder budget. If preparation is missing, clear feedback instead of an unexpected half-finished transition. Settings receive an undo; the live position and other placements are kept.

**Limits:** a freely programmable node editor is not required for this. Grid learn would only make sense for additional controllers; the APC profile stays the fast default. Priority: **loops high, patch editor later**.

## 5. Splode Lab Live — fast experiments and motion recipes

**Documented:** the free beta combines clip decks, shaders, MilkDrop, JavaScript and live sources with MIDI/OSC and video exchange. Decks can be designed differently. The developer also describes text-based Vōdl choreographies with expressions, oscillators, envelopes and hot reload. [Product](https://splodelab.com/), [Developer documentation](https://addr010.github.io/splodelab-releases/).

**For Fluxelier:** the attractive part is creating a lively look with little preparation. For this, we first need good recipes: "zoom in over four beats", "fade in a title in two bars", "change colors every bar". Such recipes should use the same stored drivers as the normal parameter editor. Our own text/title sources and visually recognizable performance banks fit with this.

**Sensible first scope:** a small library of our own motion recipes with understandable previews, parameters and reset. Text as a real source with font selection, alignment, a transparent background and optional fades; no fixed rasterized third-party templates.

**Limits:** a JavaScript runtime, MilkDrop compatibility and arbitrary hot reload would be three additional projects. They should not be a requirement for simple animations. Changed shaders still have to compile before publishing. The sources viewed are mostly function descriptions by the developer, not a complete reference of all error cases. Priority: **recipes/text medium to high, script runtime low**.

## 6. vimix — editing geometry directly in the image

**Documented:** vimix focuses on spatial mixing and direct editing of the image geometry. The older manual shows separate views for opacity, geometry, layer order and texture/masks, group editing and numeric values. It also describes recording parameters and the trade-off between frame rate and correct running time with a full recording buffer. The wiki now calls itself outdated; the new project documentation is still being built. [Project](https://brunoherbelin.github.io/vimix/), [older manual](https://github.com/brunoherbelin/vimix/wiki/User-manual), [new documentation](https://brunoherbelin.github.io/vimix-docs/).

**For Fluxelier:** Transform and Shape mask are available, but handles in the image would be more intuitive than numeric controls alone. Moving, scaling, rotating and the pivot should be possible directly in an editor preview. Numbers stay available for precise adjustment. The matrix does not have to be replaced by a spatial mixer surface for this.

**Sensible first scope:** a clear "edit transform" mode with large handles, an optional grid, an aspect ratio lock and reset. One drag gesture corresponds to exactly one undo. Preview and Apply have to check the original effect target; no secret live launches.

**Limits:** recording is a separate output consumer with a limited queue; a slow encoder must not block the show. The exact current vimix UI cannot be derived completely from the older wiki. Priority: **direct manipulation high, recording afterwards**.

## 7. EWOCvj2 — keeping the limits of the research visible

**Documentable:** the official repository describes a modern open video mixer in the beta stage, refers to external documentation and recommends a development build from the website. The linked project/documentation pages could not be reached after repeated attempts. The repository description alone is not sufficient for reliable statements about a loop station, the range of automation, transition behavior or current controller support. [Official project and README](https://github.com/paleajed/EWOCvj2).

**For Fluxelier:** I deliberately derive no further function priority from this limited evidence. The fact that the repository contains integration components does not prove how well a specific workflow functions. A general mixer idea would already be covered by several better sources anyway.

**Open comparison:** as soon as the documentation is accessible, the interesting questions would be: how are clip variants organized? Are gestures recorded and repeated? How do the preview, loop boundaries, deck changes and running media behave on changes? Which parts stay responsive under load? These points are **questions to check, not confirmed features**.

**Decision:** EWOCvj2 stays in the catalog but receives no seemingly precise rating and no implementation task of its own. This is a gap in the present research, not a negative quality judgment of the program. Priority: **wait for further evidence**.

## 8. TiXL / Tooll3 — selective snapshots and look morphing

**Documented:** TiXL combines reusable operators, procedural animation and keyframes. Presets concern operators; snapshots combine selected instance parameters. Individual parameters can be explicitly included or excluded. Changed values are visible, variations can be blended, and APC mini control is described. [Introduction](https://help.tixl.app/), [Presets and snapshots](https://help.tixl.app/using/PresetsAndSnapshots/).

**For Fluxelier:** our effect presets answer "Which chain do I want to use?". A look snapshot answers something else: "Which values of certain existing effects do I want to recall later?". This can cover several layers without reloading clips or resetting the whole session. The selection "only color and FX, no master opacity, no media, no blackout" would be particularly useful.

**Sensible first scope:** named looks with an explicit list of stable target addresses. A recall only changes these targets; missing targets are shown in advance. A preview of the captured values and "changed from the stored look" prevent accidental overwriting. Then morphing between compatible numeric parameters.

**Limits:** blend modes, Boolean values and resources must not be interpolated like continuous numbers. Different effect chains require either hard state changes or a real image crossfade. No live hover experiments on the Program output. The TiXL APC concept does not replace our fixed assignment of the nine faders. Priority: **high**.

## 9. cables.gl — reusable building blocks with a clear interface

**Documented:** subpatch operators can be created from several operators. Published variables allow a connection from outside. A profiler analyzes the CPU costs of operators and subpatches. This is a different activity from merely playing clips. [Subpatches](https://cables.gl/docs/5_writing_ops/patchingops/subpatchops), [Variables](https://cables.gl/docs/4_export_embed/dev_embed_vars/dev_embed_vars), [Profiler](https://cables.gl/docs/9_performance_optimization/01_tools/02_profiler/profiler_howto).

**For Fluxelier:** reusable "visual instruments" would make sense: internally a combination of our own generators and effects, externally a few named controls such as density, speed and palette. Even a complex creation should be usable in the matrix like a normal source. The simple outer interface is more important than the later graphical wiring.

**Sensible first scope:** our own generator presets with named, typed inputs, stable keys and version marks. Later composite instruments with explicit inputs/outputs. The technical evaluation can be created without a graphical patch editor at first.

**Limits:** do not embed the browser/JavaScript engine and do not turn every new instrument into an arbitrary program with file/network access. CPU profiling alone says nothing about the entire GPU costs. Type errors, missing resources and cycles have to be reported understandably before the start. Priority: **prepare the architecture, authoring editor later**.

## 10. Hydra — feedback and image-to-image modulation

**Documented:** Hydra links sources, transformations and image operations in a live-codable video synthesis. Several virtual outputs can serve as a source again. The modulation operations use one image to change the geometry of another; this differs from mixing their colors. [Overview](https://hydra.ojack.xyz/docs/), [Outputs](https://hydra.ojack.xyz/docs/docs/learning/video-synth-basics/outputs/), [Modulation](https://hydra.ojack.xyz/docs/docs/learning/video-synth-basics/modulate/).

**For Fluxelier:** this opens up visibly new looks: afterglow, trails, zoom feedback, rotating feedback loops and displacement by another image source. Unlike another simple color filter, these effects can change the temporal character of the material. A controlled feedback stage fits our ordered effect chains.

**Sensible first scope:** an original feedback effect with decay, zoom, rotation and reset, at first with precisely defined memory per instance and a resolution budget. Then noise displacement; external layer/image inputs only with an explicit resource model.

**Limits:** parameter modulation and image modulation are different functions. An ordinary effect graph must not get uncontrolled cycles; feedback needs a connection that is explicitly delayed by one image. For stop, source changes, resize and context loss, the memory and reset semantics have to be clear. Preview and live need separate histories. Priority: **medium to high**.

## 11. TouchDesigner — responsibility for parameters and measurability

**Documented:** parameter binding connects several controls with a central source of values and marks bound parameters. The Performance Monitor and Probe help to understand the evaluation order, running times and memory load. The distinction between CPU and GPU is explicitly important here; the normal Performance Monitor is not a complete GPU profile. [Binding](https://derivative.ca/UserGuide/Binding), [Performance Monitor](https://docs.derivative.ca/Performance_Monitor), [Probe](https://derivative.ca/UserGuide/Palette%3Aprobe).

**For Fluxelier:** the inspector, macro page, MIDI and later OSC control have to use the same functional address, not store their own state each. A diagnostics window should break down a poor frame rate: decode waiting time, upload, effects, composition, UI, output. "60 FPS" alone hides late or repeated media frames.

**Sensible first scope:** a central parameter description with type, unit, range, neutral value and permitted control sources; in addition limited diagnostic snapshots with a median/high percentiles, repeated frames and buffer occupancy. Measuring points must not slow down the render path through synchronous GPU queries.

**Limits:** do not build a second universal 3D/sensor development environment. Bidirectional binding is not always a good macro rule: with several target ranges, a target value changed manually cannot be translated back unambiguously into a single macro value. Responsibility and takeover have to be defined deliberately for this. Priority: **foundations very high, universal graphs later**.

## 12. Resolume — finely defined performance actions

**Documented:** clip triggers can be normal, toggling or held. Fader start, exceptions from column launches, adjustable thumbnails, autopilot and individual transition durations are described. Parameter animation can use time, beat, clip position or analyzed sound; choice values and bypass have their own rules as well. [Clips](https://resolume.com/support/en/clips), [Parameter animation](https://resolume.com/support/en/parameter-animation).

**For Fluxelier:** "exclude a layer from column launches" for a logo or background, a self-chosen poster frame per excerpt and different trigger types would be particularly useful. Two excerpts of the same file need distinguishable previews. A clip transition should be able to inherit a layer default but be explicitly overridden per placement. The stored **blend mode** stays separate from this: it describes the mix with the layers below, not the temporal change to the next clip.

**Sensible first scope:** column launch protection and poster selection; then cut/fade with a duration, clear inheritance and a prepared target source. Toggle/Hold need a visible status and a clear rule for Note-Off after a bank change or after a clip that has already been replaced.

**Limits:** "automatically occupy a free layer" and automatic distribution downwards contradict our desired workflow. Snapshots should also only be inserted at the chosen target. No UI copy. A later autopilot must not revive old launches after a stop or project change. Priority: **very high**.

## 13. VDMX — recording gestures and reusing them as a control source

**Documented:** VDMX connects reusable UI controls with typed data receivers and senders. LFO, step sequencer, cue list, communication monitor and custom control surfaces use this model. The Data Looper records control values in tracks and plays them back quantized to a chosen clock; record, overdub and manual modes are described. [Data control](https://docs.vidvox.net/vdmx/vdmx_data_io), [Plugins and Data Looper](https://docs.vidvox.net/vdmx/vdmx_plugins).

**For Fluxelier:** a recorded control movement is often more musical and faster to create than a drawn curve. Example: move the color and the zoom macro on the LPD8 for four bars, then let both movements loop and launch other clips with your hands. This would make more use of existing hardware without having to build a complete video timeline.

**Sensible first scope:** recording a single macro over 1/2/4/8 bars, start at the next bar, a visible countdown, a limited number of samples and Play/Stop/Replace. The curve is stored as one edit; playing it does not continuously write history. Several tracks and overdub come later.

**Limits:** no second control system next to MIDI and effects. The recorder creates a driver for the same target addresses. Manual intervention and resumption need clear rules; a recording must not continue after a project change or with a removed target. Priority: **high, after the macro/driver foundation**.

## 14. MadMapper — separating show content and the real output setup

**Documented:** MadMapper offers surfaces, mesh warping, Bezier masks, soft edges, output calibration, test patterns and cues. The cue documentation distinguishes complete scenes from selectively stored parameters; media assignment and surface colors can be recalled separately, for example. [Functions](https://madmapper.com/madmapper/features), [Scene/cue explanation](https://madmapper.com/madmapper/faq), [Cue manual](https://download.madmapper.com/guides/Scenes%20and%20Cues.pdf).

**For Fluxelier:** the venue needs its own output profile. It contains screens, source rectangles, resolutions, warps, masks and calibration. Another set on the same stage must not accidentally lose the geometry. A look recall must neither move a projector nor replace its calibration.

**Sensible first scope:** a virtual canvas with named screens and source rectangles; local at first. Test pattern, screen identification and four-point correction with preview/Apply. Then mesh, masks and edge blending including separate color/brightness correction.

**Limits:** edge blending is not just an alpha ramp: overlap, gamma and black level have to be tested in practice. Automatic 3D calibration and scanning are considerably larger projects. Output geometry belongs after the artistic mix; the final blackout has to darken all outputs safely. Priority: **high for the multi-screen path**.

## 15. Millumin / MilluNode — editing and distributed playback

**Documented:** Millumin's dashboard supports several boards and Silent Edition: changes are prepared in the workspace while the running output is kept. MilluNode outputs appear in the controller similarly to local outputs; media are transferred to the nodes, the rendering can be observed remotely and projects can run autonomously. The help page still calls MilluNode a beta. [Dashboard/Silent Edition](https://help.millumin.com/docs/playback/dashboard/), [MilluNode](https://www.millumin.com/millunode/), [Status](https://help.millumin.com/docs/millunode/getting-started/).

**For Fluxelier:** this is the most direct reference for the desired control laptop with three render computers. The user should be able to work with "left / center / right", while the IP, media copies and actual resolution are in the output profile. Before a cue, it has to be visible which node has the right medium and the required functions ready.

**Sensible first scope:** content hashes and a media manifest, explicitly triggered transfer, progress and atomic publishing. Then Prepare/Ready/Go for immutable cue versions. Feedback shows the output status, project/media version and errors; an economical node preview follows separately.

**Limits:** this is neither network video nor automatically frame synchronization. Different computers/graphics cards need measurable clock and output characteristics. A lost acknowledgement does not allow a blind replay. A "Silent Edition" of a complete show is considerably larger than our clip preview, which is already isolated. Priority: **high for nodes; complete blind editor later**.

## 16. Synesthesia — musically meaningful controls and selective presets

**Documented:** scenes have their own grouped controls, supplemented by global and media-related controls. Presets can apply scene, meta and media parts separately. Favorite slots and playlists recall scene/preset combinations; the documentation also describes changes stimulated by music. Custom scenes declare their controls as metadata for shader uniforms. [Controls](https://app.synesthesia.live/docs/manual/controls.html), [Presets and playlists](https://app.synesthesia.live/docs/manual/presets.html), [Creating scenes](https://app.synesthesia.live/docs/tutorials/first_scene.html).

**For Fluxelier:** a generator should be controlled by artistically meaningful values: speed, density, symmetry, color palette and energy. Common macro names make it easier to change between completely different sources. Selective presets fit our wish to treat clip/layer/master separately and not to reset live faders unintentionally.

**Sensible first scope:** our own generator controls with clear defaults and MIDI targets; curated variations with understandable names. A limited variation function may only change explicitly released parameters, supports locks and creates one undo step.

**Limits:** audio analysis would be an optional **input as a control source**, still without audio output. Silence, a missing device and a missing beat are different states. A BPM LFO stays usable even without sound. Third-party scene libraries are not adopted. Priority: **generator operation high, audio analysis afterwards**.

## 17. Isadora — clear cues and named outputs

**Documented:** scenes can be run linearly or jumped to freely, with separate fade-in/fade-out times. Background Scenes and Blind Mode separate running parts from prepared changes. Stage Setup assigns virtual and physical outputs and offers keystone/blend tools. [Cueing](https://troikatronix.com/isadora/cueing-show-control/), [Stages and routing](https://troikatronix.com/isadora/multi-projector-setups-blending-and-routing/).

**For Fluxelier:** the most important idea is a clearly visible show sequence with "Now", "Next" and "Go". A cue can contain several stable clip IDs plus selected looks. Permanently visible parts such as a logo or background should be able to stay outside these changes. Outputs receive functional names, independent of the Windows monitor number.

**Sensible first scope:** a cue list with manual release, the next cue, an optional preparation phase and specific start groups. A note per cue can contain operating instructions. The next cue may be edited without changing the current one.

**Limits:** a cue is not an uncontrolled reload of the entire project file. In an interrupted crossfade, it has to be defined which image is the starting point for the next transition. OSC/MIDI show control can trigger the same actions later; no copy of the actor system is required for this. Priority: **high after the launch/transition foundation**.

## 18. GrandVJ — browser preview and instrument-like triggers

**Documented:** the official pages that can now be reached describe A/B mixing with an independent preview, a browser preview for media/effects/transitions, a synth/mixer mode, MIDI feedback and output assignment. The pages name different release states and contain historical formats; they are not a reliable complete compatibility list for today's systems. [Product](https://vj.arkaos.com/grandvj/about), [Detailed functions](https://vj.arkaos.com/grandvj/detailed-features).

**For Fluxelier:** the DJ principle is convincing: choose, view in advance, prepare, deliberately bring to the output. Our clip audition already covers part of this. As a next step, the same safe preview from the media library would be helpful, without having to occupy a matrix slot first. After that, a complete A/B group can be prepared.

**Sensible first scope:** resource audition with an explicit insertion target while the show continues; then a prepared group that can be faded in with an additional crossfader. For pads, held and toggling triggers are interesting, not just a restart.

**Limits:** no implicit automatic layer assignment. Our eight layer faders stay layer faders and the ninth the master. An A/B control is mapped additionally. Historical Flash/Quartz Composer support is not a sensible new format focus. Priority: **library preview high, A/B afterwards**.

## Concrete improvements of existing Fluxelier functions

This list is our derived draft. It describes no further claimed functions of the examined programs.

| Existing | Improvement | Practical benefit |
| --- | --- | --- |
| Clip and resource library | Favorites, tags, collections, a limited recent list; independent of the matrix order | Find large sets without shifting APC addresses |
| Tile thumbnails and excerpts | A poster frame per placement within its range; visible range/loop/once marking | Immediately distinguish different parts of the same video |
| Clip audition | Entry from the library; a clear title "Source with look", later a separate mix preview | No confusion of an isolated source with the actual blend result |
| Clip/layer/master effects | Make the current scope, inheritance and effective order visible | Understand why the same clip looks different on two layers |
| Effect search and ordered chains | Categories, favorites, pinned parameters, reset to the neutral value, comparison with a stored look | Less scrolling and fewer operating errors |
| MIDI learn and pickup | Target overlay, device/channel/CC display, pickup direction, test monitor and conflict display | Understand LPD8/APC mappings instead of guessing |
| Numeric effect parameters | Show the unit and neutral value; separate the base value and currently effective value | No need to relearn percentages such as "50 % = neutral" with every effect |
| Transform/Shape mask | Direct handles in an isolated preview plus numeric values | Combine touch operation and precise positioning |
| BPM/launch grid | Visibly separate launch quantization, effect clock and later media speed synchronization | "Beat-synchronous" does not become an ambiguous promise |
| Program FPS and media errors | Decode/upload/render times, repeated frames and preparation status | Assign stutter to a cause |
| Node connection and discovery | Capability/media status and output profile after authenticated pairing | Recognize before the start which computer is ready |
| Touch-friendly matrix | Workspaces "Mix", "Perform", "Outputs" with shared state | Take in more functions without overloading the clip inspector further |

For the UI extension: labels on the left, values on the right, equal control heights and baselines, common slider/number columns, a reserved scroll bar area, states recognizable as text in addition to color. Large main actions stay directly reachable. Detailed options are expanded by task, not added in ever longer rows of buttons. The layout check at 1100×720 and 1600×960 remains part of the acceptance; a physical touch/DPI check is separate from this.

## Effect and source extension with the greatest additional benefit

Chromatic aberration, Pixelate, Invert, Halftone, Keying, Transform, Shape mask and Bloom are already included. The next selection should open up new means of expression instead of duplicating existing filters under new names.

| Extension | Benefit and first limit | Requirements |
| --- | --- | --- |
| Feedback / trails / afterimage | Movement leaves traces that can be shaped; limited history and explicit reset | Context-local persistent render targets, a separate preview history |
| Noise/image displacement | One source deforms another; internal noise first | Later typed resource/image inputs |
| Text / title / countdown | Practical stage content and a combinable generative source | Text layout, font origin, transparent texture, understandable controls |
| Gradient/palette map | Quick change of the entire color world | Model color parameters and interpolation explicitly |
| Dither / ASCII / directional blur / glitch | Supplementary looks with their own character | Alpha/resolution tests, limited costs, original recipes |
| Image masks | Logo/shape cutouts beyond the rectangle/ellipse | Extend resource references, relink and portable packages |
| ISF subset | Shaders receive described parameters and categories | An own validating adapter; no promise of "fully compatible" |
| Spout/camera source | Bring live images and other creative programs into the same matrix | Explicit selection, failure behavior, dependency check |

ISF describes generators, effects and transitions including metadata and typed inputs; multipass and persistent buffers are additional requirements. A first adapter should clearly name its permitted subset and reject other files atomically. This neither replaces Shadertoy buffer support nor does it automatically adopt the license of a shader that was found. [ISF specification](https://docs.isf.video/ref_json.html).

## Prioritization and concrete work packages

**P0** first: a safe foundation and immediately frequent operation. **P1** next: new coherent performance/output capabilities. **P2** later: extensive authoring/integration functions. The order is a recommendation from the comparison, not a promise of completion. Effort: S = locally limited, M = several existing components, L = a new state/render path, XL = several independent milestones.

| ID | Work package | Prio / effort | Dependency and verifiable first scope |
| --- | --- | --- | --- |
| F01 | Recovery and show preflight | P0 / M | Separate atomic snapshots, instance ownership, limited retention; recovery does not overwrite the original. Missing media/shaders/tools visible before the gig. |
| F02 | Media readiness and diagnostics | P0 / L | Measure first; then a limited prepared pool for explicitly next clips. Bind the status to source/range/quality, discard the cache on a change. |
| F03 | Library preview and poster selection | P0 / M | Existing isolated preview/thumbnail paths; a selection creates neither a live launch nor a matrix slot. A poster per placement and source revision. |
| F04 | Performance controls and macros | P0 / M–L | Common stable target addresses, eight macros and XY; ranges, missing targets, clear responsibility, one edit gesture per undo. |
| F05 | General parameter drivers | P0 / L | Base value separate from the result; at first numeric FX parameters, LFO/beat/range/phase. No history per frame, no recursive cycles. |
| F06 | Selective look snapshots | P1 / L | F04/F05 target model; only explicitly captured values, no decoder restarts. Separate recall and morph semantically. |
| F07 | Clip transitions and loop crossfade | P1 / L | F02, limited simultaneous decoders; cut/fade first. With fast repeated launches, no unlimited accumulation of outgoing sources. |
| F08 | Trigger types and column launch protection | P0–P1 / M | Protection first; then Hold/Toggle with an owner of the press/release pair and quantized cancellation. Separate start/end mode. |
| F09 | Groups and A/B | P1 / L | Own group IDs, a defined FX/alpha order and intermediate targets; eight layers stay independently operable. |
| F10 | Cues and follow actions | P1 / L | F02/F07; first manual Prepare/Go, then fixed follow targets and duration. Stop/project change cancels, no revival through undo. |
| F11 | Gesture looper / step sequencer | P1 / M–L | F04/F05; first record one macro, bar start, sample limit, commit as one edit. |
| F12 | Output profiles and slices | P1 / L | Virtual canvas and screen IDs, native output resolution independent of the source rectangle; local test patterns first. |
| F13 | Four-point warp, masks, soft edge | P1 / XL | F12; separate steps, draft/apply, geometry validation, calibration; blackout stays last. |
| F14 | Node media and prepared cues | P1 / XL | Authenticated capability check, manifest/hashes, transfer budget, atomic publishing, immutable cue version. |
| F15 | Generator controls, text and recipes | P1 / M–L | Reuse F04/F05 for control; own assets, transparent titles, stable named inputs. |
| F16 | Feedback and resource FX | P1 / L | Limited context-local history; version resource objects separately, preview completely isolated. |
| F17 | MIDI Clock / OSC | P1 / L | Define clock master changes and signal loss; OSC explicitly activated and limited, the same core actions. Check Link separately. |
| F18 | Spout / camera / ISF | P1–P2 / XL | Three individual integrations; package/license check before every new dependency, clear subsets and device failures. |
| F19 | Audio analysis as a control signal | P2 / M–L | An optional input, bands/levels/smoothing; no audio output. If the device is missing, BPM/MIDI stays usable. |
| F20 | Recording and hardware decoding | P2 / XL | Separate projects. Recording limited and asynchronous; decoder selection after F02 measurements and real load fixtures. |
| F21 | Patch editor / instrument designer | P2 / XL | First F04/F05/F16 and typed operators; published inputs, cycle control, a view of its own. |

This refines the earlier linear list in the short comparison: recovery, diagnostics and frequent UI improvements run before or alongside the creative foundations. A huge modulation graph does not have to be completely finished before we can deliver poster selection, column protection or better mappings.

## Technical connection to the existing code

This assignment was checked against the current state of the repository; it is a draft for coming changes, not a new API promise.

| Foundation | Today | Next development / unchanged contract |
| --- | --- | --- |
| Parameters and controls | `Core/Models.cs`, `EffectParameters.cs`, `MidiControl.cs`, `MixerEffects.cs` | `ControlTarget` also contains slot addresses for launches. Macros/cues have to receive deliberately stable functional target identities; do not adopt slot coordinates in general. Old stored targets stay readable. |
| Beat evaluation | `Core/BeatClock.cs`, `BeatModulation.cs` | Pure evaluation as a model; read the clock once, keep results separate from the project model. The preview can have its own time base, no implicit coupling to the live clock. |
| Undo and storage | `Core/EditHistory.cs`, `ProjectStorage.cs`, `PresetLibrary.cs` | Model changes with explicit migration; keep old schema 9/preset 2 files. Personal presets, project-bound looks and recovery stay different areas of ownership. |
| Media | `Media/MediaPool.cs`, `FfmpegFrameSource.cs`, `DecodeSettings.cs` | Today one active decoder per media layer. Preload/transitions are a real extension of this contract, not an additional background process without a budget. Keep serial cleanup and live identity. |
| Isolated preview | `Core/ClipAudition.cs`, `Media/ScrubPreview.cs`, desktop preview window | Still its own engine/media/bitmaps. A prepared live source is a different role from a decoder in the editor. Handover only through a clear commit, not through shared mutable objects. |
| Renderer | `Desktop/Rendering/MixerSurface.cs`, `BloomShaders.cs` | Groups, feedback and output warp need explicit pass/lifetime rules. GL only in context callbacks, alpha premultiplied, memory limited. |
| Network | `Network/NodeProtocol.cs`, `NodeClient.cs`, `NodeSession.cs` | Version the new capability/manifest/cue protocol explicitly. Discovery stays untrusted metadata; never store/log secrets; no automatic repetition of launches with unclear confirmation. |
| Operation | `Desktop/Effects/EffectRack.cs`, `MediaLibraryWindow.cs`, common UI helpers | Additional workspaces read the same core state. No separate value per inspector/macro/MIDI control. |

A universal parameter graph should start small: **one clear driver per target**, comprehensible range mapping and manual takeover. Only then several combined sources, additive modulation and nested macros. Otherwise conflicts between MIDI pickup, modulator, cue and mouse become practically unusable.

## What advances the desired multi-screen operation

1. **Named outputs:** left, center, right, each its own node/display with its native resolution.
2. **Two routing types:** a separate composition per output or a source rectangle of a shared virtual canvas. The 4K center is not automatically physically twice as wide as a 1080p side screen; geometry and pixel density are separate.
3. **Media manifest:** check files, shaders, static channels and required capabilities in advance. Transfer missing content explicitly or assign it on permitted shared storage.
4. **Prepare/Ready/Go:** hold the participants and cue version; all required nodes confirm readiness. In case of a failure, a clear decision about a partial start instead of a secret assumption.
5. **Observation:** status/preview data with lower priority; a slow preview never blocks rendering or control.
6. **Synchronization as a separate milestone:** measured clock deviation, scheduled start and jitter first. This is not yet frame or scanout synchronization. Nodes that have already started continue after a connection loss according to the existing contract.

This creates the desired small media server step by step. NDI streaming would be an alternative transport function, not a replacement for local media, output profiles or coordinated starts.

## Recommended implementation in coherent stages

**Stage A – preparing and operating reliably:** recovery/preflight, diagnostics, library audition, individual posters and column launch protection. At the same time, define the minimal common address model for new controls. Result: fewer surprises during a show and clips that are easier to recognize.

Implemented in **0.29**: [usage and concrete limits](SHOW_PREPARATION.md). Diagnostics measure CPU callbacks and active decoders; a prepared pool still belongs to stage C. The minimal common address model builds on existing `ControlTarget` IDs and named parameters.

**Stage B – playing looks:** eight macros, XY, general numeric modulation, selective looks and a simple gesture looper. Result: the existing effects and both controllers become considerably more expressive without burdening the matrix with additional special buttons.

First coherent scope **implemented in 0.30**: [Perform](PERFORMANCE_CONTROLS.md), with fixed target IDs, one driver per parameter, stored manual takeovers, numeric look recall and a limited macro track. Look morphing, multi-track gestures and a step sequencer remain independent stages.

**Stage C – changing musically:** limited media preparation, clip/loop transitions, groups/A-B and cues. Result: from an abrupt clip launcher to a mixer that can be played deliberately. Preparation and transitions have to be tested together under load.

First coherent scope **implemented in 0.31**: [Show](SHOW_PLAYBACK.md), with a prepared first frame, decoder handover, cut/fade, two A/B groups and a cue list including Prepare/Go and an optional look. Eight synthetic active plus eight additional decoders and parallel fades on two GL surfaces have been tested functionally. 0.32 adds prepared loop crossfades with a shared decoder budget and automatic Next/Jump sequences in seconds or beats. Group FX and further transition types remain open; no 4K performance promise.

**Stage D – stages and several computers:** output profiles, local slices/warps, then the same geometry on paired nodes, media distribution and prepared cues. Independent screens and panorama use the same output model.

**0.36 adds clock alignment and scheduled node starts:** five limited time samples per node, Arm/Commit for a common future deadline, an owner deadline check and a visible start deviation. No OS time change, catch-up starts or promise of genlock/drift correction. [Usage and limits](NODE_TIMING.md).

**0.35 adds jointly prepared node cues:** a separate cue assignment per participant, held first media frames, a fresh all-ready barrier and a single explicit release. In case of a failure during Go, partial starts/unconfirmed results are visible; no automatic repetition or frame synchronization. [Contract and limits](NODE_CUES.md).

**0.34 adds node deployment:** authenticated package/media distribution, a background check, separate activation per node including a backup of the previous set and selection of the transferred profile ID. Readiness means validated files; prepared node cues follow in 0.35, time synchronization stays open. [Usage and protocol](NODE_DEPLOYMENT.md).

First scope **implemented in 0.33**: [Outputs & mapping](OUTPUT_MAPPING.md), a shared canvas, eight profiles with layer selection and eight slices each, sections/rotation/mirroring/projective warp, four local output windows and calibration images. Desktop and node share the model; for now, the transfer uses locally opened sets/packages. Media provision follows in 0.34, jointly prepared node cues in 0.35. Remote geometry editing and a continuously shared media time remain further D steps; clock alignment and start deadlines follow in 0.36.

**Stage E – new image sources and authoring tools:** feedback, text/generator recipes, Spout/camera, limited ISF; later audio analysis, more extensive automation and a patch editor. Individual manageable creative functions can be inserted earlier as soon as their resource contract is defined.

## What we should not prioritize for now

A complete 3D stage construction kit, universal scripting, AI/cloud generation, a mobile app of our own, an extensive lighting desk, arbitrary native effect plugins and fully automatic projector measurement would greatly expand the core work. They remain possible directions but should only begin after there is a resilient mixer/output core.

"Free" is still a feature of an offer, not permission to integrate a runtime or distribute assets. This research only adopts concepts. Every actual new SDK/package integration receives the existing dependency check; third-party media keep their origin and license. No new dependency was added for this study.

## Acceptance of the later implementations

Positive **and** interrupted sequences are part of the acceptance of every package: project changes, deleted targets, fast repetitions, cancellation, undo/redo, missing media, device reconnects and context loss. Live faders, blackout, paused decoders and existing IDs must not be rolled back by unrelated edit actions. Tests use our own media, no real MIDI controllers or physical LAN in regular suites.

Synthetic GPU tests prove correct pixels/states, not performance with eight real 4K videos. A later performance comparison has to name the source codec, resolution, frame rate, GPU, decoder path, number of active/prepared clips and outputs. Visible start latency has to be measured separately from command quantization.

The research originally compared state 0.28; the implementation of stages A/B/C has been updated above and in the linked operating contracts. For every product version, build, Verify including GPU and local publishing of both framework-dependent apphosts according to [RELEASES.md](RELEASES.md) apply.
