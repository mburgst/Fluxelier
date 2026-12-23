#requires -Version 7.2
# Example: ./scripts/Measure-Performance.ps1 -Executable './artifacts/releases/Fluxelier-0.52.3-win-x64/Fluxelier.exe' -SampleSeconds 15
[CmdletBinding()]
param(
    [string]$Executable,
    [ValidateRange(3, 60)][int]$SampleSeconds = 8,
    [switch]$ForceLocalUploads,
    [switch]$EightLayersOnly,
    [switch]$TraceHandoffs,
    [switch]$ImmediateHandoff,
    [switch]$StandardHandoff,
    [switch]$IndependentCanvases,
    [switch]$IndependentSnapshots,
    [switch]$InlineStaging,
    [switch]$EagerPresentation,
    [switch]$QueuedProduction,
    [switch]$PollGpuFences,
    [switch]$RegisteredFenceWait,
    [switch]$CommitOutput,
    [switch]$AnimationOnlyOutput,
    [switch]$NativeAnimationClock,
    [switch]$SnapshotOutput,
    [switch]$KeyedTextureOutput,
    [switch]$LegacyOutputScheduling,
    [switch]$LegacyGlSubmission,
    [switch]$LegacyFenceHandoff,
    [switch]$LegacyAvaloniaRender,
    [switch]$LegacyDxgiPacing,
    [switch]$NativeDxgiClock,
    [switch]$LegacyDxgiTexturePacing,
    [ValidateSet('full', 'adaptive')][string]$ProgramPreview,
    [ValidateSet('dxgi', 'winui', 'dcomp')][string]$CompositionBackend
)

$ErrorActionPreference = 'Stop'
if ($NativeDxgiClock -and $CompositionBackend -and $CompositionBackend -ne 'dxgi') {
    throw '-NativeDxgiClock requires automatic backend selection or -CompositionBackend dxgi.'
}
if ($LegacyDxgiTexturePacing -and $CompositionBackend -and $CompositionBackend -ne 'dxgi') {
    throw '-LegacyDxgiTexturePacing requires automatic backend selection or -CompositionBackend dxgi.'
}
function Format-OptionalMetric($Value) {
    if ($null -eq $Value) { return '—' }
    return [Math]::Round($Value, 2)
}

$repo = Split-Path -Parent $PSScriptRoot
if (!$Executable) { $Executable = Join-Path $repo 'src/VideoMixer.Desktop/bin/Release/net10.0/Fluxelier.exe' }
if (!(Test-Path -LiteralPath $Executable -PathType Leaf)) {
    throw "Fluxelier.exe was not found at $Executable. Build the Release configuration or pass -Executable."
}
$Executable = (Resolve-Path -LiteralPath $Executable).Path

$ffmpeg = $env:VIDEOMIXER_FFMPEG
if (!$ffmpeg -or !(Test-Path -LiteralPath $ffmpeg -PathType Leaf)) {
    $ffmpeg = Join-Path $repo 'tools/ffmpeg/bin/ffmpeg.exe'
}
if (!(Test-Path -LiteralPath $ffmpeg -PathType Leaf)) {
    $ffmpeg = (Get-Command ffmpeg.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
}
if (!$ffmpeg) { throw 'FFmpeg is required. Configure VIDEOMIXER_FFMPEG or install the repository tools explicitly.' }
$ffmpeg = (Resolve-Path -LiteralPath $ffmpeg).Path
$ffmpegVersion = @(& $ffmpeg -version)
if ($LASTEXITCODE -ne 0 -or $ffmpegVersion.Count -eq 0) { throw 'Could not read the configured FFmpeg version.' }

$run = Join-Path $repo ('artifacts/performance/benchmark-' + [guid]::NewGuid().ToString('N'))
$profile = Join-Path $run 'Profile'
$localData = Join-Path $profile 'AppData/Local'
New-Item -ItemType Directory -Path $localData | Out-Null
$fixture = Join-Path $run 'video-1080p30.mp4'
$report = Join-Path $run 'benchmark.json'
$fixtureManifest = Join-Path $run 'fixture.json'
$fixtureArguments = @(
    '-hide_banner', '-loglevel', 'error', '-nostdin', '-n', '-filter_threads', '1',
    '-f', 'lavfi', '-i', 'testsrc2=size=1920x1080:rate=30', '-map', '0:v:0', '-frames:v', '360',
    '-c:v', 'mpeg4', '-threads:v', '1', '-q:v', '4', '-g', '30', '-bf', '0', '-pix_fmt', 'yuv420p',
    '-an', '-sn', '-dn', '-map_metadata', '-1', '-fflags', '+bitexact', '-flags:v', '+bitexact', $fixture
)
& $ffmpeg @fixtureArguments
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $fixture -PathType Leaf)) { throw "Video generation failed. Run directory: $run" }

