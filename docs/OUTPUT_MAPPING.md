# Output profiles, mapping and screen matching

Stage D begins with a shared virtual canvas, independent output profiles and local four-point mapping. Desktop and node use the same renderer and the same stored profiles. Since 0.34, [node deployment](NODE_DEPLOYMENT.md) can provide a set including media and select the profile ID on activation. The monitor choice stays local; opening a set or package manually remains possible.

## Usage

**▾ next to Open output → Output profiles & mapping…**, the same action in the **Set** inspector or **Nodes → Local output** opens the editor.

The preview adapts to the window height. Under **Slices & warp**, slice selection and sorting stay above the scrollable form. **Apply outputs** and **Reload / discard draft** stay visible at the bottom. Under **Screen matching**, soft edges and color correction are next to each other.

1. Enable **Enable output mapping** and set the canvas size. It determines the shared composition and the logical resolution for generators/shaders.
2. Create profiles or choose **Draft layout… → Left / 4K center / Right**. This template uses a 5760×1080 canvas and three source areas of equal width; the output profiles are 1920×1080, 3840×2160 and 1920×1080. Equal canvas shares do not mean equal numbers of output pixels. A center profile with 4K creates no additional source detail. **2 projectors · 20% overlap** creates 3456×1080 with two 1920×1080 profiles, a shared 384-pixel source strip and matching right/left edges. The actual projections still have to be aligned on the same surface.
3. Under **Slices & warp**, choose the source rectangle in canvas percent, rotation and mirroring. Drag the corners in the preview or enter target coordinates in percent. Four corners must form a convex, unfolded quadrilateral within the profile. Several slices can be sorted; later slices cover earlier ones, uncovered areas stay black.
4. **Layer routing** uses either all layers or explicitly selected stable layer IDs. Profiles can therefore show independent content or crops of the same mix. Missing IDs never bind to other layers by name.
5. **Apply outputs** applies the entire draft with one undo step. Only then does the set change. Closing discards fields that were not applied. A project change or output profiles changed elsewhere lock the old draft; **Reload / discard draft** explicitly reloads. Save the set to keep the settings permanently.
6. **Local display → Open applied profile on display** opens the applied profile on a local monitor. F11 toggles full screen, Esc leaves it. Monitor choice, window state and test patterns are runtime state and are neither saved nor transferred.

### Curved surfaces

Pillars, domes and the corner of a room need more than four corners. **Curve** under **Slices & warp** adds points to the slice:

![A slice bent around a pillar, in the large preview](images/curved-mapping.webp)

| Points across × down | For example |
| --- | --- |
| **3 × 2, 5 × 2** | A pillar. The upper and the lower edge bend. |
| **2 × 3, 2 × 5** | An arch that bends sideways |
| **3 × 3, 5 × 3, 5 × 5, 9 × 9** | A dome, a sail, an irregular wall |
| **13 × 5, 17 × 9, 24 × 12** and their upright variants | A wide or tall surface with uneven edges |
| **13 × 13, 17 × 17, 24 × 24** | Fine corrections around architectural details |

- Drag the small points in the preview. The curve runs smoothly through all of them, and three points in a row are enough for the round edge of a pillar.
- Without **Smooth**, the lines are straight and fold at each point. That fits steps and the corner of a room.
- Start with few points. More points can be chosen later and keep the shape.
- The four corners still place the whole slice. Moving one of them takes the curve along. **Reset warp** removes both.
- **Large preview** hides the settings, so that the points are easier to hit. Arrow keys move the last corner or point by one pixel of the output, with **Shift** by ten.
- Source framing, rotation, mirroring, the slice mask, soft edges and color correction work as they do on a flat slice.

### Find and adjust a single point

Choose **Column** and **Row** or use **Select center**. Crosshairs and the position in output pixels identify the point. In the preview, **Ctrl+arrows** move the selection without changing the surface. **Home** and **End** select opposite corners. **Ctrl+Home** returns to the center. Use **Backspace** or **Reset point** to restore a single point to its flat position. The four corners belong to the whole slice and are excluded from this reset.

![Point selection in a 24 by 24 projection mesh](images/dense-mesh-24.webp)

### Aligning a projector by eye

Open the profile on its display, choose **Preview grid**, and check **Show draft on outputs** below the preview. The open outputs then follow every change at once, so you can look at the wall while you drag. The set does not change until **Apply outputs**, and closing the editor returns the outputs to the applied shape. With **Grid on output** under **Local display**, the wall shows the grid as well.

### Fitting sources and matching outputs

