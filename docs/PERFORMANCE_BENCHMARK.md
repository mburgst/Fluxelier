# Performance tests of Fluxelier

## Trimmed loops with a prepared pass

A trimmed, reversed or ping-pong loop needs a new FFmpeg process for every pass. This process previously started at the boundary, and the last image stood still until the first new one arrived. It now starts up to one second earlier and waits with its first image.

A test program played one MPEG-4 clip for 12 seconds at a decode quality of 360p and recorded the interval between two new images. At 30 FPS, an even sequence has 33 ms. The computer was a Linux virtual machine with two processor cores and no graphics card.

| Clip | Playback | Intervals over 60 ms before | now | Longest before | now |
| --- | --- | ---: | ---: | ---: | ---: |
| 720p | Trimmed loop, 2 s | 5 | 0 | 99 ms | 41 ms |
| 720p | Trimmed loop, 0.3 s | 36 | 0 | 102 ms | 40 ms |
| 720p | Reverse, 4 s | 7 | 0 | 198 ms | 40 ms |
| 720p | Ping-pong, 2 s | 7 | 0 | 210 ms | 39 ms |
| 1080p | Trimmed loop, 2 s | 5 | 0 | 139 ms | 44 ms |
| 1080p | Trimmed loop, 0.3 s | 35 | 0 | 118 ms | 40 ms |
| 1080p | Reverse, 4 s | 7 | 0 | 322 ms | 39 ms |
| 1080p | Ping-pong, 2 s | 7 | 1 | 282 ms | 131 ms |

A loop that starts later in the file but has no Out point still pauses once for about 100 ms, because its length is only known after the first complete pass. The second process runs for at most one second per pass and only decodes until its output pipe is full.

## Eight videos: decoder threads and scaling

On Windows, both FFmpeg pipes block the thread that reads them. In VJ mode, clips at 360p and 720p used the shared thread pool for this. With eight clips and their prepared successors, the pool had to grow by up to 30 threads before other work continued. Every video and GIF decoder now reads on its own thread. In addition, FFmpeg scales a video before the conversion to RGBA. For a 10-second 1080p clip at 720p, this reduces the CPU time of FFmpeg from 6.8 to 1.6 s. For a 720p clip at 360p, it falls from 2.2 to 0.6 s (measured separately on Linux).

A test program launched columns with eight different MPEG-4 videos at 30 FPS and polled the media pool every 4 ms. "First image" counts from the column launch, "late" is the delay of a change to the next pass after its beat. Lower values are better. The computer was a virtual machine with four processor cores and no graphics card, so the measurement covers decoding only.

| Source and decode quality | Playback | First image, median / p95 before | now | Intervals over 100 ms before | now |
| --- | --- | ---: | ---: | ---: | ---: |
| 720p at 360p | Whole file | 414 / 669 ms | 196 / 232 ms | 201 of 3,700 | 0 of 6,312 |
| 720p at 360p | Trimmed loop | 572 / 974 ms | 226 / 267 ms | 193 of 3,710 | 77 of 5,972 |
| 720p at 360p | 4 beats at 120 BPM | 648 / 1,294 ms | 457 / 614 ms | 287 of 838 | 4 of 6,069 |
| 1080p at 720p | Whole file | 538 / 875 ms | 317 / 571 ms | 663 of 1,292 | 117 of 5,411 |
| 1080p at 720p | Trimmed loop | 564 / 965 ms | 412 / 711 ms | 708 of 1,430 | 193 of 4,894 |
| 1080p at 720p | 4 beats at 120 BPM | 998 / 2,317 ms | 882 / 1,767 ms | 35 of 40 | 432 of 1,580 |

| Beat change late | Before, median / max | Now, median / max |
| --- | ---: | ---: |
| 720p at 360p | 502 / 1,303 ms | 20 / 31 ms |
| 1080p at 720p | 676 / 3,595 ms | 505 / 1,415 ms |