$benchmarkArguments = @('--performance-benchmark', $report, $fixture, $SampleSeconds.ToString([Globalization.CultureInfo]::InvariantCulture))
if ($ForceLocalUploads) { $benchmarkArguments += '--local-uploads' }
if ($EightLayersOnly) { $benchmarkArguments += '--eight-layers' }
if ($TraceHandoffs) { $benchmarkArguments += '--trace-handoffs' }
if ($ImmediateHandoff) { $benchmarkArguments += '--immediate-handoff' }
if ($StandardHandoff) { $benchmarkArguments += '--standard-handoff' }
if ($IndependentCanvases) { $benchmarkArguments += '--independent-canvases' }
if ($IndependentSnapshots) { $benchmarkArguments += '--independent-snapshots' }
if ($InlineStaging) { $benchmarkArguments += '--inline-staging' }
if ($EagerPresentation) { $benchmarkArguments += '--eager-presentation' }
if ($QueuedProduction) { $benchmarkArguments += '--queued-production' }
if ($PollGpuFences) { $benchmarkArguments += '--poll-gpu-fences' }
if ($RegisteredFenceWait) { $benchmarkArguments += '--registered-fence-wait' }
if ($CommitOutput) { $benchmarkArguments += '--commit-output' }
if ($AnimationOnlyOutput) { $benchmarkArguments += '--animation-only-output' }
if ($NativeAnimationClock) { $benchmarkArguments += '--native-animation-clock' }
if ($SnapshotOutput) { $benchmarkArguments += '--snapshot-output' }
if ($KeyedTextureOutput) { $benchmarkArguments += '--keyed-texture-output' }
if ($LegacyOutputScheduling) { $benchmarkArguments += '--legacy-output-scheduling' }
if ($LegacyGlSubmission) { $benchmarkArguments += '--legacy-gl-submission' }
if ($LegacyFenceHandoff) { $benchmarkArguments += '--legacy-fence-handoff' }
if ($LegacyAvaloniaRender) { $benchmarkArguments += '--legacy-avalonia-render' }
if ($LegacyDxgiPacing) { $benchmarkArguments += '--legacy-dxgi-pacing' }
if ($NativeDxgiClock) { $benchmarkArguments += '--native-dxgi-clock' }
if ($LegacyDxgiTexturePacing) { $benchmarkArguments += '--legacy-dxgi-texture-pacing' }
if ($ProgramPreview) { $benchmarkArguments += "--preview=$ProgramPreview" }
if ($CompositionBackend) { $benchmarkArguments += "--backend=$CompositionBackend" }
[ordered]@{
    ffmpeg = $ffmpeg
    ffmpegVersion = $ffmpegVersion[0]
    ffmpegSha256 = (Get-FileHash -LiteralPath $ffmpeg -Algorithm SHA256).Hash
    arguments = $fixtureArguments
    video = $fixture
    width = 1920
    height = 1080
    framesPerSecond = 30
    frameCount = 360
    bytes = (Get-Item -LiteralPath $fixture).Length
    sha256 = (Get-FileHash -LiteralPath $fixture -Algorithm SHA256).Hash
    executable = $Executable
    benchmarkArguments = $benchmarkArguments
} | ConvertTo-Json | Set-Content -LiteralPath $fixtureManifest -Encoding utf8

