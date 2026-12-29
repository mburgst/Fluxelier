# Clip and group blending

Blend mode belongs to a **clip placement** in the matrix. Selecting a mode in the Clip tab changes only that clip, immediately if it is live. Selecting another clip restores that clip's own mode. A shared library source can have placements with different modes. New imports, library placements and generators start in Normal; copying a clip copies its mode independently. Moving a clip keeps its mode.

The blend is applied after clip and layer effects, against the composed layers below. Layer opacity and source alpha control its contribution. Layers above can still cover the result. Multiply on the lowest layer multiplies against the black canvas and therefore looks black; try Screen or Add for luminous overlays. Source thumbnails intentionally show the original source before blending and effects.

## Modes

| Family | Modes |
| --- | --- |
| Basic | Normal |
| Lighten | Add, Screen, Lighten, Color dodge |
| Darken | Multiply, Darken, Color burn, Linear burn |
| Contrast | Overlay, Soft light, Hard light, Linear light, Vivid light, Pin light, Hard mix |
| Compare | Difference, Exclusion, Subtract, Divide |
| Color | Hue, Saturation, Color, Luminosity |
| Matte | Alpha matte, Luma matte |

The standard modes follow the mathematical definitions in [W3C Compositing and Blending Level 1](https://www.w3.org/TR/compositing-1/#blending). Original GLSL implementation; no new dependency. Add preserves the previous additive behavior, clamping after alpha-weighted addition. Subtract means backdrop minus source. Divide uses a white result for a zero source channel, including 0/0. Linear/vivid/pin light and hard mix use the explicitly implemented formulas in `BlendShaders.cs`; no promise of pixel identity with another application's color pipeline.

Composition uses normalized RGB in RGBA8 render targets on an opaque black canvas. Inputs are unpremultiplied for blend calculations and weighted by source alpha × layer opacity. No HDR, linear-light color management or ICC conversion is claimed. Two alternating composition targets avoid reading from the active draw target; two separate scratch targets remain for clip/layer/master effects. All GL calls and resource disposal remain within context callbacks.

## Matte modes

Place the picture on a lower layer and the mask on a layer above it. Set the upper clip's blend to **Alpha matte** to reveal the picture through its opaque areas. A fully opaque video leaves the picture unchanged. Choose **Luma matte** for black and white footage. White reveals the picture, black hides it, and midtones partially reveal it. A matte does not paint its own colors on top.

Lower the matte layer's opacity to reduce its influence. Zero opacity leaves the full picture. Luma uses the weighted sum of premultiplied red, green and blue (0.2126, 0.7152 and 0.0722). Alpha is already present in these channels. Areas outside a moving transition's placement leave the backdrop alone.

On the main canvas a masked area appears black. Inside an [isolated group](LAYER_GROUPS.md) it becomes transparent, revealing the mix behind the group. You can also use a group's combined image as a matte on the group's parent. In a patch mixer the first active input supplies the picture. The remaining active inputs act as mattes at their respective levels.

## Editing and saving

Blend edits are undoable and mark the session as changed. They do not restart playback or decoders, change unrelated live faders, or change other clips. Undo after Stop does not restart a clip. Changes remain in the current session until saved. Exit with unsaved changes offers Save / Discard / Cancel. Save and Ctrl+S write the current session file; a new session asks for a path. Save session as… writes a separate file. Cancelling or a write failure keeps the application open with unsaved changes.

Session schema **7** stores the mode on every clip. Schemas 1–6 copy the old layer mode onto each existing clip during migration, preserving the old appearance; the legacy layer field is then cleared. Existing resource IDs (schema 4+), unplaced library entries, effects, MIDI mappings and references are retained. Schema-6 portable `.mixpack` files remain readable and migrate the same way. New session files require Fluxelier 0.19 or newer; use Save session as… to retain an older-format original for previous releases.

## Inspector

Clip identity, source preview, playback controls, **Blend** and **Clip effects** stay above the scrollable settings. The blend tooltip explains the selected mode. Videos and GIFs have a row for **Trim…**, **Poster…** and **Excerpts…**. The three-dot menu contains Rename, Learn launch pad and Clear. Expand **Pad color & MIDI** for the clip's pad settings. **Set** contains layer effects and rename, generator and demo insertion, and global media decode quality.

## Validation

Core tests cover independent placements, all-mode persistence, invalid/stale edits, migration of schemas 1–6, copy/move/undo and retained live values. Portable-package tests cover both new clip modes and migration from schema 6 with unplaced resources. GPU tests compare independently calculated values for all 26 modes on preview and output, opaque and partially transparent inputs, source alpha × opacity, fully transparent sources, and ordering before master effects/gain. UI tests cover the actual selector, decoder identity, save/exit confirmation, empty/inactive clips and compact layout. Real touch hardware, mixed-DPI monitors and high-resolution video performance remain separate checks.
