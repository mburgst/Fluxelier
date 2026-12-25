# Fluxelier

[![Build](https://github.com/mburgst/Fluxelier/actions/workflows/build.yml/badge.svg)](https://github.com/mburgst/Fluxelier/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

**A live visual mixer for Windows.** Launch clips from a matrix, mix up to eight layers, process them with effects and send the result to several outputs or computers. Written in C# with .NET 10, Avalonia and OpenGL, without a game engine.

![Clip matrix with the bundled demo set](docs/images/matrix.png)

## Features

| Area | What you get |
| --- | --- |
| **Matrix and layers** | 8 layers with up to 64 clips each, a blend mode per clip, A/B groups, launches in time with the set tempo · [Matrix](docs/CLIP_MATRIX.md) |
| **Sources** | Video, GIF, images, generators, live cameras, Spout, GLSL, ISF and Shadertoy shaders, YouTube import · [Live inputs](docs/LIVE_INPUTS.md) |
| **Effects** | 81 GPU effects per clip, layer, group and master, plus local cutouts and depth estimation with ONNX · [Effects](docs/EFFECTS.md) |
| **Node patches** | Wire sources, effects and mixers freely and launch the result as a clip · [Node patches](docs/NODE_PATCHES.md) |
| **Show** | Cues with Prepare/Go and Follow, show check, recovery, presentation mode · [Show](docs/SHOW_PLAYBACK.md) |
| **Control** | MIDI learn with pickup, a profile for the Akai APC mini mk2, OSC/OSCQuery, macros and audio analysis · [MIDI](docs/MIDI_CONTROL.md) · [Perform](docs/PERFORMANCE_CONTROLS.md) |
| **Output** | Multiple windows, slices, warping, soft edges, color correction, Spout, virtual camera · [Output mapping](docs/OUTPUT_MAPPING.md) |
| **Network** | Render nodes with pinned TLS, set deployment and shared media time · [Nodes](docs/NETWORK_NODES.md) |

The [full description](docs/FEATURES.md) covers every feature, how to use it and the known limits.

## Requirements

- Windows 10 or 11, x64, with a current graphics driver. The virtual camera needs Windows 11.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build, otherwise the .NET 10 Runtime
- [Visual C++ Redistributable x64](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist) for MIDI, hand detection and depth effects
- FFmpeg for video, GIF and cameras. The script below installs it locally.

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

## Project layout

| Project | Purpose |
| --- | --- |
| `src/Fluxelier.Core` | Mixing logic, sets, cues and undo, independent of UI, MIDI and FFmpeg |
| `src/Fluxelier.Media` | Decoders, live inputs, import, Spout and ONNX models |
| `src/Fluxelier.Midi` | MIDI devices and the controller profile |
| `src/Fluxelier.Network` | Node protocol, OSC, discovery and clock alignment |
| `src/Fluxelier.Desktop` | Avalonia interface and OpenGL renderer, grouped into folders by feature |
| `src/Fluxelier.Node` | Lightweight launcher for a render node |
| `src/Fluxelier.DemoAssets` | Generates the bundled demo media |
| `native/` | C++ sources of the Spout bridge and the virtual camera |

The project used to be called **VideoMixer**. The data folder (`%LOCALAPPDATA%\VideoMixer`), environment variables (`VIDEOMIXER_*`) and protocol identifiers keep the old name so that existing sets, media and nodes continue to work.

## Testing

```powershell
./scripts/Verify.ps1        # build, unit tests and media tests
./scripts/Verify.ps1 -Gpu   # also runs the GPU and UI suite and briefly opens test windows
```

GitHub Actions builds every push to `main` on Windows and runs the unit tests, the media tests and the GPU and UI suite with software rendering. On your own computer, the GPU suite needs an interactive Windows session and enough screen space. It is tested at 1920 × 1080 pixels. `scripts/Publish-Release.ps1` creates versioned packages ([process](docs/RELEASES.md)).

Further reading: [implementation plan](docs/IMPLEMENTATION_PLAN.md) · [validation log](docs/VALIDATION.md) · [performance measurements](docs/PERFORMANCE_BENCHMARK.md)

## License

The project's own code, generators and demo media are available under the [MIT License](LICENSE). Libraries, models and native components keep their own licenses, see the [third-party notices](THIRD_PARTY_NOTICES.md). The same applies to imported media and shaders.
