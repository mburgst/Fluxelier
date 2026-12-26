# Recording Program and saving still images

**● Rec** in the header of **Program** records the finished mix as a video file. **F9** does the same. While a recording runs, the button shows its length and a click ends it. Fluxelier keeps mixing without interruption when a recording starts or stops.

The **•••** button next to it holds the rest:

| Entry | What it does |
| --- | --- |
| **Save still image** (**F8**) | Saves Program as a PNG file with 1920 × 1080 pixels |
| **Recording format** | 720p or 1080p, with 30 or 60 frames per second |
| **Record sound** | Adds the sound of the input chosen in the [Audio tab](AUDIO.md) |
| **Recording folder…** | Chooses another folder. The default is `Fluxelier` in your Videos folder. |
| **Open recording folder** | Shows the files in Explorer |
| **Program scopes…** | Opens waveform and RGB parade |

The file names contain the start time, for example `Fluxelier 2026-12-25 23-31-05.mp4`. An existing file is never replaced. Format, sound and folder belong to the computer and are not part of the set.

## What is recorded

- The picture includes effects, master fader and blackout, like the main output. Output profiles, slices and test patterns are not applied. A canvas with another aspect ratio gets black borders.
- In Presentation mode, the recording shows the feed that is displayed in Program, which is the feed of the selected row.
- The file has no sound at first. With **Record sound**, it contains the sound of the input chosen in the [Audio tab](AUDIO.md) in stereo (AAC, 192 kbit/s). If the input is changed or lost during a recording, the gap stays silent and picture and sound remain in step.
- The recording runs in real time as long as the encoder keeps up. If Program stands still, the last image is repeated until something changes.
- The recording uses the preview of the main window. While that window is minimized, no new images are drawn and the recording repeats the last one. Move the window behind others instead.

## Encoder and load

On the first recording, Fluxelier checks which H.264 encoder works on this computer and takes the first one of this list: NVIDIA, AMD, Intel, Windows, OpenH264. MPEG-4 is the last choice. The tooltip of the running button names the encoder. FFmpeg does the encoding, so a recording needs the same [installation](../README.md#getting-started) as video playback.

The target rate is 18 Mbit/s for 1080p and 10 Mbit/s for 720p at 30 frames per second, and half as much again at 60. One hour of 1080p at 30 frames per second takes about 8 GB.

Images are copied in the background so that the output does not wait for them. If the graphics card or the encoder cannot keep up, the previous image fills the gap. The tooltip shows the number of missed frames during the recording, the status line shows it afterwards. If the encoder falls more than two seconds behind, this time is left out and the recording becomes shorter than the show. The status line says so as well. Choose 720p or 30 frames per second in both cases.

A recording also raises the resolution of the Program preview to the recording size, which costs additional graphics time.

## If something goes wrong

The file stays playable up to the last seconds if Fluxelier or the computer stops during a recording. If the drive is full, the recording ends by itself and the status line shows the reason. Closing Fluxelier finishes a running recording first.

## Implementation

`Rendering/ProgramReadback.cs` draws Program at the recording size, copies it into one of three pixel buffers on the graphics card and collects it in a later GL callback once its fence has been reached. `Media/ProgramRecorder.cs` owns five image buffers, one writer thread and one FFmpeg process. It assigns each image to an output frame by its capture time and fills gaps with the previous image. With sound, `Media/RawAvi.cs` sends images and samples through one pipe, because FFmpeg waits for both when it reads two. The sound follows half a second behind the images, so late blocks of the device still arrive in time. `Media/RecordingSound.cs` holds the samples on the same time axis as the images. After two seconds of backlog it skips the missing time instead of collecting ever more repeats. The MP4 file is written in fragments and turned into a normal MP4 at the end, provided that the installed FFmpeg supports it.

Tests encode synthetic images, decode the file and check its orientation, frame rate, length and the error path. Further tests check the position of recorded sound, gaps, and devices whose clock runs fast or slow. The GPU/UI suite records the real Program picture, saves a still image, and records a moment in which picture and sound change together. It runs with software rendering and without a hardware encoder.
