# Resolume effects and their implementation in Fluxelier

**Update 0.28:** 33 effects with original BPM-controlled Beat pulse/Beat motion stages and four beat presets. The broader comparison explicitly includes free and commercial alternatives; concepts are implemented independently, no third-party code is migrated. [Beat effects](BEAT_EFFECTS.md), [alternatives and further implementation](ALTERNATIVES_REVIEW.md).

**Update 0.24:** the catalog contains 31 effects including original shape masks and SDR bloom. Chroma Key has a picker on its input image, hex/RGB input and color swatches. Imported image masks and feedback remain open. [Masks/color](MASKS_COLOR.md), [Bloom and limits](BLOOM.md).

**Basis 0.22:** several numeric/choice parameters with stable MIDI IDs as well as original Luma Key, Chroma Key and Transform stages extended the catalog to 29 effects. [Usage and technical contract](EFFECT_PARAMETERS.md). The following research describes the starting point 0.21 and the further work; the updates above name the current state.

Research: November 6, 2026. This is a documented selection and technical implementation planning, not a complete compatibility catalog. Resolume names more than 100 built-in video effects; the public overview mainly describes their use and extension, not a complete version-bound parameter list. [Official effect documentation](https://resolume.com/support/en/effects).

## Existing basis

Fluxelier 0.21 still contains **26 original GLSL effects** and 24 clip blend modes. Existing effects: Desaturate, Invert, Brightness, Contrast, Saturation, Hue shift, Pixelate, Blur, Mirror, Zoom, Rotate, Kaleidoscope, Vignette, Posterize, Threshold, RGB shift, Edge detect, Strobe, Chromatic aberration, Halftone, Scanlines, Sepia, Solarize, Sharpen, Twirl and Wave distortion. Implemented in `src/Fluxelier.Core/Effects.cs` and `src/Fluxelier.Desktop/Rendering/EffectShaders.cs`.

All stages can be used on a clip, layer or the master, sorted, bypassed and operated through Amount/Wet-Dry. There is no promise that similar effects deliver the same parameters, formulas or pixels as Resolume. This version adds the video transport and the following planning; it claims no additional finished effects.

## Documented examples and effort

The assessment of feasibility in the right column is our technical evaluation of the existing C#/OpenGL renderer.

| Function documented for Resolume | State in Fluxelier | Sensible original implementation |
| --- | --- | --- |
| Vignette, Hue Rotate | Vignette and Hue shift available | Extend the parameters: center, radius, softness or specific color channels. |
| Transform, Kaleidoscope | Zoom, Rotate, Mirror and Kaleidoscope available | Separate X/Y position, scaling, center of rotation and number of segments. |
| PolkaDot | Halftone available as a related grid technique | An original colored dot grid with radius, spacing and grid offset. |
| Goo, Stingy Sphere | Twirl/Wave are related distortions, not a replacement | UV distortion, spherical projection and animated noise in original shaders. |
| Particle System | No particle system yet | Own particle data, time-dependent simulation and GPU output; a separate function with a resource budget. |
| Mask with an image/color/alpha channel | No general mask effect | A second texture, resource reference and a choice of channel/inversion; premultiply alpha correctly. |

These names/functions are described in Resolume's [official effect description including masks and transformation](https://resolume.com/support/en/6/effects). The older documentation version proves the examples, not a complete list of the current version.

| Further documented function | State in Fluxelier | Sensible original implementation |
| --- | --- | --- |
| Chroma Key | An original RGB keyer since 0.22, a color picker since 0.23 | RGB color, tolerance, soft edge and simple spill suppression available; edge refinement open. |
| Bloom | An original SDR bloom since 0.24 | Brightness selection, reduced horizontal/vertical blur passes and additive recombination with alpha. No promise of the same parameters or images as Resolume. |

The official [7.8 release](https://resolume.com/blog/21137) explicitly names both effects. The technical planning above is derived from their usual image processing tasks and our render architecture.

Resolume 7.28 adds **Background Removal, Depth Estimation, Depth Blur, Depth Field, Depth Displace, Depth Pixelation and Depth Shift**. The manufacturer describes person segmentation and depth estimation for this. This is a different class of effort than a simple color shader. [Official 7.28 release](https://resolume.com/blog/34630).

For Fluxelier, such functions would be possible in principle but need a separate selection and check of the runtime, models/weights, licenses, GPU support, memory requirements and latency. We do not adopt any Resolume binaries, models or assets for this. No new dependencies or model downloads were installed for this research.

## Next steps in the project

1. **Several effect parameters:** numbers and choice values including defaults, validation, persistence, independent preset copies and stable MIDI addresses have been available since 0.22. Since 0.23, the RGB values have a common color dialog with a picker. Own resource parameters follow. The existing Amount/Mix stays compatible.
2. **First extensions:** Luma Key, Chroma Key and an extended Transform have been available as original GLSL stages since 0.22. A colored dot grid and image masks remain open. Luma Key is our own addition, not a catalog claim completely documented in this research.
3. **Effects with several render passes:** Bloom has been implemented since 0.24 with four passes, limited intermediate images and release when inactive. Alpha, wet/dry, order and resolution changes are tested. Further blur variants, HDR and quality levels are possible extensions.
4. **Effects with an image history:** feedback, trails and frame delay as an independent planned effect family. They need persistent image memory per effect ID and GL context, a deterministic reset on a source/session change as well as clear memory limits. The current stateless shader path is not sufficient for this.
5. **Particles and computer vision:** separate larger functions, only after measuring the render budgets and selecting suitable open components/models.

This remains possible in C# with original GLSL shaders. Rust or a game engine are not required for this. For really heavy simulation/inference, a specific native library can make sense later; this is not a decision for a second general render engine.

## Plugins and limits

Resolume provides an [FFGL development repository](https://github.com/resolume/ffgl). An optional FFGL host would be a separate project: the native ABI, OpenGL context compatibility with Avalonia/ANGLE/WGL, parameter mapping and life cycle have to be clarified. The license of an SDK does not replace the check of every single plugin. Fluxelier currently loads no FFGL/Wire effect files and contains no commercial Resolume effects. The existing import of your own GLSL/Shadertoy sources stays independent of this.

For the next round of implementation, imported image masks and bloom offer a direct practical benefit. They build on keying, Transform and the existing clip/layer/master structure.
