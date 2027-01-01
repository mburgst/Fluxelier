# Documentation

New to Fluxelier? The [README](../README.md) explains the main window, the VJ and Presentation modes, node patches and render nodes with pictures. The documents here go into detail. Each one also states the limits of its feature.

## Using Fluxelier

| Topic | Document |
| --- | --- |
| Everything in one place | [Fluxelier in detail](FEATURES.md) |
| Matrix, tiles, groups and keyboard reference | [Clip matrix](CLIP_MATRIX.md) · [Matrix overview](CLIP_MATRIX.md#matrix-overview) · [Review a column](CLIP_MATRIX.md#review-a-column) · [Collapse groups](LAYER_GROUPS.md#collapse-groups-in-the-matrix) · [Copy while dragging](CLIP_MATRIX.md#copy-while-dragging) · [Editing and history](EDITING.md) |
| Nested mixes, group FX and [A/B routing](LAYER_GROUPS.md#route-a-whole-group) | [Layer groups](LAYER_GROUPS.md) · [Clear all solos](LAYER_GROUPS.md#clear-all-solos) |
| Tempo, MIDI clock, launch grid, queue and group pause | [Beat and launch control](TRANSPORT.md) |
| Sources | [Media library](MEDIA_LIBRARY.md) · [Blank clips](MEDIA_LIBRARY.md#blank-clips) · [Compare generators](MEDIA_LIBRARY.md#compare-generators) · [Generator looks](MEDIA_LIBRARY.md#generator-looks) · [Video decoding](VIDEO_DECODING.md) · [Local ISF and GLSL](LOCAL_SHADERS.md) · [Animated titles](MEDIA_LIBRARY.md#animated-titles) · [Live inputs](LIVE_INPUTS.md) · [YouTube](YOUTUBE_IMPORT.md) · [Shadertoy](SHADERTOY_IMPORT.md) · [Shader textures](SHADER_TEXTURES.md) |
| Playing clips | [Playback, loops and speed](CLIP_PLAYBACK.md) · [Timeline](CLIP_TIMELINE.md) · [Excerpts and scene detection](CLIP_EXCERPTS.md) · [Preview without going live](PERFORMANCE_PREVIEW.md) |
| Effects | [Try an effect](EFFECTS.md#try-an-effect) · [Effect chains](EFFECTS.md) · [Mix blend](EFFECTS.md#mix-an-effect-with-its-input) · [Parameters](EFFECT_PARAMETERS.md) · [Presets](PRESET_LIBRARY.md) · [Beat effects](BEAT_EFFECTS.md) · [Masks and color picker](MASKS_COLOR.md) · [Bloom](BLOOM.md) · [Blend modes](BLENDING.md) |
| Effect graphs on a tile | [Node patches](NODE_PATCHES.md) |
| Preparing a show | [Prepare and Live workspaces](SHOW_PREPARATION.md#workspaces) · [Show readiness](SHOW_PREPARATION.md#show-readiness) · [Media checks and diagnostics](SHOW_PREPARATION.md#show-check--diagnostics) |
| Running a show | [Show, cues and A/B](SHOW_PLAYBACK.md) · [Review next cue](SHOW_PLAYBACK.md#reviewing-the-next-cue) · [Transitions](SHOW_PLAYBACK.md#transitions) · [Recovery and snapshot interval](SHOW_PREPARATION.md#recovery) |
| Clips that change by themselves | [Autopilot](AUTOPILOT.md) |
| Playlists for screens | [Presentation mode](PRESENTATION.md) · [Check a schedule without starting playback](UNATTENDED.md#check-a-time-before-opening) |
| Schedule, start without an operator | [Running without an operator](UNATTENDED.md) |
| Controllers and automation | [Controller profiles, MIDI and keys](MIDI_CONTROL.md) · [Phone remote control](REMOTE_CONTROL.md) · [Macros, LFOs, looks and OSC](PERFORMANCE_CONTROLS.md) |
| Sound input, macro routing, tempo and recording | [Sound input](AUDIO.md) |
| Saving and moving sets | [Portable sessions](SESSION_PACKAGES.md) · [Collect a folder](SESSION_PACKAGES.md#collect-a-folder) · [Review playback copies](MEDIA_LIBRARY.md#review-a-batch) |

## Outputs and several computers

| Topic | Document |
| --- | --- |
| Recording and still images | [Recording Program](RECORDING.md) · [MP4, ProRes 422 and 4444](RECORDING.md#choosing-a-format) |
| Projectors and screens | [Output profiles, slice inputs and presets](OUTPUT_MAPPING.md#choose-an-input-per-slice) · [Mesh editing](OUTPUT_MAPPING.md#find-and-adjust-a-single-point) · [Screen matching](OUTPUT_MAPPING.md) |
| Other applications | [Spout and depth effects](SPOUT_DEPTH.md) · [Virtual camera](VIRTUAL_CAMERA.md) |
| LED strips and matrices | [LED lamps](LED_LAMPS.md) |
| Render nodes | [Setup and control](NETWORK_NODES.md) · [Sending sets](NODE_DEPLOYMENT.md) · [Pictures and status](NODE_MONITORING.md) |
| Starting nodes together | [Cues on several nodes](NODE_CUES.md) · [Common start](NODE_TIMING.md) · [Keeping media in step](NODE_MEDIA_TIME.md) |

## Development

| Topic | Document |
| --- | --- |
| Plan and architecture | [Implementation plan](IMPLEMENTATION_PLAN.md) |
| What was tested | [Validation log](VALIDATION.md) · [Performance measurements](PERFORMANCE_BENCHMARK.md) |
| Releases | [Building and verifying releases](RELEASES.md) · [Text shipped with a release](RELEASE_README.txt) · [Package list](dependencies.csv) |
| Name and icon | [Branding](BRANDING.md) · [Name ideas](NAME_IDEAS.md) |
| Research on other tools | [Overview](ALTERNATIVES_REVIEW.md) · [Individual analysis](ALTERNATIVES_DEEP_DIVE.md) · [Workflows and requests](ALTERNATIVES_WORKFLOWS_AND_REQUESTS.md) · [November update](ALTERNATIVES_UPDATE_2026_11.md) · [December update with Ultimate VJ](ALTERNATIVES_UPDATE_2026_12.md) · [Workflow review](WORKFLOW_REVIEW_2026_11_18.md) · [Resolume effects](EFFECT_RESEARCH.md) |
