# Video decoding on Windows

Open **Video decoding…** from the application menu or search for **D3D11** with **Ctrl+K**. The window can stay open while you mix. Use **Fallbacks and errors only** to keep an eye on clips that need attention.

![Video decoding window with sample clips and illustrative timings](images/video-decoding.webp)

The screenshot uses example rows. Measure your own clips on the show computer.

## Try it during preparation

1. Enable **Prefer D3D11**. This option starts off and is saved on this computer. The set, edit history and controller assignments stay unchanged.
2. Launch a compatible clip. Existing and prepared decoders keep their previous setting. To compare the same clip, stop it during rehearsal and launch it again.
3. Check **Decoder** and **First frame**. First frame includes the wait for decoder resources, inspection and startup. It does not measure projector latency or sustained frame rate.
4. Compare a representative mix with the preference on and off. Decode, transfer, scaling, storage and rendering costs depend on the machine. Leave the setting off if software works better.

## Reading the status

| Decoder | Meaning |
| --- | --- |
| Checking / Opening | The worker checks the input or is waiting for its first hardware frame. |
| D3D11 | FFmpeg delivered a picture from a D3D11 surface. Frames return to the CPU before scaling, conversion and upload to the renderer. |
| CPU | Software decoding is selected or the input is outside the supported formats. A note explains a skipped hardware attempt. |
| CPU fallback | The D3D11 attempt did not deliver a complete first frame. Fluxelier retries the same range in software. |
| Hap textures | A compatible Hap movie takes the separate compressed-texture path. |
| Camera / Spout | These live sources keep their own capture or receiver path. |

A software retry that also fails leaves an error in the row. A decoder error after a segment has already delivered frames is reported without replaying the segment. Stop the clip, turn off the preference and launch it again to use software from the beginning.

## Scope and limits

- The decoder checks the actual playback file, including an assigned [playback copy](MEDIA_LIBRARY.md#playback-copies). It tries H.264, HEVC and AV1 in 8-bit or 10-bit planar 4:2:0. Device, driver and codec profile determine availability. GIFs, photos, posters and editor scrubbing keep their existing paths.
- The [FFmpeg hardware input](https://ffmpeg.org/ffmpeg.html#Advanced-Video-options) and [frame download](https://ffmpeg.org/ffmpeg-filters.html#hwdownload) use the existing installation. No driver, codec or extra runtime is downloaded. Hardware decoding is independent of the desktop rendering backend.
- An optional ffprobe check runs on the decoder worker. A missing probe or unknown format leaves playback on the CPU. Native-size playback still needs its usual dimensions check.
- The first hardware read of a segment has a five-second deadline. Pausing before that read does not consume the deadline. The failed process closes before one CPU retry. A source that fell back stays on the CPU through loops and range edits. A fresh decoder may try again.
- The renderer still receives RGBA8 pictures. Decoding 10-bit source data does not add HDR output. The same setting applies to new video players in VJ layers, patch inputs and Presentation feeds. Each computer has its own preference.
