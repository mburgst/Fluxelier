# Shadertoy import · 0.51.5

A Shadertoy link can now be imported as a local shader source. A single **Image pass** is supported, optionally together with a **Common pass**. Since 0.14, up to four explicitly chosen local image textures are possible in manual GLSL mode; [usage and package format](SHADER_TEXTURES.md). The import checks the document and compiles it in the preview GPU context before it changes the library or matrix. The other imported clips and the running output are kept.

## Usage

**Import link ▾ → Shadertoy…** imports at the selected matrix position. **Media library → Shadertoy…** only registers a source. Dropping a text link on a tile, layer header or the library opens the same dialog with a prefilled target. Occupied slots move to the right; with 64 clips, the import is rejected completely without distributing to other layers. An import does not start the clip automatically.

**Manual source · no API key** is selected by default. The steps depend on whether Fluxelier has already imported the shader.

- **Existing local copy**. Enter the origin link and leave the code fields empty. With **Local copy found**, **Import shader** is enough to use the current valid copy offline. `view` and `embed` links for the same ID lead to the same cache entry. If code is pasted, it takes precedence.
- **Guided copy from Chrome**. Enter the link and choose **Copy from Chrome…**. Fluxelier opens the shader in the installed Google Chrome. Press **Ctrl+A** and **Ctrl+C** in the Image code editor. Fluxelier fills the **Image** field and then automatically waits for Common. If Common exists, switch to the Common code editor in the same Chrome tab and copy the code in the same way. Then check the fields in Fluxelier and choose **Import shader**. For shaders without Common, the Image copy is enough. **Copy Common** starts the Common step again if necessary, for example after the time limit has expired.
- **First import without a key**. Open the origin link with **Open in browser**. In the code editor, copy the texts for Image and, if present, Common separately and paste them into the fields of the same name. For combined GLSL and complete JSON exports, the **Image** field is sufficient. **Load GLSL / JSON…** loads `.frag`, `.glsl` or `.json` for Image, **Load Common GLSL…** loads a GLSL file for Common. For GLSL, the name, author and license can be added. JSON takes the metadata from the document. Independent local shaders without an origin link are still opened with **Import media**.
- **Local copy / API (optional)**. A shader that is visible to the API can be retrieved with your own app key. Optionally, the environment variable `VIDEOMIXER_SHADERTOY_KEY`, set before the app starts, can prefill the field. Fluxelier stores the key neither in sessions nor in the cache or log. **Fetch latest version** explicitly requests a new API query. Shadertoy names Silver or Gold status as the requirement for your own key. [Shadertoy guide](https://www.shadertoy.com/howto#q2)

The browser buttons only open the normalized HTTPS origin link. The guided copy uses the normal Chrome interface and observes changes of the local Windows clipboard for up to 90 seconds per active step. It ends after Common, with **Import shader**, with **Stop watching**, when the link changes or when the dialog is closed. Fluxelier checks the adopted text offline. If Chrome is missing, **Open in browser** can open the default browser for manual pasting.

**Light Cycle** by noztol only has the Image pass. In the practical test on November 19, 2026, Fluxelier 0.51.5 took over the code from normal Chrome. **Import shader** could be used directly while the optional Common step was active. The animation ran in Program and in the separate output window. The third-party shader served as a separate test medium. [Shader on Shadertoy](https://www.shadertoy.com/view/7XVSWG)

On November 19, 2026, **Piecewise Linear Simplex Terrain** by Harry Chen was tested with the guided copy. Both passes were copied one after the other in the same Chrome tab. Fluxelier automatically took over the texts separately and then recognized the local copy from an `embed` link. Both placements ran animated in Program and in the separate output window. The controlled HTTP handler recorded no API call. The test images stay local in `artifacts/shadertoy-url-qa/`. [Shader on Shadertoy](https://www.shadertoy.com/view/fsGGzh) · [Author's directory and license](https://harry7557558.github.io/shadertoy/)

Imported sources receive a preview image and the **SHADERTOY** badge. Clip/layer/master effects work as with local shaders. Undo reverses the placement or registration and keeps the source file for redo and other sessions.

## Supported contract

| Element | Behavior |
| --- | --- |
| Links | `shadertoy.com/view/ID` or `/embed/ID`, optionally with `www`, six alphanumeric ID characters; normalized to HTTPS without tracking parameters |
| Passes | Exactly one Image, at most one Common; Common is compiled before Image |
| Entry point | `void mainImage(out vec4, in vec2)` without its own `main()` or `#version` block |
| `iResolution` | Size of the respective render surface; preview images have their own dimensions |
| `iTime` | Running time of the clip; pause stops it, Retrigger resets it |
| `iFrame` | Virtual counter `floor(iTime * 60)`, not a counter of physically rendered images |
| `iTimeDelta`, `iFrameRate` | Constant virtual time base `1/60` and `60`; no measurement of the actual frame rate |
| `iMouse` | `(0,0,0,0)`; no interactive mouse forwarding yet |
| Alpha | The alpha channel output by the shader is kept |
| Size | At most 512 KiB of API/JSON data and 128 KiB of UTF-8 GLSL after joining |

Buffers A–D, several Image passes, feedback, cubemaps, sound, VR, animated channels, keyboard/audio inputs, `iDate`, `iSampleRate`, custom uniform/sampler declarations and `#include` are not implemented. Static local image channels iChannel0–3 have been available in manual GLSL mode since 0.14; API/JSON documents with inputs stay excluded for now. Such documents are rejected completely; no seemingly suitable single pass is picked out of a larger shader. No channel resources are downloaded. A shader within this scope still has to compile with the local OpenGL/ES driver.

The virtual counter avoids different frame counters between the preview, output and preview images. It is not an exact reproduction of the temporal behavior of the Shadertoy runtime. Shaders with an image history need a later buffer/feedback path.

## API and local publishing

`Fluxelier.Media` only uses .NET `HttpClient`/JSON for `https://www.shadertoy.com/api/v1/shaders/{id}?key={appKey}`. No web page is scraped; no cookies, plugins or additional tools are loaded. Redirects are not followed. Time limit 30 seconds including the response body, a limited response size even without Content-Length, a check of the ID/pass structure and rejection of duplicate JSON keys. HTTP errors are displayed without the key or the raw server response.

The official Shadertoy guide was checked in the browser on November 19, 2026. Every documented API call requires a key. Shadertoy distinguishes publicly visible shaders from shaders with **Public + API**. The share menu of the checked public shader page offers a view URL and an embedded player. An anonymous call of the documented API endpoint reached a Cloudflare security check on this computer. The regular tests use controlled HTTP responses and original shaders. [Shadertoy guide](https://www.shadertoy.com/howto#q2) · [Checked shader page](https://www.shadertoy.com/view/7XVSWG)

Default cache: `%LOCALAPPDATA%/VideoMixer/Media/Shadertoy`. Every published version receives its own folder with `shader.frag` or the textured `shader.vmshader` package, `source.json` and `README.txt`. The local manifest hash covers the code and origin metadata and, for texture packages, the pixels and sampler settings. The old manifest type 1 can still be read, type 2 marks texture packages. Reuse checks the manifest, document contract and source file again; a damaged copy is ignored and stays untouched for existing sessions. An update never overwrites an older source path. With several valid versions, the one published last is used.

Files are only created after the GPU compilation, in a `.partial-*` folder belonging to the job. They are published by renaming, followed by an atomic core commit. Cancellation and errors before publishing only clean up this staging directory. Windows file locks get the same limited retries as YouTube imports. A file that has already been published is kept even if the following project commit fails or is cancelled. No automatic cache cleanup, because other sessions can reference finished sources.

The origin link, author, description, original comments and a reported license text, if any, are kept. Missing license information is explicitly unknown. An import does not turn third-party code into MIT and grants no usage rights. The included demo and test shaders are still exclusively original MIT content.

## Next stages

Still open are testing an API query with your own key as well as API/JSON channel assignment, larger and animated textures, buffers A–D with ping-pong and ordered execution, mouse parameters, a queue for several links and media packages for nodes.
