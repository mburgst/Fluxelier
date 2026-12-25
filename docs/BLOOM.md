# Bloom · from Fluxelier 0.24

Bloom spreads bright parts of the image into their surroundings as a soft glow. It works on the input at its position in the effect chain: clip → layer → composition → master. It can be combined with masks, keying and other effects and reordered. Every instance has independent values, stable MIDI targets, undo/redo as well as session, package and preset persistence.

## Usage

In the **Effects** tab, choose the desired scope, search for **Bloom** and press **+ Add**. The additional controls are under **Parameters · 3**:

| Control | Behavior |
| --- | --- |
| Glow strength | Strength of the added glow, 0–100 %. At 0, the entire effect is skipped. |
| Threshold | Brightness threshold by RGB luminance. Only brighter pixels contribute to the glow. 100 % excludes all pixels. |
| Transition | Soft rise above the threshold up to Threshold + Transition, limited to white. 0 creates a hard selection. |
| Radius | Maximum extent of the blur kernel relative to the image height, 0–5 %. The displayed value stays the same at another output resolution. |
| Wet / dry | Mix with the unchanged input. 0 bypasses all four bloom passes. |

**Soft glow** is a single wide bloom with a soft selection. **Neon halo** combines saturation, bloom and slight chromatic aberration. Both are in the upper **•••** menu under **Presets**. Replace replaces the chosen chain, Append adds the recipe at the end. Undo is available for both.

The parameter section stays expanded when other stages are reordered, added or removed. This state belongs to the current view and is not stored in the session.

## Transparency and order

The glow may extend existing alpha edges. Completely transparent pixels create no glow, even if their invisible RGB color is white. The output stays premultiplied and is then mixed with the layer opacity and clip blend mode. A mask **before** Bloom limits the glowing source; a mask **after** it also cuts off the resulting glow. Master gain and blackout remain effective after all master effects.

The recombination adds the colored glow to the input, extends alpha by the union of both coverages and limits RGB to the resulting alpha. Wet/dry then mixes the two premultiplied results. There is no image memory across several frames, so there are no afterimages when changing clips or seeking.

## Render path and limits

Four GPU passes: brightness selection into a smaller target, horizontal and vertical blur with 13 weighted samples each, then recombination in full composition resolution. The previous Blur stays unchanged. The pass display counts four passes for an active bloom.

Per GL context, Bloom, Halation, Light rays, Anamorphic Streaks, Tilt-Shift, Pixel Sorting, Luma Mesh and Image to particles share two RGBA8 targets in the order of the effect chain. They have about half the render resolution, at most 960 × 540 pixels and together about 4 MiB. The renderer reuses them at the same size, replaces them on a size change and releases them after a frame without an active user. After a context loss, it creates them again when needed. Source, composition and intermediate targets are separate read and write targets. All GL calls run in context callbacks.

Halation uses the same brightness selection and the same separable blur. In the recombination, the brightness above the local highlight signal determines how much red-orange fringe is added. Evenly bright areas therefore keep their hue. [Halation controls](EFFECTS.md#foto-looks-und-halation)

Anamorphic Streaks spreads the selected lights in three passes, exclusively horizontally. The combination of short and longer distances creates a continuous, fading streak. In the recombination, the local highlight signal is subtracted and the streak is tinted cool. [Lens looks](EFFECTS.md#objektiv-looks)

Tilt-Shift reduces the input, filters premultiplied color and alpha horizontally and vertically with a triangle filter and blends in the blur outside the focus band. At the image edges, the filter samples the outermost pixels. [Tilt-Shift controls](EFFECTS.md#light-leak-und-tilt-shift)

Pixel Sorting uses the targets for brightness keys and cell offsets. For every cell, the sorting pass determines its rank within its run. The recombination moves premultiplied areas of the complete input based on these ranks. [Pixel Sorting controls](EFFECTS.md#pixel-sorting)

Luma Mesh samples the brightness at the grid nodes, projects the raised grid in perspective and draws edges or surface triangles into one of the reduced targets. **Surface** uses a separate 16-bit depth buffer there, in the same reduced resolution with at most about 1 MiB per GL context. The renderer releases it after a frame without an active surface mode. The second pass mixes the relief with the effect input. [Luma Mesh controls](EFFECTS.md#luma-mesh)

This is an original **SDR effect on the existing 8-bit colors**, not an HDR or physical optics simulation and not a pixel-identical copy of Resolume. Very small highlights can be weakened by the reduction; the preview and output can differ at fine edges. Radius 0 also keeps the reduced brightness selection and its interpolation. Wide or multiple bloom chains cost additional GPU time; there is no performance proof for several 4K videos yet.

Session schema 9 and preset format 2 are kept. Files with Bloom need **Fluxelier 0.24 or later**; older versions do not recognize the new effect type. Imported image masks, HDR, lens flares and time-based feedback are not implemented by this. No new packages, native components or downloads.
