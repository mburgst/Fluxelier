# Live video inputs · from Fluxelier 0.42

**Inputs ▾ → Windows video input…** at the top of the main window opens the Windows device list. Video sources that the locally installed FFmpeg lists through DirectShow are supported. This covers suitable USB webcams and HDMI capture devices. For OBS, first choose **Start Virtual Camera** in OBS and then refresh the device list in Fluxelier. [FFmpeg DirectShow](https://ffmpeg.org/ffmpeg-devices.html#dshow) · [OBS Virtual Camera](https://obsproject.com/kb/virtual-camera-guide)

1. Choose the target layer and tile and open **Inputs ▾ → Windows video input…**.
2. Select a device. If several devices have the same name, the list distinguishes them by number. **Start preview** opens the device and shows the source image in the dialog.
3. **Place clip** inserts a tile at the selected position. Occupied slots move to the right in the same layer, as with other sources. Placement and undo use the shared editing history.
4. Launch the tile to mix the live image. Clip effects, blend mode, layer opacity, effect chains, master and blackout use the existing GPU signal chain. **Clip → Preview…** and the preview in the media library can share a device that is already running.

Relinking a folder or file only applies to file-based sources. For another device, create a new live clip with the matching source. The source preview is for checking the image and signal. After a device error, stop and restart the preview or launch the clip again.

## Camera matching per input

From 0.60.0, open the matching controls through **Inputs ▾ → Windows video input…** or through **Clip → Preview…** on a live clip. Choose the input and use **Start preview** to judge the correction in the source image. These controls are available under **Camera matching**.

| Control | Effect |
| --- | --- |
| **Temperature** | Warmer or cooler, −100 to +100 %. |
| **Tint** | Green to magenta, −100 to +100 %. |
| **Exposure** | Digital brightening or darkening from −3 to +3 EV. |
| **Black point** | Negative values raise black, positive values deepen it. The range is −20 to +20 %. |

The controls first edit the source preview. **Apply** transfers all four values for the selected device into the set and the running mix. **Reset** sets the draft to zero. Changing the device or closing discards the current draft. Each **Apply** creates one undo step. All placements of the same exact device ID share the setting. Devices with the same name have their own values.

The matching processes the decoded SDR signal. Temperature and tint scale the color channels in linear light, and so does the exposure. The black point then acts on the SDR tone values. Program and output adopt the matching even when the live image is paused. With an active correction, the renderer uses one pass on existing intermediate targets and preserves alpha. Hand cutout and the combined cutout use the original camera images for detection. The color correction is applied before the other clip and layer effects. Changes to the matching renew affected effect histories in the render context.

Set schema 20 stores the matching under the exact DirectShow device ID. Sessions 1–19 load with neutral values. Portable packages of schemas 6–20 can be read. Sets and packages saved with schema 20 need Fluxelier 0.60.0 or later. [Release requirements](RELEASES.md)

## Automatic camera matching

From 0.61.0, open **Auto match…** in **Inputs ▾ → Windows video input…** or in the source preview of a live clip. Point the cameras at the same scene in the same light. Neutral surfaces with visible shadows and midtones are well suited for the comparison.

1. Choose the **Reference camera**. The other devices are preselected and can be deselected individually.
2. Click **Measure**. The measurement reads three current images per device. It shares captures that are already running and opens stopped devices one after another for the sample. **Cancel measurement** cancels and releases the input that was opened for the measurement.
3. Choose a camera under **Review target**. **Reference** shows the image of the reference with its stored values. **Current** shows the target camera with its previous correction, **Matched** with the suggestion. The four suggested control values are below the images.
4. **Apply** stores all target corrections together as one undo step. The manual correction of the reference serves as the model. You can then adjust the result per target camera under **Camera matching**.

The matching compares brightness and color distributions in the decoded SDR image. For very different views, large blown-out areas or missing detail, the suggestions are only of limited use. If the image data are insufficient, the dialog names the affected device and waits for another measurement. **Measure** is a one-time estimate per call. Only the applied control values are stored in the existing set schema 20. The live output adopts the values even on a paused image.

## Reusable camera profiles

From 0.62.0, **Profiles…** is available in **Inputs ▾ → Windows video input…** and in the source preview of a live clip. Choose the input and set temperature, tint, exposure and black point. Open **Profiles…**, enter a name and click **Save profile**. The dialog uses the four values that the controls had when it was opened, including a preview draft.

With automatic matching, choose the desired target camera under **Review target** after **Measure**. **Save profile…** opens the library with its current suggestion. You can therefore save the suggestion directly and continue reviewing the measurement.

In another set, choose the target input and open **Profiles…**. The list first shows profiles for the same exact device ID. **All cameras** also shows profiles of other inputs, for example if you want to try the values on a replacement device. **Load into preview** loads the chosen profile into the four controls. Start the preview to judge it and click **Apply** to adopt the values as one undo step. Selecting a device is enough to open and browse the library.

The local library is stored in `%LOCALAPPDATA%\VideoMixer\camera-profiles\library.json` and holds up to 256 profiles. Every name is available once per device ID. **Reload** reads the current state, also after a write conflict between two instances. Sets and mixpacks store the applied control values in schema 20. They therefore stay available on computers with a different profile library.

### Transferring camera profiles as a file

From 0.63.0, you can select a saved profile in **Profiles…** and save it as `.camera.json` with **Export…**. The file contains the format version, the name and the four correction values for temperature, tint, exposure and black point.

1. Transfer the file to the other computer and choose the desired live input there.
2. Open **Profiles…**, click **Import…** and choose the file. Fluxelier stores its own copy of the profile for the currently selected input and marks it in the library. If the name is already taken for this input, the copy gets a suffix such as `(2)`.
3. **Load into preview** loads the imported profile into the preview. **Apply** adopts the values into the set.

During import, Fluxelier checks the file size, format version and control limits. The library uses the same atomic storage and conflict check for the import as for saving a profile. A profile file is at most 16 KiB.

### Transferring several camera profiles as a package

From 0.64.0, open **Profiles… → Packages → Export package…** and mark the desired profiles. **Select all** chooses the entire local library. The export saves a `.camerapack.json` file with the selected profiles in groups per source camera. The file contains the display names of the source cameras and the correction values.

1. On the target computer, open **Profiles… → Packages → Import package…** and choose the file.
2. Assign an input to every source group under **Local input** or choose **Skip this group**. With several profiles, you can expand the list of profile names. Several source groups can be assigned to the same local input.
3. **Import profiles** adds all assigned profiles to the local library. If a profile name is already taken for the target input, the new copy gets a suffix such as `(2)`. To check and apply, choose a profile and use **Load into preview** and **Apply**.

The input assignment uses the device selection of the target computer. Sources with the same name stay visible as separate groups. A package covers up to 256 profiles and 1 MiB. The dialog checks the available places in the library. Fluxelier stores the imported selection in one step and reports write conflicts with other instances.

### Remembering assignments for the package import

From 0.65.0, enable **Remember assignments** in the import dialog and confirm with **Import profiles**. Fluxelier stores the assignments together with the imported profiles in the local library. With **Skip this group**, remembering removes an earlier assignment for this group.

On the next import, available stored targets are preselected. Check them in the dialog and change the input if needed. If a stored input is missing, the selection for this group stays open. Enable **Remember assignments** again if the new choice should also apply to later imports.

New packages use format 2. A source ID per camera allows reuse even with a different profile selection or order from the same source library. For packages in format 1, the remembered assignment applies to the same package content. Fluxelier 0.65.0 reads the profile library in format 1 and saves edits in format 2. Package and library format 2 need Fluxelier 0.65.0 or later.

### Managing camera assignments

From 0.66.0, open **Inputs ▾ → Windows video input… → Assignments…** to view assignments independently of a package. The list shows the source and the stored local input. For older entries without a source name, it shows a short excerpt of the source ID. **Source name** gives such an entry its own display name. **Local input** chooses the target for future imports, **Save** stores the change.

**Delete…** opens the confirmation for the selected assignment. This source group then needs a target choice again on the next import. A stored input without a current device is marked as **unavailable**. The assignment can still be named or deleted. **Reload** reads the library and the local device list again.

The management uses the stable source ID and exactly the chosen device ID. Display names are local labels. When remembering during a package import, Fluxelier adds names for new assignments and keeps existing source labels. The profile library stores the changes atomically in format 2 with optional display names.

## Operation and errors

The device list and placement alone do not start a capture. The explicit preview and local clip launches open the device. Several placements and the preview share one running capture per device ID. The number of devices that are active or being released at the same time is limited to eight per media pool. When paused, the placement holds an image as long as the device delivers a signal. Once the last consumer has ended, the capture process is terminated. The capture path is image only.

DirectShow negotiates the input mode with the device. Fluxelier uses a fixed raster of 640 × 360 RGBA with up to 30 frames per second and preserves the image aspect ratio. The frame buffer holds the current images and does not grow with slower consumers. The capture ends after eight seconds without a first image or after two seconds of a frozen image. On a failure, the mixer hides the affected image and shows the device status. Launching again makes another attempt. Device drivers, signal and hardware determine the actual compatibility and latency.

## Sessions, packages and nodes

Schema 16 stores the exact DirectShow device ID and the clip. The live source stays stopped when the set is opened. The package takes over the definition without recorded frames. It can appear as unavailable on another computer. For other hardware, create a matching local clip. Local matrix, column and MIDI launches work. Remote launches through node control reject clips and columns with live inputs. A live image that has already been opened locally remains part of the normal output and of an output monitor that was explicitly permitted.

Changes to or from live inputs are direct cuts. The live source has its own device clock. File In/Out, loop, cue Prepare and shared node media time apply to the respective other sources that support them.

The offline tests use synthetic frames and a test device list. In the local release build 0.42.0, the **Integrated Camera** delivered a camera image in the device preview, in the program monitor after a matrix launch and in the separate output window. F12 switched the full-screen output to black. The capture process ended after Stop. DirectShow only listed the integrated color camera on the test computer. An HDMI grabber and the OBS Virtual Camera were not available for the image check. [Validation log](VALIDATION.md)

With 0.50.1, Frame difference and Motion cutout were tested again with the physical **Integrated Camera** in Program and output. With clip and layer effects, the motion mask stays stable across repeated render passes of the same camera image. [Validation log](VALIDATION.md)

From 0.50.2, Motion cutout stores a short reference of the camera view when it is enabled. To change the background in the camera, keep still for about five seconds or switch the effect off and on briefly. Keep your hand out of the camera image at first while it learns again. [Camera cutout](EFFECTS.md#gradient-map-and-frame-difference)

For a webcam above a background clip, 0.51 offers the preset **Hand cutout**. Used in the clip or layer chain, it shows the detected hand with a filled palm. The detection runs locally, and the camera is released on stop as usual. [Hand cutout](EFFECTS.md#hand-cutout)
