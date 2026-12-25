# Media library and import · 0.10

## Resources and placements

`Core/MediaResources.cs` separates `MediaResource` from `ClipDefinition`. A resource has a stable ID as well as a name, source type, source and optional origin/attribution. Every placement has its own clip ID, effects, pad color and runtime state. `CreateClip` creates a fresh instance without effects or MIDI mappings. The matrix clipboard stays independent of this and also copies the clip effect chain.

The same source type and the same path are deduplicated; on Windows, upper/lower case and path separators are normalized. Import and load paths are resolved to absolute paths first. No content hashing, no file copy, no automatic resolution of symlinks. Origin/attribution are additionally kept on existing clip instances; the resource adopts the source metadata when it is first registered.

The maximum is 2,048 resources per session. `AddResources` plans before every change. `InsertClips` only registers new sources after a successful check of the 64 slots and within the same undo step. `PlaceResources(..., preview: true)` is read-only. Imported library sources survive undoing a later placement. `RemoveResources` completely rejects mixed selections with sources that are still in use. None of these operations changes original files.

## Persistence

`Resources` and `ClipDefinition.ResourceId` have existed since schema 4; the current schema 6 additionally contains transport values and MIDI value pickup and keeps this contract unchanged. To preserve the existing renderer/decoder contract, clips still carry the source type and path; validation requires consistency with the referenced resource. Duplicate resource IDs/sources, missing references, differing source types/paths and collisions with clip IDs are rejected.

Schemas 1–3 migrate the existing clips to a resource list. Clip/effect IDs and MIDI mappings are kept; existing schema 4 resources keep their IDs. Relative paths are resolved against the session folder; for old sessions, relative path aliases are merged afterwards as well. Unplaced resources are stored, and paths are written relatively, as with clips. The limit for the entire session file stays at 4 MiB. Older applications without schema 6 support cannot load newly saved sessions.

## Window, selection and drag and drop

`Desktop/Library/MediaLibraryWindow.cs` is a separate modeless window. Search and type filter limit the visible results; the selection is kept across filters and pages. The counter points this out. The order of insertion is the resource/import order, regardless of the order in which rows were marked. 16 rows per page limit the number of controls and requested preview images. Checkboxes and the insert button form the touch workflow; native mouse drags carry project-bound resource IDs and use Copy, matrix rearrangements still use Move.

`Desktop/Library/MediaLibrary.cs` connects the window with the matrix, handles file, clip, YouTube and Shadertoy link drops and keeps the insertion target up to date. YouTube downloads have been available since 0.8; the origin badge stays independent of the local MP4 playback format. Single-pass Shadertoy links with optional Common code have been available since 0.13, including API/GLSL/JSON import, a GPU pre-check and a local cache; see [SHADERTOY_IMPORT.md](SHADERTOY_IMPORT.md). Matrix clips are not removed when they are dropped into the library; their automatically registered sources are selected.

Matrix and library share `ThumbnailCache`: two simultaneous jobs, at most 128 finished images. At most 64 matrix tiles plus 16 library rows are requested. Identical sources share the bitmap and decoding work. Shader posters still run in the existing GL context; an invalid inactive shader does not replace live diagnostics. When the window closes or the page changes, jobs that are no longer visible are dropped. The files of visible rows are checked again in the background; the Missing only filter is evaluated anew with Refresh.

## Cancellable preparation

`MediaImport.PrepareBatch` accepts a `CancellationToken` and progress reports. It checks existence and extension and collects individual errors, but performs no codec conversion or complete media decoding. Progress is reported at most every 16 entries and at the end. The complete result is only available after a successful preparation.

The host runs the preparation in `Task.Run` and applies it synchronously on the UI/control owner. Before the commit, cancellation, project identity and the current target state are checked. A cancellation changes neither the library nor the matrix. A session change discards the result; closing cancels. Late progress reports are discarded based on the job identity. A synchronous file system access in progress cannot be cancelled immediately; the next token check follows after it returns.

## Creating video proxies

Mark the desired videos in **Media library** and choose **Create video proxies**. The selection applies across search filters and pages. Fluxelier takes the video sources of the selection into account and keeps using proxy assignments that are already valid. **Cancel operation**, closing the library and an error discard the entire job. The display names the video currently being processed and shows the progress of the entire job.

