# Recording Program and saving still images

**● Rec** in the header of **Program** records the finished mix as a video file. **F9** does the same. While a recording runs, the button shows its length and a click ends it. Fluxelier keeps mixing without interruption when a recording starts or stops.

The **•••** menu next to **Rec** contains these commands.

| Entry | What it does |
| --- | --- |
| **Save still image** (**F8**) | Saves Program as a PNG file with 1920 × 1080 pixels |
| **Recording format…** | Choose MP4, ProRes 422 MOV or ProRes 4444 MOV with alpha, 720p or 1080p, and 30 or 60 fps. Preview the estimated video size before applying. |
| **Record sound** | Adds the input chosen in the [Audio tab](AUDIO.md) to MP4 recordings |
| **Recording folder…** | Chooses another folder. The default is `Fluxelier` in your Videos folder. |
| **Open recording folder** | Shows the files in Explorer |
| **Program scopes…** | Opens waveform and RGB parade |

The file names contain the start time, for example `Fluxelier 2026-12-25 23-31-05.mp4`. An existing file is never replaced. Format, sound and folder belong to the computer. Changing them leaves the set untouched.

## Choosing a format

![Recording format and estimated disk space](images/recording-format.webp)

Open **Recording format…** from Program or search for **ProRes** with **Ctrl+K**. The settings apply to the next recording. **Cancel** or **Esc** discards your changes. Finish any running recording first.

- **MP4** is the default for compact recordings with optional sound. At 1080p and 30 fps, plan for about 8 GB of video per hour.
- **ProRes 422 · MOV** stores each frame separately for editing. It uses the CPU and needs a fast drive. Allow roughly 66 GB per hour at 1080p and 30 fps, twice that at 60 fps. Try a short recording at show load first.
- **ProRes 4444 · MOV** keeps transparent areas for compositing titles and overlays in another editor. At 1080p and 30 fps, budget about 149 GB per hour for color plus space for the alpha channel. Test a representative clip before recording a show.
- **MOV is video only.** If you selected sound for MP4, the button reads **Apply without sound**. Switching back to MP4 restores your sound preference. The input can still drive meters, tempo and effects while recording MOV.

