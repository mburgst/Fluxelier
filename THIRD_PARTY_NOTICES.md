# Third-party components

## Virtual Windows camera

`Fluxelier.VirtualCamera.dll` contains our own MIT code from `native/VirtualCamera` and uses the Media Foundation built into Windows 11. The build script `scripts/Build-VirtualCamera.ps1` uses LLVM-MinGW 20261202 x64 UCRT. The SHA-256 of the DLL is `57833BEC24534506F1BDCD7ABC44C3EEBC13102C125E325EEC1AD2E3BA45B575`. The statically linked runtime parts are documented in `licenses/SpoutBridge-LLVM-LICENSE.txt` and `licenses/SpoutBridge-COPYING.*`. [Microsoft Media Foundation](https://learn.microsoft.com/en-us/windows/win32/api/mfvirtualcamera/nf-mfvirtualcamera-mfcreatevirtualcamera) · [LLVM-MinGW](https://github.com/mstorsjo/llvm-mingw/releases/tag/20261202)

## SpoutDX and Depth Anything V2

The Windows x64 library `Fluxelier.SpoutDX.dll` contains our own C ABI adapter under MIT and the unchanged SpoutDX SDK source code (BSD-2-Clause, SDK version 2.007.018). The adapter and build script are in `native/SpoutBridge` and `scripts/Build-SpoutBridge.ps1`. The script checks the SDK archive for commit `6b68a5b4fdeca6130b851e5f9366467a844860e5` against SHA-256 `933AE8753F3FDAAE5E8CF2CAD20783289C0E0BF64D9FC4E1ED01AD91E6FB235D`. The bridge was built with LLVM-MinGW 20261202 x64 UCRT. Its SHA-256 is `05C2FD7BA2CC3541D6E04A2ACFB2AFB4E0341973D3BEC252EDA4E1E2B1C0EB81`. The statically linked runtime parts and Spout are documented in `licenses/SpoutBridge-*` and `licenses/Spout2-LICENSE.txt`. [Spout SDK](https://github.com/leadedge/Spout2/tree/6b68a5b4fdeca6130b851e5f9366467a844860e5) · [LLVM-MinGW](https://github.com/mstorsjo/llvm-mingw/releases/tag/20261202)

The included model `DepthModels/depth-anything-v2-small-q4.onnx` is the unchanged Q4 export of Depth Anything V2 Small by the ONNX Community. Size 27,404,416 bytes, SHA-256 `5D55B02762E1907589158AF3E366BD61DDF648155852A07BBF5E3A074639FCF8`. The original model and export are licensed under Apache-2.0. The license text is in `licenses/Depth-Anything-V2-Small-LICENSE.txt`. The inference uses the ONNX Runtime package that is already pinned. [Original model](https://huggingface.co/depth-anything/Depth-Anything-V2-Small) · [Pinned ONNX export](https://huggingface.co/onnx-community/depth-anything-v2-small/blob/4472b7362082ad9968fee890ca0f1e5aca36b93d/onnx/model_q4.onnx)

## Hand Cutout and video cutout

The local hand cutout uses two FP32 models from the OpenCV Zoo. The model weights are licensed under Apache-2.0. The release contains the original files as well as the license texts of both model directories in `licenses/`. [OpenCV Zoo](https://github.com/opencv/opencv_zoo/tree/48b10fa505aeb51fbd127fc60a5c660040e823b7/models)

| Model | SHA-256 |
| --- | --- |
| [MediaPipe Palm Detection](https://github.com/opencv/opencv_zoo/tree/48b10fa505aeb51fbd127fc60a5c660040e823b7/models/palm_detection_mediapipe) `palm_detection_mediapipe_2023feb.onnx` | `78ff51c38496b7fc8b8ebdb6cc8c1abb02fa6c38427c6848254cdaba57fcce7c` |
| [MediaPipe Hand Pose Estimation](https://github.com/opencv/opencv_zoo/tree/48b10fa505aeb51fbd127fc60a5c660040e823b7/models/handpose_estimation_mediapipe) `handpose_estimation_mediapipe_2023feb.onnx` | `db0898ae717b76b075d9bf563af315b29562e11f8df5027a1ef07b02bef6d81c` |

The video cutout additionally uses the FP32 model `human_segmentation_pphumanseg_2023mar.onnx` with 6,163,938 bytes and SHA-256 `552d8a984054e59b5d773d24b9b12022b22046ceb2bbc4c9aaEaceb36a9ddf24`. The model weights by PaddlePaddle are licensed under Apache-2.0. The version comes from the OpenCV Zoo. The release contains the unchanged license text `licenses/OpenCV-Zoo-PP-HumanSeg-LICENSE.txt`. [Original model in the OpenCV Zoo](https://huggingface.co/opencv/human_segmentation_pphumanseg/blob/e876e63603f6c65c1a22576bfd5fc7c07ecf9eb9/human_segmentation_pphumanseg_2023mar.onnx) · [License](https://huggingface.co/opencv/human_segmentation_pphumanseg/blob/e876e63603f6c65c1a22576bfd5fc7c07ecf9eb9/LICENSE)

The CPU inference uses `Microsoft.ML.OnnxRuntime` 1.32.0 and the transitive packages `Microsoft.ML.OnnxRuntime.Managed` 1.32.0 and `System.Numerics.Tensors` 9.0.0. All three packages are licensed under MIT. The lock files pin the versions of the binaries. The license texts and third-party notices are in `licenses/`. [ONNX Runtime as a NuGet package](https://www.nuget.org/packages/Microsoft.ML.OnnxRuntime/1.32.0) · [Source code of ONNX Runtime](https://github.com/microsoft/onnxruntime/tree/fab30a46491a40f5e4c968b80e8a59acbbb91b53) · [Source code of the .NET Runtime](https://github.com/dotnet/runtime/tree/9d5a6a9aa463d6d10b0b0ba6d5982cc82f363dc3)

## Version notes

Version 0.71.0 adds the shaded Luma Mesh surface with our own C#/GLSL code under MIT. The surface mode uses the existing Avalonia/Silk.NET renderer.

Version 0.70.0 adds Luma Mesh with our own C#/GLSL code under MIT. The effect and the synthetic test sources use the existing Avalonia/Silk.NET renderer. [Concept reference](docs/EFFECTS.md#luma-mesh)

Version 0.69.0 adds Pixel Sorting and Retro Palette with our own C#/GLSL code under MIT. The effects use the existing render libraries. The fixed RGB reference values for the VIC-II correspond to Philip Timmermann's Pepto PAL calculation. [Reference values](https://raw.githubusercontent.com/VICE-Team/svn-mirror/main/vice/data/C64/pepto-pal.vpl) · [Hardware and palette sources](docs/EFFECTS.md#retro-palette)

Version 0.68.0 adds Slit Scan with our own C#/GLSL code under MIT. The image history and synthetic test sources use the existing Avalonia/Silk.NET renderer. [Concept references](docs/EFFECTS.md#slit-scan)

Version 0.67.0 adds Light Leak and Tilt-Shift with our own C#/GLSL code under MIT. Both use the existing Avalonia/Silk.NET renderer and synthetic test images. [Concept references](docs/EFFECTS.md#light-leak-and-tilt-shift)

Version 0.66.0 adds the management of stored camera assignments with our own C# code under MIT. The dialog and the local library use the existing .NET and Avalonia libraries.

Version 0.65.0 adds reusable input assignments for camera profile packages with our own C# code under MIT. Source identifiers, the local library and the import dialog use the existing .NET and Avalonia libraries.

Version 0.64.0 adds package import and export for camera profiles with our own C# code under MIT. JSON storage, file selection and assignment use the existing .NET and Avalonia libraries.

Version 0.63.0 adds the import and export of single camera profiles with our own C# code under MIT. JSON storage and file selection use the existing .NET and Avalonia libraries.

Version 0.62.0 adds the camera profile library with our own C# code under MIT. The profile storage and dialogs use the existing .NET and Avalonia libraries.

Version 0.61.0 adds the local measurement for automatic camera matching with our own C# code under MIT. Image samples and the preview use the existing capture and Avalonia libraries.

Version 0.60.0 adds manual camera matching with our own C#/GLSL code under MIT. The correction in the already decoded SDR image and the synthetic test sources use the libraries documented for 0.59.0.

Version 0.59.0 adds HSL Color Mixer with our own C#/GLSL code under MIT. The correction and the synthetic test images use the libraries documented for 0.58.0.

Version 0.58.0 adds Vintage Glass and Anamorphic Streaks with our own C#/GLSL code under MIT. The two effects and synthetic test images use the libraries documented for 0.57.0.

Version 0.57.0 adds Golden Hour, Matte Editorial, Bleach Bypass and Halation with our own C#/GLSL code under MIT. The photo looks use our own analytical color curves. Halation uses the existing Fluxelier Bloom path. The packages and licenses correspond to version 0.56.0.

Version 0.56.0 adds Fluid warp, Image / text mask, Relief light and HUD Scanner with our own C#/GLSL code under MIT. The import uses the existing PNG decoder from SkiaSharp 3.119.4. The references are demos by CNCD and Fairlight. [Number One / Another One](https://www.youtube.com/watch?v=TaEoAJw_0Zc) · [Sokia](https://www.youtube.com/watch?v=ilHnGKGPsy8) · [Ziphead](https://www.youtube.com/watch?v=Y_lm0cZOkeA)

Version 0.55.0 adds Contour lines, Beat multi-echo and particle lines with our own C#/GLSL code under MIT, existing packages and synthetic test images. The visual references come from two public demos by CNCD and Fairlight. [Sokia](https://www.youtube.com/watch?v=ilHnGKGPsy8) · [Ziphead](https://www.youtube.com/watch?v=Y_lm0cZOkeA)

Version 0.54.0 implements Prismatic shards, Light rays and Image to particles in our own C#/GLSL code under MIT. The effects and synthetic test images use the existing Avalonia/Silk.NET renderer and the checked package versions. The demo serves as a visual reference. [Number One / Another One by CNCD and Fairlight](https://www.youtube.com/watch?v=TaEoAJw_0Zc)

Version 0.50 implements the color mapping, image comparison and matrix search with our own MIT code. The manuals of Notch, VIDVOX and Derivative served as concept references. The existing libraries and our own test media are sufficient for implementation and tests. [Notch Tritone](https://manual.notch.one/2026.2/en/docs/reference/nodes/post-fx/colour/tritone/?versionRedirect=2026.1) · [Notch Frame Difference](https://manual.notch.one/2026.2/en/docs/reference/nodes/post-fx/image-processing/frame-difference/?versionRedirect=2026.1) · [VDMX Media Bin](https://docs.vidvox.net/vdmx/vdmx_plugins#media-bin) · [TouchDesigner Search Dialog](https://derivative.ca/UserGuide/SearchReplace_Dialog)

Version 0.49 uses existing Avalonia components for the dialog layout and touch targets. Our own style centers the box in the included Fluent theme. The existing package and license versions still apply. [Avalonia 12.1.5 Checkbox](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Themes.Fluent/Controls/CheckBox.xaml)

Version 0.48 uses existing Avalonia components and our own MIT code for the direct group selection and its preview in the matrix. The existing package and license versions still apply.

Version 0.47 uses existing Avalonia components and our own MIT code for range and clip groups in schema 18. The existing package and license versions still apply.

Version 0.46 uses existing Avalonia components and our own MIT code for matrix color groups. The color selection and the storage in schema 17 need no additional dependencies.

Version 0.45 uses the existing Avalonia components and our own MIT code for the horizontal scrolling of the matrix. The USGS video serves the separate local loop test. The regular suite uses generated test media.

Version 0.44 adds our own MIT code for the local dissolve detection. The existing FFmpeg build provides the analysis images. The regular tests use our own artificial patterns. The USGS video is an external test medium and not part of the release.

For adopting chapters, version 0.43.1 uses the existing YouTube metadata and our own MIT code. The publicly released local online test media belong to the test setup outside the regular offline suite. They are not release or demo assets. The tools and package licenses that are already pinned still apply.

Version 0.43 uses our own MIT code for write protection and cue operation. The extended YouTube import uses the existing, separately set up yt-dlp with EJS and FFmpeg/ffprobe. No new packages, native tools or third-party assets are added. The long import tests use generated material.

Version 0.42 uses DirectShow in the FFmpeg build that is already set up separately. The Windows device list, resource management and time-based GLSL effects are our own MIT code. OBS Virtual Camera is an optional external video input through Windows. The packages and licenses correspond to version 0.41.

Version 0.41 uses the scene detector `scdet` of the existing, separately set up FFmpeg. The retro effect stages, film look recipes and test images are our own MIT code. The looks use analytical curves and our own parameter values. The packages and licenses correspond to version 0.40.

Version 0.40 adds our own Avalonia styles, local preview dimming and keyboard operation. The existing Avalonia components and the project artwork are used. Manufacturer manuals in the workflow comparison serve as functional references. The packages and licenses correspond to version 0.39.

Version 0.39 adds our own immutable output calibration, fit/fill calculation, Avalonia operation and GLSL edge/color correction. No new direct/transitive packages, native tools, third-party assets or downloads. Existing lock files and license texts apply unchanged. Synthetic overlap, color and geometry fixtures are our own MIT code; no effect or UI code is adopted from reference products.

Version 0.38 adds our own C# node monitoring, a separate pinned TLS image channel and a limited GL readback in the existing renderer. RGB24/Base64 and Avalonia bitmaps need no additional codec/network library. No new direct/transitive packages, native tools, third-party assets or downloads. Existing license texts and lock files stay valid; synthetic shader/video fixtures are our own MIT content.

Version 0.37 adds our own C# media time/drift control, limited FFmpeg frame pacing and Avalonia diagnostics with existing components. No new direct/transitive package versions, native tools, downloads or third-party media. The extended research on alternatives/user requests only uses public primary sources as concept references; no third-party code or presets were adopted. Our own generated video/GIF/shader fixtures and synthetic clocks/loopback connections test the scope.

Version 0.36 adds our own C# time measurement, estimation of monotonic clock offsets, Arm/Commit deadlines and Avalonia time diagnostics. Uses the existing .NET TimeProvider/TLS, the existing owner cycle and media pool. No new direct/transitive packages, native components, downloads or third-party assets. Our own deterministic clock/loopback and media fixtures; no direct code migration.

Version 0.35 adds our own C# cue coordination and Avalonia operation on the existing authenticated TLS and media path. No new direct/transitive packages, native tools, downloads or third-party assets. Existing lock files stay valid; tests use our own generated media and loopback. No code migration from third-party products.

Version 0.34 adds our own C# deployment/transfer/backup and operating logic on the existing .NET TLS/cryptography/ZIP and package path. No new direct/transitive packages, native tools or downloads. Our own loopback/media fixtures, no direct code migration. Imported sources and their attributions are transferred unchanged.

Version 0.33 adds our own C# output profiles, homography calculation, Avalonia mapping operation and an original GLSL output pass. No new direct/transitive packages, native tools, third-party assets or downloads. Existing lock files and licenses apply unchanged; reference shaders and test patterns are self-made. Concepts are implemented independently, without code migration from compared products.

Version 0.32 adds our own C# loop preparation, cue follow actions and an original GLSL source image dissolve with existing media/render components. No new direct/transitive packages, native tools, third-party assets or downloads. Compared with 0.31, the same 31 product packages with identical versions and SHA512 values are present. Video/GIF/alpha test fixtures are generated with our own test code and the separately set up FFmpeg.

Version 0.31 adds our own C# preparation/cue/group logic and an original GLSL dissolve on the existing renderer. Native decoding still uses the separately set up FFmpeg; no new library, no plugin, no download and no third-party demo assets. The product graph stays at the same 31 package versions and SHA512 values as 0.30. Test videos and reference shaders are self-made; no direct code migration from alternative products.

Version 0.30 adds our own C# macros, XY operation, numeric LFO evaluation, selective looks and a limited gesture looper. Existing .NET/Avalonia/render/MIDI components and immutable collections from the runtime; no new direct/transitive packages, native libraries, third-party assets or downloads. Concepts are implemented independently, without code migration or adopted UI templates. Test media and reference shaders are our own synthetic fixtures.

Version 0.29 adds our own recovery/preflight/diagnostics, poster and operating logic on existing .NET/Avalonia/FFmpeg paths. No new direct/transitive packages, native components, third-party assets or downloads. Lock files and license texts stay unchanged. Concepts from the comparison of alternatives are implemented independently; no direct code migration.

Version 0.28 adds our own C#/GLSL implementations of an independent clip preview, beat pulse/motion effects and four original presets. The comparison of alternatives uses public product documentation as a source of ideas, explicitly no direct code migration, third-party shaders, UI templates or assets. No new direct/transitive packages, native components or startup downloads; lock files and existing notices stay unchanged. Imported media keep their existing origin/license.

Version 0.27 adds our own collection editor for video/GIF excerpts and atomic placement based on the existing core/Avalonia/media components. Our own C# code and synthetic test fixtures under MIT; no new direct/transitive packages, native libraries, third-party media or startup downloads. Shared sources keep their origin and licenses unchanged.

Version 0.26 adds our own effect preset library with atomic JSON persistence and an isolated GPU demo preview. Our own C# code, existing generators and synthetic test media under MIT. Only existing .NET/Avalonia/render components; no new direct/transitive packages, native libraries, third-party content or downloads. The personal preset library changes no media licenses or attributions.

Version 0.25 adds our own visual clip excerpt editor, serialized still previews and a limited in-memory cache. Existing Avalonia/.NET and the FFmpeg/ffprobe that is already set up separately; no new direct/transitive packages, native tools or downloads. Our own synthetic video/GIF fixtures stay MIT, imported media keep their existing rights and attributions.

Version 0.24 adds our own four-stage SDR bloom pipeline with a separable 13-tap binomial filter, two original glow presets and a preserved expansion state of the parameters. Our own C#/GLSL code and synthetic test fixtures under MIT. No new direct/transitive packages, native components, third-party assets or startup downloads; existing license obligations and package lock files stay unchanged.

Version 0.23 adds an original GLSL shape mask shader, RGB/hex color operation and a limited GPU readback in the existing render callback. No new color picker library, NuGet packages, native components, third-party assets or downloads. Test colors/shaders and dialogs are our own MIT code. The product package versions and content hashes stay unchanged.

Version 0.22 adds original luma/chroma key and transform shaders, named effect parameters and UI corrections. No new direct/transitive packages or native components. Immutable collections come from the existing .NET runtime. Our own layout uses the existing Avalonia properties; reference for the scroll bar geometry: [Avalonia 12.1.5 ScrollViewer](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Themes.Fluent/Controls/ScrollViewer.xaml). No third-party template or effect code adopted.

Version 0.21 adds our own clip range/playback logic with the FFmpeg/ffprobe that is already set up separately. No new packages, codec binaries, models or startup downloads. The Resolume research in `docs/EFFECT_RESEARCH.md` uses public documentation as a functional reference; no commercial shaders, effects, assets or software were adopted. Imported videos/YouTube files keep their existing origin and license; non-destructive excerpt information does not change them.

Version 0.20 adds a separate node apphost and IPv4 LAN discovery with existing .NET libraries (sockets, JSON, cryptography). No new direct or transitive package versions, native libraries or startup downloads. The node package graph is identical to the desktop package graph; both apphosts share the same shipped files and license texts. The new node lock file pins this graph including win-x64. Discovery only contains the instance name/ID and endpoint metadata, no imported third-party content.

As of November 6, 2026. Project code: MIT. This overview does not replace the complete license texts for a later binary distribution.

Version 0.19 adds original GLSL blend implementations, clip persistence and Avalonia layouts without new direct/transitive packages, native components or third-party media. Mathematical reference for standard blends: [W3C Compositing and Blending Level 1](https://www.w3.org/TR/compositing-1/#blending). Master fader distances use existing theme resources from [Avalonia 12.1.5 Slider](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Themes.Fluent/Controls/Slider.xaml); no third-party control template adopted. Our own implementation and test shaders stay MIT.

Version 0.18 adopts Fluxelier as the provisional product name. The existing project icon, media, license texts and dependencies are kept. No new packages or external content. Historical references to VideoMixer mean the same project; source attributions and third-party licenses are not rewritten by the change of name.

Version 0.17 adds a project icon created with the integrated Imagegen tool without including third-party/reference images. The unchanged master PNG, prompt and origin are documented in `docs/BRANDING.md`; the project graphic is provided under MIT like our own assets. The size and ICO conversion happens locally with existing Windows/.NET components. No new packages, native tools or network dependencies at runtime. Name suggestions are not yet a product renaming or a promise of availability.

Version 0.16 adds framework-dependent Windows x64 releases and system information without new product dependencies. Package versions stay unchanged; the desktop lock file additionally contains the win-x64 target graph. The native apphost comes from the .NET SDK used, under its MIT license; the runtime/SDK itself is not shipped. Native Windows render and MIDI libraries stay part of the application. Debug symbols, macOS libraries and the unused 32-bit MIDI library are removed from this x64 package. In addition to the existing native notices, the original MIT texts of Avalonia, Silk.NET, DryWetMidi, MicroCom, Tmds.DBus, SkiaSharp and .NET are in `licenses/`; the origin based on NuGet repository commits and SHA256 is in `licenses/release-license-sources.json`. Release packages contain these texts, product notices and the resolved package inventory. FFmpeg stays an optional separate setup and is not included in the ZIP.

Version 0.15 adds portable session packages with existing .NET libraries (`System.IO.Compression`, SHA256 and JSON). No new direct or transitive packages, native tools or downloads. Package files contain media imported by the user unchanged, with existing origin/attribution fields; their licenses stay independent. FFmpeg, downloaders and other programs are not packed.

## Directly used product packages

As of December 2026, after version 0.73.0: Avalonia 12.2.2 and DryWetMidi 9.0.0 (both MIT). The native packages of SkiaSharp, HarfBuzzSharp, ANGLE and ONNX Runtime stay unchanged, and so do their notices in `licenses/`. DryWetMidi 9 additionally puts a preview version of the Microsoft component `Windows.Devices.Midi2` into the build directory. Fluxelier uses WinMM and does not load it; the release script removes it from the package. Versions are managed centrally in `Directory.Packages.props`.

| Package | Version | License / source |
| --- | --- | --- |
| Avalonia.Desktop / Avalonia.Themes.Fluent | 12.2.2 | MIT – https://github.com/AvaloniaUI/Avalonia |
| Silk.NET.OpenGL | 2.23.0 | MIT – https://github.com/dotnet/Silk.NET |
| Microsoft.ML.OnnxRuntime | 1.32.0 | MIT – https://github.com/microsoft/onnxruntime |
| Melanchall.DryWetMidi | 9.0.0 | MIT – https://github.com/melanchall/drywetmidi |

Transitive: Avalonia modules, SkiaSharp, HarfBuzzSharp, MicroCom, Silk.NET.Core/Maths, Tmds.DBus.Protocol, the managed ONNX Runtime and Microsoft runtime helpers. The complete resolved package inventory is in `docs/dependencies.csv`. Exact graphs including content hashes are in the `packages.lock.json` files.

Avalonia.Angle.Windows.Natives contains ANGLE under BSD-3-Clause. SkiaSharp/HarfBuzzSharp are MIT-licensed bindings; the native libraries contain their own open-source components and notices (including BSD, MIT, Apache and the FreeType license). The complete notices shipped with the Windows packages in use are kept in `licenses/`. Before a distribution, also adopt the notices of the native artifacts that are actually packed. Paid Avalonia add-on products are not referenced.

## Development and tests

Version 0.14 adds our own C# data/import classes for portable shader packages and local static image channels. Decoding uses the FFmpeg/ffprobe tools that are already set up, GL samplers use the existing Silk.NET. No new NuGet packages, native components, downloads or third-party demo assets. Tests generate our own bitmap/RGBA fixtures; shaders and images of imported packages keep their stated author/license notes. [Khronos glTexParameter](https://wikis.khronos.org/opengl/GLAPI/glTexParameter) was consulted as a technical reference; no third-party shader code was adopted. Package versions, lock files and native distribution obligations stay unchanged.

Version 0.13 adds our own Shadertoy Image/Common importer with existing .NET HTTP/JSON/hash functions and the existing GPU renderer. No new NuGet packages, native tools or third-party demos. The API structure was traced using the publicly visible [SHADERed Shadertoy client](https://github.com/dfranx/PluginShadertoy/blob/master/Shadertoy.cpp); its implementation is not included. Regular tests only use self-made MIT shader code and controlled API responses. Imported third-party shaders keep their source text, origin, author and reported license, if any; missing information stays unknown and receives no MIT license through the import. No claim of a successful current online API query without a configured key.

Version 0.12 adds our own project `Fluxelier.Network` for optional node control. TCP, TLS, X.509 certificates, cryptographic randomness, SHA256 and JSON only use the existing .NET runtime. No additional NuGet packages, downloads, certificate authorities, services or media. The UI uses the Avalonia Fluent theme that is already included with our own color/size resources; no third-party slider template was copied. Basis for the theme resources used: [Avalonia 12.1.5 Slider](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Themes.Fluent/Controls/Slider.xaml) and [Fluent palettes](https://docs.avaloniaui.net/docs/styling/themes). Package versions and existing license obligations stay unchanged.

Version 0.11 adds twelve further original demo files for a total of 24. All motifs, animations and five additional GLSL shaders were created with our own C#/GLSL code, without third-party media, fonts or downloads. The existing local FFmpeg handles the encoding as before, now also BMP and lossless WebP with alpha. No new NuGet packages or tool installations. The code and generated demo media are licensed under MIT.

Version 0.10 adds our own C# value pickup, mapping management and learnable bank navigation with existing components. No new NuGet packages, native tools, downloads or third-party content; the APC protocol was not extended.

Version 0.9 adds our own C# beat clock, quantized launch commands, column launches and transport operation with existing .NET/Avalonia/MIDI components. No new packages, downloads or media. The new APC waiting display uses the color/brightness messages that are already integrated.

Version 0.5 adds an edit history, clip clipboard and six original effect presets without new external packages. The recipes consist of the existing original effect shaders and are licensed under MIT as well.

Version 0.6 adds a resource library, search, shared preview images and a cancellable file import with existing framework/project components. No further NuGet packages, native tools or third-party media were added. The library stores the source origin and attribution; imported user content receives no MIT license through this.

Version 0.7 adds media details and relinking without further NuGet packages or downloads. The metadata analysis uses `ffprobe` from the same FFmpeg package that is already set up locally. Its `-version`/`-L` outputs were checked: the same build `n9.0.2-47-gb204e94e90-20261104`, LGPLv3 or later, without `--enable-gpl`/`--enable-nonfree`. Like FFmpeg, ffprobe stays a separate tool that is not shipped in the Git repository; the following distribution notes apply accordingly.

xUnit 2.9.3 and the VS adapter 4.0.1: Apache-2.0; Microsoft.NET.Test.Sdk 18.11.0 and its components: MIT. They are not part of the product runtime. `xunit.abstractions` 2.0.3 uses the Apache-2.0 license linked upstream. The .NET SDK/runtime have their own MIT and third-party notices.

## FFmpeg

FFmpeg runs as a separate local tool. The Git repository contains no FFmpeg binaries. By default, `scripts/Install-Ffmpeg.ps1` selects the newest stable Windows x64 LGPL branch listed under [BtbN's named latest tag](https://github.com/BtbN/FFmpeg-Builds/releases/tag/latest). The installer checks the archive SHA-256, build options and license output, and records the exact origin and license information in `tools/ffmpeg/`. An existing local installation stays in place.

A clean installation on December 29, 2026 selected `n9.1-68-g08fe207199-20261228` and passed the installer checks. Its archive SHA-256 was `d4edabbfdedf4f8b4afa8c154f8d13412aa635e16302e4958db63e3f53b6cb92`. The named tag changes as new builds are published.

The checked local build is `n9.0.2-47-gb204e94e90-20261104`, with `--enable-version3`, without `--enable-gpl` or `--enable-nonfree`: **LGPLv3 or later**. The license is independent of the MIT license of our code. BtbN build scripts and FFmpeg binaries do not have identical licenses.

Passing this tool on later requires suitable license texts, corresponding sources and build information as well as compliance with the included libraries. The local installer alone does not fulfill these distribution obligations. Authoritative: https://ffmpeg.org/legal.html and the exact build artifacts. Codec/patent questions have to be assessed in addition to the software license.

## Optional YouTube tools · 0.8

The C# importer calls external, separately installed tools. `scripts/youtube-requirements.txt` records the versions and SHA256 of the two Python wheels; `Install-YoutubeTools.ps1` installs them into `tools/youtube/` without further extras. No PyInstaller release program and no global packages. No further NuGet dependencies.

| Component | Checked version | License / evidence |
| --- | --- | --- |
| yt-dlp, pure Python wheel | 2026.10.26 | Unlicense; `licenses/yt-dlp-2026.10.26-LICENSE.txt`; [upstream licensing](https://github.com/yt-dlp/yt-dlp#licensing) |
| yt-dlp-ejs | 0.8.0 | Unlicense AND MIT AND ISC according to the wheel metadata; `licenses/yt-dlp-ejs-0.8.0-LICENSE.txt` and `licenses/yt-dlp-ejs-0.8.0-BUNDLED-NOTICES.txt`; [upstream](https://github.com/yt-dlp/ejs/tree/0.8.0) |
| meriyah, included in the EJS script | 6.1.4 | ISC; complete notice in the bundle notice mentioned |
| astring, included in the EJS script | 1.9.0 | MIT; complete notice in the bundle notice mentioned |
| Python, existing external runtime | here 3.14.8, required ≥3.11 | PSF license and its own third-party notices; [Python licenses](https://docs.python.org/3/license.html) |
| Node.js, existing external runtime | here 24.21.0, required ≥22 | MIT and included third-party notices; [Node license file](https://github.com/nodejs/node/blob/v24.21.0/LICENSE) |

According to the [official setup](https://github.com/yt-dlp/yt-dlp/wiki/EJS), EJS needs a suitable JavaScript runtime; the app explicitly activates Node and disables remote component downloads. Python/Node are external runtimes provided by the user, not NuGet/product bundles. pip is only part of the setup. The locked wheels and their embedded license information were checked locally; their source/version evidence still has to be adopted for a later distribution. The yt-dlp PyInstaller binary packages, licensed under GPLv3+, are not used here. On November 5, 2026, the PyPI metadata of both locked versions reported no known vulnerabilities; this does not replace a future check.

On an explicit test call, the online function test downloads into the ignored `artifacts/` folder; these files are not part of the MIT demo media. The title, channel, origin and license reported by the provider are kept; the app grants no rights to imported media. FFmpeg/ffprobe and their distribution notes stay as described above.

## Not integrated yet

- FFmpeg.AutoGen: conceivable for a later decoder path, currently no dependency.
- Shaders from Shadertoy and downloaded media: not part of the project license. Do not ship unchecked third-party content as examples.

For the manual Shadertoy access, `Light Cycle` by noztol (`https://www.shadertoy.com/view/7XVSWG`) was read in the browser. Its code and media are not shipped and are not our own MIT demos. The browser button uses the existing Avalonia launcher; no browser/WebView packages or extensions are installed.

The eight demo generators, all 30 effect shaders, `samples/pulse.frag` and the 24 media in `samples/demos/` were created specifically for this project and are licensed under MIT. No Resolume, Shadertoy or other third-party demo assets were adopted. `Fluxelier.DemoAssets` generates the MP4/GIF/PNG/JPEG/BMP/WebP/GLSL examples with our own C# code and the FFmpeg that is already set up; it adds no NuGet dependencies. The origin, generation command and MIT license are included in the demo folder.
