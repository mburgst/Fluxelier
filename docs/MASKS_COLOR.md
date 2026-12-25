# Shape masks and color picker · 0.23

## Shape mask

Search for `Shape mask` under **Effects** and add the stage to a clip, layer or master. Expand **Parameters**:

- **Shape:** Rectangle or Ellipse.
- **Center X/Y:** center from the left/top in percent of the image width/height.
- **Width/Height:** size relative to the output image. For a circle at 16:9, the width in percent has to be smaller than the height, for example Width 45 %, Height 80 %.
- **Rotation:** −180 to +180 degrees, with aspect ratio correction.
- **Feather:** soft transition towards the inside, relative to the image height; for ellipses an approximation of the edge distance. Zero creates a hard edge.
- **Keep:** Inside keeps the inner area, Outside inverts the mask. A width or height of zero gives an empty mask; inverted, the entire image is kept.
- **Strength:** strength of the masking. **Wet/Dry** mixes the entire effect stage.

Masks multiply the existing alpha transparency. On a clip/layer, the layers below become visible; on the master, the finished mix is masked and removed areas appear black in the output window. The position in the effect chain matters: Transform before a mask moves the content, Transform after it moves the image that has already been masked.

Since 0.56.0, **Image / text mask** uses a PNG as an alpha or luminance mask. [PNG masks and controls](EFFECTS.md#fluid-warp-image--text-mask-relief-light-and-hud-scanner)

## Choosing the chroma key color

Click **Choose color…** on a **Chroma key** stage. The dialog offers hex values (`#RRGGBB` or `#RGB`), RGB numbers 0–255, eight color swatches and a color picker on a frozen image.

The picker reads the **input image directly before the selected effect stage**. Active effects placed before it are included; the selected keying stage and later effects are not. Green can therefore be chosen even if the keyer already removes it. For a bypassed chain, the picker shows the unchanged chain input. Pause is not lifted; running playback continues during the color selection.

The still image is at most 512 pixels wide and comes from the preview renderer, not from a screenshot of the desktop or the full original file. A click/touch takes margins and the image orientation into account. Semi-transparent pixels are unpremultiplied for the color selection; almost completely transparent pixels (alpha below 8/255) are rejected because their color is unreliable. The sampled 8-bit RGB value is not a colorimetric measurement of the original file or of HDR.

**Refresh snapshot** reads the current image again. An inactive clip or a muted layer/one set to zero has no live input; the dialog explains this and still allows manual color input. The picker does not start any clips automatically. No screenshot is stored or transferred.

All inputs stay a draft at first. **Apply color** applies R/G/B together as one undo step; **Cancel**, Escape and closing the window discard the draft. An effect stage that has been removed in the meantime or a replaced session prevents the change. Undoing the color keeps later live changes to tolerance, softness, wet/dry and other controls. The decoder and pause are kept.

## Selective color replacement

Add **Color & grading → Color Replace** in the catalog. Use **Source color** to pick the color to be replaced from the input image. **Replacement color** opens the same color dialog for the target color. Both fields support hex, RGB, color swatches and the picker. **Apply color** applies one color at a time as a common undo step.

**Tolerance** determines the range around the source color that is completely replaced by the target color. At 0 %, the matching 8-bit RGB value is hit. **Feather** determines how far the soft transition to the original color extends beyond this tolerance. At 0 %, the boundary is hard. **Wet / dry** doses the entire effect. The opacity of the pixels is kept. The start values are green as the source color, magenta as the target color, 8 % tolerance and 12 % feather.

The controls for tolerance, feather and the individual RGB channels can be assigned to MIDI targets and numeric drivers like other effect parameters. Set schema 24 and preset format 2 store the parameters. Opening a saved **Color Replace** stage requires a build with this effect type.

## Effect search and reset

**Find an effect…** filters the catalog by name and description. Without a match, Add is disabled. Stages that have already been added and playback stay unchanged.

**Reset** returns Amount, Wet/Dry and all named parameters of a stage to their defaults. The ID, position, on/off state and MIDI mappings are kept. Reset is a separate undo step; a stage that is already unchanged creates no history. MIDI pickup then uses the current target values again.

## Compatibility and resources

Schema 9 and preset format 2 stay unchanged. The color selection writes the existing RGB parameters and is therefore still compatible with Fluxelier 0.22. Sessions/presets **with Shape mask need 0.23 or later**; older versions do not know this effect type. All previous files can still be read, and portable packages include mask parameters like other effects.

At most one capture request per renderer is held on the control owner. Only in the GL callback is the matching input texture copied into a limited temporary target and read back. The texture/FBO are released immediately, dialog bitmaps are disposed of on refresh/closing; cancellation and a time limit remove the request. Inactive sources report availability without marking the live renderer as faulty. No additional decoder, no continuous readbacks and no new packages, models or downloads.
