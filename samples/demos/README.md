# Original VideoMixer demo media

All 24 files were created for VideoMixer from original mathematical patterns and GLSL code. No downloaded media, stock images, third-party shaders or fonts are included. Code and generated visuals: MIT; see LICENSE.txt.

The starter set places each of these files once: Motion, Stills and Shaders occupy separate rows beside the eight unique built-in generators. Only the first generator starts playing. No tools or network connection are needed to construct the layout; decoding media needs the separately installed FFmpeg.

Use **Add missing demo media here** in the Clip inspector to insert only sources not already placed anywhere in the matrix. A repeated click adds nothing. Missing sources insert rightward in the selected layer, atomically, without starting playback or spilling into another layer. Ordinary file drops, library placement and Copy/Paste still allow deliberate reuse. Existing saved sessions are not deduplicated automatically.

- 5 MP4 videos: 640×360, 24 FPS, four-second loops, MPEG-4 Part 2; no audio.
- 3 animated GIFs: 320×180, 12 FPS, four-second loops.
- 4 PNG images: 960×540; transparent-orbits.png and paper-cut.png include alpha.
- 2 JPEG images, 1 BMP and 1 lossless WebP: 960×540; petal-glass.webp includes alpha.
- 8 local mainImage GLSL shaders, including transparent light and glass overlays.

Regenerate with `scripts/Generate-Demos.ps1`. The C# source is in `src/VideoMixer.DemoAssets/Program.cs`; FFmpeg is used only for encoding. This is an explicit development command; the application never downloads or generates media automatically at startup. Output bytes can vary between FFmpeg builds.