The size shown in the window is a planning estimate in decimal GB, excluding audio and container overhead. For MOV the estimate scales the [nominal ProRes rates](https://support.apple.com/en-il/102207) of about 147 Mbit/s for 422 and 330 Mbit/s for 4444 color at 1080p and 29.97 fps by the number of pixels per second. The alpha data varies with the picture and is extra. Actual size depends on the picture and encoder. The chooser does not scan the recording drive or reserve space.

## Recording transparent overlays

1. In VJ mode, stop or mute any opaque background. Launch a title, an overlay generator or an image with transparency. An opaque black clip still covers the picture.
2. Select **Recording format… → ProRes 4444** and apply. Use **F9** to start and finish a short clip.
3. In your editor, use **straight** (unassociated) alpha. Place the result above a bright image and check the edges.

Clip, layer and nested layer group effects can stay on. Bypass the Master chain and A/B bus effects and stop adjustment clips before recording alpha. These stages can read an already flattened mix.

With A/B enabled, use a compatible crossfade such as **Dissolve**, **Push** or **Wipe**. The A/B styles **Negative**, **Flash**, **Burn**, **Dip**, **Zoom**, **Inset** and **Fly in** rely on an opaque background or use bus opacity to change colors. You can still use those transitions between clips on a layer. Disabling A/B leaves the stored style intact.

The chooser explains a conflict. The recorder checks again at startup and stops before accepting an incompatible frame if the mix changes during capture. Choose **ProRes 422** or **MP4** to include these stages or record a Presentation feed.

Program and other outputs keep their usual black backing. Only the 4444 file gets transparent borders and uncovered areas. The master fader adjusts brightness while preserving coverage. **Blackout** covers the entire frame with opaque black. Artistic blends keep their appearance over black. When an additive highlight exceeds its coverage, the recorder increases alpha enough to preserve its brightness.

## What is recorded

- The picture includes effects, master fader and blackout, like the main output. Output profiles, slices and test patterns are not applied. A canvas with another aspect ratio gets black borders in MP4 and ProRes 422.
- In Presentation mode, the recording shows the feed that is displayed in Program, which is the feed of the selected row.
- MP4 starts with sound off by default. With **Record sound** and an input chosen in the [Audio tab](AUDIO.md), the file includes stereo AAC at 192 kbit/s. If the input is changed or lost during a recording, the gap stays silent and picture and sound remain in step.
- The recording runs in real time as long as the encoder keeps up. If Program stands still, the last image is repeated until something changes.
- The recording uses the preview of the main window. While that window is minimized, no new images are drawn and the recording repeats the last one. Move the window behind others instead.

## Encoder and load

For MP4, Fluxelier tries H.264 encoders in order, starting with NVIDIA, then AMD, Intel, Windows and OpenH264. MPEG-4 is the last choice. The tooltip of the running button names the encoder. FFmpeg does the encoding, so a recording needs the same [installation](../README.md#getting-started) as video playback.

MP4 targets 18 Mbit/s for 1080p and 10 Mbit/s for 720p at 30 fps, and half as much again at 60 fps.

MOV uses the local FFmpeg `prores_ks` encoder with four encoder threads. FFmpeg converts the 8-bit Program image to 10-bit 4:2:2 for ProRes 422 or 4:4:4 with alpha for ProRes 4444. Both use BT.709 video levels. The conversion cannot add source precision. A failed ProRes test reports the problem and leaves MP4 available as an explicit choice. No extra SDK, runtime or download is required.

Images are copied in the background so that the output does not wait for them. If the graphics card or the encoder cannot keep up, the previous image fills the gap. The tooltip shows the number of missed frames during the recording, the status line shows it afterwards. If the encoder falls more than two seconds behind, this time is left out and the recording becomes shorter than the show. The status line says so as well. Choose 720p or 30 frames per second in both cases.

A recording also raises the resolution of the Program preview to the recording size, which costs additional graphics time.

## If something goes wrong

After an interruption, complete fragments may be recoverable. The last seconds can be lost. If the drive is full, the recording ends by itself and the status line shows the reason. Closing Fluxelier finishes a running recording first.

## Implementation

`Rendering/ProgramReadback.cs` draws Program at the recording size, copies it into one of three pixel buffers on the graphics card and collects it in a later GL callback once its fence has been reached. `Media/ProgramRecorder.cs` owns five image buffers, one writer thread and one FFmpeg process. It assigns each image to an output frame by its capture time and fills gaps with the previous image. With sound, `Media/RawAvi.cs` sends images and samples through one pipe, because FFmpeg waits for both when it reads two. The sound follows half a second behind the images, so late blocks of the device still arrive in time. `Media/RecordingSound.cs` holds the samples on the same time axis as the images. After two seconds of backlog it skips the missing time instead of collecting ever more repeats. FFmpeg writes MP4 and MOV in fragments and finalizes a conventional file on clean stop when its muxer supports [hybrid fragmentation](https://ffmpeg.org/ffmpeg-formats.html#mov_002c-mp4_002c-ismv). Older muxers leave a fragmented file, which some editors may not accept.

`Rendering/RecordingAlpha.cs` checks for opaque processing stages and converts premultiplied color to straight RGBA after scaling. Coverage travels in the existing canvas alpha channel. While recording 4444, the preview skips opaque media shortcuts and finished canvas sharing. This can increase graphics load. Recording uses the same export target and bounded readbacks as MP4. Other exports draw an opaque picture even at the same size.

Tests encode synthetic images, check MP4 orientation, frame rate, length and the error path, and verify the single ProRes video stream, profile, pixel format and color tags with ffprobe. Further tests check the position of recorded sound, gaps, and devices whose clock runs fast or slow. The GPU/UI suite checks format changes, cancellation and sound preferences, records Program in all three formats, saves a still image and checks a simultaneous picture and sound change in MP4. The 4444 fixture checks clear, half-covered and opaque pixels in the decoded MOV, straight color at reduced master gain, unchanged Program brightness and opaque blackout. It runs with software rendering and without a hardware encoder.