Eight beat loops with 1080p sources need up to sixteen decoders and still overload four cores. Trimmed loops without a crossfade started a new FFmpeg process at every boundary at the time of this measurement, which explains their long intervals. They now [prepare the next pass](#trimmed-loops-with-a-prepared-pass). Values on a computer with more cores and a graphics card will differ.

## Adaptive Program preview

The relief takes effect for VJ compositions with at least two visible, active layers. A layer that is muted or turned down completely does not count. As soon as only one layer is visible, the preview runs at the regular rate again.

Three frame intervals of more than 25 ms within half a second at a visible local output trigger the relief. For this, a direct window measures the drawing time of every new output texture. For the other output paths, the progress of the render callback or image handover serves as an approximation. The Program preview then requests regular images with a target of 30 FPS. Three seconds after the last accumulation, the throttling ends. After the last affected output has been closed or minimized, the next regular preview request is released again. The output keeps its own rate. Explicit image queries can request a render callback immediately. With an active Spout Program output or virtual camera, the preview works at its regular rate.

On Windows with ANGLE, the multi-layer Program preview uses the existing context-local D3D11 upload for suitable file videos up to Full HD. A video buffer that has already been created stays usable when the second layer is hidden. If support is missing, OpenGL takes over. For two to eight suitable VJ video layers, the same shader as at the direct output can calculate normal mixing and simple color correction in one pass. The preview still uses its own GL context and the existing decoders.

The comparison adds a visible Program preview with the pixel budget of the main window to the test setup. `full` uses the previous GL upload, the individual mixing passes and the regular preview rate. `adaptive` uses the optimizations of the development build. Both variants use the same output settings. Measured are the first drawing of every new texture per window and the render callbacks of the preview.

```powershell
./scripts/Measure-Performance.ps1 -SampleSeconds 15 -TraceHandoffs -CompositionBackend dxgi -IndependentCanvases -IndependentSnapshots -LegacyDxgiTexturePacing -ProgramPreview full
./scripts/Measure-Performance.ps1 -SampleSeconds 15 -TraceHandoffs -CompositionBackend dxgi -IndependentCanvases -IndependentSnapshots -LegacyDxgiTexturePacing -ProgramPreview adaptive
```

On Intel Arc 140T, two pairs in reverse order ran before the limitation to multi-layer compositions. Every cell contains the average number of new images per second per output and the total number of frame intervals above 25 ms in both windows during the 15 seconds. The synthetic file videos delivered 1080p30, each of the two independent compositions had 1920 × 1080 pixels. Measured in the process when drawing the new texture.

| Run | 1 layer · images/s / gaps | 4 layers · images/s / gaps | 8 layers · images/s / gaps | Report |
| --- | ---: | ---: | ---: | --- |
| 1 · previous preview | 60.0 / 0 | 58.4 / 34 | 37.2 / 520 | Measurements (`artifacts/performance/benchmark-8d7116b54cc945e2ba94ff5f0bd0ee1c/benchmark.json`) |
| 2 · optimized preview | 59.9 / 1 | 59.3 / 22 | 55.9 / 133 | Measurements (`artifacts/performance/benchmark-0b5daa34e11a430aa2b5175903a59ae4/benchmark.json`) |
| 3 · optimized preview | 57.2 / 72 | 50.9 / 182 | 11.3 / 189 | Measurements (`artifacts/performance/benchmark-4e3d1d537499464f8e5d2c8946847eb8/benchmark.json`) |
| 4 · previous preview | 59.7 / 9 | 32.8 / 520 | 11.2 / 290 | Measurements (`artifacts/performance/benchmark-e6d1e79d5f074dfe8b66c528cccd4eb0/benchmark.json`) |

With four and eight layers, the long frame intervals decreased in both pairs. With one layer, the previous path had fewer outliers in both pairs. During the cross-check, further Fluxelier instances ran on the test computer. The share of the parallel load in the differences is open. The measurement covers neither the physical scanout nor a user's set.

For a single visible layer, the final build uses the regular preview rate. In the follow-up measurement, the preview with one layer stayed at 59.8 render callbacks/s. With eight layers, it executed 436 mixing passes for several layers and 3,156 native video uploads in 15 seconds. With eight layers, the number of new images at the outputs rose by about 36 %. With four layers, the output rates were close together, the optimized variant had eleven additional long frame intervals.

| Final comparison | 1 layer · images/s / gaps | 4 layers · images/s / gaps | 8 layers · images/s / gaps | Report |
| --- | ---: | ---: | ---: | --- |
| Optimized preview | 59.9 / 2 | 58.4 / 55 | 38.9 / 480 | Measurements (`artifacts/performance/benchmark-d6e7febcf4614f3eb32bf2ee6bc21f96/benchmark.json`) |
| Previous preview | 59.9 / 2 | 58.6 / 44 | 28.6 / 599 | Measurements (`artifacts/performance/benchmark-00cf17b8b169436ebbc81da74c274b86/benchmark.json`) |

## Presentation

Run it in PowerShell 7 on an interactive Windows desktop:

```powershell
./scripts/Measure-Presentation.ps1 -Executable './artifacts/releases/Fluxelier-0.53.6-win-x64/Fluxelier.exe'
```

With `-BaselineExecutable <Exe> -PairCount 3`, the script compares two instrumented builds in three pairs of runs. Every second pair reverses the order. The reference builds use the same measuring function with the playback path of the respective version. `-Fixture <MP4>` uses an existing test file. Without the parameter, FFmpeg generates 30 seconds of moving 1080p30 material. The runs use the same file and record checksums for the source and FFmpeg.

The test window contains 1, 4 or 8 visible render surfaces. Each renders its own feed internally at 1920 × 1080. All surfaces share one Windows process, the control thread and the GPU. After warming up, a stationary measurement and one simultaneous start of all feeds each with **Dissolve**, **Soft wipe** and **Push** follow. Every crossfade is set to 750 ms. At the start, the next slide of every feed has already been prepared. After the crossfade has ended, Fluxelier automatically preloads the next image for every feed.

- The **render interval** is the time between two completed render callbacks. The **source image interval** is the time until a callback draws another frame version or another source of the running or incoming slide. A changing crossfade can use the same source image several times.
- For each phase and feed, the report contains the p99, maximum and number of intervals above 50 ms. Intervals across a phase boundary are counted in both affected phases. A standstill at the end of a transition is therefore also visible in the subsequent preloading.
- **Preload** reaches from the end of the crossfade to the observed first image of all following clips. The report measures the MediaPool synchronization on the control thread at the end of the transition separately. The CPU time of the render callbacks includes possible driver waiting time.
- `longestFadeGap` and `longestPreloadGap` assign the longest render pause in time to the respective start of the phase. Timestamps before and after every OpenGL update record Avalonia work outside the render callback. `compositionBatchWaitMilliseconds` measures from the last logged update of a batch until its changes are processed in the compositor. The waiting time can overlap with control thread ticks. The report also records uploads, texture creation, shader compilation, runtime pauses by the garbage collector and the CPU time of the callbacks. The partial times of the uploads and compiler calls are allocated proportionally at interval boundaries. [Avalonia composition and throttling](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Media/MediaContext.Compositor.cs)
- From 0.53.6, the benchmark marks `Processed` and `Rendered` of a batch separately. This shows how much of the waiting time is due to processing the previous batch. `fadeComposition` and `preloadComposition` report the peaks per batch whose last recorded handover lies within the phase, as well as the highest number of measured feed updates per batch. [Processing phases in Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs)
- For each feed, `preloadDecoders` contains the times from the end of the fade for the call that ends the old decoder, the request and worker start of the new decoder, the beginning and return of `Process.Start` and the publication of the first image.
- `longestSteadySourceGap`, `longestFadeSourceGap` and `longestPreloadSourceGap` check the largest source image interval of every phase based on the decoder and frame identity. The report contains the repeated render callbacks, the images published in the interval as well as the waiting time, pipe read time and publication of the first newly available image. On a slide change, its first image may already have been prepared before the interval. The measurement uses a limited timestamp buffer per decoder that is only active in the benchmark.
- The test requires one active decoder per feed, at most one additional decoder and one active Full HD surface. All times refer to the render and media path in the local test process.

Detailed reports per run, a summary as CSV and the fixture manifest are in `artifacts/performance/presentation-*/`.

From 0.53.1, Presentation ends outgoing FFmpeg decoders in the background. Up to and including 0.53.4, new processes wait for all outgoing decoders to finish. When closing, the outstanding work is completed. For simple file media, the wipe and push use the same direct path as the crossfade. The general Presentation composition stores the outgoing and incoming mix in existing render targets.

From 0.53.2, the render context compiles the required transition and preloads the first image of a slide prepared on the CPU in steps. Per media pool, the next preparation step is executed after about 17 ms at the earliest. The start stays bound to the decoder readiness. A matching prepared texture is taken over at the start. With normal mixing without clip or layer effects, one shader draws the three variants directly from the two source textures. Other combinations use the existing composition paths.

From 0.53.3 on Windows, a separate thread takes over the FFmpeg pipe read and the pacing for every started video or GIF decoder in Presentation. A prepared decoder holds its first image and waits there for the start. On a cancellation, the cancellation signal wakes the waiting thread, and ending the FFmpeg process releases a pipe read in progress. The image format, decoder slots and frame buffers follow the existing media path.

From 0.53.4, the direct Presentation media path on Windows uses a context-local D3D11 texture if ANGLE can bind the native texture. The upload updates it through ANGLE's immediate context. The decoder resolution, pixel representation, composition size and image pacing stay the same. If interop is not available, the OpenGL upload takes over. The report counts executed direct uploads per load level. [Direct3D 11 UpdateSubresource](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-updatesubresource)

### GPU memory and texture lifetime

The existing 0.53.6 run with eight separate node processes on the same Intel Arc GPU took 8:29 min. The sum of the process-related Windows counters for shared GPU memory rose from 1.04 GiB at the start to 2.52 GiB at the last measuring point after 8:00 min. Every node recorded an increase of 174–202 MiB. The measurement assigns the usage to processes. The shares of individual clip textures, Avalonia output surfaces and driver allocations stay open. GPU measurement data (`artifacts/performance/presentation-soak-6bb68511f12d4bc4afd9bdf10eeb88f8/gpu-memory.csv`) · [Windows GPU memory counters](https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/)

0.53.6 released the outgoing texture after the crossfade and created a new texture when preloading the following clip. Direct3D 11 can defer the release of GPU resources. From 0.53.7, the render surface keeps at most one retired local D3D11 texture of the same playlist for the next complete upload with matching dimensions. On a stop, row or context change, it cleans up the reserve. When the visible row changes, it also releases the media and transition textures of the previous row. The effect on the GPU memory values of the eight-feed run stays open. [Direct3D 11 and deferred release](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-flush)

### Avalonia output textures

The Avalonia output surface and its swapchain belong to the control and use the physical window pixels. A clip change in the same window only changes the content. On the OpenGL path, Skia copies the handed-over texture into a snapshot. The output surface releases its previous snapshot when it is replaced. The swapchain creates an export buffer if fewer than two matching images are ready for reuse. It can therefore grow in case of a backlog. Reserve buffers of the same size remain until the swapchain is torn down. [OpenGL control](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Avalonia.OpenGL/Controls/OpenGlControlBase.cs) · [Swapchain](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Avalonia.Base/Rendering/SwapchainBase.cs) · [Snapshot lifetime](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositionDrawingSurface.cs)

Avalonia's normal throttling releases the next batch at `Processed`, before the server jobs for the texture takeover run. From 0.53.8, Fluxelier only releases the next regular handover of the same Windows ANGLE surface after `Rendered`. Ready surfaces can continue rendering. Specific image queries can request their GL callback directly. The signal marks the end of the Avalonia render pass on the render thread. GPU memory, frame intervals and scanout cannot be derived from it. [Batch signals and server jobs](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs)

### Comparison of 0.53.5 with 0.53.6

The 64.6 ms measured earlier lay between the last GL surface handover and Avalonia `Processed`. With separate recording of `Rendered`, a 134.5 ms render gap at the end of the fade showed 110.3 ms of batch waiting time. 94.5 ms of it overlapped the processing of the previous batch. An additional measuring point after the surface handovers recorded 36.9 ms of compositor work during a 60.0 ms render gap in preloading, including 32.0 ms before the window was drawn. In this phase, Avalonia takes over the GL surfaces and copies the images into its own textures. Batch waiting time (`artifacts/performance/presentation-23f8a1a796614bf293b33092c1638d6b/candidate.json`) · Detailed measurement of the surface handover (`artifacts/performance/presentation-a4681cbc4ff24640a1debf693303d6d9/candidate.json`) · [Texture copy in Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Skia/Avalonia.Skia/Gpu/OpenGl/GlSkiaExternalObjectsFeature.cs)

On Windows ANGLE, 0.53.6 distributes regular Presentation updates to up to four surfaces per animation cycle. A surface can queue at most one normal job. Tearing down the window or context removes the job. Queries of a specific output image can request a GL callback directly. Fluxelier prefers Avalonia's DXGI swapchain mode, whose pacing waits for the refresh through DXGI. During initialization, Avalonia can fall back to WinUI, DirectComposition or the Windows redirection surface. [DXGI pacing in Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Windows/Avalonia.Win32/DirectX/DxgiConnection.cs) · [WinUI pacing in Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Windows/Avalonia.Win32/WinRT/Composition/WinUiCompositorConnection.cs)

Three pairs of runs on Intel Arc with ANGLE/D3D11 use the same generated 1080p30 file. Every cell of the table shows the range of the three run maxima in milliseconds. Every arrow compares the instrumented 0.53.5 with 0.53.6. The reports recorded `DwmRenderTimerLoop` in the reference and `DxgiRenderTimerLoop` in the new build.

| Feeds | Preload render | Preload source image | Crossfade render | Crossfade source image |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 20.6–20.8 → 20.4–21.0 | 49.6–50.0 → 49.9–50.1 | 18.3–18.8 → 17.8–19.1 | 49.9–50.4 → 50.0–50.7 |
| 4 | 24.1–32.1 → 25.2–27.5 | 55.5–67.9 → 52.1–64.7 | 21.8–26.8 → 22.1–23.5 | 53.5–67.9 → 53.0–66.7 |
| 8 | 51.2–79.8 → 53.3–81.0 | 70.2–90.9 → 84.0–109.4 | 74.4–251.9 → 73.9–102.8 | 126.6–251.9 → 97.9–136.2 |

When preloading with eight feeds, the maximum number of surface handovers per batch fell from eight to four. The longest waiting time of a single batch with its last handover within the preload phase fell from 45.0 to 29.6 ms. Its longest processing phase after acceptance fell from 60.3 to 36.6 ms. The 81.0 ms render gap of the third optimized run overlaps 51.6 ms of batch waiting time, 29.4 ms of it during the processing of the previous batch. The preload render maxima per pair were 75.0 → 68.0 ms, 79.8 → 53.3 ms and 51.2 → 81.0 ms. Measurement overview of the release version (`artifacts/performance/presentation-8cd450e995a94c14b4641e3b84ec5bc8/summary.csv`) · Detailed report of the 81 ms gap (`artifacts/performance/presentation-8cd450e995a94c14b4641e3b84ec5bc8/candidate-3.json`)

In the stationary phase, eight feeds ran with about 30 render callbacks per second and surface compared with 53–60 in the reference. With 1 and 4 feeds, the rates were around 60. With eight feeds, all following clips were ready in 0.61–0.72 s compared with 0.65–0.82 s in the reference. In the trial run, six regular updates per cycle resulted in about 45 render callbacks per second and surface. In the separate comparison of this variant, its longest preload render pause was 130.8 ms with 104.5 ms of batch waiting time. For 0.53.6, the shorter measured preload peak is decisive. Group of six in the trial run (`artifacts/performance/presentation-b7ead6ce703a46a99d44c3ab07ab30a2/candidate.json`) · Comparison with groups of six (`artifacts/performance/presentation-c0fc49f4b174488ab26564b8837af444/summary.csv`)

### Comparison of 0.53.4 with 0.53.5

In the instrumented reference with eight feeds, all eight FFmpeg start calls began within about one millisecond after the last old decoder had been released. The following first images and running uploads coincided in the same phase. In an 85.4 ms render pause, 64.9 ms were due to uploads with preparation, including 7.3 ms for creating textures. The control thread took 0.02 ms. A separate interval of 230.9 ms across the end of the fade contained 195.2 ms of batch waiting time and ended before the first new FFmpeg start. Preload peak (`artifacts/performance/presentation-5b24235e028b46eca3d926a1cd652a32/candidate.json`) · Pause at the end of the fade (`artifacts/performance/presentation-202749eb3f40401bb0da2e3e154ddb0e/candidate.json`)

0.53.5 releases preparations at intervals of at least 40 ms as soon as the old decoder of the respective feed has ended. Outgoing decoders pause when their slot is released. On Windows, a dedicated worker reads the blocking FFmpeg error pipe of the Presentation video and GIF decoders so that the thread pool can work through the jobs that end decoders. The preparation after a set change still waits for the decoders of the previous set. [Windows pipes in .NET](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Diagnostics.Process/src/System/Diagnostics/Process.Windows.cs#L743-L750)

Three pairs of runs on Intel Arc with ANGLE/D3D11 use the same generated Full HD file with 30 fps. The table shows the range of the three run maxima across all feeds and transition types in milliseconds. Every arrow compares the instrumented 0.53.4 with 0.53.5.

| Feeds | Preload render | Preload source image | Crossfade render | Crossfade source image |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 20.9–23.4 → 20.6–21.8 | 48.6–50.2 → 49.7–50.5 | 18.7–23.4 → 18.2–20.1 | 50.5–51.8 → 50.3–51.4 |
| 4 | 26.9–44.4 → 25.2–35.6 | 56.2–62.8 → 54.8–66.8 | 23.1–39.7 → 34.1–40.4 | 51.7–71.7 → 53.1–55.8 |
| 8 | 50.6–139.5 → 49.2–106.6 | 85.7–141.1 → 86.6–144.1 | 76.4–199.5 → 69.4–131.8 | 121.7–238.7 → 99.0–131.8 |

The longest preload render intervals of the three eight-feed pairs were 139.5 → 49.2 ms, 50.6 → 106.6 ms and 80.6 → 69.4 ms. The 139.5 ms gap overlaps the end of the fade. After a wipe, 110.5 ms with 85.3 ms of batch waiting time occurred completely within the preload window in the reference and 106.6 ms with 64.6 ms of batch waiting time in 0.53.5. Four images were published during the related 144.1 ms source image gap in 0.53.5. The share of preload render intervals above 50 ms was 119 of 2,024 and 101 of 2,008. Measurement overview (`artifacts/performance/presentation-5f3b4da8b3d048a6b99d0ff6c8f8b6c0/summary.csv`) · Remaining preload peak (`artifacts/performance/presentation-5f3b4da8b3d048a6b99d0ff6c8f8b6c0/candidate-2.json`)

With eight feeds, the last call to end a decoder per test cycle began after 249 ms at the latest in the reference and 19 ms in 0.53.5. The native start calls were spread over 358–526 ms per cycle compared with about 1–2 ms before. All eight following clips were ready in 0.60–0.89 s and 0.62–0.86 s respectively. With four feeds, the period shifted from 0.24–0.44 s to 0.34–0.39 s. There, readiness took longer in two pairs of runs. Reference details (`artifacts/performance/presentation-5f3b4da8b3d048a6b99d0ff6c8f8b6c0/baseline-2.json`) · Details of 0.53.5 (`artifacts/performance/presentation-5f3b4da8b3d048a6b99d0ff6c8f8b6c0/candidate-3.json`)

### Comparison of 0.53.3 with 0.53.4

In the earlier 213 ms pause with eight feeds, 51 ms were due to the eight render callbacks, 49 ms of them to uploads. The extended measurement assigns the section after the callbacks more precisely. In a 136 ms pause, Avalonia waited about 100 ms for the processing of the previous composition batch. In a second 135 ms pause, it was 96 ms. The control thread continued during both pauses, and in both cases the decoder published four new images for the affected feed. Earlier comparison (`artifacts/performance/presentation-baba95a191b643f8abda101bfec1c1a2/candidate-2.json`) · Measurement of the composition batches (`artifacts/performance/presentation-df113dbafda64b3f810a4db789c5cdb2/candidate.json`)

Three new pairs of runs with the same Full HD test file at 30 fps on Intel Arc with ANGLE/D3D11. Every cell shows the largest observed gap across all feeds and the three 750 ms crossfades in the respective run. The values are in milliseconds and compare 0.53.3 with 0.53.4.

| Feeds | Render, pair 1 / 2 / 3 | Source image, pair 1 / 2 / 3 |
| ---: | --- | --- |
| 1 | 18.6 → 18.8 / 20.1 → 22.1 / 20.1 → 19.9 | 50.4 → 50.0 / 49.9 → 55.0 / 50.0 → 52.6 |
| 4 | 22.7 → 31.4 / 24.5 → 36.8 / 36.1 → 25.6 | 67.6 → 52.5 / 52.7 → 55.7 / 53.3 → 54.3 |
| 8 | 67.5 → 67.2 / 74.9 → 71.0 / 80.3 → 72.5 | 100.6 → 94.4 / 101.3 → 93.8 / 84.8 → 105.9 |

With eight feeds, 2,664 to 2,803 direct uploads were executed per optimized run in the tested section. The largest recorded share of batch waiting in the fade peaks was 24.9 → 18.2 ms, 37.6 → 39.8 ms and 41.8 → 30.6 ms for the three pairs. In the new pairs of runs, the 213 ms peak did not occur again in the reference either. In the subsequent preloading, the second optimized run had a 109 ms render interval and a 112 ms source image interval. The results show the time between software callbacks in the local test window. Measurement overview and preload times (`artifacts/performance/presentation-e1335ddf0c7f4de1b5cb480f26a355f3/summary.csv`)

### Comparison of 0.53.2 with 0.53.3

In the 243 ms source image gap of the second reference run with eight feeds, one feed drew the same frame version 13 times. Its longest render interval in this gap was 29 ms. The decoder pacing waited 212 ms until the beginning of the next pipe read. The read took 9 ms and comprised 254 partial reads. For the redirected FFmpeg stdout, Windows uses a synchronous pipe in .NET. The previous asynchronous reading and the pacing continuation used the same thread pool with decoders running at the same time. Reference report (`artifacts/performance/presentation-baba95a191b643f8abda101bfec1c1a2/baseline-2.json`) · [.NET implementation of the process pipes](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Diagnostics.Process/src/System/Diagnostics/Process.Windows.cs#L743-L750)

Two pairs of runs with the same 1080p30 test file on Intel Arc with ANGLE/D3D11. The columns show the largest intervals across all feeds and all three simultaneous crossfades per run in milliseconds. Every arrow compares the instrumented 0.53.2 with 0.53.3.

| Feeds | Source image, pair 1 | Source image, pair 2 | Render, pair 1 | Render, pair 2 |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 51.5 → 51.0 | 50.5 → 51.8 | 28.5 → 20.0 | 18.5 → 21.6 |
| 4 | 63.9 → 63.9 | 71.1 → 64.8 | 45.7 → 52.1 | 54.6 → 24.5 |
| 8 | 477.2 → 187.2 | 243.2 → 213.4 | 439.9 → 54.0 | 89.8 → 213.4 |

With eight feeds, the longest source image intervals in stationary playback fell from 134 to 68 ms and from 109 to 65 ms. The longest render intervals there fell from 99 to 40 ms and from 59 to 40 ms. In the subsequent preloading, the source image intervals fell from 378 to 187 ms and from 243 to 135 ms. The render intervals there were 156 → 155 ms and 96 → 123 ms. In the largest source image gap of both optimized runs, the decoder waited 36 and 24 ms before reading. The remaining peaks coincided with render pauses. During the 213 ms render pause, the decoders published seven new images. Measurement overview with all four runs (`artifacts/performance/presentation-baba95a191b643f8abda101bfec1c1a2/summary.csv`) · Detailed report of the 213 ms pause (`artifacts/performance/presentation-baba95a191b643f8abda101bfec1c1a2/candidate-2.json`)

### Comparison of 0.53.1 with 0.53.2

The 224 ms interval in the first reference run with eight feeds began immediately before the transition. In the eight render callbacks of this gap, about 85 ms were due to shader compilation and another 85 ms to uploads including preparation. About 30 ms of this was in calls that create textures. The control thread took about 1.6 ms. In the largest reference outlier of 441 ms, about 188 ms were due to recorded render callbacks. In the longest gaps of the optimized runs, all shaders and textures had already been created.

| Feeds | Longest render pause in measurement pair 1, ms | Longest render pause in measurement pair 2, ms |
| ---: | ---: | ---: |
| 1 | 27.4 → 19.5 | 25.3 → 19.2 |
| 4 | 67.3 → 48.1 | 70.0 → 46.6 |
| 8 | 224.4 → 92.9 | 440.9 → 144.6 |

The arrows compare 0.53.1 with 0.53.2. Both pairs ran on the same Intel Arc GPU with the same 1080p30 fixture. The longest render interval in the subsequent preload phase with eight feeds was 87 and 190 ms in the reference and 66 and 151 ms in the optimized version. With eight feeds, the intervals between new source images still reached up to 284 ms in the optimized run.

Measurement overview with all four runs (`artifacts/performance/presentation-54f780670d3d4176aba5294e21ab5f18/summary.csv`) · Breakdown of the 224 ms gap (`artifacts/performance/presentation-54f780670d3d4176aba5294e21ab5f18/baseline-1.json`)

### Comparison of 0.53.0 with 0.53.1

Two pairs of runs on Intel Arc with ANGLE/D3D11. The table shows the longest interval in milliseconds across all outputs, both runs and the three transition types.

| Feeds | Render interval when preloading | Render interval when crossfading | Source image interval when preloading | Source image interval when crossfading |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 52.8 → 18.5 | 52.8 → 26.1 | 68.4 → 50.9 | 68.4 → 51.0 |
| 4 | 171.9 → 40.0 | 171.9 → 64.7 | 171.9 → 53.2 | 171.9 → 78.0 |
| 8 | 448.2 → 86.8 | 448.2 → 249.8 | 448.2 → 216.5 | 448.2 → 285.5 |

With eight feeds, the time needed for the MediaPool synchronization at the end of the transition fell from 327–358 ms to 0.05–0.16 ms. All eight following clips were ready within 0.51–0.67 s, compared with 0.72–1.04 s before. At this load level, the wipe and push previously occupied three additional Full HD targets per surface each. The optimized version uses the existing targets for this. In the eight-feed test, the longest pauses during simultaneous transitions remain visible.

Measurement overview with all four runs (`artifacts/performance/presentation-8e0daa0780974e8ab69919a1e308d3b8/summary.csv`)

## VJ with two local outputs

Run it in the project directory in PowerShell 7 on an interactive Windows desktop. The script uses the existing FFmpeg from `VIDEOMIXER_FFMPEG`, `tools/ffmpeg/bin` or `PATH`.

```powershell
./scripts/Measure-Performance.ps1 -Executable './artifacts/releases/Fluxelier-0.52.3-win-x64/Fluxelier.exe'
```

Without `-Executable`, the script uses the release build output of the solution. `-SampleSeconds` sets the duration of the stationary measurement per case (3–60 seconds, default 8). The script generates its own 1080p30 test source of 360 moving frames and stores a report and a fixture manifest with the FFmpeg version, options and checksums per run in `artifacts/performance/`.

`-ForceLocalUploads` simulates missing support for texture sharing. The comparison uses the same app, test file and two outputs. In this mode, the report checks that the output performs local uploads and reads no shared texture.

## Load scenario

Fluxelier renders 1, 4 and 8 active video layers one after the other, each with its own decoder, a Saturation stage and 85 % layer opacity. Two visible mapped output windows use separate GL contexts, the same media pool and one Full HD composition each. The windows open without activation. The test starts after the first complete render callbacks with two seconds of warm-up. It then measures the stationary playback, checks one rendered image per output and performs a 750 ms crossfade on the topmost active layer. The benchmark uses its own process and profile. For comparable runs, use the same display arrangement, resolution, scaling, running time and fixture checksum.

## Reading the measurements

- **Render callbacks per second and CPU p50/p95/p99** describe completed application callbacks including uploads and possible driver waiting time. **Within 17 ms** shows which share of the callback intervals is at most 17 ms. The interval p99 and intervals above 50 ms show conspicuous callback intervals.
- **Cadence** contains the interval p95 time, the longest interval, intervals above 25 ms and the longest continuous time without such an interval. For the longest interval, the report also records the time before the next callback as well as its CPU and upload time. It also counts deferred source texture samples and the age of the texture reused in this case since its last upload.
- **First all** measures from the common column launch to the first successful callback that has sampled a frame of every active layer. The report separately contains the time of the first available decoder frame.
- **Version gaps** counts skipped, published source frame versions within the same decoder instance. **Repeat samples** counts repeated samples of the same version across all active layers. These repetitions can result from different render and decoder rates.
- **Transition** measures the time from the single clip launch to the observed end of the crossfade. The report separately records the first decoder frame, the start of the fade on the control owner, the time until the transition phase is released and the delay until the observation by the benchmark. The transition phase is outside the stationary callback sample.
- **Texture sharing** counts output contexts, transfers per upload buffer as well as direct and local transfers. The dependency counters record accesses to textures of other outputs, queued GPU waits and dependencies that have already been completed. The counters cover the entire test case. The upload bytes and callback times in `outputs` refer to the stationary measuring window.
- For local uploads, **Texture visibility** checks before the start of playback whether the second GL context can read the bytes of a small texture created in the first context through the same texture name. The one-time diagnosis waits for the GPU and releases its test object before the measurement. The path with Direct3D sharing skips this diagnosis.
- **Upload** counts actual texture transfers and handed-over bytes. Upload CPU times contain waiting time for the frame lock and the driver. `Upload CPU p99` shows the peaks per callback. In the development build, `Native CPU p95` records the share for texture creation, driver calls and copying into the upload buffer. The rest of the composition and output are recorded separately. `decoderWindow` counts published source frames in the stationary measuring window.

The report covers the output render surfaces without the normal Program monitor, Windows scanout or physical display latency. The numbers are comparison values of the tested system with synthetic material. The success check requires the intended decoders and two functional outputs per load level.

### Comparison with release 0.71.0

Two measurements each in reverse order on Intel Arc 140T with ANGLE/D3D11, the same synthetic 1080p30 file and two windows of 640 × 360 pixels. Every load level ran for eight seconds after warming up. The ranges cover both windows and repetitions.

| Video layers | Release 0.71.0, callbacks/s | Development build, callbacks/s |
|---:|---:|---:|
| 1 | 59.9–60.1 | 59.1–60.0 |
| 4 | 55.0–57.6 | 49.0–60.0 |
| 8 | 31.9–54.4 | 46.4–58.1 |

With eight layers, the CPU composition time of output 1 without uploads fell from 1.56–1.73 ms to 0.38–0.70 ms in the p95. Under higher load, the callback rate varies between the runs. With four layers, the development build once reached an average of 60 callbacks/s. With eight layers, both runs stayed below 60. Release, run 1 (`artifacts/performance/benchmark-c3d1ea7d464145fc866102f5e59fa971/benchmark.json`) · Development build, run 1 (`artifacts/performance/benchmark-8a63a0fd159a42f3976981b48fa3af2f/benchmark.json`) · Development build, run 2 (`artifacts/performance/benchmark-1fd32c5fdcff4806baa0a79cfd091536/benchmark.json`) · Release, run 2 (`artifacts/performance/benchmark-018b7f30314440b38d9873f3bec47545/benchmark.json`)

### Upload comparison with eight video layers and two outputs

Two pairs of runs in alternating order compare the same development state before and after the upload optimization. The measuring windows were eight seconds long each. Both outputs composed in Full HD. The windows of 640 × 360 pixels ran on Intel Arc 140T with ANGLE/D3D11 and the same synthetic 1080p30 file.

| Measurement | Before | With upload buffers |
|---|---:|---:|
| Render callbacks/s per output | 52.0–53.0 | 57.4–59.4 |
| Callback interval p99 across both outputs | 47.2–56.2 ms | 36.1–43.4 ms |
| Upload CPU per callback p95, output 1 | 11.50–12.00 ms | 6.13–7.31 ms |
| Upload CPU per callback p95, output 2 | 4.28–7.68 ms | 3.32–3.53 ms |

More than 99 % of the shared uploads used the upload buffers. Across the entire eight-layer case, the queued GPU waits fell from 1,131 and 1,151 to 670 and 807 per run. In the faster run, both outputs averaged 59.4 callbacks/s and had no callback interval above 50 ms. The goal of a continuous 60 stayed open. Reference, run 1 (`artifacts/performance/benchmark-1c86c60a845447f587bd0efe00016f13/benchmark.json`) · Upload buffers, run 1 (`artifacts/performance/benchmark-1a3db320d6a14f909786a95fb6754d51/benchmark.json`) · Reference, run 2 (`artifacts/performance/benchmark-339e76304f7c4aa493eb0d4bd1bde06b/benchmark.json`) · Upload buffers, run 2 (`artifacts/performance/benchmark-1d4682fbaf924ae5959e21d84357eea7/benchmark.json`)

### Frame pacing for local VJ outputs

In the development build, outputs with shared Direct3D textures and the same Avalonia compositor share one budget per render batch. When 24 MiB are exceeded or after 4 ms of upload CPU work, the renderer can keep sampling the existing texture for up to four running full loops in the same batch. This texture is exactly one source version behind and less than 50 ms old since the last upload. Only source images published at most 12 ms ago are considered for a new deferral. The next batch preferably takes the latest version. Transitions, one-shot clips, range loops, paused or externally clocked sources, new textures and image queries take the direct path. [Avalonia composition batch](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Compositor.cs)

On Windows, Full HD video decoders run on dedicated pipe workers in VJ mode. Full loops read one raw frame ahead into the existing spare buffer and still check pause and media time before publishing. For local playback, half a source image interval limits the catch-up rate after a late publication. Avalonia still requests the output callbacks at its display rate.

With eight layers and two outputs, direct measurements compared the previous development build with the new frame pacing on Intel Arc 140T with ANGLE/D3D11. Both builds used the same synthetic 1080p30 file and the same Full HD composition. The 16-second measuring windows included one pass of the 12-second test file. The ranges cover both outputs and the repetition of the longer run with frame pacing.

| Measuring window | Render callbacks/s before → now | Callback interval p99 before → now | Source versions not sampled before → now |
|---|---:|---:|---:|
| 8 seconds | 59.5–59.6 → 59.9 | 24.5–25.4 → 23.8–23.9 ms | 3–6 → 2 |
| 16 seconds | 57.7 → 58.9–59.7 | 37.7–38.5 → 21.3–34.8 ms | 56–70 → 5–39 |

The eight-second run with frame pacing had two intervals above 25 ms per output. The 16-second runs had 5 to 19 such intervals and a single interval of 112.9 ms. In the repetition, the longest interval per output was about 37.7 ms. Of this, 31.1 and 37.2 ms were due to the time before the beginning of the next render callback. In this run, the eight decoders delivered about 30 source images per second. Reference 8 s (`artifacts/performance/benchmark-dc076730354b4ec5854e213fc106ccb6/benchmark.json`) · Frame pacing 8 s (`artifacts/performance/benchmark-877ae68f19264102ae26f402a49ad2a9/benchmark.json`) · Reference 16 s (`artifacts/performance/benchmark-3e29df6c1a7e47468b7e701c1d047f72/benchmark.json`) · Frame pacing 16 s (`artifacts/performance/benchmark-aa686dbeae634870a8b3eb8acab57ce6/benchmark.json`) · Repetition 16 s with time breakdown (`artifacts/performance/benchmark-354d09e275c2494ab5d331a31a9ed69e/benchmark.json`)

### Examination of long render intervals

The original 112.9 ms gap was recorded as a total duration. In the longer instrumented reference path, a comparable gap of 181.2 ms occurred. 136.2 ms lay in upload work of both outputs. In another run, 52.8 ms of an 88.6 ms interval were due to batch waiting time, 36.1 ms of it during the work on the previous batch. Another gap of 91.1 ms contained 29.9 ms for the native Direct3D handover and 18.3 ms for staging. The time shares of the control thread and compositor can overlap. Reproduction (`artifacts/performance/benchmark-f7f040b83e4e4a12b46b28d319b8f567/benchmark.json`) · Breakdown (`artifacts/performance/benchmark-f2e87d1911ce4a7f8992a51ab939e46e/benchmark.json`)

For diagnosis, `-EightLayersOnly` runs the GPU load test with eight video layers and two outputs. `-TraceHandoffs` marks the time before, in and after the GL callbacks. The report records the five longest intervals per output, the acceptance and completion of the Avalonia batches, the phases of the native uploads as well as pauses by garbage collection. `-ImmediateHandoff` activates the earlier request without countermeasures against a backlog. For an old/new comparison of the staging change, `-Executable` additionally uses the previous instrumented build. [Avalonia batch signals](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs)

The standard OpenGL path lets regular VJ updates and the processing of the previous output overlap. If an older handover is still open after 25 ms, the window places exactly one new render request after Avalonia `Rendered`. The direct follow-up message on the control thread saves an additional animation cycle. Outputs of the same batch share the completion, and an image query can attach to the frame that is already queued. [Avalonia composition batch](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Transport/Batch.cs)

The Direct3D staging slots receive a fence sequence for their last GPU copy. A slot whose copy is still running is skipped during CPU mapping. If the matching pool is temporarily full, the existing frame can continue to be displayed until the next batch under the normal age and version limits. New sources, crossfades, paused images and image queries keep priority. [Direct3D Map](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-map) · [Direct3D Fence](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-getcompletedvalue)

A first 40-second comparison waited for `Rendered` with every handover. The rate fell from 60.0 to 58.2 render callbacks/s and the longest interval rose from 23.9 to 82.1 ms. The demand-dependent variant was then measured for 60 seconds each. The runs used the same synthetic 1080p30 file, Intel Arc 140T with ANGLE/D3D11, the Full HD composition and two windows of 640 × 360 pixels. Early handover, 40 s (`artifacts/performance/benchmark-8f77ce21324c46beb5792f5681656ff8/benchmark.json`) · Permanent lock, 40 s (`artifacts/performance/benchmark-1ab1c9e87c0c4a82a8170812b1656e87/benchmark.json`)

| 60-second comparison | Render callbacks/s per output | Largest callback interval | Intervals above 25 ms per output |
|---|---:|---:|---:|
| Earlier handover → demand-dependent handover | 57.3 → 59.7 | 91.1 → 57.0 ms | 177–202 → 20–32 |
| Earlier handover → demand-dependent handover and staging fence | 59.8 → 59.9 | 70.5 → 38.6 ms | 25–37 → 12–16 |

The second comparison ran in reverse order. In the new state, the interval p99 shortened from 23.9–25.0 to 23.4–23.5 ms. The source versions not sampled per output fell from 27–51 to 20–21. In this run, the staging cushion took effect four times. Earlier handover, pair 1 (`artifacts/performance/benchmark-f2e87d1911ce4a7f8992a51ab939e46e/benchmark.json`) · Demand-dependent, pair 1 (`artifacts/performance/benchmark-bd941bd660e046b98208bb4242b09ce8/benchmark.json`) · Earlier handover, pair 2 (`artifacts/performance/benchmark-ac02421e39204544a0a8c4e49da2bce3/benchmark.json`) · Demand-dependent and staging fence, pair 2 (`artifacts/performance/benchmark-da0940a73bac46d087047c97c8b2390f/benchmark.json`)

In the additional 16-second control run, one and four layers each reached 59.9 render callbacks/s. With eight layers, it was 56.7 and 56.8. The largest interval was 67.2 ms and overlapped about 61.5 ms of compositor work. About 13 ms lay in upload work. The backpressure counters reported 43 and 41 waiting cases across the entire eight-layer case. Control run with 1, 4 and 8 layers (`artifacts/performance/benchmark-86f7006ba1d746c6a9d6dae8277df842/benchmark.json`)

### Avalonia handover for two mapped VJ outputs

The extended load test marks the drawing in every Avalonia output target. In a repeated DXGI run, 164.7 ms of the longest interval fell before the first drawing of a window. In this phase, Skia takes over the OpenGL output textures on Windows ANGLE. For this, the standard path acquires the DXGI keyed mutex and copies the texture into a snapshot. On the same test computer, WinUI Composition and DirectComposition reached fewer draws on average than DXGI with eight layers. DXGI (`artifacts/performance/benchmark-55e313eec341445b83ac045df8d63ab2/benchmark.json`) · WinUI (`artifacts/performance/benchmark-ab94892d4b3a4395beff96d57b938cc4/benchmark.json`) · DirectComposition (`artifacts/performance/benchmark-f3bff78155874429a3bbec0b9ace1b19/benchmark.json`) · [Avalonia texture takeover](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Skia/Avalonia.Skia/Gpu/OpenGl/GlSkiaExternalObjectsFeature.cs)

Mapped VJ outputs on compatible Windows ANGLE contexts check the GPU fence before the handover to Avalonia. The handover happens with the next regular Avalonia update at the earliest. There are up to three export textures per window. In case of a backlog, a window holds its last image and only passes on the latest of the completed images that match the current output. Blackout hides the held image immediately. Size, project and profile changes invalidate pending images. The application submits the video and output fences together. If support is missing, the standard OpenGL path takes over. [Avalonia drawing surface](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/CompositionDrawingSurface.cs) · [Direct3D fence](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-getcompletedvalue)

Compatible outputs with a complete layer selection can share the finished mix of at least two normal file media up to Full HD in the same batch. Supported pointwise effects are kept. The shared texture lies before mapping and color correction. Every output applies its profile, master, test pattern and blackout itself. With selected layers, transitions, A/B, master effects, active modulations and image queries, every window mixes itself. The pool comprises up to two shared textures and reuses them after all GPU writes and reads have been completed.

Two neutral full-frame outputs with the same image, aspect ratio and physical size also use the same Avalonia drawing surface. Skia then creates one snapshot, and both windows draw it. Windows with a different color correction, mapping or size receive their own snapshots. If the window that provides the snapshot closes, the remaining output can keep its last snapshot until its own next presentation.

For comparison, `-StandardHandoff -IndependentCanvases` activates the previous handover and composition path. `-IndependentSnapshots` activates individual Avalonia snapshots with an otherwise identical render path. `-TraceHandoffs` reports the render callbacks and Avalonia draws per window with their own intervals. These are points in time in the app and in the compositor. The measurement ends before the physical scanout.

The following 60-second runs used eight independent decoders for the same synthetic 1080p30 file, a Full HD composition and two neutral windows of 640 × 360 pixels. The outputs ran on Intel Arc 140T and DXGI. The ranges apply to the two windows of one run.

| Render path compared | Avalonia draws/s | Longest draw interval | Draw intervals above 25 ms |
|---|---:|---:|---:|
| Standard handover and separate mixes | 56.92 | 99.8 ms | 198–209 |
| GPU sharing, shared mix and separate snapshots | 59.52–59.58 | 36.3 ms | 28–33 |
| GPU sharing, shared mix and shared snapshot | 59.43–59.45 | 51.3 ms | 36–37 |
| Shared snapshot, repetition after the control run | 54.37–54.88 | 116.5 ms | 270–286 |

The first run with a shared snapshot saved 3,566 copies and created 3,568 snapshots. The repetition saved 3,258 copies and created 3,299 snapshots. In the control run with separate snapshots, the counters recorded about 3,570 handovers per window. Shared snapshot (`artifacts/performance/benchmark-fce780cb1a19426b973171e4f1153985/benchmark.json`) · Separate snapshots (`artifacts/performance/benchmark-c24bb4f23a1f441ebadfc49aec6439e5/benchmark.json`) · Repetition (`artifacts/performance/benchmark-860cc996d4ae4ebb86c75a7ca3c5315d/benchmark.json`)

The longest callback interval of the repetition was 125.7 ms. About 62.9 ms lay in the staging phase of the video upload. In a second interval of about 125 ms, about 40 ms lay before the drawing of the output targets and 60 ms after the last window within the Avalonia render pass. In an earlier run with separate snapshots, a draw interval of 112.9 ms occurred. A continuous 60 draws per second stayed open in these runs. Standard handover (`artifacts/performance/benchmark-35666b4bb6f946899b0e93f514c2e818/benchmark.json`) · Time trace of the repetition (`artifacts/performance/benchmark-860cc996d4ae4ebb86c75a7ca3c5315d/benchmark.json`) · Earlier run with separate snapshots (`artifacts/performance/benchmark-2380e7242ef945e3ad5220a804bc8cfc/benchmark.json`)

### Upload staging and output completion

The trace separates CPU mapping, copying the rows and unmapping. It assigns the five largest **draw intervals** per window to the overlapping upload and Avalonia phases and measures the duration from the last draw mark to `Rendered`. This duration covers the further work of the compositor and can contain driver waiting time. It is a time span on the render thread. [Direct3D Map](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-map) · [Avalonia render pass](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs)

A prototype recorded staging commands on a deferred context. Playing the lists in the render thread increased the measured upload CPU per callback from 6.65 to 11.74 ms in the p95. The following approach uses a separate Direct3D device on the same adapter. The rendering context only imports a background texture after its upload fence has been completed. The rendering contexts release the buffer for reuse as soon as their GPU reads have been completed. [Deferred context](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11device-createdeferredcontext) · Reference of the prototype (`artifacts/performance/benchmark-ed83ed8506cf4460a1784f4479b2518e/benchmark.json`) · Deferred context prototype (`artifacts/performance/benchmark-1fdb03a9c96748a584ecd444968caeea/benchmark.json`)

The worker processes the latest published version. It holds at most twelve sources with up to three background textures per source and uses a pool of at most eight CPU-writable staging textures. The third slot is only needed when the other two are still occupied. The worker maps the staging buffer, copies the decoded bytes directly into it under a short lock and releases the lock before unmapping and the GPU handover. After a backlog, it may replace a version that has not been read yet as soon as the source is at least two versions ahead. With a lag of more than two source versions or from 90 ms since the last finished texture, the renderer begins with the direct update. At first, one source per batch receives this path. From 120 ms, the throttling is dropped. New, external and paused sources, transitions and image queries use the direct update.

A window with a matching shared snapshot omits its own GL composition and GPU handover. The leading output saves the additional copy of the Full HD mix as long as all other outputs use its finished image. A local image query still renders in the respective window. The output status of the mirrored window takes new images of the leading window into account. Per output and image state, at most one regular GPU frame stays in preparation. Other outputs and specific image queries can continue rendering meanwhile. An early attempt coupled new work to overdue Avalonia `Rendered` signals. In two 60-second runs with DirectComposition, the throughput with this coupling stayed at 54.4 draws per second, with maximum intervals of 64.6 and 159.2 ms. First run (`artifacts/performance/benchmark-b446ec2b26e948c981a58c1d50471ed9/benchmark.json`) · Repetition (`artifacts/performance/benchmark-d944026c0e4249d3bf132ce9917696e1/benchmark.json`)

The Windows development build prefers DirectComposition. Avalonia's DXGI swapchain mode waits for VBlank and completes the window drawing through `Present`. In DirectComposition mode, the pacing is bound to the processing of the commit calls by the desktop compositor. WinUI, DXGI and the Windows redirection path are still available during initialization. [Avalonia DirectComposition](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DComposition/DirectCompositionConnection.cs) · [Avalonia DXGI swapchain](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DirectX/DxgiRenderTarget.cs) · [DirectComposition commit](https://learn.microsoft.com/en-us/windows/win32/api/dcomp/nf-dcomp-idcompositiondevice-waitforcommitcompletion)

`-InlineStaging -EagerPresentation -CompositionBackend dxgi` compares with the combination of the previous build. With the same `-CompositionBackend` in both runs, the effect of the changes to the upload and snapshot can be compared independently of the choice of the Windows path. `-QueuedProduction` leaves the shared presentation active and allows several unfinished GPU frames per window.

#### Comparison with eight video layers and two outputs

The runs on Intel Arc 140T use eight independent decoders for the same synthetic 1080p30 file, a Full HD composition and two windows of 640 × 360 pixels. The FPS column counts Avalonia's window draws. For every run, the table uses the larger of the two draw intervals. The last column reaches from the last draw mark to Avalonia `Rendered`.

| Output and upload path | Duration | Draws per window and second | Largest draw interval | Upload CPU p95 at the leading output | After the last draw mark p95 / max. |
| --- | ---: | ---: | ---: | ---: | ---: |
| DXGI, previous path (`artifacts/performance/benchmark-bca6baa220fb4552b07e17286e100d54/benchmark.json`) | 60 s | 47.2–47.5 | 152.0 ms | 9.02 ms | 1.52 / 17.43 ms |
| DirectComposition, previous upload and snapshot path (`artifacts/performance/benchmark-c7ab6ec640f64baf9fea1f62c0a9a3be/benchmark.json`) | 24 s | 51.4–51.8 | 106.5 ms | 8.90 ms | 2.83 / 42.81 ms |
| DirectComposition, several open GPU frames (`artifacts/performance/benchmark-b9af7fa399b5407f841f058ed50c15e0/benchmark.json`) | 60 s | 57.2 | 67.1 ms | 0.01 ms | 2.04 / 24.98 ms |
| DirectComposition, development build (`artifacts/performance/benchmark-16fd71dbede14ca393fa47e11a4f7898/benchmark.json`) | 60 s | 58.4 | 47.3 ms | 0.0060 ms | 1.50 / 12.35 ms |
| DirectComposition, repetition of the development build (`artifacts/performance/benchmark-78165add94b4471fb18a5c9bff4ab0d5/benchmark.json`) | 60 s | 59.1 | 56.5 ms | 0.0048 ms | 1.14 / 10.87 ms |

The peak of 116.5 ms measured before lay between two draws. A GL callback interval of 125.7 ms comprised 62.9 ms of staging. In a separate interval, about 60 ms lay after the last draw mark. In the first standard run, the worker took over 14,971 of 15,059 uploads including the warm-up and transition. In the standard runs, the mirrored window skipped 3,626 and 3,806 GL productions of its own. In both runs, the largest remaining interval was mainly due to the waiting time of Avalonia batches. There were still 57 to 133 draw intervals above 25 ms per window. Original time trace (`artifacts/performance/benchmark-860cc996d4ae4ebb86c75a7ca3c5315d/benchmark.json`)

### Batch waiting time with two Windows outputs

In the previous DirectComposition run, 55.1 ms of the largest draw gap of 56.5 ms overlapped with batch waiting time. In the same gap, 19.1 ms lay before the first draw mark and 10.9 ms after the last one. These intervals can belong to the processing of the previous batch and overlap with the waiting time of the following batch. Staging in the render thread contributed 0 ms to this gap. Time trace (`artifacts/performance/benchmark-78165add94b4471fb18a5c9bff4ab0d5/benchmark.json`)

Mapped VJ outputs combine their render requests in one callback per Avalonia compositor. If a GPU image is still unfinished at the next update, only the affected output waits for the fence signal. The following available batch can then take over the finished texture. During the waiting time, the window keeps its visible image. Mirrored outputs draw the new snapshot of the leading window and omit their own regular callback request. A changed profile, another window size or scaling, a calibration pattern or an image query can trigger a specific job. Tearing down a context or window detaches pending notifications from the output. [D3D11 fence notification](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-seteventoncompletion)

The load test marks the call to publish, the end of the UI update before the handover as well as `Processed` and `Rendered` separately. The drawing boundaries come from both Avalonia targets. For the largest gaps, the report shows the overlap with a previous render pass that is still running. `-PollGpuFences` uses the previous query in the next regular batch with the same uploads, profiles and time marks. [Avalonia batch handover and throttling](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Compositor.cs) · [Render phases](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs)

In two experiments, the GL production ran outside the UI commit. Pacing after `Processed` had a draw gap of 180.4 ms in the 24-second run. Pacing after `Rendered` reached 33.1 ms in the 24-second run and 251.1 ms in the first 60-second run. In the longest callback interval of this run, about 191.8 ms lay in an Avalonia render pass. The development build uses the common callback planning with a specific fence notification. Processed experiment (`artifacts/performance/benchmark-6722f91e32dd4ca1833f8b88c68a6c98/benchmark.json`) · Rendered experiment, 24 s (`artifacts/performance/benchmark-11a6c0d749484ed8be43ed6f976bcb14/benchmark.json`) · Rendered experiment, 60 s (`artifacts/performance/benchmark-6f05134fb93347f1b351ee1ac0e2c130/benchmark.json`)

#### Comparison under load

The following 60-second runs use Intel Arc 140T and DirectComposition. Eight independent decoders play the same 1080p30 test file. Two windows of 640 × 360 pixels show the same Full HD composition. The FPS column counts Avalonia's window draws. The intervals above 25 ms are stated per window.

| Sequence | Draws per window and second | Largest draw interval | Draw intervals above 25 ms | UI commit to `Processed`, maximum |
| --- | ---: | ---: | ---: | ---: |
| Original run (`artifacts/performance/benchmark-78165add94b4471fb18a5c9bff4ab0d5/benchmark.json`) | 59.12 | 56.54 ms | 65 / 57 | 46.42 ms from the end of the measured GL update |
| Current build with the previous fence query (`artifacts/performance/benchmark-afca5368777c43f3a4ddae57fcf4be09/benchmark.json`) | 54.27 | 169.25 ms | 282 / 261 | 165.47 ms |
| Common callback with a fence signal (`artifacts/performance/benchmark-368868ae6aca433684263d422be87e8c/benchmark.json`) | 59.58 | 36.26 ms | 35 / 28 | 33.87 ms |
| Repetition with a fence signal (`artifacts/performance/benchmark-0a08c4ccdddb498fb0270869f806377a/benchmark.json`) | 51.45 | 111.65 ms | 611 / 573 | 89.19 ms |

In the first run of the development build, 934 fence notifications woke the leading output. The second window showed 3,577 publications of the shared snapshot. The largest remaining draw gap had about 3.2 ms of overlap with batch waiting time. From the last recorded draw mark to `Rendered`, at most 6.77 ms passed in the assigned render passes. In the comparison of the pair, the time from the UI commit to `Processed` was 16.74 ms in the p95 with fence notification and 30.77 ms with the previous query. Time trace (`artifacts/performance/benchmark-368868ae6aca433684263d422be87e8c/benchmark.json`)

In the repetition, the same p95 was 32.79 ms. Of the largest draw gap, 85.8 ms overlapped with the previous Avalonia render pass. About 0.6 ms were due to staging in the UI render path. The batch waiting before the drawing explains most of the gap. The measurement assigns the long render pass to no single Windows or driver operation. A continuous 60 draws per second stayed open on the test computer. Time trace of the repetition (`artifacts/performance/benchmark-0a08c4ccdddb498fb0270869f806377a/benchmark.json`)

### Direct GPU texture in the Avalonia render pass

In the run with the 111.65 ms draw gap, 85.8 ms overlapped with the previous Avalonia render pass. 78.4 ms of this lay before the first draw mark. Within the gap, the share of upload staging in the UI render path was about 0.6 ms. The trace narrows the gap down to composition work and batch waiting time. An exact assignment to individual native calls stays open. Time trace (`artifacts/performance/benchmark-0a08c4ccdddb498fb0270869f806377a/benchmark.json`)

In the snapshot path, Avalonia's Skia/OpenGL backend copies the imported image into a new texture and hands the snapshot over to the window drawing. The direct variant imports one shared D3D11 texture per output buffer once into the current ANGLE context of the Avalonia compositor. Skia draws this texture in the window. In the following historical runs, the producer released the buffer through the DXGI keyed mutex after its GPU fence. The compositor attempted the takeover with a timeout of zero and held the visible buffer until it was replaced. With a temporarily occupied buffer, the previous frame could stay visible. [Avalonia snapshot](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Skia/Avalonia.Skia/Gpu/OpenGl/GlSkiaExternalObjectsFeature.cs) · [Skia lease in Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Skia/Avalonia.Skia/ISkiaSharpApiLeaseFeature.cs) · [DXGI keyed mutex](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgikeyedmutex-acquiresync)

The development build prefers direct drawing for mapped VJ outputs on Avalonia's DirectComposition window surface. Identical outputs can draw the same finished GPU image. Up to four output buffers per window include the visible buffer, which replaces the separately stored snapshot. Changes to the project, profile or blackout discard unsuitable image content. With other composition modes or after a failed direct import, the output uses the GPU snapshot. Finished frames are registered for display before the Avalonia commit. Their handover and the following GL production can therefore happen in the same batch. If the entire buffer pool is occupied, the production waits for a return and saves the related GL update job.

`-SnapshotOutput` runs the load test with the snapshot handover. The report counts direct draws and snapshot jobs. The duration from `Processed` to the observed completion of a snapshot job also contains the work before it in the compositor and the notification of completion. For directly drawn frames, the report measures the time from registration to the first draw. Both times refer to the process.

#### Comparison of the render pass

The runs use the same synthetic 1080p30 file with eight independent decoders, a Full HD composition and two windows of 640 × 360 pixels. The values come from the Windows test computer with Intel Arc 140T and DirectComposition. All runs in the table measure 60 seconds each. The maximum render pass is the time span from Avalonia `Processed` to `Rendered`.

| Output | Draws per window and second | Largest draw interval | Maximum render pass | Observed snapshot jobs |
| --- | ---: | ---: | ---: | ---: |
| Original snapshot run (`artifacts/performance/benchmark-0a08c4ccdddb498fb0270869f806377a/benchmark.json`) | 51.45 | 111.65 ms | 86.21 ms | — |
| Snapshot comparison of the development build (`artifacts/performance/benchmark-187c162fa1c24efdb992f600f59b2e0b/benchmark.json`) | 58.12 | 133.92 ms | 118.90 ms | 3,487 |
| Direct output, run 1 (`artifacts/performance/benchmark-71941060cafb4c268226aa10d4c0d2ab/benchmark.json`) | 55.40 | 98.71 ms | 40.51 ms | 0 |
| Direct output, run 2 (`artifacts/performance/benchmark-8d997966952048f090a0ec4a50128dc7/benchmark.json`) | 57.87 | 124.16 ms | 68.55 ms | 0 |

With three direct buffers, the largest draw interval fell to 53.31 ms at 57.73 draws per window and second in the respective run after an earlier buffer check. The producer waited for a free buffer 1,166 times. In the two runs with four buffers, there were 47 and 24 waiting cases. With the DXGI swapchain mode, the direct prototype reached 39.54 draws per second in a 28-second run. The development build therefore uses the direct output for the DirectComposition window surface. Three buffers (`artifacts/performance/benchmark-dc08d74e152a4329a39d6cdd31174669/benchmark.json`) · DXGI prototype (`artifacts/performance/benchmark-e9fa5bb9a76641e8a6144f1534242cb9/benchmark.json`)

Both direct runs draw through the shared GPU texture in both windows. In both runs, the longest render pass is shorter than in the snapshot comparison. A continuous 60 draws per window and second stay open. The 124.16 ms draw gap in the second run lies almost completely outside the recorded batch and render phases. Another interval of about 81 ms overlaps with a pass that takes another 64.64 ms after the last draw mark. The measurements describe the drawing work in the process on this test computer. A measurement at the physical outputs is still pending.

### Frame handover between Avalonia batches

The archived 124.16 ms draw gap began at 19.580 s. In the surrounding producer interval of 137.93 ms, 0.47 ms lay in the GL callback, 0.23 ms in the work after it and 14.25 ms in recorded batch waiting phases. The .NET measurement reported no GC pause there. The first decoder had three further source versions ready. The time trace locates the gap before the next production job. At that time, the D3D11 fence, its notification, the UI queue and the preparation of the batch had no measuring marks of their own yet. Archived time trace (`artifacts/performance/benchmark-8d997966952048f090a0ec4a50128dc7/benchmark.json`)

The producer now registers the D3D11 fence directly with the GPU job. One background thread per active output window that waits in a blocking way receives the signal and reports it to the common dispatcher. The direct output prepares the image handover in the same dispatcher job. A one-time check after about 16 ms can pass on an image that is already finished if the delivery is late. With unfinished GPU work, the native signal stays responsible. Window changes and shutdown invalidate pending notifications. A state of the fence that can be evaluated remains a requirement for every newly published frame. [D3D11 fence](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-seteventoncompletion) · [.NET wait thread](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.CoreLib/src/System/Threading/PortableThreadPool.WaitThread.cs)

The return of a directly drawn buffer wakes a waiting producer through the common dispatcher. The return task still keeps the GPU resource alive until its release.

`-TraceHandoffs` now also contains the time trace from sending the GPU job to the next UI commit callback. Fence registration to notification covers GPU work and event delivery. The first completion observed by the process is a separate measuring point. The five largest gaps contain the neighboring events and the UI control ticks. In the direct output, additional timestamps mark the takeover of the image in Skia, the draw call and the buffer return. Overlapping spans partly contain the same time. For comparison, `-RegisteredFenceWait` activates the previous sequence with a registered thread pool notification, later fence registration and separate preparation before the commit. Both variants use the same media and output windows as well as direct drawing.

#### Comparison of the frame handover

The runs on the Intel Arc 140T test computer take 60 seconds each. They use the same synthetic 1080p30 file with eight independent decoders, a Full HD composition and two windows of 640 × 360 pixels. The values record draws in the process.

| Run | Draws/s per window | Largest draw gap | Longest interval between GL callbacks |
| --- | ---: | ---: | ---: |
| Historical 124 ms time trace (`artifacts/performance/benchmark-8d997966952048f090a0ec4a50128dc7/benchmark.json`) | 57.87 | 124.16 ms | 137.93 ms |
| Repetition of the unchanged reference build (`artifacts/performance/benchmark-cc93bc38be9c45e6a0b0c83bd019cb81/benchmark.json`) | 58.23 | 47.68 ms | 53.04 ms |
| Registered thread pool wait with new diagnostics (`artifacts/performance/benchmark-92a48920fccc48d194c7f13629d67215/benchmark.json`) | 59.83 | 35.70 ms | 49.06 ms |
| Early fence registration and dedicated waiter, before direct buffer feedback (`artifacts/performance/benchmark-3213c90676654adb8c3c41ec779453f8/benchmark.json`) | 57.08 | 164.63 ms | 183.54 ms |
| Dedicated waiter and direct buffer feedback (`artifacts/performance/benchmark-5138e6e9fd6d4981bab08b494ed62c59/benchmark.json`) | 59.78 | 51.03 ms | 34.90 ms |
| Final development build (`artifacts/performance/benchmark-8b8478e2339b4f68b7decbf2de2f0f17/benchmark.json`) | 58.92 | 73.97 ms | 67.23 ms |
| Final development build with a registered thread pool wait (`artifacts/performance/benchmark-aed112d6d01349f49723df202e3f54aa/benchmark.json`) | 59.43 | 121.41 ms | 132.72 ms |

In the run with 164.63 ms, the fence was reported after 9.14 ms and the UI dispatcher reached after another 0.08 ms. From registering the finished image to the next production callback in the commit, 173.34 ms passed. About 146.6 ms of the draw gap overlapped with the previous Avalonia render pass. The seven UI control ticks in the surrounding producer interval show that the control thread continued during the gap. This dropout therefore has a different observed pattern from the archived 124 ms gap. The one-time restart after 19.18 ms measured in the intermediate step proves a separate case of late fence delivery.

With direct buffer feedback, at most 0.56 ms in the first and 1.30 ms in the final run lay between the return of a buffer and its resumption by the UI. In the 73.97 ms draw gap of the final run, the registration of a finished image already reached the UI thread 6.14 ms after the fence registration. In this run, the largest span between the image registration and the commit callback for the next production was 59.83 ms. Continuously even draws in a 16.7 ms cycle stay open.

In the final comparison with the registered thread pool wait, the largest draw gap was 121.41 ms. It overlapped a previous Avalonia pass for 94.36 ms. The measured return section for the GPU texture took 33.48 ms in it. Another 9.77 ms lay between the end of this section and the UI job. A single native trigger for the historical 124.16 ms gap stays open.

### Direct output between Avalonia commits

In the archived 73.97 ms draw gap, the recorded buffer return took 0.094 ms. The production had finished a new image and registered it at 52.084 s. Until the following production callback within the Avalonia commit, 59.83 ms then passed. The first draw call after the gap already lay about 15 ms before this production callback. The time trace shows separate delays for the next draw and the next production job. Time trace (`artifacts/performance/benchmark-8b8478e2339b4f68b7decbf2de2f0f17/benchmark.json`)

Direct DirectComposition windows hand the finished GPU image over to Avalonia's render thread through a single shared handover slot per image source. Avalonia's animation cycle takes over at most one new image per image source and tick. The dispatcher only continues producing after this takeover or for a specific image query. The render work runs in the previous GL context owned by the UI. Up to four native output buffers per output are still available. When the project, profile or size changes and with blackout, unsuitable images are discarded. Compatible mirrors can draw the same image. Geometry, visibility, attachment of the windows and release at the end of use still use Avalonia messages. [Avalonia commit](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Compositor.cs) · [Animation cycle for custom visuals](https://api-docs.avaloniaui.net/docs/M_Avalonia_Rendering_Composition_CompositionCustomVisualHandler_RegisterForNextAnimationFrameUpdate)

On an image change, the render thread returns the previous texture after the draw call for the replacement image. One COM reference per buffer keeps the D3D11 handle open until the first import. The upload budget and the jointly rendered canvas use the same identifier per common production pass. In the direct path, the texturing and output work therefore needs no separate composition commit per frame. The benchmark measures the takeover time in the render thread and the native calls for mutex acquisition and return separately. For comparison, `-CommitOutput` chooses the handover by Avalonia commit with the same fence waiter and the same texture return. [DXGI texture return](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgikeyedmutex-releasesync)

#### Load comparison of the direct output

The runs on Intel Arc 140T and DirectComposition use the same 1080p30 test file, eight independent decoders, the Full HD composition and two windows of 640 × 360 pixels. The frequency refers to observed draws in the process. The image commits count those batches that explicitly serve the image handover.

| Run | Duration | Draws/s per window | Largest draw gap | Image commits | Waits for free buffers |
| --- | ---: | ---: | ---: | ---: | ---: |
| Repetition of the unchanged reference build (`artifacts/performance/benchmark-4bad63feb1184b5ea096eaa899bf54ef/benchmark.json`) | 60 s | 58.00–58.02 | 69.51 ms | 3,481 | 63 |
| Handover by commit in the new renderer (`artifacts/performance/benchmark-55328b93df27483baeffb4c585050f01/benchmark.json`) | 60 s | 58.07 | 84.56 ms | 3,486 | 14 |
| Image takeover in the render thread, short run (`artifacts/performance/benchmark-871a0fe257c0430bb131fc9a5e746ab9/benchmark.json`) | 20 s | 59.65 | 40.54 ms | 0 | 0 |
| Image takeover in the render thread, run 1 (`artifacts/performance/benchmark-c50908f61d614ef3ab109308290f4700/benchmark.json`) | 60 s | 57.53 | 93.07 ms | 0 | 0 |
| Image takeover in the render thread, run 2 (`artifacts/performance/benchmark-876bf598eafc4753b0481d55a106ab51/benchmark.json`) | 60 s | 58.45 | 39.12 ms | 0 | 0 |
| Final development build (`artifacts/performance/benchmark-7c1528fb322e44659082a2b084153af9/benchmark.json`) | 60 s | 59.03 | 36.80 ms | 0 | 0 |

The runs with the image takeover in the render thread used at most three buffers at the leading and two at the mirrored output. In the run with a maximum draw interval of 93.07 ms, a further gap of 81.51 ms shows that the image had already been ready for takeover for 72.17 ms. The mutex return in the respective draw interval took 0.25 ms. In the final run, the maxima were 24.73 ms from the image registration to the takeover and 4.05 ms for the native return call. The direct handover saves the regular image commit and keeps the number of buffers lower. Continuously even draws in a 16.7 ms cycle stay open.

### Image takeover in the Avalonia render cycle

In the archived draw gap of 36.80 ms, the finished image was in the handover slot after 8.22 ms. There it waited 24.09 ms for the takeover. The subsequent GPU takeover took 1.82 ms and the return of the old buffer 0.59 ms. The five largest gaps in the second window showed 22.69 to 24.09 ms between placement and takeover. The recording did not contain time marks for Avalonia's animation call yet. Archived time trace (`artifacts/performance/benchmark-7c1528fb322e44659082a2b084153af9/benchmark.json`)

Per image source, the handover slot is queried in the animation cycle. If the next image is still on its way, this call can queue a complete redraw once. The image can then still be taken over in the first complete draw call of the same cycle. The first selection applies to all mirrors and partial draws of this cycle. With a partial invalidation, an image that has arrived since the animation query stays in the handover slot until the next suitable cycle. Mirrors that were left out in the current cycle receive an invalidation in the next cycle if necessary. The GPU producer starts the follow-up job after the non-blocking attempt to take over the new texture. For follow-up jobs of the same Avalonia cycle, compatible windows use a common GPU canvas and a common upload budget, even with separate UI jobs. [Avalonia render pass](https://raw.githubusercontent.com/AvaloniaUI/Avalonia/12.1.5/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs)

`-TraceHandoffs` records animation calls, empty handover slots, late collection, texture takeover and the first draw per image. The report also shows new output frames per window. Drawing the same buffer again does not increase this number. `-AnimationOnlyOutput` limits the collection to the animation call and already starts the follow-up job with this collection. The runs measure in-process cycles. Before the next render loop, Avalonia's DirectComposition backend waits for the processing of the preceding native commit. This Windows call and the physical image output need a separate measurement. [Avalonia render clock](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DComposition/DirectCompositionConnection.cs) · [DirectComposition wait call](https://learn.microsoft.com/en-us/windows/win32/api/dcomp/nf-dcomp-idcompositiondevice-waitforcommitcompletion)

#### Comparison of the image takeover in the render cycle

The runs on Intel Arc 140T and DirectComposition use the same synthetic 1080p30 file, eight independent decoders, the Full HD composition and two windows of 640 × 360 pixels. New output frames count GPU render generations drawn for the first time per window. The original reference build only recorded draws. Its repetition over 60 seconds reached 59.45 draws per second per window and a maximum draw interval of 54.38 ms. Reference build (`artifacts/performance/benchmark-94183c73275b470eb2ceec1ff75b95c8/benchmark.json`)

| Run | Duration | New output frames/s per window | Largest interval between new output frames | Maximum GPU takeover call | Late takeovers |
| --- | ---: | ---: | ---: | ---: | ---: |
| Animation query only and early follow-up job (`artifacts/performance/benchmark-8b74b9cbfa4349499dadf36508237ca2/benchmark.json`) | 60 s | 59.32–59.33 | 64.90 ms | 30.38 ms | 0 |
| New image takeover (`artifacts/performance/benchmark-1ad64b41fc3742b990a7d8bd4717db64/benchmark.json`) | 60 s | 59.37 | 45.81 ms | 10.78 ms | 0 |
| Short run with a late takeover (`artifacts/performance/benchmark-c8463d37b5024ae1ad9e855c8dc53c13/benchmark.json`) | 25 s | 59.76–59.80 | 32.97 ms | 9.24 ms | 1 |
| Repetition of the final development build (`artifacts/performance/benchmark-846f909449094f66afd54d0323b52252/benchmark.json`) | 60 s | 59.50 | 61.85 ms | 16.73 ms | 1 |

The short run recorded an image that was taken over in the draw call 1.76 ms after it had been placed and drawn 0.60 ms later. In the 60-second comparison, an image was in the handover slot at every recorded animation call. In the largest dropout with the new handover, the finished image stayed in the handover slot for 23.27 ms until the next animation query. The GPU takeover of this image took 1.17 ms. The largest span between two animation calls in this run was 48.90 ms. The final repetition recorded a second takeover while drawing. In its largest draw gap, another finished image waited 33.87 ms for the next animation call. The time trace of this repetition recorded all events of the measuring window within the memory limit. Continuously even output frames in a 16.7 ms cycle stay open.

### Avalonia animation cycle on Windows

In the archived output test, 61.85 ms passed between two new images in the second window. The GPU reported image 580 as finished, 8.20 ms later it was in the handover slot. There it waited another 33.87 ms for the following animation call. The GPU takeover then took 1.28 ms. The time trace at that time records the animation call but no independent Windows clock and no duration for the individual native commit. Time trace (`artifacts/performance/benchmark-846f909449094f66afd54d0323b52252/benchmark.json`)

The animation of the direct output visual parks after 120 ms without new image work. When a finished image or a new validity state arrives, a single Avalonia message reactivates the subscribing visuals. The running image handover keeps working with one prepared image per output stream. Parking checks the handover slot again after switching to account for a texture published at the same time. After being shown again, hidden windows can keep using the texture taken over last through their next draw call. The development build uses the render thread priority chosen by Avalonia.

For comparison, `-NativeAnimationClock` uses the permanently registered animation. `-CompositionBackend winui` compares the same direct texture path with Avalonia's WinUI pacing. The backend shown in the report comes from the window surface actually used. DirectComposition and WinUI keep the existing GPU check and the snapshot fallback. Before its tick, Avalonia's DirectComposition connection waits for the previous commit. In this version, every output window triggers a native commit at the end of its transaction. WinUI processes the output windows in the tick and then uses one common asynchronous commit. [DirectComposition render clock](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DComposition/DirectCompositionConnection.cs) · [WinUI render clock](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/WinRT/Composition/WinUiCompositorConnection.cs)

`-TraceHandoffs` additionally records Avalonia's measurements for the target update and drawing work, animation callbacks and the native texture release of the producer. The Windows 11 clock is observed passively and only during the measuring window. Its signals are separate from the actual Avalonia calls. The meters for the drawing work cover the work within the output surface. Native calls to set up and complete the surface lie outside this measurement. [Windows compositor clock](https://learn.microsoft.com/en-us/windows/win32/directcomp/compositor-clock/compositor-clock)

#### Comparison of the Windows animation cycles

The runs on Intel Arc 140T use the same synthetic 1080p30 file, eight independent decoders, the Full HD composition and two windows of 640 × 360 pixels. New output frames count GPU render generations drawn for the first time per window. The passive Windows cycle is measured independently of the drawing path of the process.

| Run | Duration | New output frames/s per window | Largest frame interval | Largest interval between animation calls | Largest interval between Windows ticks |
| --- | ---: | ---: | ---: | ---: | ---: |
| DirectComposition, continuous animation (`artifacts/performance/benchmark-5e0ed3bbbd3241d6b74012a9e8cbfcaa/benchmark.json`) | 60 s | 59.73 | 36.39 ms | 33.87 ms | 33.47 ms |
| DirectComposition, parking and experimentally higher priority (`artifacts/performance/benchmark-8bf778960c60447a815c21c499074d1b/benchmark.json`) | 60 s | 59.73 | 36.73 ms | 34.92 ms | 23.22 ms |
| WinUI, parking and experimentally higher priority (`artifacts/performance/benchmark-ea3a026259994f0397ac473c42e0ea2b/benchmark.json`) | 60 s | 59.70–59.72 | 48.94 ms | 48.17 ms | 26.66 ms |
| WinUI trial run (`artifacts/performance/benchmark-a131a4ace33248e28a127eee14da36c8/benchmark.json`) | 24 s | 58.63 | 94.26 ms | 97.24 ms | — |
| Final development build, DirectComposition (`artifacts/performance/benchmark-205d1b1ab6fa4ed1a4c512faa205e91d/benchmark.json`) | 60 s | 58.75–58.77 | 39.69 ms | 35.94 ms | 35.89 ms |
| Repetition of the final development build (`artifacts/performance/benchmark-2e0a11d9a7724c6fb686732cc6313f1e/benchmark.json`) | 60 s | 59.07 | 79.92 ms | 82.63 ms | 57.95 ms |

The two DirectComposition runs with normal and raised priority each drew 3,584 new images per window. In this comparison, the higher priority brought no advantage. In the experiment with raised priority, an image was already ready at 24.903 s. The passive Windows clock reported a tick at 24.909 s. The following Avalonia animation call was only recorded at 24.927 s. In the final run, an image was ready at 7.543 s. The next observed Windows tick was at 7.559 s and the Avalonia animation call at 7.564 s. The Windows tick and the call in the process can therefore diverge even with a finished image. In the short WinUI run, a finished image was ready for 83.89 ms until the takeover. DirectComposition remains the default. Even output frames in a 16.7 ms cycle stay open.

### DXGI texture handover with D3D11 fences

In the archived 79.92 ms gap with eight video layers and two outputs, the finished image was in the handover slot for 8.14 ms. After the takeover in the animation call, 64.14 ms passed between entering and returning from `IDXGIKeyedMutex::AcquireSync`. Measured was the elapsed call time including possible thread interruptions. The call used a timeout of zero. The affected Avalonia render pass took 65.07 ms, and at the same time the passive Windows clock showed an interval of 57.23 ms between two signals. Archived load run (`artifacts/performance/benchmark-2e0a11d9a7724c6fb686732cc6313f1e/benchmark.json`) · [DXGI texture takeover](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgikeyedmutex-acquiresync)

In the direct path, DirectComposition and WinUI now use ordinary shareable D3D11 textures. The producer only registers an image for display after its write fence. Skia draws the imported texture directly. On replacement, the render thread signals a read fence for the old buffer on Skia's D3D11 device. All mirrors of the same compositor choose the same image per cycle. On replacement, their previous draw commands are already in the GPU queue. The regular ANGLE flush at the end of the window drawing submits the signal. When a visible output is discarded outside the drawing, the render thread submits the signal immediately. [Avalonia render order](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs) · [ANGLE output session](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.OpenGL/Egl/EglGlPlatformSurfaceBase.cs) · [D3D11 fence signal](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11devicecontext4-signal)

A buffer is only written again after its return by the render thread and the completion of its GPU read fence. Images discarded before being read need no read fence. If all four buffers are occupied, the image drawn last stays visible and the production checks the available buffers again. After an error in the direct texture import, the direct path with the DXGI keyed mutex is tried first, then the snapshot path. [D3D11 progress query](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-getcompletedvalue)

With the same build and Windows backend, `-KeyedTextureOutput` switches to the previous direct mutex transport. For this, the benchmark confirms the active path `keyed` per window. The new path is shown as `fence`. `-TraceHandoffs` still measures the duration of native mutex calls in the comparison run and, in the new path, records `ReaderSignalStart` to `ReaderSignalEnd` as well as the time until the reusability observed by the producer, `ReaderFenceReturned`. Compared are new output images per window, their longest intervals and the number of intervals above 25 ms. The measurement ends in the render process.

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -KeyedTextureOutput
```

Four 60-second runs with DirectComposition used the same build, eight synthetic Full HD video layers and two windows of 640 × 360. The order was reversed in the second pass. The windows shared the finished image. Both reported the expected transport and zero waits for occupied export buffers.

| Transport and run | New images/s per window | Maximum intervals per window | Intervals above 25 ms per window |
| --- | ---: | ---: | ---: |
| Fence, first run (`artifacts/performance/benchmark-e7f4a8473456454482229275d4450ed0/benchmark.json`) | 59.88 / 59.88 | 36.47 / 34.63 ms | 41 / 11 |
| Keyed mutex, first run (`artifacts/performance/benchmark-63a737b1c74b4b3a89ca6702858a1e04/benchmark.json`) | 59.73 / 59.73 | 34.88 / 35.33 ms | 18 / 17 |
| Keyed mutex, second run (`artifacts/performance/benchmark-c1d13c77f1d54017971244b8142d2706/benchmark.json`) | 59.92 / 59.92 | 28.05 / 26.19 ms | 8 / 4 |
| Fence, second run (`artifacts/performance/benchmark-c6c0608ca54c4861a128fe2baea06889/benchmark.json`) | 59.55 / 59.55 | 69.07 / 68.48 ms | 31 / 27 |

The fence runs logged no mutex calls in the direct path. The series still show fluctuations in the interval between new images. In the largest remaining gap of the second fence run, 33.54 ms passed between the report of the write fence and its processing on the UI dispatcher, then 23.36 ms between placement in the handover slot and the takeover by Avalonia's animation cycle. The signal of the read fence took 0.31 ms in this section. The comparison shows no continuously kept 16.7 ms cycle. Trace of the second fence run (`artifacts/performance/benchmark-c6c0608ca54c4861a128fe2baea06889/benchmark.json`)

The additional runs with `-IndependentSnapshots` tested separately provided textures. The output paths ran through in both modes. Windows reported `STATUS_GRAPHICS_PRESENT_OCCLUDED` and delivered no native ticks to the passive measuring point. In this situation, both variants reached 3.83 new images per second per window. This status remained even after a temporary Windows request for an active screen. The benchmark script reports the status as a warning for the cadence comparison. Fence (`artifacts/performance/benchmark-6aa4652f41c84205b7dfa5f91381bfd5/benchmark.json`) · Keyed mutex (`artifacts/performance/benchmark-c691d8afe4bf43179ae18497b2e1cdd8/benchmark.json`) · [Windows compositor cycle](https://learn.microsoft.com/en-us/windows/win32/api/dcomp/nf-dcomp-dcompositionwaitforcompositorclock)

### UI dispatcher and image takeover in the Avalonia cycle

In the long 69.07 ms gap of the previous fence run, the write fence report for image 3615 arrived at 58,456.77 ms. The UI dispatcher processed it at 58,490.32 ms. The image stayed in the handover slot until the animation call at 58,513.70 ms. The previous frame was still visible in two draw calls in this gap. The new frame only appeared 68.48 and 69.07 ms after the previous new frame in the respective window. Archived trace (`artifacts/performance/benchmark-c6c0608ca54c4861a128fe2baea06889/benchmark.json`)

With a compatible direct output that is already visible, the UI-owned GL context prepares the handover entry when the texture is submitted. The dedicated fence wait thread checks the completion and can offer the immutable image directly in the handover slot. GL, the project state, the assignment of mirrors and the release of native textures stay with their respective owners. The atomic selection discards outdated offers when the output geometry, project, profile, test pattern or blackout changes or on closing. The buffer stays protected until the reads have been completed. [D3D11 progress](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-getcompletedvalue)

UI processing of the completion messages and GL production run in separate dispatcher calls. The completion messages are combined per compositor and prioritized with `Normal`. The next `Render` call checks the available images of all affected outputs before the first GL job. Avalonia's render thread can still take over an image that arrives late in the first suitable full-frame draw of the same cycle. The selection applies to all mirrors. The follow-up job of the fence path starts after the read fence signal of the old image and after the draw call for the new image. Up to two additional drawing attempts cover an expected following image. After that, the animation call parks with an empty handover slot without further drawing work. [Avalonia dispatcher](https://docs.avaloniaui.net/docs/app-development/threading) · [Custom visuals and render thread](https://docs.avaloniaui.net/docs/graphics-animation/custom-rendering)

`-LegacyOutputScheduling` uses the previous dispatcher and image selection in the same build. The trace records native mailbox publications, the waiting distance to the dispatcher and, for every window, the five largest intervals between actually new images with fence values. The image cadence has its own limited measuring buffer, which reports its overflow separately. An image drawn again stays visible in the statistics of the draws.

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -LegacyOutputScheduling
```

The load comparison used eight synthetic Full HD video layers and two output windows of 640 × 360 pixels each. In both 60-second runs, the native Windows composition cycle was active. Both windows drew the same output texture. The separate cadence buffers stayed complete.

| Scheduling | New images/s per window | Maximum intervals per window | Intervals above 25 ms per window |
| --- | ---: | ---: | ---: |
| Optimized (`artifacts/performance/benchmark-09c1b29b6b64406f898982be315423ee/benchmark.json`) | 59.50 / 59.48 | 40.49 / 37.84 ms | 39 / 33 |
| Previous (`artifacts/performance/benchmark-8145368863d34233a7bb6691f2496801/benchmark.json`) | 59.37 / 59.37 | 78.37 / 57.95 ms | 38 / 36 |

The fence wait thread directly provided 3,569 of 3,570 images of the leading window. The time from the fence report to the native provision was at most 0.19 ms. In the largest dropout, 24.86 ms lay between the provision and Avalonia's takeover. The read fence signal took 0.28 ms there. The measurement reaches up to the drawing in the Avalonia process. A constant 16.7 ms cycle stays open. Trace of the optimized run (`artifacts/performance/benchmark-09c1b29b6b64406f898982be315423ee/benchmark.json`)

The additional 20-second run with `-IndependentSnapshots` tested two separately provided textures with an active Windows composition cycle. Both windows drew 58.95 new images/s with maximum intervals of 70.31 and 73.43 ms. In this common gap, 55.68 ms lay in the first window between the beginning of its GL job and the submission of the write fence. After that, the UI dispatcher prepared the second output and submitted its texture. Both finished images reached the handover slot within 0.01 ms after the respective fence report. Trace of the separate output textures (`artifacts/performance/benchmark-dc2d2d70e77542f2873cb6c2366b6b9f/benchmark.json`)

### GL job up to the write fence with separate output textures

In the archived 73.43 ms interval between new images, two outputs with separate presentation textures followed each other. The first GL job for frame 617 started at 8,247.14 ms and reported the submission at 8,302.82 ms. 55.49 of the 55.68 ms lay in the renderer callback. Of this, the trace at that time recorded 2.51 ms for taking over prepared textures and 0.57 ms for the media submission. For the rest of the time, the trace contained no individual measuring phases. The second output started its GL job afterwards. Archived load run (`artifacts/performance/benchmark-dc2d2d70e77542f2873cb6c2366b6b9f/benchmark.json`)

For compatible mapped VJ outputs, one draw call creates the normal mix of two to eight video layers. It uses the existing rules for prepared textures, layer opacity, partial transparency and RGBA8 rounding per layer. The path supports videos without an effect or with a simple color pass of Saturation, Desaturate, Invert, Brightness and Contrast. Other layer constellations keep the general renderer. For compatible outputs, the renderer can create the mix directly in one of the two existing shared canvas buffers. Every output executes its own mapping, color correction, master and blackout. [D3D11 sharing of textures](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11device-opensharedresource)

In the first longer run with the multi-layer variant, a 206.99 ms section occurred in `GlShow` at the first mixing pass of its own in a window that had only been reading before. In the current state, every compatible output context prepares the program before its first output with a small private RGBA8 draw. It can therefore already use the mixing pass when the order changes. The time for this lies in opening the window. Intermediate state with a cold shader (`artifacts/performance/benchmark-6e541a5778d2456b9c72347c398f925c/benchmark.json`)

On the same ANGLE device, a common signal and one submission secure both the media accesses and the finished output texture. The native wait thread can already be registered for this signal before the flush. Prepared media keep existing texture imports. The GPU buffer maintenance checks replaced textures with open reads. [D3D11 fence signal](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11devicecontext4-signal) · [D3D11 flush](https://learn.microsoft.com/en-us/windows/desktop/api/d3d11/nf-d3d11-id3d11devicecontext-flush)

The load test records context changes, buffer selection, resource maintenance, media work, canvas takeover, composition, presentation, readback, fence signal and flush separately. For each window, `slowestGlSubmissions` records the five longest intervals from the context change to the completed flush, each with a fence value and time shares. For comparison, `-LegacyGlSubmission` switches back to individual video passes, a canvas copy and separate media and output fences. `-IndependentSnapshots` requests separate output textures. `-IndependentCanvases` additionally disables the shared Full HD composition.

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -IndependentSnapshots
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -IndependentSnapshots -LegacyGlSubmission
```

The comparison used the same build, eight synthetic Full HD videos and two windows of 640 × 360 pixels each. Both windows had separate output textures and shared the Full HD composition with compatible geometry. Windows reported an active composition cycle and the measuring buffers did not overflow.

| Render path | New images/s per window | Largest image gap per window | Longest GL job up to `Submitted` per window |
| --- | ---: | ---: | ---: |
| Optimized (`artifacts/performance/benchmark-04c20cf37b3849109fef9f5b62a203fa/benchmark.json`) | 59.70 / 59.72 | 46.63 / 40.37 ms | 4.67 / 13.10 ms |
| Previous (`artifacts/performance/benchmark-889a405998a245c9b64950e38945ce6d/benchmark.json`) | 58.22 / 58.28 | 88.54 / 84.66 ms | 30.19 / 6.10 ms |

In the optimized sample window, 3,584 direct canvas renderings and zero canvas copies were created. The comparison path copied 3,498 compositions. Both optimized contexts were warmed up. In the largest image interval of the optimized run, 17.59 ms passed after the flush until the write fence report and, after the immediate provision, another 13.37 ms until the takeover in the Avalonia cycle. The numbers measure the path up to the drawing in the process. A continuous 16.7 ms cycle stays open. Trace of the optimized run (`artifacts/performance/benchmark-04c20cf37b3849109fef9f5b62a203fa/benchmark.json`)

In the supplementary 20-second run, both windows also rendered their Full HD composition separately. The two outputs drew 59.25 and 59.45 new images/s. The maximum intervals were 42.15 and 52.18 ms. Both renderers used the multi-layer shader. Two separately mixed Full HD compositions (`artifacts/performance/benchmark-b0f85c3edbc64ac1b3c2339d13e8a89a/benchmark.json`)

### Fence waiting time and image takeover with separate Full HD compositions

In the archived 52.18 ms interval for output 2, the write fence took 2.68 ms after the flush until the report. The finished texture was in the handover slot from 18,308.79 ms. Avalonia only took it over at 18,350.76 ms, after 41.97 ms. Meanwhile, Windows reported further native ticks and Avalonia's render thread drew output 1. For the second output, 4.11 ms passed after the takeover until the draw mark, including 3.06 ms in the signal call of the read fence. With this trace, the waiting phases around the window transactions cannot be divided into individual native calls. Archived load run (`artifacts/performance/benchmark-b0f85c3edbc64ac1b3c2339d13e8a89a/benchmark.json`) · [Windows compositor cycle](https://learn.microsoft.com/en-us/windows/win32/api/dcomp/nf-dcomp-dcompositionwaitforcompositorclock)

With an empty handover slot, the animation checks the status of an existing write fence once. Immediately before the first complete draw, the render thread may check again. The query reads the current fence value. A confirmed texture is published through the same handover slot and checked by scope and image number. An image reported as finished that is still in the handover slot after 24 ms can trigger a specific draw request once. At least 100 ms per output lie between these requests. Collection or discarding ends the deadline. A single window may replace an image that has not been drawn yet with a newer finished one. Mirrors still share the same selection per cycle. [Querying the fence value](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-getcompletedvalue) · [Invalidating an Avalonia custom visual](https://api-docs.avaloniaui.net/docs/Overload_Avalonia_Rendering_Composition_CompositionCustomVisualHandler_Invalidate)

On an image change, the read fence of the old image is signaled before the regular target flush. The next producer job follows after the new draw call. Read completions that have already been confirmed can be reused. With a completely occupied output ring, the existing wait thread can react to the first read fence event that can be registered. The texture holds its handle until the confirmed completion or the release of the fence. An output registers at most one open return. [Registering a fence event](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-seteventoncompletion)

In the same build, `-LegacyFenceHandoff` keeps the native write fence wait thread and the previous image takeover. The messages `FenceObservedOnRender`, `FencePollGpuReady` and `MailboxDrawWake` distinguish render queries, images confirmed by a query and specific draw requests. Both comparison runs disable both the shared Full HD composition and the shared output texture.

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -IndependentSnapshots -IndependentCanvases
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -IndependentSnapshots -IndependentCanvases -LegacyFenceHandoff
```

In the repeated 60-second run, an intermediate state with 15.5 ms until the draw request created 205 additional requests to both windows together. The largest image gap was 65.21 ms, that of the previous variant 68.38 ms in the preceding run. At the same time, the rate of new images fell from 56.78–56.87 to 54.07–54.22 per second. This led to the longer deadline, the minimum pause and the return to the previous position of the read fence signal before the new draw call. Intermediate state (`artifacts/performance/benchmark-9dea00ee04c84f7490bc32b84688b521/benchmark.json`) · Previous variant (`artifacts/performance/benchmark-8f3c3678e2ff47b5b791ae755bb9632e/benchmark.json`)

In the final 60-second comparison with DirectComposition, both runs used the same build, eight synthetic Full HD video layers and two separate Full HD compositions with separate output textures. The native Windows ticks were active in both runs and the measuring buffers recorded the complete period.

| Image handover | New images/s per window | Largest image gap per window | Handover slot to takeover (P95) |
| --- | ---: | ---: | ---: |
| Optimized (`artifacts/performance/benchmark-b10e762f2ccd427ead67489b2351bf0d/benchmark.json`) | 59.45 / 59.55 | 90.93 / 90.68 ms | 9.26 / 10.07 ms |
| Previous (`artifacts/performance/benchmark-d0a87d853f6b4c9fbb3216ca7016a424/benchmark.json`) | 59.60 / 59.63 | 34.51 / 36.85 ms | 9.41 / 10.25 ms |

The final optimized run confirmed two images through the render query and triggered one additional draw request. In the largest common gap, both windows had already taken over their images. From the takeover to the drawing, 79.81 ms passed in the first window and 76.51 ms in the second. The comparison shows a slightly shorter path from the handover slot to the takeover in the 95th percentile. A constantly kept 16.7 ms cycle stays open. Trace of the optimized run (`artifacts/performance/benchmark-b10e762f2ccd427ead67489b2351bf0d/benchmark.json`)

In the additional 30-second run of the same development state with WinUI, the windows drew 57.00 and 57.10 new images/s with largest intervals of 69.23 and 67.83 ms. The passive Windows cycle probe was active in this run as well. WinUI load run (`artifacts/performance/benchmark-d85ede73062e43ff94529041c21c8df0/benchmark.json`)

### Avalonia render phase after the image takeover

In the archived 90.93 ms dropout, Avalonia had taken over both textures in the same cycle. In the window processed first (output 2), 74.37 ms lay between the end of the target update and the beginning of the measured Avalonia drawing body. The window's draw mark followed 76.51 ms after the takeover, that of the second window (output 1) after 79.81 ms. Avalonia only records `TargetRender` after creating the drawing context. In the archive, the native target takeover, ANGLE/Skia and the scheduling of the render thread within this gap stay open. Archived load run (`artifacts/performance/benchmark-b10e762f2ccd427ead67489b2351bf0d/benchmark.json`) · [Avalonia 12.1.5 render target](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositionTarget.cs)

On an image change, the custom visual keeps using the Skia image checked during the read. The old read fence uses the already checked Skia context of the same render target. For context changes and a release outside the running draw, the complete check stays active. The regular target flush submits the work.

If a single output window has not drawn an image it took over after 28 ms, the existing fence wait thread can request the production of exactly one following image through the UI owner. Requirements are the same output identity, a free texture slot and an empty handover slot. Only a new draw call releases another advance production. If the following image is finished at the complete draw, the existing selection can switch to the newer image. Mirrors keep their common image selection. Blackout, size changes and closing invalidate open requests.

On Windows, Fluxelier prioritizes Avalonia's DXGI swapchain. It keeps its ANGLE target between size changes and submits the GPU work before `Present`. With the same adapter, the custom visual can read the existing GPU output textures directly. Avalonia can fall back to DirectComposition, WinUI or redirection. If necessary, `VIDEOMIXER_COMPOSITION_BACKEND=dcomp` or `winui` prioritizes the chosen Windows path. [Avalonia 12.1.5 DXGI target](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DirectX/DxgiRenderTarget.cs)

`-LegacyAvaloniaRender` serves the comparison in the same development build. `TargetPreRender` measures the gap after the target update per window. With DirectComposition and WinUI, `TargetSurfaceAcquire` and `TargetSurfaceRelease` record the native surface session. `VisualRenderStart`, `VisualLeaseReady`, `VisualImageReady`, `VisualDrawIssued` and `VisualLeaseReleased` divide the time in the custom visual. With DirectComposition, the native release measurement also covers the window-related commit. The time values measure application code and blocking calls on the CPU. [DirectComposition BeginDraw](https://learn.microsoft.com/en-us/windows/desktop/api/dcomp/nf-dcomp-idcompositionsurface-begindraw) · [DirectComposition EndDraw](https://learn.microsoft.com/en-us/windows/win32/api/dcomp/nf-dcomp-idcompositionsurface-enddraw)

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -IndependentSnapshots -IndependentCanvases
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -IndependentSnapshots -IndependentCanvases -LegacyAvaloniaRender
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -IndependentSnapshots -IndependentCanvases
```

#### Comparison under load

The runs use eight synthetic Full HD video layers at a source rate of 30 fps, two separate Full HD compositions and separate output textures. All time values come from the application. The rate counts new output textures in the drawing path. The scanout follows the Windows and monitor cycle.

| Render path | New images/s per window | Largest image gap per window | Preparation of the render target (P95) |
| --- | ---: | ---: | ---: |
| DirectComposition, archived 90.9 ms measurement (`artifacts/performance/benchmark-b10e762f2ccd427ead67489b2351bf0d/benchmark.json`) | 59.45 / 59.55 | 90.93 / 90.68 ms | — |
| DirectComposition, new path (`artifacts/performance/benchmark-a919198686f04b05b2de47cf26a5f8c7/benchmark.json`) | 58.63 / 58.68 | 176.76 / 173.00 ms | 0.98 / 1.68 ms |
| DirectComposition, `-LegacyAvaloniaRender` (`artifacts/performance/benchmark-ed9b94c24a19439a91c371a3180ef67f/benchmark.json`) | 59.70 / 59.70 | 45.09 / 47.41 ms | 0.87 / 1.32 ms |
| DXGI, chosen explicitly (`artifacts/performance/benchmark-8cceab46fea14eecbb2bbf792e929b30/benchmark.json`) | 59.62 / 59.47 | 38.06 / 35.14 ms | 0.10 / 0.25 ms |
| Automatic start, DXGI active (`artifacts/performance/benchmark-9001a35086fd4792a2a46f4acc4899d1/benchmark.json`) | 59.88 / 59.87 | 35.66 / 33.65 ms | 0.11 / 0.29 ms |

In the longest new DirectComposition gap, both finished textures stayed in the handover slot for about 142 ms. Avalonia only began the two animations afterwards. The native `BeginDraw` stayed below 0.1 ms in the window processed first and took at most 1.08 ms in the entire run. When Avalonia's render loop reached the second output, the first had additionally needed 14.91 ms in the signal call of its old read fence. In this run, the advance production took effect once per window in other gaps. DirectComposition trace (`artifacts/performance/benchmark-a919198686f04b05b2de47cf26a5f8c7/benchmark.json`)

In both DXGI runs, both outputs used the direct fence path. With the automatic start, there were 12 and 9 gaps above 25 ms. The measured run stays clearly below the archived peak. Individual intervals still exceed the 16.7 ms budget. Load run with automatic start (`artifacts/performance/benchmark-9001a35086fd4792a2a46f4acc4899d1/benchmark.json`)

### DXGI frame pacing for independently rendered outputs

In the archived 35.66 ms image interval, both following images were finished at 39,518.46 and 39,521.81 ms. Avalonia took them over at 39,532.13 ms. Output 2 drew first and spent 7.14 ms in the signal call of its old D3D11 read fence. Its next GL job signaled the write fence from 39,540.45 to 39,545.37 ms. In this period, output 1 began to draw and needed another 2.20 ms for its own read fence. Other archived gaps of about 33 ms arose between two animation calls although both images were ready. Archived load run (`artifacts/performance/benchmark-9001a35086fd4792a2a46f4acc4899d1/benchmark.json`) · [D3D11 fence signal](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11devicecontext4-signal)

DXGI outputs with separate image streams register for the common release of their next production if Avalonia has already taken over a fresh image in the same cycle. The UI owner receives the follow-up jobs together at the end of the actual render callback, after the native `Present` of both windows. The existing scheduler then checks all outputs before the first GL job and produces in drawing order. The window drawn first therefore receives its follow-up job first. A window whose draw call is dropped only holds up the follow-up job of its neighbor until the end of the same pass. It takes part in the common release again after an actual draw. Up to four texture slots per output and one existing follow-up job per window limit the memory. Single windows and backends without a suitable render callback start their follow-up jobs directly.

The benchmark records the actual DXGI callback (`DxgiCallback`) after Avalonia's native waiting. The interval between two callbacks also covers thread scheduling and the work in the previous callback. `TargetSurfaceAcquire` measures the target preparation, `TargetSurfaceRelease` the EGL completion including `Present`. The measuring points describe the CPU calls of the render path. [DXGI WaitForVBlank](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgioutput-waitforvblank) · [Avalonia 12.1.5 DXGI connection](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DirectX/DxgiConnection.cs)

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dxgi -IndependentSnapshots -IndependentCanvases -LegacyDxgiPacing
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dxgi -IndependentSnapshots -IndependentCanvases
```

An intermediate state already released both follow-up jobs after the last Skia lease. Under load, it reached 53.65 and 52.48 new images/s with peaks of 152.87 and 163.98 ms. In this run, target completions and individual measured drawing bodies also took considerably longer. The release at the end of the actual render callback replaces this variant. Intermediate state (`artifacts/performance/benchmark-6f1a7fd71c554b6e8ad4cf22bf3d01e8/benchmark.json`)

The runs use eight synthetic 1080p30 video layers, two separate Full HD compositions and two independent DXGI output textures. The output number counts new textures drawn in the respective window. The results also vary in the reference path with individually released follow-up jobs.

| Render path | New images/s per window | Largest image gap per window | Gaps above 25 ms per window |
| --- | ---: | ---: | ---: |
| Archived start with DXGI (`artifacts/performance/benchmark-9001a35086fd4792a2a46f4acc4899d1/benchmark.json`) | 59.88 / 59.87 | 35.66 / 33.65 ms | 12 / 9 |
| Individual release, comparison run 1 (`artifacts/performance/benchmark-b2e7c5e99f57437cb1bccc2d5a850ab2/benchmark.json`) | 58.78 / 58.65 | 41.09 / 38.05 ms | 98 / 84 |
| Individual release, comparison run 2 (`artifacts/performance/benchmark-f18b331583bb4f7cb9506a4e84a7a7f3/benchmark.json`) | 54.77 / 55.10 | 102.60 / 91.23 ms | 327 / 257 |
| Release after `Present`, earlier job order (`artifacts/performance/benchmark-d34df0fa5eeb4e10870c147e9433b366/benchmark.json`) | 59.27 / 57.98 | 50.30 / 50.67 ms | 54 / 116 |
| Release after `Present` in drawing order (`artifacts/performance/benchmark-ef1e71ec3ac640b192b13d6ea8721a52/benchmark.json`) | 59.80 / 59.77 | 34.29 / 33.70 ms | 12 / 14 |

In the final run, 3,560 follow-up jobs per window were released together. In the longest gap of output 1, the previous DXGI callback ended at 37,979.51 ms. Output 2, drawn first in this cycle, started its GL job at 37,979.65 ms, output 1 at 37,981.82 ms. Both textures were ready by 37,988.90 ms. The next DXGI callback began at 38,009.99 ms, 33.53 ms after the beginning of the previous one. The previous callback itself took 3.05 ms. Final trace (`artifacts/performance/benchmark-ef1e71ec3ac640b192b13d6ea8721a52/benchmark.json`)

For the long image intervals, the final run was below both newly recorded reference runs. Compared with the earlier archive, the peak in the first window fell by 1.37 ms. In the second window, it stayed at about 33.7 ms. The cycle temporarily exceeded the 16.7 ms budget in both windows. Final trace (`artifacts/performance/benchmark-ef1e71ec3ac640b192b13d6ea8721a52/benchmark.json`) · Earlier archive (`artifacts/performance/benchmark-9001a35086fd4792a2a46f4acc4899d1/benchmark.json`)

### Even DXGI render pacing at 60 Hz

In the archived run, three consecutive DXGI calls only began after 32.91, 33.41 and 33.53 ms. The previous calls themselves took 1.07, 1.02 and 3.05 ms. Both textures were in the handover slot at least 21 ms before the resumption in each case. The passive Windows compositor cycle showed longer intervals at the same places. Archived load run (`artifacts/performance/benchmark-ef1e71ec3ac640b192b13d6ea8721a52/benchmark.json`)

On Windows 11, the DXGI render thread can initiate its next call with a high-resolution Windows timer. Requirements are known and almost equal 60 Hz modes on all active display paths. The period contains the fractional value of the display mode, for example at 59.94 Hz. With mixed frequencies, dynamic refresh rates, a different Avalonia connection or timer errors, native waiting applies. The display modes are checked again during the running output outside the render thread. After a longer standstill, the pacing continues from the actual next call and leaves out elapsed intervals. On this render thread, Avalonia controls the parking, the output targets and `Present`. [Windows timer](https://learn.microsoft.com/en-us/windows/win32/api/synchapi/nf-synchapi-createwaitabletimerexw) · [QueryDisplayConfig](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig) · [Avalonia 12.1.5 DXGI connection](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DirectX/DxgiConnection.cs)

The report lists the active render pacing and intervals above 25 ms separately for DXGI calls and output textures drawn for the first time. Passive Windows timing serves as a cross-check. The comparison covers the application and the compositor cycle. The physical image output on the displays requires a separate measurement.

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dxgi -IndependentSnapshots -IndependentCanvases -NativeDxgiClock
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dxgi -IndependentSnapshots -IndependentCanvases
```

Both 60-second runs used the same build, eight synthetic 1080p30 video layers as well as two separate Full HD compositions and DXGI textures. The table names the pacing source that was actually active.

| Pacing | DXGI calls | DXGI intervals above 25 ms | New images/s per window | Image intervals above 25 ms per window | Largest image interval per window |
| --- | ---: | ---: | ---: | ---: | ---: |
| Native DXGI waiting (`artifacts/performance/benchmark-294464220b824f26acf884897ec7f708/benchmark.json`) | 3,547 | 35 | 58.75 / 58.83 | 49 / 47 | 96.06 / 105.33 ms |
| High-resolution render pacing (`artifacts/performance/benchmark-c253a073a4984b70b7ad0ed7f091b8c9/benchmark.json`) | 3,598 | 1 | 59.33 / 59.52 | 41 / 28 | 41.69 / 40.41 ms |

In the second run, the Windows compositor observed in parallel reported ten intervals above 25 ms. The longest DXGI call interval was 25.10 ms and followed a render pass of 24.81 ms. In the longest new image gap in the first window, the next texture was available at 5,600.55 ms, shortly after the query in the previous cycle. The window took it over at 5,613.32 ms and drew it at 5,617.60 ms. The new pacing shortens the call gaps. The waiting time for finished GPU images and individual Windows output calls can still exceed the 16.7 ms budget. Final trace (`artifacts/performance/benchmark-c253a073a4984b70b7ad0ed7f091b8c9/benchmark.json`)

### Texture reserve for independent DXGI outputs

The texture reserve can be selected in the benchmark. In a regular start, Fluxelier uses the short handover path with one waiting image.

In the archived run, the largest interval between newly drawn images was 41.69 ms at the first output. Avalonia checked the write fence at 5,597.78 ms. The completion message followed at 5,600.55 ms, the new image was drawn at 5,617.60 ms. At the second output, an earlier completion of the target surface delayed the production of the following image by 15.52 ms. Archived load run (`artifacts/performance/benchmark-c253a073a4984b70b7ad0ed7f091b8c9/benchmark.json`)

Behind a finished image that is still waiting, an independent DXGI output can prepare exactly one following image in an existing texture ring slot. The reserve opens for 750 ms if the output draws the previous texture twice within 500 ms while the following image has no finished write fence yet at the drawing time. The UI owner may begin the advance production with a free slot, outside the Avalonia render pass and in the first 12 ms after a new drawing. Every newly drawn image allows at most one such advance production. The finished following image waits until the preceding image has left the handover slot. If Avalonia has already chosen the predecessor for drawing, it keeps this choice within the ordering window. With longer waiting times, the more recent finished texture takes precedence after 50 ms. Blackout, size changes and a new output context invalidate old offers and reset the reserve release.

The ring stays limited to four textures. The reserve can hold an additional image generation between GL production and drawing. The comparison therefore also measures the time from the beginning of the GL drawing to the first draw of this generation in the output window. `Draw issued` uses the same markers for newly drawn textures in both variants. The additional row `Target released` appears if the native DXGI target completions can be assigned without gaps. These points in time lie in the process and describe no physical display.

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dxgi -IndependentSnapshots -IndependentCanvases -LegacyDxgiTexturePacing
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dxgi -IndependentSnapshots -IndependentCanvases
```

Eight synthetic 1080p30 video layers each, separate Full HD compositions and separate DXGI textures with high-resolution pacing. All numbers refer to new textures drawn in the respective window. The variant and reference within a pair ran with the same build.

| Run | Gaps above 25 ms per window | P99 per window | Largest image interval per window |
| --- | ---: | ---: | ---: |
| 60 s, reference (`artifacts/performance/benchmark-57c87c5b037843779ee9634c6a1cc06f/benchmark.json`) | 138 / 105 | 33.82 / 34.17 ms | 65.49 / 73.85 ms |
| 60 s, permanent reserve (`artifacts/performance/benchmark-84afe6f87da343808e8c0c3d3b2dab1b/benchmark.json`) | 43 / 23 | 26.42 / 21.63 ms | 74.39 / 106.89 ms |
| 30 s in reverse order, permanent reserve first (`artifacts/performance/benchmark-2f6a360107b74188995e19675298065c/benchmark.json`) | 3 / 4 | 21.38 / 19.09 ms | 52.90 / 42.40 ms |
| 30 s in reverse order, reference afterwards (`artifacts/performance/benchmark-7588cb0519054a0e9ee6312269b702d3/benchmark.json`) | 3 / 0 | 18.08 / 17.32 ms | 33.53 / 19.24 ms |
| 60 s, reference of the demand-driven reserve (`artifacts/performance/benchmark-5876c869b27247ac9c8342ad6b1e2e67/benchmark.json`) | 11 / 6 | 21.59 / 19.36 ms | 33.03 / 33.45 ms |
| 60 s, demand-driven reserve (`artifacts/performance/benchmark-41b72be099a2482abe09f7f3786d4673/benchmark.json`) | 57 / 47 | 32.42 / 31.19 ms | 164.16 / 171.52 ms |

In the first pair, the permanent reserve increased the P95 of the time from the beginning of the GL drawing to the first window draw from 21.46 / 17.85 to 34.04 / 33.02 ms. In the cross-check, the total number of long image intervals rose from three to seven. The demand-driven reserve submitted 274 / 179 additional advance productions. In this run, a single DXGI callback took 155.47 ms, including 77.79 ms for the completion of the first target and 73.54 ms in the drawing path of the second window. The control measurement at the end of the DXGI target surface resulted in 58 / 48 long intervals for the demand-driven reserve and 9 / 6 in the reference. Final reserve trace (`artifacts/performance/benchmark-41b72be099a2482abe09f7f3786d4673/benchmark.json`)

## Render path from 0.52.1

Normally mixed file media with no or one supported pointwise color effect can calculate the source, effect and mix in one pass. The usual RGBA8 intermediate steps are reproduced mathematically. Transitions, loop crossfades, A/B buses, the effect color picker, temporal and other effect chains use the general path.

For completely opaque file videos in a 1:1 composition, the SIMD path can upload four RGB pixels as three RGBA texels and read them exactly. The resolution and RGB values are kept. The decoder prepares the requested buffer outside the render lock. The at most two additional RGB buffers per source are released if there is no request for a while. Transparent, scaled and incompatible sources use RGBA.

From 0.52.2, simple file crossfades use the direct normal mix pass for both branches. The existing texture can follow the outgoing source. The renderer mixes both results over the same background and uses an existing working target for this. Other crossfades use the additional show targets when needed.

## Shared GPU textures on Windows

The Avalonia outputs of the test computer run on Intel Arc with ANGLE/D3D11. They received different EGL displays, and a GL texture name allowed no access to the texels of the other window. In this mode, Avalonia 12.1.5 creates separate D3D11 contexts. [Avalonia ANGLE backend](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/OpenGl/Angle/D3D11AngleWin32PlatformGraphics.cs)

The first test setup used EGL pbuffers. With `glFlush`, the second window read the fifth image in the sixth pass. This was followed by a separate Direct3D fence prototype with versioned texture bytes and an asynchronous GPU sample. [ANGLE handle import](https://chromium.googlesource.com/angle/angle/+/HEAD/extensions/EGL_ANGLE_d3d_share_handle_client_buffer.txt)

From 0.52.3, two or more local ANGLE outputs on the same DXGI adapter open suitable file video sources up to Full HD as shared Direct3D textures. The direct normal mix path and the related simple file crossfade use the current source version. One GPU fence per output orders the render commands of the separate queues. The upload path needs neither `glFinish` nor a CPU query that waits for the completion of a fence value. [D3D11 Wait](https://learn.microsoft.com/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11devicecontext4-wait) · [D3D11 Signal](https://learn.microsoft.com/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11devicecontext4-signal)

A single output, different adapters, missing driver functions or an interop error lead to local uploads. The preview and live sources use their context-local resources. The texture pool holds at most 32 active resources. Inactive textures are retired on a schedule. When the output contexts change, a new pool state is created and every output cleans up its GL bindings in its own callback. [ANGLE D3D11 devices](https://chromium.googlesource.com/angle/angle/+/HEAD/extensions/EGL_ANGLE_device_d3d11.txt)

In the development build, general VJ file video passes and loop crossfades can use the shared pool as well. At most eight temporary textures are created per output context. The renderer maps an available texture without blocking and copies the pixels, taking the row pitches into account. The subsequent GPU copy works from the upload buffer, so the frame lock has already been released. If no buffer is free, `UpdateSubresource` takes over. Inactive buffers are released after about one second. [Direct3D Map](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-map) · [Direct3D CopyResource](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-copyresource)

A reader only waits for the last write of its texture, a writer for previous readers of the same texture. For fence values that have already been completed or considered in its own queue, the renderer uses the existing state. Repeated image versions directly use the texture that has already been uploaded. [Direct3D GetCompletedValue](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-getcompletedvalue) · [Direct3D Wait](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11devicecontext4-wait)
