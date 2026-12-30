# Effect chains · Fluxelier

## Try an effect

Choose a clip, layer, group or the master in **Effects**, then open **+ Effect**. With a clip selected, **Ctrl+K → Try clip effects…** opens the demo directly. Check the target below the preview before adding an effect.

- In the regular list a click or **Enter** adds the selected effect. Hold **Shift** to keep browsing. Use the star to remember a favorite on this computer.
- Choose **Try first** before browsing to keep the chain untouched. Select effects with a click or the arrow keys. **Show original** and **Show effect** compare a moving Prism generator with the selected effect. The demo has its own playback and history. It uses no media from your set.
- Search for **ring depth** to find Polar warp by its control, or **stipple transparent** for a particular choice. **Ctrl+F** selects the query. A search covers all categories.
- In the demo, **Add effect** or **Ctrl+Enter** applies the choice to the current chain. **Esc** dismisses the picker. **Exit demo** returns to one-click additions.

![Effect search and isolated preview in the Effects inspector](images/effect-browser.webp)

For neutral defaults, **Prism · example settings** shows a visible adjustment. Displacement uses the built-in Rings generator. **Add with defaults** and **Ctrl+Enter** always insert the usual rack defaults without the example adjustments.

The demo skips Strobe, Hand cutout, depth models, local masks, LUTs and custom shader imports. The preview uses a built-in picture. Effects based on transparency can look different on a keyed clip. Each comparison starts a new instance of the effect, so it clears temporal history in the demo.

## Mix an effect with its input

Expand a card in **Effects**. Under **Mix blend**, choose how the processed picture combines with the picture entering that card. Try **Blur** with **Screen** for a soft glow or **Freeze** with **Difference** to see what moved since the frame was held. A collapsed card shows its active blend beside the effect name.

![The Invert card set to Multiply in the Effects inspector](images/effect-blend.webp)

- **Amount** and the effect parameters control the processing. **Mix** fades from the input at 0% to the chosen blend at 100%. **Normal** gives the processed picture alone at full mix. **Reset** returns the card to Normal and restores its default controls.
- The 24 color choices apply to one stage. The next stage receives its result. The clip's own blend with lower layers stays independent. The two matte modes operate on lower layers and are available only for compositing. **Hand cutout** supplies a camera image and has an opacity control instead.
- Patch effect nodes offer the same choice. The set, copies and [presets](PRESET_LIBRARY.md) keep it. A preset with a custom blend requires format 3. Earlier sets and presets use Normal.

The renderer combines straight RGB where both inputs have coverage. It applies the wet alpha to the result before fading between premultiplied images. A key can still remove a pixel completely. If either picture has zero coverage, the stage uses the ordinary wet/dry fade. The blend runs in the final effect pass and adds no render target. Non-Normal modes bypass the fused media shortcut. Temporal effects keep their original history update.

## Contract

