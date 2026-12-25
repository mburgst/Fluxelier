# Fluxelier · product name and icon

Since 0.18 the product carries the provisional name **Fluxelier**. The **Light ribbon** motif, in use since 0.17, shows three folded planes of light in mint, cyan and violet on a dark tile. It picks up the ideas of layers and motion and the existing mint palette. The icon remains unchanged.

The product name is defined centrally in `Directory.Build.props` (`Product`); the interface reads the assembly metadata. The desktop assembly and executable are called `Fluxelier`, their Avalonia resources use `avares://Fluxelier/`. Persistent data paths stay `VideoMixer` so that existing sessions and tools continue to work. The Windows file description, system information and release manifest say Fluxelier.

## Files and integration

- Unmodified generated original: `src/Fluxelier.Desktop/Assets/Branding/light-ribbon-master.png` (1254 × 1254, RGBA).
- PNGs at 16, 20, 24, 32, 40, 48, 64, 96, 128 and 256 pixels: `app-<size>.png` in the same folder.
- Windows icon with all ten sizes: `app.ico` (32-bit DIBs up to 128 px, PNG for 256 px).
- `ApplicationIcon` embeds the ICO in the executable. The global Avalonia style `:is(Window)` also assigns it to derived windows. Since 0.40 the header shows the wordmark with an amber bar.
- The release also contains the ICO and the 256-pixel PNG in `artwork/`.

`scripts/Build-Icons.ps1` regenerates the sizes and the ICO from the existing master. It scales and converts the format, without new artwork or a network call. The normal build uses the checked-in export files. Transparency is preserved; the Windows LoadImage check covers all nominal sizes.

## Origin

Created on 6 November 2026 with the integrated **Imagegen** tool (built-in mode, no CLI or API key call). No reference images. The generated original is kept unchanged. The project artwork is provided under the project's MIT license. This is not a statement about trademark exclusivity of the motif or of a product name chosen later.

## Prompt used

```text
Use case: logo-design. Asset type: production Windows desktop application icon for an original live visual mixer / VJ instrument. Create ONE square icon asset, no presentation sheet, no lettering or words. The mark is a bold sculptural folded light-ribbon made of three interlocking broad planes, suggesting visual layers and a forward-moving play motion without using a generic play triangle. Strong asymmetric but balanced silhouette: a luminous mint-green upper plane (#77E7BB), a cyan middle plane, and a subtle violet lower plane; clear near-black negative-space separations. Subtle dimensional shading, crisp controlled edges, contemporary professional creative-software identity, restrained luminous color rather than bloom. Place the large mark centered on a deep charcoal (#101317) rounded-square tile with a very thin subtle rim. Tile occupies 94 percent of canvas, mark occupies 75 percent. Transparent canvas outside the tile's rounded corners. Designed to remain recognizable at 16, 24, 32 and 48 pixels: only three broad shapes, no hairlines, no details, no particles, no lens flares, no tiny facets, no camera or filmstrip, no letters, no watermark. Flat front view, no perspective tilted tile, no external cast shadow. Original visual identity, no existing product logos. 1024 by 1024 square.
```