**SOURCE FRAMING** in the slice tab chooses **Stretch** (previous behavior), **Fit** (the whole source crop with black borders) or **Fill** (crop centrally to fill the slice). The starting point is the chosen canvas source rectangle, not the original resolution of a single media file. Rotation by 90/270 degrees swaps its aspect ratio; mirroring stays independent. The target aspect ratio results from the average lengths of opposite edges of the quad in profile pixels. With a perspective warp, the rectangle fitted this way is then distorted projectively. The window/monitor area is still letterboxed to the profile aspect ratio.

**Screen matching** belongs to the chosen profile and applies to all its slices:

- **Left / Right / Top / Bottom:** 0–50 % of the respective profile width/height; 0 disables the edge. Soft, complementary smoothstep ramps. With blend gamma 1, two matching edges digitally add up to the original intensity if source crop, overlap and alignment match. Corners multiply both ramps.
- **Blend gamma:** 0.25–4; the weight is raised to the power of `1 / BlendGamma`. This approximates the brightness response of a projector. There is no automatic measurement and no universally correct projector preset.
- **Red / Green / Blue:** independent gain 0–200 %, 100 % neutral. Then **Color gamma** 0.25–4, neutral 1. The SDR color is limited and raised to the power of `1 / Gamma`; black stays black. The edges and finally master/blackout follow.
- **Reset screen matching** only resets these calibration values in the draft. Source framing, geometry, routing and running clips are kept. Apply is still one common undo step; saving the set keeps the values after a restart.

**Preview safe area** or **Local display → Safe area on output** shows 5 %/10 % guides and the center in profile coordinates. The test pattern is neither saved nor activated automatically on load. The other test patterns, the safe area and node previews pass through the same final correction. Color calibration is not ICC/HDR color management; blend ramps cannot remove the physical black level of a projector. Real brightness, alignment and color matching must be checked on the installation.

**Preview grid / color bars / live** only change the editor preview. **Grid on output / Bars on output** explicitly calibrate the profile that is already open. **Test off**, closing the editor and a project change end its test patterns. Master opacity and blackout also act on test patterns. The preview reads the current mix with its own GL surface but launches or seeks no clips and creates no additional decoders.

## Route a group of layers

Choose the output profile, open **Layer routing**, pick a group and choose **Use group layers**. This replaces the draft's selection with all current member layers, including layers in nested groups. Empty or removed groups cannot replace a route. Adjust the individual checkboxes if needed, then apply the draft. Undo restores the previous routing.

![Selecting layers from a nested group for an output profile](images/output-group-routing-1100.webp)

Slices set to **Profile** use this list of stable layer IDs. Moving a layer into or out of a group later leaves the list unchanged. Use the button again to refresh it.

## Choose an input per slice

In VJ mode open **Slices & warp**. For a side-by-side layout, select a straight slice without a mask and choose **Split L/R**. Each half gets the original source crop, framing and input. The right half is selected so you can change its input immediately. Choose **Preview live** to check it. Set **Fit** if you want to keep the picture's proportions. Click inside a dashed outline to select another visible, straight slice. Use the list for curves, masks and covered slices.

![Two slices on one screen with the right slice following a group](images/output-mapping.webp)

| Input | What the slice shows |
| --- | --- |
| Profile | The selection in **Layer routing**, initially all layers |
| Program | The full layer mix, even if the profile uses selected layers |
| L1, L2, … | One layer, identified by its saved ID even if the order changes |
| Group | All current members and subgroups, following membership changes |

All options keep mute, solo, group processing, A/B and master controls. A deleted layer or group appears as missing and its slice stays black. Undo the deletion or pick a different source. Readiness flags missing sources and empty groups. **Show slice…** in the check report visits the affected slice when the editor has no pending changes. Presentation uses its assigned feed and retains the VJ choices for later.

## Reuse a screen layout

1. Choose **Presets…**, enter a name and use **Save as…** to write a `.output.json` file from the current draft. It holds the output size, slice layout, visibility, framing, curves, masks and screen matching.
2. Select the destination profile and use **Presets… → Load preset…**. Check the preview of changes. For a private review leave **Show draft on outputs** off.
3. **Load into draft** keeps the destination profile name and ID, canvas size, layer selection and local monitor. Slice IDs and inputs stay with their positions. Extra incoming slices inherit **Profile**. A shorter preset removes the surplus slices in the draft. Check the assignments before choosing **Apply outputs**.

![Review of a screen preset before loading it into the draft](images/output-preset-review.webp)

Preset files are limited to 512 KiB. Grids above 9 × 9 require a build that supports dense meshes. They contain no media or display assignments. The set stores the result of Apply and can run without the preset file.

## Rendering and limits

