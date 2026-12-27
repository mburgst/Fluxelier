# Virtual camera on Windows 11

Since version 0.73.0, the Windows x64 release includes the virtual camera. On Windows 11, the Fluxelier desktop app can provide Program as a camera with 1280 × 720, 30 fps and NV12. It sends the mix including clip, layer and master effects, master fader and blackout. The output uses the program canvas with black borders when its aspect ratio differs from 16:9.

## Using an Elgato Facecam in Teams

1. In Fluxelier, open **Inputs ▾ → Windows video input…**, place the **Elgato Facecam MK.2** as a clip and launch it in the matrix. Add the effects you want. The Windows live inputs use the FFmpeg that is already set up for Fluxelier. [Live inputs](LIVE_INPUTS.md)
2. Choose **▾ next to Open output → Virtual camera output… → Set up and start…**. Windows asks for administrator approval once. After that, **Start camera** is enough. The interface uses the camera component shipped with Fluxelier and Windows Media Foundation. [Virtual cameras in Windows](https://learn.microsoft.com/en-us/windows/win32/api/mfvirtualcamera/nf-mfvirtualcamera-mfcreatevirtualcamera)
3. In the Teams desktop app, open **Settings → Devices → Camera** and select **Fluxelier (Windows Virtual Camera)**. The suffix of the name depends on the Windows language. Check the result in the preview and choose the microphone separately. [Teams device settings](https://support.microsoft.com/de-de/teams/notifications-settings/manage-your-device-settings-in-microsoft-teams)

The DirectShow input currently processes the camera at 640 × 360 and up to 30 fps. The 720p mix that is sent can contain titles and other sources at a higher resolution. The detail of the camera image stays limited by the input raster.

**Stop camera** and closing Fluxelier remove the camera from the running Windows session. The dialog can be closed while the output is running. **Remove registration** removes the Windows registration of the camera module for your account on request, with administrator approval. The next start then asks for setup again. The device output only starts manually. It belongs to the current Windows account and is not stored in sets or packages.

## Technology and testing

The bundled Media Foundation source runs in the Windows Camera Frame Server. The registration loads the file from an administratively protected folder below `Program Files`. For each account, the service creates a protected shared memory area for the most recent image. Fluxelier only reads Program inside GL callbacks and while an application is requesting images. Spout and the virtual camera use the same GL target for the export. The conversion to NV12 takes place outside the render callback. Blackout, context loss and outdated render data result in black.

`Fluxelier.exe --smoke-test <report.json> virtual-camera` checks the image path with a generated test pattern and a Media Foundation reader. `virtual-camera-windows` additionally checks the Windows device enumeration and the image output through the camera that is already registered for this build. With FFmpeg set up, this test uses a separate DirectShow reader. The automated check does not use a physical camera.