$start = [Diagnostics.ProcessStartInfo]::new($Executable)
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
$start.WorkingDirectory = $run
$start.Environment['VIDEOMIXER_FFMPEG'] = $ffmpeg
$start.Environment['USERPROFILE'] = $profile
$start.Environment['LOCALAPPDATA'] = $localData
$start.Environment['APPDATA'] = Join-Path $profile 'AppData/Roaming'
foreach ($argument in $benchmarkArguments) { $start.ArgumentList.Add($argument) }
$expectedLayers = if ($EightLayersOnly) { @(8) } else { @(1,4,8) }
Write-Output "Measuring $($expectedLayers -join ', ') video layers with two outputs. Results: $run"
$process = [Diagnostics.Process]::Start($start)
try {
    # Each case also has bounded context, decoder startup, render probe and transition phases.
    $timeoutMilliseconds = (20 + $expectedLayers.Count * ($SampleSeconds + 70)) * 1000
    if (!$process.WaitForExit($timeoutMilliseconds)) {
        throw "Performance benchmark timed out. Run directory: $run"
    }
    if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $report -PathType Leaf)) {
        throw "Performance benchmark exited with code $($process.ExitCode). Report path: $report"
    }
} finally {
    if (!$process.HasExited) {
        $process.Kill($true)
        [void]$process.WaitForExit(5000)
    }
    $process.Dispose()
}

