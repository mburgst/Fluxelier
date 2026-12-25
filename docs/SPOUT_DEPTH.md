# Spout and model-based depth

## Spout input and output on Windows

Open **Live inputs… → Spout I/O…** in the main window. Under **Spout input**, choose a sender from the list or enter its exact name. **Place clip** inserts it at the selected matrix position. A local launch opens the receiver. **Retry input** repeats a failed reception. Several running placements of the same sender use a shared receiver. Up to four senders can be active or fading out at the same time.

Under **Program output**, choose the sender name and 720p or 1080p and press **Start sending**. The stream contains the mixed Program canvas including master effects, master fader and blackout. The pixel resolution is independent of the size of the Program area. If the canvas has a different aspect ratio, black borders fill the 16:9 image. Projection profiles and their calibration apply to the respective mapped outputs. **Stop** removes the sender. A started sender stays active when the Spout dialog is closed and ends when the main window is closed.

The Windows x64 bridge uses SpoutDX 2.007.018 and D3D11 shared textures. It exchanges images with the Avalonia renderer through a limited CPU transfer. Input and output process up to 30 images/s. The input supports 8-bit RGBA/BGRA/BGRX up to 2,073,600 pixels with at most 1920 pixels per side. Sharing requires compatible graphics adapters and the same Windows session. The output and receivers belong to the respective local Fluxelier instance.

Schema 23 stores the Spout source as an exact local sender name and opens it stopped. In a portable package, the binding is in the set manifest. The matrix is used to launch Spout clips locally in VJ mode.

## Model-based depth effects

Open **Model depth** in the effect catalog. The effects can be used in clip, layer and master chains.

- **Depth Fog** tints parts of the image from a relative distance onwards. Density, start, gradient and RGB color can be adjusted.
- **Depth Focus** blurs parts of the image in front of and behind the chosen focus. Focus distance, focus range and radius can be adjusted.
- **Depth Map** makes the relative depth visible as grayscale. Near areas appear brighter.
- **Depth Mask** cuts out parts of the image using the same relative depth estimate. As a clip or layer effect, the mix below becomes visible through the transparent areas. In the master chain, the mask acts on the entire mix.

### Cutting out the foreground or background

Add **Model depth → Depth Mask** to the desired effect chain. With **Keep**, choose **Foreground** or **Background**. **Depth cutoff** sets the boundary on the relative scale from near (0 %) to far (100 %). **Feather** controls the width of the soft transition around this boundary. At 0 %, the separation is hard. **Strength** and **Mix** dose the cutout. The start values are the foreground, a depth boundary of 50 % and a transition of 15 %.

To cut out a camera image, place the desired new background below the camera layer in the mixing order and add the mask to the clip or layer. Choose the boundary in the running image. The depth is estimated relatively for the respective input image and can shift with another camera position, composition or lighting. The effect parameters are stored with the set and preset. Opening a saved **Depth Mask** effect requires a build with this effect type.

### Depth map and resources

Fluxelier evaluates Depth Anything V2 Small locally with the existing ONNX Runtime. The model processes the image at the respective effect input. The inference resolution is typically 224 × 126 pixels at 16:9. The sampling runs with a delay and a limited queue. While the model starts and no current map is available, the effect input stays visible. Bypass, source changes, blackout and context teardown discard the related maps. The scale refers to the estimated distance within the image. Input pixels stay local.

The included model and bridge files are copied locally during the build. The Windows x64 build needs a computer with SSSE3 support for the bridge. Origin, license and checksums are in the [third-party notices](../THIRD_PARTY_NOTICES.md).

## Testing

- `Fluxelier.exe --smoke-test <report.json> spout-depth` uses generated images, the SpoutDX transfer and the real model. It checks the foreground/background mask, soft transparency over a second layer, mix, master, blackout, image orientation, bypass and signal loss.
- `Fluxelier.Node.exe --smoke-test <report.json> show-rehearsal` checks the compact cue UI, simulated APC inputs and authenticated node control over loopback. If a second display is available, the node output window is opened there.
