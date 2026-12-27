# Windows releases · from 0.16

Every new version receives a local release build in `artifacts/releases/`. The current package `Fluxelier-0.73.0-win-x64.zip` contains `Fluxelier.exe`, `Fluxelier.Node.exe` and the virtual camera `Fluxelier.VirtualCamera.dll`. The ZIP and `.zip.sha256` are in the same release directory. Extract the ZIP completely and keep both EXEs together with their DLLs and demo files in the same folder. Old release folders are kept. Publishing happens locally.

## Requirements to start

Since 0.20, the same folder also contains `Fluxelier.Node.exe`. It starts the named host/render mode; `--name`, `--port` and `--no-discovery` are described in [NETWORK_NODES.md](NETWORK_NODES.md). Both EXEs share libraries, media and artwork. The release test checks both apphosts with an isolated runtime, both abort paths without a runtime as well as metadata and icons. The published GPU/UI suite runs through the node apphost; its network tests only bind loopback.

Windows x64 with **Microsoft.NETCore.App 10.0.x**. The normal .NET 10 Runtime is sufficient; a matching Desktop Runtime or an SDK contains it as well. Other major versions or an x86 runtime alone are not sufficient. The SDK is only needed for developers/builds. Suitable newer 10.0 patches are used (`LatestPatch`).

For **Hand Cutout** and the model-based depth effects, ONNX Runtime additionally needs the Microsoft Visual C++ Redistributable for x64, and so does the MIDI library from DryWetMidi 9. The package contains the local models and the CPU inference libraries. The Spout bridge uses Direct3D 11 and requires SSSE3. [.NET package](https://www.nuget.org/packages/Microsoft.ML.OnnxRuntime/1.32.0) · [Windows requirements of ONNX Runtime](https://onnxruntime.ai/docs/install/#requirements) · [Spout and model-based depth](SPOUT_DEPTH.md)

The native apphost EXE looks for the installed runtime before C# or Avalonia start. If .NET or the required framework is missing, the Windows error message with version/architecture and an installation hint appears; the start is aborted. No custom managed check that would itself need .NET first. No automatic download or installer. Technical basics: [Microsoft: framework-dependent publishing](https://learn.microsoft.com/en-us/dotnet/core/deploying/) and [app startup errors](https://learn.microsoft.com/en-us/dotnet/core/runtime-discovery/troubleshoot-app-launch?pivots=os-windows).

FFmpeg for video/image/GIF and ffprobe for metadata are set up separately. The built-in generators and local shaders work without these programs. The release only contains the optional script `setup/Install-Ffmpeg.ps1`, which has to be run explicitly, no codec binaries. Further notes: `START_HERE.txt` in the release.

If .NET is missing completely, the native Windows dialog calls its installation offer ".NET Desktop Runtime". This also contains the required runtime; the smaller normal .NET 10 x64 Runtime is sufficient for Fluxelier and has been tested separately as the only runtime.

## Build process

Related changes are collected for a new version. In between, the affected projects are built and tested specifically, with a GPU test for shader changes. The release script runs the complete suite for the collected state.

A development computer with the .NET SDK according to `global.json`, PowerShell 7.2+ and, for GPU tests, an interactive Windows session as well as a separately installed local FFmpeg:

```powershell
dotnet build Fluxelier.slnx
./scripts/Publish-Release.ps1 -Gpu
```

The script performs the normal locked restore/build/test checks, publishes with `Properties/PublishProfiles/Windows-x64.pubxml`, adds demo data/licenses/documentation, checks the start and optionally the complete GPU suite with the **published EXE**. `-Gpu` is intended for new version deliveries; without this switch, no GPU test is claimed. The version source is `Directory.Build.props`; assembly, EXE file version, interface and manifest receive the same version. Update the version and documentation before the next delivery. An existing version folder is not overwritten.

Product package: `SelfContained=false`, `UseAppHost=true`, no trimming/single-file bundling. Native rendering and runtime resolution stay comprehensible this way. The x64 package contains no .NET runtime/SDK, FFmpeg/YouTube programs, PDB files, macOS/Linux native libraries or the unused preview DLL of the Windows MIDI Services. The normal build outputs keep their symbols for development.

Only completely tested staging outputs are adopted as a new version folder. The ZIP and SHA256 file are added. The file manifest records relative paths, sizes and SHA256 as well as the SDK/runtime requirement and the tests performed. ZIP hashes detect damage, they are not signatures; the EXE is currently not code-signed. The process pins dependencies and build parameters but, because of timestamps/ZIP metadata, claims no byte-identical archives from different runs.

Delivery stays local. There are no saved source snapshots of earlier development states here; no builds are created from them and passed off as old versions afterwards.

## Diagnostics and verification

**Fluxelier ▾ → System info…** shows the app/runtime version, architecture, GPU, detected media tools and log path. The text can be checked before copying; no sessions, API keys, node invitations or complete environment variables are included. Paths can contain user names. Changes to tools require an app restart.

For headless startup diagnostics without GPU/MIDI initialization:

```powershell
.\Fluxelier.exe --system-info .\system-info.json
```

`scripts/Verify-Release.ps1 -Directory <Releaseordner> -Gpu` checks the package again. It copies existing .NET 10 files offline into its own temporary runtime folder **without an SDK/Desktop Runtime**, only restricts the child process environment and checks the runtime actually used. Further child processes test an installation without the framework and an empty .NET folder: error message, error code, no execution of the managed entry point. The machine installation and registry stay unchanged. In these automated error cases, the native dialog is suppressed and its diagnostics are checked on stderr.

The GPU test uses the copied runtime, locally set up FFmpeg tools, generated fixtures and loopback nodes. From 0.72.0, it checks Spout and the depth effects through the packaged node apphost. The desktop apphost additionally checks Program and cue operation at 1100 × 720. From 0.73.0, it checks the image path from Program to the virtual camera on Windows 11. The reports are in `artifacts/release-verification.json` and `artifacts/release-gpu/`.