$result = Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
if ($result.passed -ne $true -or ($result.cases.videoLayers -join ',') -ne ($expectedLayers -join ',') -or
    ($result.cases | Where-Object { @($_.outputs).Count -ne 2 })) {
    throw "Expected successful $($expectedLayers -join ', ') video-layer cases with two outputs each. Report: $report"
}
if ($NativeDxgiClock -and (!$result.requestedNativeDxgiClock -or $result.dxgiRenderClock -ne 'native')) {
    throw "The native DXGI comparison did not select the native DXGI render clock. Report: $report"
}
if ($LegacyDxgiTexturePacing -and (!$result.requestedLegacyDxgiTexturePacing -or ($result.cases | Where-Object {
    @($_.directDraws | Where-Object { $_.active -and $_.windowCompositor -eq 'dxgi' -and $_.textureTransport -eq 'fence' }).Count -ne 2 -or
    ($_.handoffs.frameScheduling | Where-Object { $_.dxgiTextureReserves -gt 0 })
}))) {
    throw "The legacy texture-pacing comparison requires two direct DXGI fence outputs using the legacy path. Report: $report"
}
if ($result.dxgiRenderClock) { Write-Output "DXGI render clock: $($result.dxgiRenderClock)" }
if ($KeyedTextureOutput -and ($result.cases | Where-Object {
    @($_.directDraws | Where-Object { $_.active -and $_.textureTransport -eq 'keyed' }).Count -ne 2
})) {
    throw "The keyed-mutex comparison requires the keyed direct output texture transport on both outputs. Report: $report"
}
if ($LegacyOutputScheduling -and (!$result.requestedLegacyOutputScheduling -or ($result.cases | Where-Object {
    $_.directDraws | Where-Object { $_.nativeMailboxPublications -gt 0 }
}))) {
    throw "The legacy scheduling comparison must publish images through the dispatcher. Report $report"
}
if ($LegacyFenceHandoff -and (!$result.requestedLegacyFenceHandoff -or ($result.cases | Where-Object {
    $_.handoffs.frameScheduling | Where-Object {
        $_.fenceHandoffEvents.renderObservations -gt 0 -or $_.fenceHandoffEvents.readyByPoll -gt 0 -or
        $_.fenceHandoffEvents.drawWakes -gt 0
    }
}))) {
    throw "The legacy fence comparison entered the optimized fence handoff. Report $report"
}
if ($LegacyAvaloniaRender -and (!$result.requestedLegacyAvaloniaRender -or ($result.cases | Where-Object {
    ($_.handoffs.frameScheduling | Where-Object { $_.renderLookAheads -gt 0 })
}))) {
    throw "The legacy Avalonia comparison entered the render look-ahead path. Report: $report"
}
if ($LegacyDxgiPacing -and (!$result.requestedLegacyDxgiPacing -or ($result.cases | Where-Object {
    $_.handoffs.frameScheduling | Where-Object { $_.dxgiCoalescedFrames -gt 0 -or $_.dxgiPeerSkips -gt 0 }
}))) {
    throw "The legacy DXGI comparison entered coordinated production. Report: $report"
}
$rows = foreach ($case in $result.cases) {
    foreach ($output in $case.outputs) {
        [pscustomobject]@{
            Layers = $case.videoLayers
            Output = $output.name
            'Callbacks/s' = [Math]::Round($output.renderCallbacksPerSecond, 1)
            'CPU p95 ms' = [Math]::Round($output.callbackP95Milliseconds, 2)
            'CPU p99 ms' = [Math]::Round($output.callbackP99Milliseconds, 2)
            'Interval p99 ms' = [Math]::Round($output.intervalP99Milliseconds, 2)
            'Within 17 ms %' = if ($null -ne $output.intervalsWithin17MillisecondsPercent) {
                [Math]::Round($output.intervalsWithin17MillisecondsPercent, 1)
            } else { '—' }
            'First all ms' = [Math]::Round($output.firstAllLayersMilliseconds, 1)
            'Version gaps' = $output.sourceVersionGaps
            'Repeat samples' = $output.repeatedSourceSamples
        }
    }
}
$rows | Format-Table -AutoSize
if ($ProgramPreview) {
    foreach ($case in $result.cases) {
        Write-Output ("Program preview ({0}, {1} layers): {2:N2} callbacks/s, {3} native video uploads" -f
            $result.programPreview, $case.videoLayers, $case.programPreviewFramesPerSecond, $case.programPreviewNativeUploads)
    }
}
if ($null -ne $result.cases[0].outputs[0].cadence) {
    $cadence = foreach ($case in $result.cases) {
        foreach ($output in $case.outputs) {
            [pscustomobject]@{
                Layers = $case.videoLayers
                Output = $output.name
                'Interval p95 ms' = Format-OptionalMetric $output.cadence.intervalP95Milliseconds
                'Max interval ms' = Format-OptionalMetric $output.cadence.longestIntervalMilliseconds
                'Gaps over 25 ms' = $output.cadence.intervalsOver25Milliseconds
                'Deferred sources' = $output.cadence.deferredSourceSamples
                'Version gaps' = $output.sourceVersionGaps
            }
        }
    }
    $cadence | Format-Table -AutoSize
}
if ($LegacyGlSubmission -and (!$result.requestedLegacyGlSubmission -or ($result.cases | Where-Object {
    $_.canvasDirectRenders -gt 0 -or $_.textureSharing.sharedOutputFenceSignals -gt 0 -or
    ($_.directDraws | Where-Object { $_.batchedVideoDraws -gt 0 -or $_.batchedVideoProgramWarmed })
}))) {
    throw "The legacy GL comparison entered the optimized GL path. Report: $report"
}
if ($TraceHandoffs -and $null -ne $result.cases[0].handoffs) {
    foreach ($case in $result.cases) {
        $clock = $case.handoffs.avaloniaTiming.dwmClock
        if ($clock.lastUnsignaledStatus -eq 0xC01E0006u) {
            Write-Warning "The Windows compositor clock reported an occluded display with $($case.videoLayers) video layers. Verify the display state before comparing cadence."
        }
    }
    Write-Output "Output handoff scheduling: $($result.handoffScheduling)"
    if ($CompositionBackend) { Write-Output "Requested composition backend: $CompositionBackend" }
    if ($RegisteredFenceWait) { Write-Output 'Requested GPU fence waiter: registered ThreadPool wait' }
    if ($result.requestedCommitOutput) { Write-Output 'Requested direct output: staged through the Avalonia commit' }
    if ($result.requestedAnimationOnlyOutput) { Write-Output 'Requested direct output: animation-only mailbox sampling and early producer wake' }
    if ($result.requestedNativeAnimationClock) { Write-Output 'Requested Avalonia clock: continuously armed baseline' }
    if ($result.requestedKeyedTextureOutput) { Write-Output 'Requested direct output texture transport: DXGI keyed mutex' }
    if ($result.requestedLegacyOutputScheduling) { Write-Output 'Requested direct output scheduling: legacy dispatcher and mailbox' }
    if ($result.requestedLegacyGlSubmission) { Write-Output 'Requested GL submission: legacy draw and fence sequence' }
    if ($result.requestedLegacyFenceHandoff) { Write-Output 'Requested fence handoff: legacy waiter and animation behavior' }
    if ($result.requestedLegacyAvaloniaRender) { Write-Output 'Requested Avalonia renderer: legacy draw and scheduling' }
    if ($result.requestedLegacyDxgiPacing) { Write-Output 'Requested DXGI pacing: independent successor submissions' }
    if ($result.requestedLegacyDxgiTexturePacing) { Write-Output 'Requested DXGI texture pacing: legacy path' }
    $publications = foreach ($case in $result.cases) {
        $phase = $case.handoffs.publications
        if ($null -eq $phase -or ($phase.batches -eq 0 -and !$phase.observedDirectFrames)) { continue }
        [pscustomobject]@{
            Layers = $case.videoLayers
            'Fence wakeups' = ($case.readyHandoffs | Measure-Object -Property gpuWakeups -Sum).Sum
            'Fence recoveries' = ($case.readyHandoffs | Where-Object { $null -ne $_.fenceRecoveries } | Measure-Object -Property fenceRecoveries -Sum).Sum
            'Image batches' = $phase.batches
            'Publication → commit p95 ms' = Format-OptionalMetric $phase.publicationToCommitP95Milliseconds
            'Commit → processed p95 ms' = Format-OptionalMetric $phase.commitToProcessedP95Milliseconds
            'Commit → processed max ms' = Format-OptionalMetric $phase.commitToProcessedMaximumMilliseconds
            'Snapshot jobs' = $phase.snapshotJobs
            'Processed → snapshot p95 ms' = Format-OptionalMetric $phase.processedToSnapshotP95Milliseconds
            'Publication → direct draw p95 ms' = Format-OptionalMetric $phase.directPublicationToDrawP95Milliseconds
        }
    }
    $publications | Format-Table -AutoSize
    $frameSchedules = foreach ($case in $result.cases) {
        foreach ($output in $case.handoffs.frameScheduling) {
            foreach ($phase in $output.phases) {
                [pscustomobject]@{
                    Layers = $case.videoLayers
                    Output = $output.output
                    'Observed phase' = "$($phase.from) → $($phase.to)"
                    Samples = $phase.samples
                    'p95 ms' = Format-OptionalMetric $phase.p95Milliseconds
                    'Max ms' = Format-OptionalMetric $phase.maximumMilliseconds
                }
            }
        }
    }
    $frameSchedules | Format-Table -AutoSize
    $clockCadence = foreach ($case in $result.cases) {
        foreach ($cadence in $case.handoffs.avaloniaTiming.cadence) {
            [pscustomobject]@{
                Layers = $case.videoLayers
                'Avalonia clock' = $cadence.phase
                Ticks = $cadence.ticks
                'Interval p95 ms' = Format-OptionalMetric $cadence.intervalP95Milliseconds
                'Max interval ms' = Format-OptionalMetric $cadence.maximumIntervalMilliseconds
                'Gaps over 25 ms' = $cadence.intervalsOver25Milliseconds
            }
        }
    }
    $clockCadence | Format-Table -AutoSize
    $avaloniaPasses = foreach ($case in $result.cases) {
        foreach ($phase in $case.handoffs.avaloniaTiming.phases) {
            [pscustomobject]@{
                Layers = $case.videoLayers
                'Avalonia phase' = $phase.phase
                Samples = $phase.count
                'p95 ms' = Format-OptionalMetric $phase.p95Milliseconds
                'Max ms' = Format-OptionalMetric $phase.maximumMilliseconds
            }
        }
    }
    $avaloniaPasses | Format-Table -AutoSize
    $targetPasses = foreach ($case in $result.cases) {
        foreach ($target in $case.handoffs.avaloniaTiming.targets) {
            if ($target.renderPasses -eq 0) { continue }
            [pscustomobject]@{
                Layers = $case.videoLayers
                'Matched render target' = $target.output
                Passes = $target.renderPasses
                'CPU p95 ms' = Format-OptionalMetric $target.p95Milliseconds
                'CPU max ms' = Format-OptionalMetric $target.maximumMilliseconds
                'Pre-render samples' = $target.preRenderSamples
                'Pre-render p95 ms' = Format-OptionalMetric $target.preRenderP95Milliseconds
                'Pre-render max ms' = Format-OptionalMetric $target.preRenderMaximumMilliseconds
            }
        }
    }
    $targetPasses | Format-Table -AutoSize
    $targetSurfaces = foreach ($case in $result.cases) {
        foreach ($surface in $case.handoffs.avaloniaTiming.targetSurfacePhases) {
            [pscustomobject]@{
                Layers = $case.videoLayers
                Output = $surface.output
                'Native target phase' = $surface.phase
                Samples = $surface.count
                'p95 ms' = Format-OptionalMetric $surface.p95Milliseconds
                'Max ms' = Format-OptionalMetric $surface.maximumMilliseconds
            }
        }
    }
    $targetSurfaces | Format-Table -AutoSize
    $handoffs = foreach ($case in $result.cases) {
        foreach ($output in $case.handoffs.outputs) {
            $gap = $output.largestGaps[0]
            [pscustomobject]@{
                Layers = $case.videoLayers
                Output = $output.output
                'Prior handoff pending' = $output.updatesBeforePreviousHandoff
                'Backpressure waits' = $output.backpressureWaits
                'Max gap ms' = Format-OptionalMetric $gap.intervalMilliseconds
                'Before GL ms' = Format-OptionalMetric $gap.beforeGlMilliseconds
                'Inside GL ms' = Format-OptionalMetric $gap.glCallbackMilliseconds
                'After GL ms' = Format-OptionalMetric $gap.afterGlMilliseconds
                'Batch wait ms' = Format-OptionalMetric $gap.batchWaitMilliseconds
                'Compositor ms' = Format-OptionalMetric $gap.compositorRenderMilliseconds
            }
        }
    }
    $handoffs | Format-Table -AutoSize
    foreach ($case in $result.cases) {
        if ($null -eq $case.handoffs.targetCadence) { continue }
        $targetRows = for ($index = 0; $index -lt $case.handoffs.targetCadence.Count; $index++) {
            $target = $case.handoffs.targetCadence[$index]
            [pscustomobject]@{
                Layers = $case.videoLayers
                Output = $target.output
                'Avalonia draws/s' = [Math]::Round($case.handoffs.targetDrawsPerSecond[$index], 2)
                'Direct draws' = if ($null -ne $case.directDraws) { $case.directDraws[$index].draws }
                'Draw p99 ms' = Format-OptionalMetric $target.intervalP99Milliseconds
                'Max draw gap ms' = Format-OptionalMetric $target.longestIntervalMilliseconds
                'Draw gaps over 25 ms' = $target.intervalsOver25Milliseconds
            }
        }
        $targetRows | Format-Table -AutoSize
    }
    $mailboxes = foreach ($case in $result.cases) {
        for ($index = 0; $index -lt $case.directDraws.Count; $index++) {
            $direct = $case.directDraws[$index]
            if ($null -eq $direct.mailboxOutput) { continue }
            [pscustomobject]@{
                Layers = $case.videoLayers
                Output = $case.outputs[$index].name
                'Mailbox active' = $direct.mailboxOutput
                'Windows compositor' = $direct.windowCompositor
                'Texture transport' = $direct.textureTransport
                'Mailbox publications' = $direct.mailboxPublications
                'Native mailbox publications' = $direct.nativeMailboxPublications
                'Mailbox takes' = $direct.mailboxTakes
                'Late takes' = $direct.lateMailboxTakes
                'Empty ticks' = $direct.mailboxEmptyTicks
                'Animation parks' = $direct.animationParks
                'Animation wakes' = $direct.animationWakes
                'Slot waits' = $direct.slotWaits
            }
        }
    }
    $mailboxes | Format-Table -AutoSize
    $freshDraws = foreach ($case in $result.cases) {
        foreach ($output in $case.handoffs.frameScheduling) {
            foreach ($point in @('Draw issued', 'Target released')) {
                $frames = if ($point -eq 'Draw issued') { $output.newFrames } else { $output.freshTargetReleases }
                if ($null -eq $frames) { continue }
                [pscustomobject]@{
                    Layers = $case.videoLayers
                    Output = $output.output
                    'Timing point' = $point
                    'New frames' = $frames.count
                    'New frames/s' = Format-OptionalMetric $frames.perSecond
                    'New-frame p95 ms' = Format-OptionalMetric $frames.intervalP95Milliseconds
                    'New-frame p99 ms' = Format-OptionalMetric $frames.intervalP99Milliseconds
                    'Max new-frame gap ms' = Format-OptionalMetric $frames.longestIntervalMilliseconds
                    'Gaps over 25 ms' = $frames.intervalsOver25Milliseconds
                    'Gaps over 33.3 ms' = $frames.intervalsOver33Point3Milliseconds
                    'Sample limit reached' = $frames.sampleLimitReached
                }
            }
        }
    }
    $freshDraws | Format-Table -AutoSize
    $fenceEvents = foreach ($case in $result.cases) {
        foreach ($output in $case.handoffs.frameScheduling) {
            if ($null -eq $output.fenceHandoffEvents) { continue }
            [pscustomobject]@{
                Layers = $case.videoLayers
                Output = $output.output
                'Fence observations while rendering' = $output.fenceHandoffEvents.renderObservations
                'Fences ready by polling' = $output.fenceHandoffEvents.readyByPoll
                'Ready-image draw wakeups' = $output.fenceHandoffEvents.drawWakes
                'Render-stall look-aheads' = $output.renderLookAheads
                'DXGI coalesced' = $output.dxgiCoalescedFrames
                'DXGI skipped peers' = $output.dxgiPeerSkips
                'DXGI texture reserves' = $output.dxgiTextureReserves
            }
        }
    }
    $fenceEvents | Format-Table -AutoSize
}
if ($null -ne $result.cases[0].outputs[0].textureUploadCount) {
    $stages = foreach ($case in $result.cases) {
        foreach ($output in $case.outputs) {
            [pscustomobject]@{
                Layers = $case.videoLayers
                Output = $output.name
                Uploads = $output.textureUploadCount
                'Upload MiB/s' = [Math]::Round($output.textureUploadBytes / 1MB / $case.sampleSeconds, 1)
                'Upload CPU p95 ms' = [Math]::Round($output.uploadCpuP95Milliseconds, 2)
                'Upload CPU p99 ms' = Format-OptionalMetric $output.uploadCpuP99Milliseconds
                'Native CPU p95 ms' = Format-OptionalMetric $output.nativeUploadCpuP95Milliseconds
                'Compose CPU p95 ms' = [Math]::Round($output.compositionWithoutUploadCpuP95Milliseconds, 2)
                'Present CPU p95 ms' = [Math]::Round($output.presentationCpuP95Milliseconds, 2)
            }
        }
    }
    $stages | Format-Table -AutoSize
}
if ($null -ne $result.cases[0].transition.commandToFadeStartMilliseconds) {
    $fades = foreach ($case in $result.cases) {
        $transition = $case.transition
        [pscustomobject]@{
            Layers = $case.videoLayers
            'Decoder first ms' = [Math]::Round($transition.incomingDecoderFirstFrameMilliseconds, 1)
            'Command to fade ms' = [Math]::Round($transition.commandToFadeStartMilliseconds, 1)
            'Fade active ms' = [Math]::Round($transition.fadeStartToCompletionMilliseconds, 1)
            'Observation delay ms' = [Math]::Round($transition.completionToObservationMilliseconds, 1)
            'Command to complete ms' = [Math]::Round($transition.commandToCompletionMilliseconds, 1)
            'GL texture pixels visible' = $case.textureVisibility.matchingPixels
        }
    }
    $fades | Format-Table -AutoSize
}
if ($null -ne $result.cases[0].textureSharing) {
    $sharing = foreach ($case in $result.cases) {
        [pscustomobject]@{
            Layers = $case.videoLayers
            'Shared uploads' = $case.textureSharing.sharedUploads
            'Staged uploads' = $case.textureSharing.stagedUploads
            'Direct uploads' = $case.textureSharing.directUploads
            'Cross-context reads' = $case.textureSharing.crossContextReads
            'Fence waits' = $case.textureSharing.fenceWaits
            'Completed dependencies' = $case.textureSharing.completedDependencies
            'Deferred uploads' = $case.textureSharing.deferredUploads
            'Staging busy deferrals' = $case.textureSharing.busyStagingDeferrals
            'Local uploads' = $case.textureSharing.localUploads
            'Fallback reason' = $case.textureSharing.fallbackReason
        }
    }
    $sharing | Format-Table -AutoSize
}
Write-Output "Benchmark report: $report"
Write-Output "Fixture manifest: $fixtureManifest"
