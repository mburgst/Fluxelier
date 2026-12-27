# Comparison update · December 27, 2026

This round had two questions: which functions of other tools support what makes Fluxelier different, and what does Ultimate VJ offer that is still missing here. It continues the [short comparison](ALTERNATIVES_REVIEW.md), the [individual analyses](ALTERNATIVES_DEEP_DIVE.md) and the [review of November 2026](ALTERNATIVES_UPDATE_2026_11.md).

## What makes Fluxelier different

> **One set for the stage and for the screens. Local, open source, on one computer or several, and able to run on its own.**

A VJ mixer usually stops where an evening without an operator begins, and signage software usually needs a cloud account and cannot mix. Fluxelier covers both with the same media, effects and outputs. Functions that strengthen one of these points come first:

| Point | Already there | Missing before this round |
| --- | --- | --- |
| Stage and screens | VJ and Presentation mode in one application | a schedule for slides, more than one feed per computer |
| Runs on its own | cues with Follow, playlists, render nodes that continue alone | an autopilot for VJ sets, a start without an operator |
| Local, from anywhere in the room | OSC on the same computer, MIDI, node control | a remote control for phones without an app or a cloud |
| Open source | MIT, no account, no download at startup | |

## Method and clean room

Only public pages were read: manuals, feature lists, comparison pages, news and forum discussions. No other program was downloaded, installed, decompiled or tested for this round, and no source code of another tool was opened. Everything in Fluxelier is designed and written independently. Functions are described in our own words, and names, shaders, artwork and presets of other products are not used.

Statements about other products describe what their pages said in December 2026. A function that is not mentioned there can still exist.

## Ultimate VJ

