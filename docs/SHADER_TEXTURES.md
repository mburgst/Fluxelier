# Local shader textures · 0.14

In addition to the Image/Common code, the manual Shadertoy import supports up to four static local images on `iChannel0` to `iChannel3`. The output still runs completely through the existing C#/OpenGL renderer. No new packages, web views or external services.

## Usage

1. Open **Import link ▾ → Shadertoy…** and enter the origin link in the mode **Manual source · no API key**. Take over the passes with **Copy from Chrome…** or paste the GLSL code into the fields **Image** and optionally **Common**.
2. Expand **Textures · iChannel0–3** and choose a local PNG, JPEG, BMP or WebP file for each channel used in the code. The channel number stays visible even when a path is filled in. **Clear** removes the respective choice.
3. Adjust the settings to the original shader: with **Nearest** on, the closest texel is chosen, with it off, linear interpolation. **Repeat** repeats the image; with it off, the edge is continued (clamp to edge). **Flip Y** mirrors the vertical orientation. Default: linear, Repeat, Flip Y. Names and author/license notes can be added per image.
4. **Import shader** prepares the images, validates the assignment and compiles the GLSL code on the GPU. Only then is the package published and inserted into the library or matrix. No automatic start; existing clips only move to the right within the chosen layer.

A channel that is named in the code but has no chosen image is rejected. The app does not download textures from Shadertoy or other URLs. For this first version, texture shaders have to be available as GLSL: API/JSON documents with channel inputs are still rejected completely. They are not adopted partially.

## Image and shader contract

- Up to four two-dimensional static RGBA8 textures. The existing local FFmpeg/ffprobe prepares the images with cancellation and a time limit. The longest edge is reduced to at most **512 pixels**; the aspect ratio is preserved except for rounding, small images are not enlarged. The original image is not changed.
- `iChannel0` … `iChannel3` are `sampler2D`. `iChannelResolution[n]` returns the width/height actually stored and `1` for the depth; unused channels report zero. `iChannelTime[n]` stays `0` because images have no playback time.
- Alpha is kept. Stored pixels are RGBA with straight alpha; the existing shader output takes care of the premultiplication for the composition. The textures are uploaded as RGBA8 without an additional automatic sRGB transformation.
- Nearest/Linear apply to minification and magnification; no mipmaps are created. OpenGL basis: [Khronos – glTexParameter](https://wikis.khronos.org/opengl/GLAPI/glTexParameter).
- At most 128 KiB of UTF-8 shader code and a package size of 7 MiB. Invalid dimensions, pixel amounts, duplicate channels, unknown format versions and unknown/duplicate JSON fields are rejected.
- Videos/GIFs as channel inputs, cubemaps, 3D textures, audio, keyboard, buffers A–D and feedback are not implemented yet. Custom uniform/sampler declarations are still not permitted.

## Portable file and existing sessions

A textured import creates **`shader.vmshader`**: a versioned JSON package with GLSL code, embedded RGBA pixels, filter/wrap/flip settings, the shader name, origin, shader attribution and individual image notes. The original image paths are no longer needed for playback. The file name of the original image is kept as a note; the package contains no external paths to load. The original image files are not included in their original compression format but as prepared pixels.

A `.vmshader` file can also be imported into other sessions with **Import media**, a file drop or the media library; the name, origin and shader attribution are adopted. **Inspect** recognizes the package and shows the number of channels. For shaders without images, the previous `.frag` cache format is kept. Existing cache versions can still be read. Session schema 6 and resource IDs do not change; rendering the new file format requires VideoMixer 0.14.

A changed image file or sampler setting creates a new cache version when importing manually again. Old packages are never overwritten or deleted by undo. **Local copy / API (optional)** uses the last valid local package without choosing images again. The cache checks the hash, structure and code again; damaged versions stay untouched. Missing original images do not prevent the use of a finished copy.

When a shader is changed, stopped, muted, removed or a package is replaced, channel textures that are no longer active are released. Thumbnail textures of inactive sources are only resident while they are being captured. The preview and output have separate GL resources; with eight active shaders and four maximum-size images each, up to 32 MiB of pure channel pixels per context are possible, in addition to driver, render target and CPU data. Reading packages, first GPU uploads and compilation can cause start latency; no statement about high-resolution texture performance or long live sessions.

The regular tests use original pixel/image fixtures. Pixel tests confirm all four channels, alpha, filtering, wrap, flip, channel resolution/time and clip effects applied afterwards on both GPU outputs. The UI import, preview images, undo/redo and the release of inactive textures are covered. No third-party shader is added to the MIT demos for this.
