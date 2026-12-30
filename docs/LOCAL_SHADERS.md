# Local shaders

Choose **Add → ISF or GLSL shader…**, search for **GLSL** with **Ctrl+K**, or drop a local file into a VJ matrix slot. The file stays untouched. For a single embedded shader, **Effects** opens with the controls expanded. To revisit them, use **GLSL controls** on the Clip tab.

| Local source | What the set keeps | How to update it |
| --- | --- | --- |
| GLSL fragment with `main()` in `.frag` or `.glsl` | One editable shader stage embedded in the clip | Import the edited file again |
| ISF with a JSON header in `.fs`, `.isf`, `.frag` or `.glsl` | The ISF stage with its own inputs and optional matching vertex file | Import again |
| Local `mainImage` file in `.frag` or `.glsl` | Source path | Save the linked file to refresh it |
| [Shadertoy import](SHADERTOY_IMPORT.md) | A reference to the imported [cached file or bundle](SHADER_TEXTURES.md) | Import through the separate Shadertoy workflow |

A shader without a picture input becomes a generator. A supported image input creates an adjustment clip that processes the layers below it. To put the stage inside a chain instead, choose **Import ISF or GLSL…** in the effect picker. The desktop checks embedded stages on the current GPU before inserting them. If a batch contains an invalid shader, the status line lists skipped items and the valid files stay available for insertion.

![GLSL generator controls in the effect inspector](images/glsl-controls.webp)

## Try a fragment

Save this original example as `Curtain.frag`. Drag it to an empty slot and launch it. Adjust **width** to change the size of the bright band and **center** to move it. Right-click a value for animation and controller mapping.

```glsl
#version 300 es
precision highp float;
uniform float width = 0.18;
uniform vec2 center = vec2(0.5, 0.5);
uniform float u_time;
in vec2 uv;
out vec4 picture;
void main() {
    float x = uv.x - center.x - 0.08 * sin(u_time + 7.0 * (uv.y - center.y));
    float glow = 1.0 - smoothstep(0.0, max(0.001, width), abs(x));
    picture = vec4(glow, glow * glow, 0.2, 1.0);
}
```

## GLSL main() inputs

The local adapter recognizes one declaration per statement. Names are case-sensitive. Input and output declarations must be unconditional. Standard precision lines and a file version are handled by the host. A shader must compile against the renderer's GLSL ES 3.00 or GLSL 3.30 context.

| Declaration | Value in Fluxelier |
| --- | --- |
| `uniform vec2 u_resolution` or `resolution` | Render size in pixels. Both names also accept a `vec3`, as does `iResolution`. |
| `uniform float u_time`, `time` or `iTime` | Seconds on the stage clock |
| `uniform float u_delta`, `u_timeDelta` or `iTimeDelta` | Renderer time step |
| `uniform int u_frame` or `iFrame` | Renderer frame index. `u_frame` also accepts a float. |
| `in vec2` or `varying vec2` with `uv`, `vUv`, `v_uv`, `v_texcoord` or `texCoord` | Normalized coordinates |
| One `uniform sampler2D` with `inputImage`, `u_tex0`, `tex0`, `u_texture` or `uTexture` | Incoming picture. Use a two-argument `texture` or `texture2D` call to sample straight RGBA. |
| `gl_FragColor` or one `out vec4`, optionally with `layout(location = 0)` | Final straight RGBA color. Fluxelier applies alpha and the stage blend. |

Other uniforms become controls. Number sliders for floats and positions show up to four decimal places. Press **Enter** to type an exact value, including finer fractions. Both a decimal point and a decimal comma work. A float starts at 0.5 and uses a 0–1 range extended to include a literal default. A bool starts off. A vec2 starts at the center. A vec3 or vec4 starts white and exposes RGB or RGBA controls. Vector defaults accept a matching constructor with one literal or one per channel, each between 0 and 1. The source and generated controls share the 64 KiB stage limit. There are up to 32 inputs and 40 controls. A vec3 uses three inputs. Keep names distinct and avoid the host prefix `flux`.

## Limits and references

Use one self-contained fragment and one color output. The adapter handles a subset of GLSL declarations. HLSL, external includes, mouse or audio inputs, uniform arrays, custom vertex inputs, extra textures, buffers and feedback are outside this path. Use the existing ISF importer for named menus and author-defined parameter ranges. Linked `mainImage` files can be packaged without embedding their text in a stage. Packaging alone does not establish that a file meets the size and compilation limits for playback. File-backed shaders and Shadertoy imports retain their own validation rules. Only load shaders you trust and have permission to use. Check other display computers separately before the show.

The implementation uses the [Khronos language specification](https://registry.khronos.org/OpenGL/specs/es/3.0/GLSL_ES_Specification_3.00.pdf) and the [ISF input conventions](https://docs.isf.video/primer_chapter_4) as public references. The example and tests are original. No new runtime or external compiler is required.