[Ultimate VJ](https://ultimatevj.com/) is a clip mixer by Walz Media. It is free, including paid shows, but [not open source](https://ultimatevj.com/docs/faq/general/), because its core comes from a proprietary engine. The Windows version is young: public beta 0.1.6 of December 21, 2026. It needs 64-bit Windows 10 or later and a graphics card with Vulkan 1.3. There is a separate edition for Apple Silicon.

### What it covers

Sources: [features](https://ultimatevj.com/features/), [mixing and effects](https://ultimatevj.com/docs/windows/mixing-and-effects/), [media and shaders](https://ultimatevj.com/docs/windows/media-and-shaders/), [audio, control and API](https://ultimatevj.com/docs/windows/audio-control-and-api/), [outputs](https://ultimatevj.com/docs/windows/outputs-spout-ndi-recording/), [sets and troubleshooting](https://ultimatevj.com/docs/windows/sets-storage-and-troubleshooting/), [keyboard and MIDI](https://ultimatevj.com/docs/control/keyboard-and-midi/).

| Area | Ultimate VJ for Windows | Fluxelier before this round |
| --- | --- | --- |
| Clip start | normal, while held, or on and off; launch grid of 1 or 2 beats and 1, 2 or 4 bars | normal; next beat or next bar |
| Clip change | 52 transitions, an autopilot by time, beats or loop count | a fade per layer; dissolve, wipe and push in Presentation mode |
| Layers | nested groups with effects, solo, an empty clip as an adjustment layer | two groups with effects and a crossfader |
| Effects | 59 effects, up to 64 per chain, 24 layer blend modes | 81 effects, 24 blend modes |
| Modulation | oscillators, random hold, envelopes, clip position, three audio bands and seven audio drivers | LFOs, macros, gesture looper, clip keyframes, three audio bands |
| Decoding | DXV3, HAP, H.264, HEVC and AV1 on the graphics card | FFmpeg on the CPU |
| Mapping | crop, corner pin, a curved mesh of up to 24 × 24 points, soft edges; no slice masks on Windows | crop, corner pin, polygon masks, soft edges |
| LEDs | Art-Net 4 | none |
| Exchange | Spout2, NDI 6 with a separately installed runtime | Spout, virtual camera |
| Sound | plays the sound of files, records AAC | no sound output by design, records AAC |
| Tempo | tap, estimate from the music, Ableton Link; no MIDI clock | tap, estimate from the music, MIDI clock |
| Controllers | 18 recognized models, feedback, keyboard learn | Akai APC mini mk2, MIDI learn, keys only for node patches |
| Interfaces | OSC, local REST, WebSocket and MCP | OSC and OSCQuery |

### What Fluxelier has and its pages do not mention

- **Presentation mode** with an independent playlist per screen. The [use cases](https://ultimatevj.com/use-cases/) name clubs, stages and streaming, not bars, signage or unattended playback.
- **Several computers.** Render nodes with set deployment, a coordinated start, shared media time and monitoring. Ultimate VJ can pass a picture on through NDI.
- **Cues** with Prepare, Go, Follow and a rehearsal. The cue points there are positions inside one clip.
- **Cameras and capture cards** without a detour, and **MIDI clock**. Its own [comparison with Resolume](https://ultimatevj.com/compare/resolume/) lists both as missing.
- **Effect chains as presets** and **masks per output slice**, both missing in its Windows version.
- Node patches, local person and hand cutout, depth effects, virtual camera, clip keyframes, scene detection, YouTube and Shadertoy import, a show check, an edit lock.
- Source code under the MIT license, and OpenGL or Direct3D 11 instead of Vulkan 1.3.

### What we take from it as an idea

| Function | Decision |
| --- | --- |
| Hold and toggle starts, finer launch grid, solo, random modulation, keyboard learn | Small steps with an immediate use on stage. |
| Transitions between clips | The most visible gap. Own shaders that serve both modes and the autopilot. |
| Adjustment layer | Fits the existing effect chains. |
| Art-Net LEDs | Useful for bars and stages. Our version should also reach WLED controllers directly. |
| Curved mesh mapping | Extends the existing slices. |
| HAP and DXV on the graphics card | The largest technical gap. It needs a different path through the decoder and measurements on real graphics cards. |
| NDI | Open. The runtime is proprietary and would have to be installed separately by the user. |
| Ableton Link | Not planned. Its license does not fit an MIT project. MIDI clock and the music itself already set the tempo. |
| Sound output | Not planned. Fluxelier deliberately leaves the sound to the audio system of the venue. |

## Other tools in this round

| Tool | What its pages describe | Meaning for Fluxelier |
| --- | --- | --- |
| [Resolume Autopilot](https://resolume.com/article/153) | Clips advance by time, beats or the end of the clip, in order or at random. One random mode plays every clip once before it repeats. A start by hand always wins. | The same rule for manual starts. One place for the settings instead of several levels that can contradict each other. |
| [Phosphor](https://phosphorvj.com/guides/installation-that-runs-itself/), open source, Apple Silicon | Opens the show at login, puts the outputs back on their screens, changes clips on its own and is controlled from a phone through a QR code. A schedule by time of day is not mentioned. | Confirms the direction. The combination with a schedule, playlists and several computers is ours. |
| [Screenly](https://www.screenly.io/blog/2026/07/29/simpler-way-to-schedule-your-content/) | Rules with a date range, a time and weekdays, summarized in plain text. Impossible plans are reported. | A rule per slide with the same three parts and a readable summary. Times after midnight have to be clear, because bars are open then. |
| Bar signage, for example [Fugo](https://www.fugo.ai/industries/bar-digital-signage/) | Happy hour menus that switch by time, changes from a phone. Hosted, with a subscription per screen. | The same evening without a cloud account. |
| [WLED](https://kno.wled.ge/interfaces/ddp/) | Receives pixels over the network through DDP, and also through Art-Net and E1.31. | One more output that needs no lighting console. |

## Result of this round

The [implementation plan](IMPLEMENTATION_PLAN.md) and the [feature description](FEATURES.md) show what has been built since. Each function has its limits listed there.
