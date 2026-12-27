# YouTube import

## Setup and usage

`scripts/Install-YoutubeTools.ps1` sets up the optional tools in `tools/youtube/`. An existing Python 3.11 or later and Node.js 22 or later are required. The installer only installs the two SHA256-locked wheels from `scripts/youtube-requirements.txt`: yt-dlp 2026.10.26 and yt-dlp-ejs 0.8.0. No global package changes, no PyInstaller binary, no `default` extras and no automatic tool updates. FFmpeg/ffprobe still come from the existing LGPL package. License texts and EJS bundle notes are in `licenses/`; see [THIRD_PARTY_NOTICES](../THIRD_PARTY_NOTICES.md).

The app looks for `tools/youtube/Scripts/python.exe` upwards from the app/working directory; alternatively `VIDEOMIXER_YOUTUBE_PYTHON`. Node is located through `VIDEOMIXER_NODE` or the PATH. Your own Python environments must contain the same required packages. Missing tools produce a hint with the setup command. On the tested computer: Python 3.14.8, Node.js 24.21.0. These externally provided runtimes are neither downloaded by the app nor published with it.

**Import link ▾ → YouTube…** in the main window imports a finished video of up to 61 minutes into the selected matrix position. The additional minute covers short intros and credits of one-hour videos. In the library, only the source is registered. Dropping a text link takes its target into the same dialog. 720p is the default, 1080p is optional. Browsers provide links in different ways. If a drag provides no text link, copy the URL into the dialog.

**Clip → Excerpts… → Detect scenes** checks the imported local video for cuts and dissolves. The analysis needs no chapter marks. Suggestions use the same media resource and can be viewed and edited before they are placed. [Scenes and excerpts](CLIP_EXCERPTS.md)

**Use YouTube chapters** optionally adopts existing chapter marks and titles as suggestions. For new imports, valid chapters are recorded in the local media manifest. For older imports, the explicitly chosen action only retrieves the metadata again if necessary. The assignment is checked against the unchanged local copy and its measured duration.

The interface and import control are C#. Python/Node only run as external tools during an import that was started explicitly. No game engine and no audio output.

## Pipeline

1. `YoutubeLink.Parse` accepts HTTP(S) links with a valid eleven-character video ID from youtube.com/www/m/music and youtu.be. Watch, Shorts, Embed and Live paths are reduced to a canonical watch link. No other hosts, credentials, special ports, channel/playlist imports or CLI options. Time, tracking and playlist parameters are removed.
2. The matrix checks its insertion capacity before the download through the read-only `InsertClips(..., preview: true)`. Before the actual change, the insertion is checked again against the current state. The project identity is bound for the entire operation.
3. A matching unchanged local copy is checked by its small manifest record, file size/modification time and ffprobe profile. Reuse needs no call to the provider. Damaged copies are kept but not used.
4. `YtdlpSource` reads the title, duration, uploader and reported license. An unknown/too long duration, running/announced streams, other IDs, playlists and reported DRM are rejected. Then follow a video format up to the chosen height and a separate temporary working folder. Video-only is preferred; a combined format is the fallback.
5. FFmpeg converts to a silent MP4 with the existing MPEG-4 Part 2 encoder, yuv420p, 30 FPS and at most 1280×720 or 1920×1080. The output only contains the first video stream in its original size or smaller. For videos of more than 30 minutes, the conversion limits the video bit rate to 4 Mbit/s for the 720p profile or 7 Mbit/s for the 1080p profile. Two codec threads and one filter thread limit CPU competition. The conversion still takes processing time next to the live output. The existing encoder can create larger files than the YouTube source.
6. ffprobe checks the codec, dimensions, FPS, size and duration of the result. For long imports, the output duration must match the duration reported by the provider to within two seconds. Only after a successful check is the working folder atomically renamed to a new immutable media folder. Intermediate download files are deleted beforehand. Existing finished copies are kept for saved sessions.
7. On the UI owner, the finished source is either registered or inserted atomically together with its clip. Preview, type badge, effects, MIDI and session persistence use the same paths as local video sources. The source and origin fields that have existed since schema 4 are sufficient. The new clip is stopped after the import.