The installed FFmpeg creates silent files with individually encoded frames. Normal 8-bit videos in YUV 4:2:0 with even dimensions are stored as MPEG-4 in MP4. For other sources, such as videos with alpha, Fluxelier uses FFV1 in Matroska. The profile fits videos into 1280 × 720, or 720 × 1280 in portrait format, without upscaling. FFV1 files can be larger than the original. The metadata check requires a known duration and frame rate and compares both values as well as the aspect ratio.

After a complete check, Fluxelier stores the finished files in `%LOCALAPPDATA%/VideoMixer/Media/Proxies` and links them in one undo step. Temporary files of a cancelled or failed job are cleaned up. Finished files are kept for redo and other sessions. The next start of a placement uses the assigned proxy if both files still match the verified version. Placements with **Use original pixel size**, the set quality **4K · source detail** and portable packages use the original files. [Playback with proxies](CLIP_PLAYBACK.md)

## Media details and relinking

`Media/MediaProbe.cs` reads the first video/image stream with the external ffprobe: codec, dimensions, frame rate, duration and pixel format. A single process runs for at most eight seconds; stdout/stderr are limited, permitted protocols are file/pipe. Probe budget: 5 MB and three seconds of analysis; the information is not a complete integrity test. No audio track is played. Images get no misleading default FPS or duration. Shaders are read up to 128 KiB and checked against `ShaderSourceRules`; GPU compilation remains the task of the renderer.

`MediaProbeCache` serializes analyses and holds up to 128 successful results by type/path/file size/modification time. Errors are not cached permanently. File changes during a job prevent the result from being adopted. There is no automatic analysis of the entire library and no schema change. `FfmpegLocator.FindProbe` first looks at `VIDEOMIXER_FFPROBE`, then next to the FFmpeg that was found and finally in the PATH.

`RelinkPlanner.Search` only creates suggestions based on the complete file name (on Windows regardless of upper/lower case). The search runs in a chosen folder and up to 64 levels of subfolders; reparse points and inaccessible folders are skipped. More than 20,000 files considered abort the search without a partial result. Several matches, two missing sources with the same target and targets that are already used by other resources stay blocked. No claim about identical content is made.

`Desktop/Library/RelinkReviewWindow.cs` shows at most 16 suggestions per page, complete old/new paths, error status, checkboxes and an explicit Apply. `MediaRelinking.cs` binds the search/file dialog to the original project and checks the source IDs/paths again before the commit. `RelinkValidation.PrepareAsync` checks all selected files for existence, the same source type and readable metadata or the shader contract. Errors, cancellation and outdated suggestions lead to no change; file system accesses can delay the cancellation until they return.

`Core/ResourceRelinking.cs` replaces resource paths and the paths of all related placements in one undo step. Core does not access the file system for this. Unplaced resources are supported as well. Existing clip/effect objects as well as IDs, names, colors, origin and MIDI mappings are kept. Undo only stores paths and resets no live values. `MediaPool` additionally compares the path captured when the decoder started: only active sources that have actually changed are reopened, pause is kept, stopped clips stay stopped. Playback begins at the first video position; the layer/effect clock continues unchanged. Decoder and thumbnail jobs capture a path snapshot so that a later change does not silently alter their job.

Restoring a file at the unchanged path is not a relink step. After a decoder error, launch the clip again. The source check does not eliminate later decoding errors or shader compiler errors. Original files are never moved, overwritten or deleted.

Since 0.14, `.vmshader` packages with embedded local images can be imported like normal shader files, stored in the library and dragged into the matrix. Origin/attribution from the package are kept; Inspect shows the number of channels. Details: [SHADER_TEXTURES.md](SHADER_TEXTURES.md).

## Limits / next steps

- No global library database across projects, no folder monitoring and no media packages.
- No automatic transcoding of local file imports, content hashes, file collection or complete frame validation. The YouTube import has its own MP4 conversion step.
- At most one import/analysis/search preparation at a time; progress and cancellation use the same controls. Single YouTube videos with local reuse and conversion are available; a parallel job/link queue is open. See [YOUTUBE_IMPORT.md](YOUTUBE_IMPORT.md).
- Actual mouse drags between windows and touch gestures must be tested on a device. Automated tests cover the routed file/resource drops, selection/search/pages, cancellation, cache and GPU output.