A source first passes through its clip chain and then through the layer chain. It is then mixed into the composition with the layer opacity and the blend mode of the clip. With A/B active, every finished group image receives its own effect chain before the crossfader. Outside layers are added afterwards. The master chain processes the finished composition, followed by master opacity and blackout. [Group effects](SHOW_PLAYBACK.md#editing-group-effects)

Every chain contains at most 16 `EffectDefinition` instances. The regular effects run in list order. Hand cutout processes the camera source before the chains. Every instance has a stable ID, type, Enabled, Amount, Mix, MixBlend and named parameters. Parameters are normalized (0–1), values that are not finite are rejected. A disabled effect or Mix = 0 needs no effect pass. An entire chain can be disabled as well.

Clip, layer and group chains belong to their respective stable ID. Clip changes do not affect any layer/master chain. Editing an inactive clip does not start it. Changes to active chains take effect live. Copying duplicates parameters and order with new IDs. Removing a clip, layer or effect instance removes orphaned MIDI mappings.

## Adjustment clips

An adjustment clip has no picture of its own. Its source is everything below its layer, and its effects change that. Right-click an empty tile, choose **New adjustment clip** and add effects under **Effects → Clip**.

- Launch and stop it like any other clip: a strobe over the whole picture while you hold a pad, or a black and white look for one song. With **Runs while held**, it becomes an effect button.
- The layer opacity blends between the picture below with and without the effects. Transitions, blend modes and MIDI work as usual.
- Layers above the adjustment clip stay unchanged. With A/B mixing, it works within its own group.
- On the lowest layer there is nothing to change, so it stays black.

A layer has one clip at a time. Use an empty layer above the ones you want to change.

## Responsibilities

- `Fluxelier.Core/Effects.cs`: catalog, normalized model, effect addresses.
- `Fluxelier.Core/MixerEffects.cs`: adding, removing, ordering, copying and chain bypass.
- `Fluxelier.Core/EffectPresets.cs` contains the built-in recipes. Preset file format 2 also reads version 1 and supports validated loading/saving and atomic application.
- `Fluxelier.Core/EditHistory.cs`: undo/redo with preserved IDs and MIDI mappings; manual parameters through `EditEffect`, live/MIDI changes through `Execute`.
- `Fluxelier.Core/ProjectStorage.cs` validates and stores and migrates the schemas. Named effect parameters were introduced in schema 9. Beat pulse and Beat motion use the session beat clock.
- `Fluxelier.Desktop/Effects/EffectRack.cs`: editor for exactly one selected chain. The other chains stay active.
- `Fluxelier.Desktop/Rendering/EffectShaders.cs`: original GLSL implementations, no third-party shaders.
- `Fluxelier.Desktop/Rendering/MixerSurface.cs`: execution and life cycle of the GPU resources.

The renderer uses two reusable intermediate targets for the effect stages and two separate composition targets per GL context. Intermediate targets contain premultiplied RGBA. Color effects calculate with straight RGB and then multiply with alpha again; spatial effects and wet/dry work on premultiplied values. The opacity is only applied when the layer is mixed in. Shader programs and uniform locations are cached. Textures are created again on a size change and after a context loss.

Clip and layer effects use the respective playback time of the layer. Pause stops this clock and the media decoder; launching again resets both. Group and master effects use the continuous composition time. Both output surfaces use the same clocks and decoders but have their own GL contexts and compositions; they are not synchronized frame-accurately.

## New effects in the development build

- **Alpha Contour** draws inner and outer edges from transparent parts of the image. Color, width and soft edge can be adjusted. Put the effect after a keyer, a mask or a cutout.
- **Directional Blur** blurs along an angle. **Radial Blur** works around a movable center and offers zoom and spin blur.
- **Color Curves** offers one curve each for luma, red, green and blue. Drag one of the five control points vertically in the diagram or set it with the slider. **3D LUT** loads a local `.cube` file with a 3D table of 2³ to 33³. Color values are interpolated tetrahedrally and processed as SDR in the effect chain. Both effects can limit the correction to a part of the image with **Choose PNG mask…**.
- **Freeze** holds the first image after activation. **Beat Stutter** captures one image per beat subdivision and holds it for the configured share of the grid. **Learn on/off** and **Learn** assign the bypass and controls by MIDI. **Motion Particles** estimates the direction from two reduced images and puts particles on top. The direction can be inaccurate with fast changes or areas with little texture.
- **Custom filters → Import ISF or GLSL…** accepts [single-pass local shaders](LOCAL_SHADERS.md) up to 64 KiB including controls. An optional image input filters the incoming picture. The desktop compiles each embedded stage on the GPU before insertion. [ISF reference](https://docs.isf.video/ref_json)
- **Position on image…** opens a still image of the effect input for **Vignette** and **Tilt-Shift**. The handles change the center and radius, or the position, width and angle of the focus band. **Apply** applies the position in one undo step.
- **+ Effect** groups individual effects by category and searches names, descriptions, controls and choices. The star stores local favorites. **Last used** shows the stages added last in the running app. The control shows the stored value, effective value, driver and MIDI pickup.

## Effect catalog with 86 entries

### Auto scroll, Polar warp and Camera shake

- **Auto scroll** moves a tiled picture to the right at 0°, up at 90° or left at 180°. Each copy takes four seconds to travel its own width at the default speed. Set **Tiles per axis** to 2× for four copies. **Wrap** works well with seamless textures. For footage with visibly different left and right edges, **Mirror** alternates the direction of adjacent copies. Set **Speed** to zero and move **Offset** to position the tiles manually.
- **Polar warp** wraps the source from left to right around **Center X** and **Center Y**. **Rotation** places the join and **Copies per turn** repeats the picture up to eight times in a full turn. **Ring depth** sets how far the picture extends radially as a percentage of the short canvas edge. Successive rings reflect back through the source. Try a scrolling title before Polar warp.
- **Camera shake** combines a horizontal and vertical shake with a small roll. **Travel** scales the displacement and roll together. Choose a single **Axis** and set **Roll** to 0° for motion in only one direction. Mirroring at the edges keeps the frame filled.

### Stipple and Block shuffle

- **Stipple** uses brightness to vary colored dot radii. **Dot spacing** sets the grid relative to the short canvas edge, with a two-pixel minimum. **Scatter** offsets the dots within their cells. Black and white grounds preserve the input matte. Use **Transparent** to show the layers underneath through the gaps.
- **Block shuffle** displaces rectangular parts of the picture. **Density** selects the proportion of affected blocks and **Travel** changes the displacement. **Channel split** separates red and blue inside the shifted blocks. Set **Updates** to zero for a fixed pattern while the source plays through it.

Each of these effects uses one GPU pass and the ordinary chain controls. Zero amount, zero mix and bypass skip the pass. Moving patterns use the existing playback clock, so a clip or layer pause holds them in place. Changing a rate during playback recalculates the pattern from the current time and can move it immediately. These effects use the existing set and preset formats. Open sets that include them on a build that recognizes all five names.

### Displacement

Under **Distortion & geometry → Displacement**, open a local image file with **Choose map image…** or choose a built-in visual generator under **Generator map…**. All 15 [animated visuals](MEDIA_LIBRARY.md#compare-generators) can serve as maps. Try **Silk** for flowing offsets or **Rosette** for displacement along a transparent pattern. The map is fitted to the input image. Its red channel controls the horizontal sampling offset, its green channel the vertical one. For image maps, the neutral point of both channels is 128. Transparent areas of a map dampen the offset down to zero. Outside the input image, the nearest edge value is used.

**Strength** controls the maximum offset per axis. At 100 %, it is up to 20 % of the shorter image side; the start value is 25 %. **Wet / dry** mixes the distorted image with the original. The sampling moves color and alpha together. Generators are evaluated directly in the effect and follow the clock of the effect chain. **Clear** removes the map. Choosing the map can be undone, and the strength control supports MIDI and numeric drivers.

PNG, JPEG, BMP, WebP and the first GIF image can serve as an image map. If necessary, Fluxelier reduces the map to at most 512 pixels on the longest side and a compressed budget of 10 KiB. Sets, portable packages and effect presets contain the prepared map or the generator name. Opening a saved **Displacement** stage requires a build with this effect type. The effect works in one GPU pass. Image textures are released in their GL context after active use.

### Color Replace

**Color Replace** replaces a source color chosen with the picker by a target color. **Tolerance** sets the range of complete replacement, **Feather** the soft transition to the original color. The single pass keeps the existing transparency. [Picker and usage](MASKS_COLOR.md#selective-color-replacement)

### Depth Mask

**Model depth → Depth Mask** cuts out the foreground or background with transparency. **Depth cutoff** sets the boundary between near and far, **Feather** smooths the transition. The effect uses the existing local depth estimate at the input of the chosen effect stage. [Usage and depth map](SPOUT_DEPTH.md#cutting-out-the-foreground-or-background)

### Luma Mesh

Add **Luma Mesh** to a clip, a layer or the master in the **Effects** tab with **+ Add…**. The brightness of the input raises the nodes of a grid in perspective. **Render mode** switches between a wireframe and a filled surface. The other controls apply in both modes.

| Control | Effect |
| --- | --- |
| **Strength** | Mixes in the result from 0 to 100 %. |
| **Render mode** | **Wireframe** draws the grid edges. **Surface** fills the cells with the source color and shades the relief. |
| **Grid density** | Sets 8 to 48 grid rows under **Parameters**. The number of columns follows the aspect ratio and is limited to 96. |
| **Height** | Controls the height difference between black and white from 0 to 55 % of the image height under **Parameters**. At 0, the grid stays flat. |
| **Tilt** | Tilts the grid plane from 0° to 80° under **Parameters**. At 0°, you look at the plane from the front. |

One GPU pass draws the relief into an existing reduced effect target. A second one mixes the input and relief with premultiplied transparency. In surface mode, a depth buffer determines which triangles are visible when they overlap. Completely transparent gaps reveal triangles that lie further back. The visible surface adopts the source alpha. In the wireframe, the areas between the lines stay transparent at full strength. 0 % Strength, 0 % Wet / dry and bypass skip both passes.

The controls support undo and MIDI learn. Numeric controls can be connected to a driver. Older Luma Mesh settings open in **Wireframe** mode. Sets, packages and presets with a stored **Render mode** need Fluxelier 0.71.0 or later. They use set schema 20 and preset format 2.

[Shared render targets](BLOOM.md#render-path-and-limits) · [Concept reference Mosh-Pro](https://moshpro.app/guides/effects/#luma-mesh)

### Pixel Sorting

Add **Pixel Sorting** to a clip, a layer or the master in the **Effects** tab with **+ Add…**. **Strength** mixes in the complete effect. Three settings are available under **Parameters**.

| Control | Effect |
| --- | --- |
| **Sort direction** | **Horizontal** sorts from left to right, **Vertical** from top to bottom. In every run, darker cells come before brighter ones. |
| **Brightness threshold** | Sorts from the chosen brightness upwards. Darker and completely transparent cells limit the runs. |
| **Max streak length** | Limits the run to 1 to 20 % of the respective image axis. |

The effect determines the order and boundaries on a grid of at most 320 × 180 cells and moves the related image areas from the source in full resolution during the recombination. The renderer uses the two existing reduced GPU targets for brightness and sorting. Up to three GPU passes run per active stage. 0 % Strength, 0 % Wet / dry and bypass skip all passes. Sets, packages and effect presets with Pixel Sorting need Fluxelier 0.69.0 or later. They use set schema 20 and preset format 2.

[Concept reference Glitch Lab](https://play.google.com/store/apps/details?id=com.ilixa.glitch) · [Concept reference Mosh-Pro](https://moshpro.app/guides/effects/#pixel-sort)

### Retro Palette

Add **Retro Palette** to a clip, a layer or the master in the **Effects** tab with **+ Add…**. **Strength** mixes in the look. At full strength and full wet/dry, all opaque pixels at the output of this stage lie on the chosen palette. The stage keeps the input alpha.

| Palette | Fixed colors in Fluxelier |
| --- | --- |
| **IBM EGA** | 16 colors of the BIOS default palette including brown. [IBM EGA](https://bitsavers.trailing-edge.com/pdf/ibm/pc/IBM_Personal_Computer_Seminar_Proceedings/PC_Seminar_V02_N11_198411.pdf#page=7) |
| **Commodore 64 · PAL** | 16 RGB reference colors after Philip Timmermann's Pepto PAL approximation of the analog VIC-II. [Pepto PAL](https://raw.githubusercontent.com/VICE-Team/svn-mirror/main/vice/data/C64/pepto-pal.vpl) · [Timmermann on the calculation](https://www.pepto.de/projects/colorvic/) |
| **ZX Spectrum** | Eight hues at normal and increased brightness with a shared black. In this sRGB representation, the channel levels are 205 and 255. [Sinclair BASIC Programming](https://worldofspectrum.org/ZXBasicManual/zxmanchap16.html) |
| **IBM CGA · Mode 4** | Black with light cyan, magenta and white. This selection corresponds to palette 1 with high intensity. [IBM Color/Graphics Monitor Adapter](https://bitsavers.org/pdf/ibm/pc/cards/Technical_Reference_Options_and_Adapters_Volume_2_Apr84.pdf#page=52) |
| **Amstrad CPC** | The 27 hardware colors as an RGB grid with three levels per channel. [Amstrad Firmware Guide, Appendix V](https://www.cpcwiki.eu/imgs/e/ef/S968ap05.pdf) |
| **Game Boy · DMG** | Four brightness levels in the green tones of a fixed LCD approximation. [Nintendo Game Boy Programming Manual](https://files.nekoblog.org/uploads/pdf/39999184-GameBoy-Programming-Manual.pdf#page=46) |
| **Sega Master System** | 64 colors of the Master System VDP as an RGB grid with four levels per channel. [Sega Master System VDP](https://www.smspower.org/Development/SMSOfficialDocs) |

Under **Parameters**, **Dithering** chooses between **Off**, three ordered Bayer grids (2 × 2, 4 × 4 and 8 × 8), **Clustered dots** for grouped dots and **Random** for a spatially stable random pattern. **Dither strength** influences how often intermediate colors are represented by the second palette color in the pattern. **Dither cell size** scales the grid relative to the image height from 1 to 12 pixels at 1080p.

#### Custom palettes

In the development build after 0.71.0, **Custom palette…** opens the palette editor. Enter a name and 1 to 32 colors as `#RRGGBB` or `#RGB`. The color swatches show the respective color while you type. **Save and apply** stores the palette locally and applies it to the effect. **Apply** adopts the current colors for this set. **Use system palette** switches back to the system palette selected before. In both cases, the dithering controls are under **Parameters**.

**Effects → ••• → Retro palettes…** opens the same library even without a selected effect. Choose a stored palette, change the name or colors and confirm with **Save palette**. **Delete…** asks before deleting the selected entry. Sets, portable set packages and effect presets store the name and the colors used in the effect stage. They keep their colors even after the palette has been renamed or deleted in the library. Applying and returning to the system palette are one undo step each.

**Export → Selected palette…** saves an entry as `.palette.json`. **Export → Palette package…** writes the ticked stored palettes together as `.palettepack.json`. On the other computer, open **Import…** and choose the file. A package is adopted completely if there is room for all entries. In case of name collisions, the imported palettes receive a number such as **Ink (2)**. The local library in `%LOCALAPPDATA%/VideoMixer/retro-palettes/library.json` has room for 128 palettes.

#### Creating palettes automatically

Open **Custom palette… → Generate…**. With **From image…**, choose a local PNG, JPEG, BMP, WebP or GIF file. For a GIF, the first image is read. **Capture frame** takes the video image at the input of the chosen effect stage in the Program preview. This also works with paused playback. The library under **Effects → ••• → Retro palettes…** offers creation from an image file.

With **Colors**, choose the desired number of 1 to 32 colors. **Original** and **With palette** show the same capture next to each other. **Zoom** enlarges both views from 100 to 800 %. In the enlarged view, drag with the left mouse button in one of the two images to move the same section up to the image edges. **Center** centers both views at the chosen magnification. Below, you can try out **Dithering method**, **Dither strength** and **Dither cell size**. As in the effect, the cell size is shown in pixels at 1080p. The result view calculates the grid in the capture resolution. Frequent, opaque colors receive more weight in the analysis. If fewer colors are available, the preview shows the existing swatches.

**Use colors** takes the swatches and your dithering changes into the draft. **Save and apply** stores the named palette in the library and applies the colors including changed dithering controls to the effect in one undo step. The dithering settings are stored with the effect in the set. The named library palette contains its RGB colors.

The analysis works with a capture of at most 512 pixels on the longest side. Image files may be up to 64 MiB in size and contain up to 40 megapixels. The library stores the determined RGB colors with their name.

The color assignment and dithering run in one GPU pass. 0 % Strength, 0 % Wet / dry and bypass skip the stage. The system palettes are available from Fluxelier 0.69.0, custom colors from the development build after 0.71.0. Both use set schema 20 and preset format 2.

### Slit Scan

Add **Slit Scan** to a clip, a layer or the master in the **Effects** tab with **+ Add…**. The effect divides the image into 64 strips. At the starting edge, it shows the current image. In the chosen direction follow strips from increasingly older images.

| Control | Effect |
| --- | --- |
| **Strength** | Mixes in the entire effect from 0 to 100 %. |
| **Direction** | **Left to right** and **Right to left** produce vertical strips. **Top to bottom** and **Bottom to top** produce horizontal strips. The first edge always shows the most recent state. |
| **Time span** | Chooses the maximum time span from 0 to 2 seconds. When added, it is 1 second. A shorter time span keeps fast movements closer together. |

The history fills up during playback. As long as a requested image time lies before the oldest available capture in the time window, the strip uses this oldest capture. In between, neighboring captures are blended based on their timestamps. Changes to the direction or time span use the existing history directly. Clip and layer effects hold this history while the source is paused. Master effects follow the running renderer time.

Per effect branch and GL context, Slit Scan uses one RGBA8 texture with up to 25 image tiles of at most 240 × 135 pixels. There is at least 1/12 second between captures. One pass per frame mixes the strips, and a new capture takes another one in reduced resolution. The history follows the shared life cycle of the [time-based effects](#trails-echo-and-feedback). 0 % Strength, 0 % Wet / dry, Time span 0 and bypass release the texture. Sets, packages and effect presets with Slit Scan need Fluxelier 0.68.0 or later. They use set schema 20 and preset format 2.

[Concept reference TimeSlicer Camera](https://apps.apple.com/us/app/timeslicer-camera/id6753163891) · [Concept reference Mosh-Pro](https://moshpro.app/guides/effects/#slit-scan)

### Light Leak and Tilt-Shift

In the **Effects** tab, choose the clip, layer or master. Search for **Light Leak** or **Tilt-Shift** under **+ Add…**. **Strength** mixes in the complete effect from 0 to 100 %. **Wet / dry** and bypass work as with other effects.

**Light Leak** overlays a soft red-golden light leak at the left edge of the image. Under **Parameters**, **Beat animation** increases the movement and pulsing from 0 % (static) to 100 % (full modulation). **Cycle** chooses ¼ to 8 beats per pass. **Waveform**, **Phase** and **Gate width** shape the movement. The animation uses the BPM, Tap and Sync of the session and continues while the source image is paused. The procedural shader keeps the input alpha. [Session beat](BEAT_EFFECTS.md) · [Concept reference 8mm Vintage Camera](https://apps.apple.com/de/app/8mm-vintage-camera/id406541444)

**Tilt-Shift** keeps a band in focus and blurs the surroundings with a soft transition. Under **Parameters**, **Band position X** moves the center from left to right and **Band position Y** from top to bottom. **Band angle** turns the band from −90° to +90°, with 0° as a horizontal band. **Band width** measures the width relative to the shorter image edge. Four passes use the two reduced GPU targets from Bloom for blurring and recombination. In the blurred zone, color and alpha are filtered together. [Shared render targets](BLOOM.md#render-path-and-limits) · [Concept reference Snapseed](https://support.google.com/snapseed/answer/3113907?hl=en)

0 % Strength, 0 % Wet / dry and bypass skip all related passes. The controls are available for undo and MIDI learn. Sets, packages and effect presets with one of the two stages need Fluxelier 0.67.0 or later. They use set schema 20 and preset format 2.

### Selective color correction with HSL

Add **HSL Color Mixer** in the **Effects** tab to a clip, layer or master. Under **Color ranges**, choose red, orange, yellow, green, cyan, blue, violet or magenta. The display shows **Hue** (−60° to +60°), **Saturation** and **Lightness** (−100 % to +100 % each). The neutral center of the control corresponds to 0. The corrections of all configured color ranges act at the same time.

For muted green, choose **Green** and lower **Saturation**. Then switch to **Blue** and lower **Lightness** for darker blue. Orange can stay neutral. Neighboring ranges blend softly based on the original hue. Almost gray parts of the image receive a weaker correction according to their colorfulness.

At values above 0 %, **Skin-tone protection** dampens the correction in warm red to yellow-orange tones. The weight depends on the hue and also applies to objects of a similar color. **Strength** doses the entire stage. The controls support MIDI learn, drivers and undo. Sets and your own presets store their values.

The active correction uses one GPU pass on the existing effect targets and adopts the input alpha. Centered HSL controls, 0 % Strength, 0 % Wet / dry and bypass skip the pass. Sets, packages and effect presets with this stage need Fluxelier 0.59.0 or later, also on render nodes. They use set schema 19 and preset format 2.

### Lens looks

In the **Effects** tab, choose the clip, layer or master. Search for **Vintage Glass** or **Anamorphic Streaks** and click **+ Add**. The two presets are under **Effects → ••• → Browse library…** with the search word **lens**.

- **Vintage Glass** weights slight blur, vignette and red-blue color fringes with increasing distance from the image center. The color filter uses one GPU pass and adopts the input alpha.
- **Anamorphic Streaks** draws narrow, cool streaks to the left and right from bright parts of the image. The brightness decreases with the distance. The glow can extend across transparent areas. The stage uses the brightness selection from Bloom, three horizontal filter passes and a recombination on the existing targets. [Shared SDR render path](BLOOM.md#render-path-and-limits)

**Strength** mixes in the complete look from 0 to 100 %. **Learn** and **Drive** bind the control to MIDI or numeric modulators. Bypass, 0 % Strength and 0 % Wet / dry skip all related passes.

Sets, packages and presets with these two effect types need Fluxelier 0.58.0 or later, also on render nodes. They use set schema 19 and preset format 2.

### Photo looks and Halation

In the **Effects** tab, choose the clip, layer or master. Search for the name and click **+ Add**. The three photo looks are also available under **Effects → ••• → Browse library…** with the search word **photo**.

| Look | Effect |
| --- | --- |
| **Golden Hour** | Mainly warms the highlights and softens the contrast. |
| **Matte Editorial** | Raises the dark tones, dampens white and desaturates the colors. |
| **Bleach Bypass** | Deepens the shadows, emphasizes bright tones and leaves only part of the original color. |

**Strength** mixes in the complete look. 0 % shows the input, 100 % the full look. Every stage uses one GPU pass and keeps the input alpha. **Learn** and **Drive** bind Strength to MIDI or numeric modulators.

**Halation** puts a red-orange fringe around bright edges. Under **Parameters**, **Threshold** selects the brightness, **Transition** controls the soft transition and **Radius** determines the extent up to 3.5 % of the image height. The effect subtracts the local share of the highlights from the blurred light signal. The fringe therefore stays in the surroundings of the highlights and can extend beyond a transparent edge. It uses four passes and the same two reduced targets as Bloom. Bypass, 0 % Strength, 0 % Wet / dry and a radius of zero skip all Halation passes. [Shared SDR render path](BLOOM.md#render-path-and-limits)

Sets, packages and presets with these four effect types need Fluxelier 0.57.0 or later, also on render nodes. They use set schema 19 and preset format 2.

### Fluid warp, Image / text mask, Relief light and HUD Scanner

- **Fluid warp** bends lettering, contours and textures with a moving two-dimensional field. **Strength** doses the offset. Under **Parameters**, **Structure size** changes the size of the folds relative to the shorter image edge. **Speed** controls the cycles per second. At 0 Hz, the field stands still. The movement follows the respective clip, layer or master clock. The three controls can be bound to MIDI or numeric modulators with **Learn** and **Drive**. [Number One / Another One at 3:42](https://www.youtube.com/watch?v=TaEoAJw_0Zc&t=222s)
- **Image / text mask** opens a local mask with **Choose PNG…**. Choose **Alpha** for a PNG with a transparent background or **Luminance** for bright lettering and shapes on a dark background. **Feather** makes the edge soft, **Keep → Outside** inverts the mask. The PNG area is centered and keeps its aspect ratio. **Clear** removes the mask and releases the input. [Sokia at 0:47](https://www.youtube.com/watch?v=ilHnGKGPsy8&t=47s)
- **Relief light** calculates shadow and gloss from the brightness edges in the input. **Strength**, **Light direction** and **Highlight sharpness** shape the light. The input alpha is kept. [Ziphead at 1:13](https://www.youtube.com/watch?v=Y_lm0cZOkeA&t=73s)
- **HUD Scanner** is in the generator selection under **Set → Add content**. Choose an empty slot with a higher layer number than the subject and click **Add generator**. Rings, scale marks and a scanner arm lie on a transparent background. The arm turns once per eight beats, one ring pulses on every beat. The rhythm follows the set tempo even while the source is paused. [Sokia at 1:57](https://www.youtube.com/watch?v=ilHnGKGPsy8&t=117s)

The three effect stages are available on clips, layers and the master and need one pass each on existing GPU targets. Zero strength, zero mix and bypass skip the pass. Without a chosen PNG, the mask stage is skipped as well.

The mask stores alpha and alpha-weighted brightness with at most 512 pixels on the longest edge. Complex masks are reduced further until the compressed coverage fits into the effect file. The import accepts PNGs up to 64 MiB and 40 megapixels. The set, package and preset carry the coverage along. Import and Clear can be undone individually. Every GL context loads the masks currently in use as small two-channel textures, reuses them and releases unused textures.

Sets, packages and presets with these stages or the generator need Fluxelier 0.56.0 or later. Set schema 19 and preset format 2 are kept.

### Contour lines, Beat multi-echo and particle lines

- **Contour lines** interprets the image brightness as height and draws lines at the steps of equal brightness. **Density** sets the number of steps, **Line width** the width relative to 1080p. **Scan strength** doses the light strip from left to right. **Scan rate** determines the passes per second and parks the strip in the image center at 0 Hz. The effect keeps the input alpha and uses one GPU pass. [Sokia at 0:23](https://www.youtube.com/watch?v=ilHnGKGPsy8&t=23s)
- **Beat multi-echo** mixes up to three earlier images over the current input. **Spacing** chooses the grid from ⅛ to 2 beats, **X offset per echo** staggers the copies to the side and **Opacity per step** determines how much every older copy fades. For dance silhouettes, a keying effect can be placed before it. [Ziphead at 2:50](https://www.youtube.com/watch?v=Y_lm0cZOkeA&t=170s)
- With **Link strength** above 0 %, **Image to particles** draws lines between pairs from the original dot grid. **Link reach** determines up to which distance the dots stay connected as they drift apart. The lines adopt the color and transparency from both ends. At Link strength 0 %, the previous dot display appears. [Ziphead at 0:24](https://www.youtube.com/watch?v=Y_lm0cZOkeA&t=24s)

Beat multi-echo captures at most one image per observed beat interval. The current state and the three earlier states occupy four tiles of an RGBA8 texture of up to 480 × 270 per effect branch and GL context. One pass for the recombination runs per image, plus one pass for a new capture. Paused sources hold their history. Changes to the spacing, a reset beat or skipped intervals empty the sequence. Source changes, bypass, context loss and blackout use the shared history management.

Particle lines use an additional drawing pass on the same reduced target as the dots. There are at most two candidates for a connection per dot. A completely transparent end point suppresses the connection. Scan and particle drift follow the clip, layer or master clock. The beat spacing of the echo follows the set tempo.

Sets, packages and presets with Contour lines, Beat multi-echo or stored values for the particle lines require Fluxelier 0.55.0 or later, also on render nodes. They use schema 19 and preset format 2.

### Prismatic shards, Light rays and Image to particles

The three effects are available on clips, layers and the master through **Effects → + Add…**. Additional controls open under **Parameters**.

| Effect | Setting and result |
| --- | --- |
| **Prismatic shards** | **Offset** moves slanted segments against each other. **Shard size** changes the grid. **Color fringe** separates red and blue at the edges of the segments. At 0 % Offset, the image fits together. |
| **Light rays** | **Ray strength** doses the fan of light. **Highlight threshold** selects the bright areas. **Ray length** determines the reach. **Light origin X/Y** position the origin from the left and from the top. Bright areas can create rays beyond the alpha edge. |
| **Image to particles** | **Scatter** fades the input image into a moving 2D point cloud. The dots adopt the color and alpha of the input. **Density**, **Dot size** and **Drift rate** control the grid, dot size and movement. A PNG with alpha or a keyer placed before it provides a silhouette. At 0 % Scatter, the original image appears. |

For MIDI, choose **Learn** next to **Offset** and move the desired control. For a regular pulse, open **Drive** next to **Offset**, choose **LFO**, **Sine** and **Beats**, set **Cycle** to 1, **From** to 0 and **To** to about 0.8 and press **Apply driver**. The session beat clock continues while the clip is paused. A manual change or MIDI after the pickup takes over the control. **Resume driver** gives it back to the LFO. [Performance controls](PERFORMANCE_CONTROLS.md)

Prismatic shards needs one GPU pass. Light rays selects highlights in reduced resolution, samples them with 24 weighted lookups in the direction of the light origin and mixes the rays back in the third pass. Image to particles draws at most 11,520 dots per stage and mixes them with the input through Wet / dry. The processing needs two passes for dots or three with particle lines. Both multi-pass effects share the two reduced RGBA8 targets (at most 960 × 540) with Bloom. The stages work without an image history. Bypass, Wet / dry at 0 % or the respective main control at 0 % skip all passes.

Sets, portable packages and effect presets with one of these stages need Fluxelier 0.54.0 or later, also on render nodes. They use schema 19 or preset format 2. The visual ideas come from [Number One / Another One by CNCD and Fairlight](https://www.youtube.com/watch?v=TaEoAJw_0Zc).

### Hand cutout

Start a webcam above a background clip and enable **Hand cutout** in the clip or layer chain. The preset of the same name uses 100 % **Coverage** and **Opacity**. The cutout follows a locally detected hand based on 21 points. A filled palm and shaped fingers form the mask. Outside the detected shape, the camera clip stays transparent. **Coverage** influences the coverage at the contours. **Opacity** controls the opacity of the cutout.

The camera key runs before the other clip and layer effects. With several active hand stages for the same camera source, the first stage in the clip chain takes precedence, then the layer. The evaluation uses the first suitable running camera and shares the same evaluated camera image with the preview and output. If fingers are covered or cut off at the image edge, the model-based contour can differ from the real edge of the hand. At the start, without a detection and after inference errors, the active camera key stays transparent. The tooltip of the live status shows the state.

The included CPU models are only loaded for an active camera key. The analysis uses at most one running pair of models and accesses the latest camera image with every pass. Images and hand points stay in memory during operation. On Windows, the evaluation model needs the Microsoft Visual C++ Redistributable for x64. Sets and presets with this stage need Fluxelier 0.51 or later. [License and model references](../THIRD_PARTY_NOTICES.md)

### Gradient map and Frame difference

**Gradient map** colors shadows, midtones and highlights according to brightness. Under **Parameters**, the RGB colors of all three ranges and the brightness point of the middle color can be adjusted. The effect needs one GPU pass and keeps the input alpha. **Copper dusk** and **Glacier ink** are two preconfigured looks. [Concept reference: Notch Tritone](https://manual.notch.one/2026.2/en/docs/reference/nodes/post-fx/colour/tritone/?versionRedirect=2026.1)

**Frame difference** compares the input image with the previous sample on the same grid. **Change threshold** hides small changes, **Transition** controls the soft transition. **Motion matte** shows the change in grayscale. In file, shader and master chains, **Motion cutout** outputs the color at changed places and makes unchanged places transparent. [Concept reference: Notch Frame Difference](https://manual.notch.one/2026.2/en/docs/reference/nodes/post-fx/image-processing/frame-difference/?versionRedirect=2026.1)

Sets and presets with these two types need Fluxelier 0.50 or later, also on nodes.

**Motion cutout on a webcam** compares new images in clip and layer chains with a reference of the camera view. Keep the area clear for about one and a half seconds when enabling it or after a change. The effect estimates common color and brightness shifts, smooths small holes and adopts the camera view as a new reference after about five seconds of measured rest. An object that is held still for longer can therefore merge into the background. If a face, the camera or objects in the room move, the effect can detect these changes as foreground. To learn the background again deliberately, switch the effect off and on briefly.

The mask holds when the same camera image is rendered repeatedly and during a pause. It stays in the GL context and uses two existing half-resolution targets and a small grid to detect rest. The master chain compares temporally sampled images of the entire composition.

#### Moving subjects in front of a static background

**Motion cutout + hands** combines the motion mask of a live camera with the filled shape of a locally detected hand. Choose **Output → Motion cutout** and **Camera hand fill → On** for this, or use the preset. Point a fixed camera at a background that stays as constant as possible and keep it clear for about 1.35 seconds at the start. The reference then stays fixed so that slow movements and subjects that briefly stand still remain visible. With a new background, launch the clip again or switch the stage off and on. The combined camera key processes the matched image before the other effects. If no hand is detected, the motion mask stays available.

For video and GIF files, the preset sets **File reference → Static background**. For each render surface, the effect uses the first image at the start of the stage as a fixed reference. Open the output before launching the clip and set the In point to an image with a clear background. This suits a recording with a fixed camera and a background that stays as constant as possible. **Previous frame** compares with the previous sample instead. Both additional parameters are available from 0.51.

From 0.51.1, the preset considers color differences independently of the brightness and removes the share of the reference color from the foreground at the edge. A local person detection supplements the mask if the stage processes the video or GIF directly. It examines the first suitable running source based on the latest decoded image and delivers the mask matching exactly this image. The background reference also carries the cutout when person detection is not available, with effects placed before it or during a loop crossfade. The model and evaluation stay local. [Model reference](../THIRD_PARTY_NOTICES.md)

From 0.51.2, the preset checks again after filling the mask whether color and relative saturation match the colored reference background. Its shaded area between arm and body can therefore stay transparent as well. Opacity and edge transition still follow the settings of the preset.

### Trails, Echo and Feedback

The effects are available under **Effects**. Start with **Light trails**, **Step echo** or **Spiral feedback** in the preset library.

| Effect | Behavior |
| --- | --- |
| **Trails** | Bright parts of earlier frames stay visible and fade with the chosen half-life. |
| **Echo** | Mixes in a stored earlier input image. The effect updates the sample at intervals of 0.1 to 1 second. |
| **Feedback** | Mixes the previous result with the current input. Zoom, rotation and drift shape the repetition. |

Trails and Feedback offer a half-life of 0.1 to 2.5 seconds. The history of a clip or layer effect follows its playback time. Master effects use the continuous renderer time. On a source or range change, a retrigger, a size change and blackout, the affected history is discarded. Bypass and Mix 0 release unused images. Fade branches have separate histories.

Up to eight effect branches per GL context can keep their own histories. Trails, Echo, Feedback and Frame difference use two RGBA8 targets each in half resolution, limited to 480 × 270. The basic budget for these histories is just under 8 MiB per context. Within this budget, Beat multi-echo uses one target of the same maximum size. Slit Scan takes at most about 3.1 MiB per branch and reaches just under 25 MiB in total with eight active branches. The webcam cutout adds a grid of 20 × 13 per active branch. For Trails, Echo, Feedback and Motion matte, one GPU pass runs for the result and, for a new sample, a second one in reduced resolution. The webcam cutout updates the reference, grid and mask in reduced resolution. For the statistics, it uses one pixel of an existing intermediate target. Effect branches beyond this pass the input signal through and report the limit. The renderer works with premultiplied alpha. At runtime, the image history stays in the respective GL context. Trails, Echo and Feedback need Fluxelier 0.42 or later, also on nodes.

### Retro effects and film looks

The five new effect stages are available on clips, layers and the master under **Effects**. The filter **retro** under **Effects → ••• → Browse library…** shows the new recipes together with **CRT lines**.

| Effect | Setting and result |
| --- | --- |
| **CRT** | Tube curvature, scanlines, phosphor mask, grid density and edge falloff. **Studio CRT** offers a starting point. |
| **VHS** | Line offset, color smear, a moving tracking band and dropouts. **Worn tape** intensifies the worn tape look. |
| **1-bit dithering** | Ordered 4×4 dither with threshold, cell size and two RGB colors. At Mix 100 %, the effect stage has two output colors. **Two-tone print** uses dark petrol and warm paper white. |
| **Film grain** | Size, shadow weighting, colored grain and rate of change. A rate of 0 holds the pattern. |
| **Film look** | Tone curve, fade, saturation, warmth separately for shadows and highlights as well as weighted black and white. **Cool slide**, **Faded negative** and **Silver print** combine the color correction with film grain. |

**Pixelize** combines **Pixelate** with a reduction of color levels. The effect search finds the stage with both spellings. The five new effects use one GPU pass each on existing intermediate targets. VHS and film grain follow the time of their clip, layer or master context. The film looks use original analytical curves. When new effect types are used, sets and presets need Fluxelier 0.41 or later, also on nodes.

### VHS Glitch

Add **VHS Glitch** to a clip, a layer or the master with **Effects → + Add…**. The effect simulates a short tracking failure. The image rolls vertically out of the visible area, horizontal strips jump sideways and bright noise lines lie over the image. Between the failures, the clean image returns. As a starting point for the strong look from the intro, use **Tracking failure** under **Effects → ••• → Presets**. [Video reference from 0:02](https://www.youtube.com/watch?v=vdSFpNo9Yzs&t=2s)

| Control | Effect |
| --- | --- |
| **Strength** | Mixes in the entire glitch. |
| **Picture roll** | Controls the vertical image jump. At 100 %, the image information can briefly fail completely. |
| **Horizontal tear** | Controls the sideways offset of lines and wider strips. |
| **Tape static** | Doses bright dots and short horizontal noise lines. |
| **Color bleed** | Mixes in shifted color and colored noise lines at the edge of the signal band. |
| **Burst rate** | Repeats the disturbance at 0.25 to 2 Hz. |
| **Start delay** | Moves the first failure by up to four seconds on the respective effect time. |

Clip and layer effects follow the playback time of the active clip. When it is paused, the glitch freezes as well. On the master, it continues with the renderer time. The effect draws in one GPU pass on existing targets and keeps the input alpha. The controls are available for MIDI learn. Sets and presets with **VHS Glitch** need a build with this effect type, also on nodes.

### Retro and glitch presets

All five looks are available under **Effects → ••• → Presets** and in **Browse library…**. Choose the effect chain of a clip, a layer or the master.

| Preset | Effect chain and look |
| --- | --- |
| **VHS Tracking Intro** | **VHS → VHS Glitch → CRT**. A slight tape look, then a strong image jump with a dark signal failure and bright noise lines. On a freshly launched clip, the first failure starts after 2.6 seconds. |
| **Tube Monitor** | **Film grain → CRT**. Fine noise, visible scanlines, phosphor mask and tube curvature. |
| **RGB Fringes** | **RGB shift → Chromatic aberration**. Color channels shifted sideways and additional color fringes at the image edge. |
| **Pixel Tear** | **Pixel Sorting → RGB shift**. Bright areas draw horizontal streaks with a slight color offset. |
| **Beat Skip** | **Beat Stutter → Slit Scan**. Briefly holds the image on half beats and drags it along in horizontal time strips. |

### Black and white, vignette and film grain

- At **Monochrome** 100 %, **Film look** converts the image to black and white with separate weights for red, green and blue. **Tone curve contrast** and **Fade** shape the tones. **Silver print** is a finished black-and-white look with film grain.
- **Vignette** darkens the image edge. In the development build, **Center X** and **Center Y** control the center, **Radius** the inner area and **Feather** the width of the transition. **Strength** doses the darkening. The default values correspond to the previous centered vignette.
- **Film grain** offers **Strength**, **Grain size**, **Shadow weighting**, **Color grain** and **Grain rate**. For neutral grain, set **Color grain** to 0 %.

Beat pulse, Beat motion and the animation of Light Leak follow the session beat, even while the source is paused. Each of these stages renders in one pass. [Parameters and time contract](BEAT_EFFECTS.md)

Since 0.24, Bloom uses a four-stage multi-pass path. Two reduced RGBA8 targets per GL context are shared serially with Halation, Light rays, Anamorphic Streaks, Tilt-Shift, Pixel Sorting, Luma Mesh and Image to particles. The targets have about half the resolution and are limited to 960 × 540. After a frame without an active user, these targets are released. [Alpha contract and limits of Bloom](BLOOM.md)

All effects can be combined on clips, layers and the master, reordered, bypassed and mixed with Wet/Dry. The previous stages keep their main parameter. Luma Key, Chroma Key and Transform add several numeric/choice parameters; see [EFFECT_PARAMETERS.md](EFFECT_PARAMETERS.md).

| Family | Implemented | Main parameter / behavior |
| --- | --- | --- |
| Color | Desaturate, Invert, Brightness, Contrast, Saturation, Hue shift, Retro Palette | Desaturation, inversion, gain, contrast, saturation, color rotation and palettes with dithering |
| Tones | Posterize, Threshold, Sepia, Solarize | Number of tone levels, threshold, sepia strength, per-channel solarization above the threshold |
| Image structure | Pixelate, Blur, Edge detect, Sharpen, Pixel Sorting | Block size, simple nine-point blur, edge strength, sharpening and sorted brightness streaks |
| Geometry | Mirror, Zoom, Rotate, Kaleidoscope, Twirl, Wave distortion, Fluid warp, Luma Mesh | Mirroring, zoom, angle, segments, twirl, waves, a moving distortion field and a height grid in perspective |
| Optics | Vignette, RGB shift, Chromatic aberration, Vintage Glass, Anamorphic Streaks, Tilt-Shift | Edge darkening, color separation, glass look, horizontal light streaks and selective blur |
| Grid / time | Halftone, Scanlines, Strobe | Black-and-white dot grid by brightness, horizontal lines, flash frequency |
| Beat animation | Beat pulse, Beat motion, Light Leak | BPM-synchronous brightness, movement or light leak with adjustable waveform, phase and cycle length |
| Image history | Slit Scan | Vertical or horizontal time strips with up to two seconds between the first and last edge |
| Keying | Luma key, Chroma key | Brightness/RGB key, soft edge, inversion; Chroma additionally RGB color and spill suppression |
| Multi-parameter geometry | Transform | X/Y position, overall/axis scaling, rotation and pivot; transparent outside |
| Masking | Shape mask, Image / text mask | Procedural rectangle/ellipse or PNG coverage. Inversion, soft edges and multiplication with the input alpha |
| Light | Bloom, Halation, Relief light | Soft glow, red-orange fringe from SDR highlights, or directional gloss and shadow at brightness edges |

The eight extensions in 0.4 only use original GLSL implementations. Chromatic Aberration differs from the existing RGB shift through its radial separation. Halftone represents dark areas as larger black dots and preserves the input transparency. Scanlines darkens a fixed line grid. Twirl is neutral at Amount 50 %; Wave distortion follows the respective clip/layer or master clock. Pixel/grid sizes are mostly based on a normalized image height; antialiasing can differ between the preview and a large output.

## Further feasible effect families

Assessment based on the existing render architecture; the following functions are not implemented yet:

| Extension | Required work | Sensible order |
| --- | --- | --- |
| Larger Gaussian blur, further glow variants | The Bloom multi-pass path has been available since 0.24; additional quality/resolution levels need their own tests | The current Blur stays a simple filter; Bloom does not change it |
| Motion blur | Temporally weighted multisampling and separate load measurements | Build on the limited time-based effect path |
| Multi-pass effect shaders | Single-pass ISF and GLSL filters are available. Multiple passes need resource limits, versioning and diagnostics | After the multi-parameter and multi-pass model |

These families can in principle be implemented in C#/OpenGL without additional commercial packages. For high-quality results, they need the architecture work mentioned and their own pixel/performance tests; they should not be hidden as another meaning of a single Amount control.

## Adding an effect

1. Add a new `EffectKind` at the end of the enum and a catalog entry with an understandable parameter, neutral default and description.
2. For single-pass effects, add the GLSL branch in `EffectShaders.Body`. `ReducedEffectPipeline.cs` manages the shared targets for Bloom, Halation, Light rays, Anamorphic Streaks, Tilt-Shift, Pixel Sorting, Luma Mesh and Image to particles. Preserve transparency and execute GL in the context callback. Reuse existing intermediate targets in the next frame.
3. The editor supports the catalog entry automatically. Define further numeric/choice parameters in EffectParameters with stable keys; uniforms and the editor are generated from them. Resource parameters need their own contract.
4. Add expected pixel values or spatial differences in `EffectSmokeTest`. The existing test compiles every catalog entry and checks bypass; specific behavior needs an additional pixel check.
5. Test the effect specifically on the GPU. The complete GPU suite runs for a bundled release. Update the README and catalog and, for new dependencies, the license overview as well.

## Next stages

Since 0.23, the color picker reads a limited still image before the chosen stage in the GL callback. PNG masks are available from 0.56.0. [Shape masks, color dialog and reset](MASKS_COLOR.md)

Named preset files and undo/redo for structural/manual parameter changes have been implemented since 0.5, including merged control gestures. Presets can be replaced or appended per scope; export/import preserves parameters and bypass but creates independent IDs. Details: [EDITING.md](EDITING.md).

1. Since 0.26: a searchable personal preset library with tags, favorites and an isolated generator preview ([PRESET_LIBRARY.md](PRESET_LIBRARY.md)). Previews of your own media and preset automation remain open.
2. Additional resource parameters through the existing contract for named effect values and stable MIDI IDs.
3. A shared GPU composition result for preview and output, profiling with 1/2/4/8 videos and long chains.
4. Multi-pass effect shaders with an explicit uniform contract, diagnostics and resource limits.

These stages are planned and not implemented yet. The local `mainImage` import has a [separate texture workflow](SHADER_TEXTURES.md). Use [ISF or GLSL](LOCAL_SHADERS.md) to filter the incoming picture.