In the development build, **Slice mask** limits the selected slice to a polygon in profile coordinates. Set three to 16 corner points in the preview and move them by mouse or touch. Concave shapes are valid as well. **Set mask in draft** takes the shape into the draft, and **Apply outputs** applies it to the session as one undo step. The projection shader cuts the slice area along this contour and uses the same render targets.

- At most eight profiles, eight slices per profile and four local output windows open at the same time. The program preview still shows the whole canvas. The normal **Open output** opens this full view; specific profiles are assigned in the mapping editor.
- Canvas and profiles: 16–8192 pixels per side, at most 8,294,400 pixels. All local outputs render the shared canvas size. A profile resolution determines the output aspect ratio; it changes neither the Windows display mode nor the actual monitor resolution. The final image is fitted into the existing window/monitor area, with black borders if the aspect ratio differs.
- Rendering: routed layers including their clip/layer effects and transitions → existing A/B/Outside compositing → master effects → crop/framing/rotation/mirroring/projective transformation → profile RGB/gamma correction → soft edge → master opacity/blackout. The edge coordinates belong to the entire profile and do not rotate with the source image. Arbitrary additional effect chains per profile remain open.
- An inverse homography in a dedicated GLSL pass avoids the diagonal distortion of a plain bilinear corner interpolation. Existing composition targets are reused; the mapping needs no additional full-frame render targets. GL objects are created and destroyed only in context callbacks.
- A curved slice is drawn as triangles with the perspective of its corners. Each axis uses eight steps per interval up to nine points, then as many whole steps as fit within 64 cells. Unchanged meshes reuse their geometry. A flat slice with points looks the same as one without. The points can leave the output, and what lies outside is cut off.
- With active mapping, the program preview is limited to a total budget of 960×540 pixels and the editor preview to 512×288; the aspect ratio is preserved. Generators/shaders still receive the same logical canvas coordinates. Pixel-dependent effects and sampling can look different in the reduced preview. Sources keep the chosen decode quality. Slice framing fits a canvas crop; an individual media fit per clip remains a separate function.
- Consecutive visible slices with the same input share a composition pass. Each change of input costs another pass, up to eight, reusing the existing canvas targets and decoders. Keeping related slices together can save GPU work where overlap order permits. Effect histories are separate per pass and share the existing per-window limits. Monitoring samples the finished projection.
- Every output context has its own composition/effect textures. Large canvases and several windows need GPU memory and processing time accordingly. Synthetic tests are no promise for several 4K videos or for projector or multi-computer synchronization.
- A removed assigned profile stays black with a render diagnostic until an existing profile is chosen. A project change closes additional windows and resets the primary output to the full canvas. Disconnecting from a controller does not change the local output.
- Still open: interactive remote editing of the geometry, black level compensation and frame lock. Deployment, prepared node cues, coordinated starts and shared media time are implemented separately; local panorama geometry alone does not synchronize separate computers. Synthetic tests are no physical proof for several computers or projectors.

## Persistence and responsibility

Schema **15** adds immutable profile calibration and slice framing to the OutputConfiguration/Profile/Slice values from schema 14. It reads sessions 1–14 and packages 6–15. Schema 14 keeps geometry and routing and gets neutral corrections and Stretch; before schema 14, mapping stays disabled. Newly saved sets and packages need Fluxelier 0.39+, also on nodes. Preset 2 and node protocol 1 stay unchanged. Copied profiles get independent profile/slice IDs; their immutable calibration values can be replaced independently.

Schema **51** allows up to 24 × 24 control points. Sets with dense grids use compact JSON within the same 4 MiB limit. Schema **50** stores VJ slice inputs. Earlier sets open with **Profile** on every slice. Update desktop and nodes together before using newly saved sets. Output preset format 1 is independent of the set version.

Schema **46** stores the curve of a slice. Older versions of Fluxelier cannot open such a set.

Core fully validates names, limits, IDs, layer references, rectangles and projective geometry before the commit. Apply binds to the original project instance and the original immutable output configuration. Undo only changes this configuration; running/paused decoders, master fader, blackout and prepared starts are kept. Persistent files contain neither local screen numbers nor test patterns.

Tests: OutputMappingTests/OutputMeshTests/OutputCalibrationTests for geometry, atomic rejection, history, migration, framing and package round trip; OutputMappingSmokeTest/CurvedMappingSmokeTest/OutputCalibrationSmokeTest for real pixels in two GL contexts, additive overlap, gamma/master order, framing, editor life cycle and unchanged native decoders. Node deployment/monitor tests cover the transferred and finally rendered values. No additional GL targets or decoders for the correction. Screenshots are in the respective GPU report folder. Physical multi-screen/projector alignment must be tested separately.