`ExternalProcess` uses argument lists without a shell, limits stdout/stderr, reads both at the same time and, on cancellation/timeout, only ends its own process tree. In addition, blocked pipe reads are released by ending the process; the same safeguard has been added for ffprobe. yt-dlp runs with `--ignore-config`, without plugins, browser cookies, remote component downloads or the user's cache configuration. EJS comes from the installed wheel and uses the explicitly specified Node. The FFmpeg conversion only accepts local file/pipe inputs.

## Storage and cancellation

Default folder: `%LOCALAPPDATA%/VideoMixer/Media/YouTube`. A profile/video ID prefix and a GUID name every finished copy; it contains `clip.mp4` and `source.json`. There is no automatic cache cleanup because sessions reference these files permanently. Remove unused and undo delete no media files. To transfer a set to other computers, take the media along or relink them.

The app's own `.partial-<GUID>` working folders are removed after an error/cancellation. Before the recursive cleanup, it is checked that the folder is the app's own direct subfolder of the intended media directory. A process crash or missing file system permission can leave a temporary file behind; there is no automatic global cleanup.

A cancellation or session change prevents the project commit. If the file had already been completely published at this time, it is kept as a local copy for later imports. A target that fills up during the import is rejected atomically at the commit; the finished copy is kept for another attempt. Unrelated playback/decoders are not restarted by an import or undo.

Since 0.11, short-term Windows file locks during the atomic rename and the cleanup of the app's own working folder are retried within limits: at most five retries with a total waiting time of 1.5 seconds per operation. The download and conversion are not repeated. A cancellation still prevents publishing; the cleanup waits briefly for the release if necessary. Permanent permission problems remain visible errors.

## Limits

- One finished video per operation with a running time of at most 61 minutes. The download is at most 2 GiB, the converted file below 4 GiB with a reserve for finalizing the container. The metadata query takes at most 90 seconds, download and conversion at most 60 minutes each. The separate limit of 2 GiB per node deployment package still applies. Network accesses have shorter timeout and retry limits.
- No live streaming, login, cookie import, DRM circumvention, playlist download, link batch or resuming of cancelled downloads. Restrictions by the provider remain and are shown as errors. Shadertoy has had a separate limited import path since 0.13; see [SHADERTOY_IMPORT.md](SHADERTOY_IMPORT.md).
- Title/channel/license are statements by the provider; the app claims no content identity or automatic license clearance. Only download media you are authorized to use. Imported content does not receive an MIT license through this project.
- The cache checks the path/manifest/file fingerprint and stream profile, not a complete cryptographic content comparison. Damaged files that are already referenced are not repaired silently; relinking is available for this.
- Changes at YouTube can require updated yt-dlp/EJS versions. Updates are made deliberately through a reviewed change to the version/hash file, never when the app starts.

## Validation

The normal test run `scripts/Verify.ps1 -Gpu` uses original local fixtures. Among other things, tests cover the conversion to a silent MP4, cache reuse, origin, undo, process cancellation and cleanup. A synthetic 60-minute video with 64×36 pixels and 1 fps runs through the real MP4 conversion to 30 fps. The scene analysis then finds both cuts, including the one at minute 40, and importing it again uses the same file. A second test checks that the pipeline publishes no file if the input is ten seconds too short. The GPU/UI test opens the dialog and checks faulty input, cancellation and link drops. With a local test provider, it takes a video into the library and matrix, which both GPU outputs play.

A real online test is only started explicitly:

```powershell
./scripts/Verify-Youtube.ps1 -Url 'https://www.youtube.com/watch?v=VIDEO_ID'
```

It uses the same C# import pipeline, checks the finished file and then its reuse. Files/reports are stored in `artifacts/youtube-online-cache/` and `artifacts/youtube-online.json`, not in demo assets or Git. Network access and storing the requested video are explicitly part of this test. Successful on November 5, 2026 with the official Blender upload "Big Buck Bunny" (`aqz-KE-bpKQ`, provider statement Creative Commons Attribution): 1280×720, 30 FPS, MPEG-4, 634.57 seconds, 491,903,599 bytes; then a cache import without another download. This proves the function for this public upload, not for all videos, networks or simultaneous live load.
