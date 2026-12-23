#requires -Version 7.2
param([Parameter(Mandatory)][string]$Directory, [switch]$Gpu)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$releaseRoot = [IO.Path]::GetFullPath($Directory)
# Previous local releases remain verifiable after the product rename.
$appName = if (Test-Path -LiteralPath (Join-Path $releaseRoot 'Fluxelier.exe')) { 'Fluxelier' } else { 'VideoMixer' }
$executable = Join-Path $releaseRoot ($appName + '.exe')
$config = Get-Content -LiteralPath (Join-Path $releaseRoot ($appName + '.runtimeconfig.json')) -Raw | ConvertFrom-Json
if ($config.runtimeOptions.framework.name -ne 'Microsoft.NETCore.App' -or $config.runtimeOptions.framework.version -ne '10.0.0' -or $config.runtimeOptions.rollForward -ne 'LatestPatch') {
    throw 'Release must require Microsoft.NETCore.App 10.0.x with patch roll-forward.'
}
$forbidden = @('coreclr.dll','hostfxr.dll','hostpolicy.dll','dotnet.exe','ffmpeg.exe','ffprobe.exe','yt-dlp.exe')
$badFiles = Get-ChildItem -LiteralPath $releaseRoot -File -Recurse | Where-Object { $_.Name -in $forbidden -or $_.Extension -in @('.pdb','.dylib','.so','.lib') }
if ($badFiles) { throw ('Unexpected runtime/tool/debug/platform files: ' + ($badFiles.Name -join ', ')) }
if (-not (Test-Path -LiteralPath $executable)) { throw 'Release executable missing.' }
$fixtureRoot = Join-Path ([IO.Path]::GetTempPath()) ('VideoMixer-release-check-' + [Guid]::NewGuid().ToString('N'))
$runtimeRoot = Join-Path $fixtureRoot 'runtime-only'
$missingRoot = Join-Path $fixtureRoot 'missing-framework'
$emptyRoot = Join-Path $fixtureRoot 'no-dotnet'
$reportRoot = Join-Path $taskRoot 'artifacts'
New-Item -ItemType Directory -Path $fixtureRoot,$runtimeRoot,$missingRoot,$emptyRoot,$reportRoot -Force | Out-Null
$checks = [ordered]@{}
$iconPath = Join-Path $releaseRoot 'artwork/app.ico'
if (Test-Path -LiteralPath $iconPath) {
    Add-Type -AssemblyName System.Drawing
    $actualIcon = [Drawing.Icon]::ExtractAssociatedIcon($executable)
    $expectedIcon = [Drawing.Icon]::new($iconPath,$actualIcon.Width,$actualIcon.Height)
    $actualBitmap = $actualIcon.ToBitmap(); $expectedBitmap = $expectedIcon.ToBitmap()
    try {
        for ($y=0; $y -lt $actualBitmap.Height; $y++) {
            for ($x=0; $x -lt $actualBitmap.Width; $x++) {
                if ($actualBitmap.GetPixel($x,$y).ToArgb() -ne $expectedBitmap.GetPixel($x,$y).ToArgb()) {
                    throw 'Native EXE icon does not match the supplied artwork.'
                }
            }
        }
        $checks['NativeExeIconMatchesArtwork'] = $true
    } finally { $actualBitmap.Dispose(); $expectedBitmap.Dispose(); $actualIcon.Dispose(); $expectedIcon.Dispose() }
}
function Invoke-Release([string[]]$Arguments, [string]$DotnetRoot, [int]$TimeoutMs = 30000, [hashtable]$ExtraEnvironment = @{}, [string]$Binary = $executable) {
    $start = [Diagnostics.ProcessStartInfo]::new($Binary)
    $start.WorkingDirectory = $fixtureRoot
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $start.RedirectStandardError = $true
    $start.RedirectStandardOutput = $true
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    # Only this child process is isolated; never change machine/user/runtime settings.
    foreach ($key in @($start.Environment.Keys)) { if ($key -like 'DOTNET_*' -or $key -like 'COREHOST_*') { $null = $start.Environment.Remove($key) } }
    $start.Environment['DOTNET_ROOT_X64'] = $DotnetRoot
    $start.Environment['DOTNET_ROOT'] = $DotnetRoot
    $start.Environment['DOTNET_DISABLE_GUI_ERRORS'] = '1'
    $start.Environment['PATH'] = "$env:SystemRoot\System32;$env:SystemRoot"
    foreach ($item in $ExtraEnvironment.GetEnumerator()) { $start.Environment[$item.Key] = $item.Value }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutMs)) { $process.Kill($true); $process.WaitForExit(); throw 'Release process timed out.' }
        return [pscustomobject]@{ ExitCode=$process.ExitCode; Output=$stdout.GetAwaiter().GetResult(); Error=$stderr.GetAwaiter().GetResult() }
    } finally { $process.Dispose() }
}
try {
    # Reuse installed runtime files offline in a private fixture that contains NO SDK or Desktop Runtime.
    $installedDotnet = Split-Path (Get-Command dotnet -ErrorAction Stop).Source
    $runtime = Get-ChildItem -LiteralPath (Join-Path $installedDotnet 'shared/Microsoft.NETCore.App') -Directory |
        Where-Object Name -Match '^10\.0\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    $runtimeHost = Get-ChildItem -LiteralPath (Join-Path $installedDotnet 'host/fxr') -Directory |
        Where-Object Name -Match '^10\.0\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (-not $runtime -or -not $runtimeHost) { throw 'Installed x64 .NET 10 runtime/host required for release verification.' }
    foreach ($root in @($runtimeRoot,$missingRoot)) {
        Copy-Item -LiteralPath (Join-Path $installedDotnet 'dotnet.exe') -Destination $root
        New-Item -ItemType Directory -Path (Join-Path $root 'host/fxr') -Force | Out-Null
        Copy-Item -LiteralPath $runtimeHost.FullName -Destination (Join-Path $root 'host/fxr') -Recurse
    }
    New-Item -ItemType Directory -Path (Join-Path $runtimeRoot 'shared/Microsoft.NETCore.App') -Force | Out-Null
    Copy-Item -LiteralPath $runtime.FullName -Destination (Join-Path $runtimeRoot 'shared/Microsoft.NETCore.App') -Recurse
    $infoFile = Join-Path $fixtureRoot 'system-info.json'
    $success = Invoke-Release @('--system-info',$infoFile) $runtimeRoot
    if ($success.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $infoFile)) { throw ('Runtime-only launch failed: ' + $success.Error) }
    $info = Get-Content -LiteralPath $infoFile -Raw | ConvertFrom-Json
    if (-not $info.RuntimeDirectory.StartsWith($runtimeRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or $info.Architecture -ne 'X64') {
        throw 'EXE did not use the isolated x64 runtime.'
    }
    if (Test-Path -LiteralPath (Join-Path $runtimeRoot 'sdk')) { throw 'SDK unexpectedly present in fixture.' }
    $checks['RuntimeOnlyNoSdk'] = $true
    $checks['Version'] = $info.Version
    $checks['Runtime'] = $info.Runtime
    $fileInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($executable)
    if ($fileInfo.ProductName -ne $appName -or $fileInfo.ProductVersion -ne $info.Version) {
        throw 'Native executable product/version metadata is inconsistent.'
    }
    if ($appName -eq 'Fluxelier' -and ($info.Product -ne $appName -or $fileInfo.FileDescription -ne $appName)) {
        throw 'Product branding differs between diagnostics and Windows executable metadata.'
    }
    $checks['Product'] = $fileInfo.ProductName
    $checks['NativeProductMetadataMatches'] = $true
    $dependencyManifest = Get-Content -LiteralPath (Join-Path $releaseRoot ($appName + '.deps.json')) -Raw | ConvertFrom-Json
    $onnxRuntime = $dependencyManifest.libraries.PSObject.Properties.Name -like 'Microsoft.ML.OnnxRuntime/*'
    if ($onnxRuntime -or (Test-Path -LiteralPath (Join-Path $releaseRoot 'HandModels'))) {
        $expectedModels = @{
            'palm_detection_mediapipe_2023feb.onnx' = '78FF51C38496B7FC8B8EBDB6CC8C1ABB02FA6C38427C6848254CDABA57FCCE7C'
            'handpose_estimation_mediapipe_2023feb.onnx' = 'DB0898AE717B76B075D9BF563AF315B29562E11F8DF5027A1EF07B02BEF6D81C'
        }
        foreach ($model in $expectedModels.GetEnumerator()) {
            $modelPath = Join-Path $releaseRoot ('HandModels/' + $model.Key)
            if (!(Test-Path -LiteralPath $modelPath -PathType Leaf) -or (Get-FileHash -LiteralPath $modelPath -Algorithm SHA256).Hash -ne $model.Value) {
                throw "Hand Cutout model missing or corrupt: $($model.Key)"
            }
        }
        foreach ($file in @('onnxruntime.dll','onnxruntime_providers_shared.dll','Microsoft.ML.OnnxRuntime.dll','System.Numerics.Tensors.dll',
            'licenses/OpenCV-Zoo-MediaPipe-palm-detection-LICENSE.txt','licenses/OpenCV-Zoo-MediaPipe-hand-pose-LICENSE.txt',
            'licenses/ONNX-Runtime-1.32.0-LICENSE.txt','licenses/ONNX-Runtime-1.32.0-THIRD-PARTY-NOTICES.txt',
            'licenses/System.Numerics.Tensors-9.0.0-LICENSE.txt','licenses/System.Numerics.Tensors-9.0.0-THIRD-PARTY-NOTICES.txt')) {
            if (!(Test-Path -LiteralPath (Join-Path $releaseRoot $file) -PathType Leaf)) { throw "Hand Cutout payload missing: $file" }
        }
        $checks['HandCutoutModelsAndNoticesVerified'] = $true
    }
    if ([version]$info.Version -ge [version]'0.51.1') {
        $personModel = Join-Path $releaseRoot 'PersonModels/human_segmentation_pphumanseg_2023mar.onnx'
        $personHash = '552D8A984054E59B5D773D24B9B12022B22046CEB2BBC4C9AAEACEB36A9DDF24'
        if (!(Test-Path -LiteralPath $personModel -PathType Leaf) -or (Get-FileHash -LiteralPath $personModel -Algorithm SHA256).Hash -ne $personHash) {
            throw 'PP-HumanSeg model is missing or corrupt.'
        }
        if (!(Test-Path -LiteralPath (Join-Path $releaseRoot 'licenses/OpenCV-Zoo-PP-HumanSeg-LICENSE.txt') -PathType Leaf)) {
            throw 'PP-HumanSeg license is missing.'
        }
        $checks['PersonMatteModelAndLicenseVerified'] = $true
    }
    $hasSpoutAndDepth = [version]$info.Version -ge [version]'0.72.0'
    if ($hasSpoutAndDepth) {
        $pinnedFiles = @{
            'Fluxelier.SpoutDX.dll' = '05C2FD7BA2CC3541D6E04A2ACFB2AFB4E0341973D3BEC252EDA4E1E2B1C0EB81'
            'DepthModels/depth-anything-v2-small-q4.onnx' = '5D55B02762E1907589158AF3E366BD61DDF648155852A07BBF5E3A074639FCF8'
        }
        foreach ($file in $pinnedFiles.GetEnumerator()) {
            $path = Join-Path $releaseRoot $file.Key
            if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $file.Value) {
                throw "Spout or model-depth payload missing or corrupt: $($file.Key)"
            }
        }
        foreach ($notice in @('Spout2-LICENSE.txt','Spout2-NOTICE.txt','SpoutBridge-LLVM-LICENSE.txt','ANGLE-LICENSE.txt',
            'SpoutBridge-COPYING.MinGW-w64.txt','SpoutBridge-COPYING.MinGW-w64-runtime.txt','SpoutBridge-COPYING.winpthreads.txt',
            'Depth-Anything-V2-Small-LICENSE.txt')) {
            if (!(Test-Path -LiteralPath (Join-Path $releaseRoot "licenses/$notice") -PathType Leaf)) {
                throw "Spout or model-depth license missing: $notice"
            }
        }
        $checks['SpoutAndDepthPayloadAndLicensesVerified'] = $true
    }
    $nodeExecutable = Join-Path $releaseRoot 'Fluxelier.Node.exe'
    if ($hasSpoutAndDepth -and !(Test-Path -LiteralPath $nodeExecutable -PathType Leaf)) { throw 'Fluxelier.Node.exe is missing.' }
    if (Test-Path -LiteralPath $nodeExecutable) {
        $nodeConfig = Get-Content -LiteralPath (Join-Path $releaseRoot 'Fluxelier.Node.runtimeconfig.json') -Raw | ConvertFrom-Json
        if ($nodeConfig.runtimeOptions.framework.name -ne 'Microsoft.NETCore.App' -or $nodeConfig.runtimeOptions.framework.version -ne '10.0.0' -or $nodeConfig.runtimeOptions.rollForward -ne 'LatestPatch') { throw 'Node launcher runtime configuration differs.' }
        $nodeInfoFile = Join-Path $fixtureRoot 'node-system-info.json'
        $nodeSuccess = Invoke-Release @('--system-info',$nodeInfoFile) $runtimeRoot -Binary $nodeExecutable
        if ($nodeSuccess.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $nodeInfoFile)) { throw ('Node runtime-only launch failed: ' + $nodeSuccess.Error) }
        $nodeInfo = Get-Content -LiteralPath $nodeInfoFile -Raw | ConvertFrom-Json
        if ($nodeInfo.Version -ne $info.Version -or -not $nodeInfo.RuntimeDirectory.StartsWith($runtimeRoot + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Node version/runtime mismatch.' }
        $nodeMetadata = [Diagnostics.FileVersionInfo]::GetVersionInfo($nodeExecutable)
        if ($nodeMetadata.ProductName -ne 'Fluxelier' -or $nodeMetadata.ProductVersion -ne $info.Version -or $nodeMetadata.FileDescription -ne 'Fluxelier Node') { throw 'Node executable metadata mismatch.' }
        $nodeIcon = [Drawing.Icon]::ExtractAssociatedIcon($nodeExecutable)
        $nodeBitmap = $nodeIcon.ToBitmap(); $referenceIcon = [Drawing.Icon]::new($iconPath,$nodeIcon.Width,$nodeIcon.Height); $referenceBitmap = $referenceIcon.ToBitmap()
        try {
            for ($y=0; $y -lt $nodeBitmap.Height; $y++) {
                for ($x=0; $x -lt $nodeBitmap.Width; $x++) {
                    if ($nodeBitmap.GetPixel($x,$y).ToArgb() -ne $referenceBitmap.GetPixel($x,$y).ToArgb()) { throw 'Node icon differs from artwork.' }
                }
            }
        } finally { $nodeBitmap.Dispose(); $nodeIcon.Dispose(); $referenceBitmap.Dispose(); $referenceIcon.Dispose() }
        foreach ($fixture in @($missingRoot,$emptyRoot)) {
            $nodeRejectedFile = Join-Path $fixtureRoot 'node-rejected.json'
            $nodeRejected = Invoke-Release @('--system-info',$nodeRejectedFile) $fixture -Binary $nodeExecutable
            if ($nodeRejected.ExitCode -eq 0 -or (Test-Path -LiteralPath $nodeRejectedFile) -or $nodeRejected.Error -notmatch '(?i)install.*\.NET') { throw 'Node launcher did not stop when .NET was missing.' }
        }
        $checks['NodeRuntimeOnlyMissingRuntimeMetadataAndIconVerified'] = $true
    }
    foreach ($fixture in @(@{Name='MissingFramework';Root=$missingRoot},@{Name='MissingDotnet';Root=$emptyRoot})) {
        $rejectedFile = Join-Path $fixtureRoot ($fixture.Name + '.json')
        $rejected = Invoke-Release @('--system-info',$rejectedFile) $fixture.Root
        if ($rejected.ExitCode -eq 0 -or (Test-Path -LiteralPath $rejectedFile) -or $rejected.Error -notmatch '(?i)install.*\.NET') {
            throw ($fixture.Name + ' did not stop with a .NET installation message: ' + $rejected.Error)
        }
        $checks[$fixture.Name] = [ordered]@{ ExitCode=$rejected.ExitCode; Message=$rejected.Error.Trim() }
    }
    $checks['NoBundledRuntimeSdkToolsOrSymbols'] = $true
    if ($Gpu) {
        $ffmpeg = Join-Path $taskRoot 'tools/ffmpeg/bin/ffmpeg.exe'
        if (-not (Test-Path -LiteralPath $ffmpeg)) { throw 'GPU release check needs explicitly installed local FFmpeg.' }
        $gpuRoot = Join-Path $reportRoot 'release-gpu'
        New-Item -ItemType Directory -Path $gpuRoot -Force | Out-Null
        & $ffmpeg -hide_banner -loglevel error -f lavfi -i 'testsrc2=size=640x360:rate=30' -t 3 -an -c:v mpeg4 -q:v 3 -y (Join-Path $gpuRoot 'demo-video.mp4')
        if ($LASTEXITCODE -ne 0) { throw 'Release video fixture failed.' }
        & $ffmpeg -hide_banner -loglevel error -f lavfi -i 'color=c=0x77E7BB:s=320x180' -frames:v 1 -y (Join-Path $gpuRoot 'demo-image.png')
        if ($LASTEXITCODE -ne 0) { throw 'Release image fixture failed.' }
        & $ffmpeg -hide_banner -loglevel error -f lavfi -i 'testsrc=size=160x90:rate=10' -t 1 -y (Join-Path $gpuRoot 'demo-animation.gif')
        if ($LASTEXITCODE -ne 0) { throw 'Release GIF fixture failed.' }
        $gpuReport = Join-Path $gpuRoot 'gpu-smoke.json'
        $gpuBinary = if (Test-Path -LiteralPath $nodeExecutable) { $nodeExecutable } else { $executable }
        $gpuEnvironment = @{
            VIDEOMIXER_FFMPEG=$ffmpeg; VIDEOMIXER_FFPROBE=(Join-Path $taskRoot 'tools/ffmpeg/bin/ffprobe.exe')
        }
        # A cold published copy on an isolated runtime can take several minutes.
        $gpuResult = Invoke-Release @('--smoke-test',$gpuReport) $runtimeRoot 300000 $gpuEnvironment -Binary $gpuBinary
        if ($gpuResult.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $gpuReport)) { throw "Published EXE GPU check failed. See $gpuReport" }
        $gpuData = Get-Content -LiteralPath $gpuReport -Raw | ConvertFrom-Json
        if (-not $gpuData.passed) { throw "Published EXE GPU check failed. See $gpuReport" }
        $checks['PublishedExeGpuRuntimeOnly'] = $true
        $checks['GpuExecutable'] = [IO.Path]::GetFileName($gpuBinary)
        $checks['GpuReportEntries'] = @($gpuData.checks.PSObject.Properties).Count
        if ([Environment]::OSVersion.Version.Build -ge 22000 -and
            (Test-Path -LiteralPath (Join-Path $releaseRoot 'Fluxelier.VirtualCamera.dll') -PathType Leaf)) {
            $cameraReport = Join-Path $gpuRoot 'virtual-camera.json'
            $cameraResult = Invoke-Release @('--smoke-test',$cameraReport,'virtual-camera') $runtimeRoot 60000 $gpuEnvironment
            if ($cameraResult.ExitCode -ne 0 -or !(Test-Path -LiteralPath $cameraReport) -or
                !(Get-Content -LiteralPath $cameraReport -Raw | ConvertFrom-Json).passed) {
                throw "Published Desktop virtual camera check failed. See $cameraReport"
            }
            $checks['PublishedDesktopVirtualCamera'] = $true
        }
        if ($hasSpoutAndDepth) {
            $cueRoot = Join-Path $gpuRoot 'compact-live'
            New-Item -ItemType Directory -Path $cueRoot -Force | Out-Null
            $cueReport = Join-Path $cueRoot 'live-cues.json'
            $cueResult = Invoke-Release @('--smoke-test',$cueReport,'live-cues') $runtimeRoot 120000 $gpuEnvironment
            if ($cueResult.ExitCode -ne 0 -or !(Test-Path -LiteralPath $cueReport)) {
                throw "Published Desktop compact cue check failed. See $cueReport"
            }
            $cueData = Get-Content -LiteralPath $cueReport -Raw | ConvertFrom-Json
            if (!$cueData.passed -or $cueData.checks.'Main window lays out at 1100 by 720' -ne $true -or
                $cueData.checks.'Program, Now, Next, readiness, four touch-sized actions and one-shot speed fit at 1100 by 720' -ne $true -or
                $cueData.checks.'Collapsed inspector and compact tiles keep Program, cues and the beat buttons visible at 1100 by 720' -ne $true) {
                throw "Published Desktop compact cue check failed. See $cueReport"
            }
            $checks['PublishedDesktopProgramAndCuesAt1100x720'] = $true
            $checks['CompactCueReportEntries'] = @($cueData.checks.PSObject.Properties).Count
        }
    }
    [ordered]@{ Passed=$true; Executable=$executable; Checks=$checks } | ConvertTo-Json -Depth 8 |
        Set-Content -LiteralPath (Join-Path $reportRoot 'release-verification.json') -Encoding utf8
    Write-Output 'Release checks passed: isolated runtime without SDK, missing runtime rejected, package contents verified.'
} finally {
    $resolvedFixture = [IO.Path]::GetFullPath($fixtureRoot)
    $expectedParent = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath()))
    if ([IO.Path]::GetDirectoryName($resolvedFixture) -ne $expectedParent -or [IO.Path]::GetFileName($resolvedFixture) -notlike 'VideoMixer-release-check-*') {
        throw 'Unsafe release fixture cleanup path.'
    }
    Remove-Item -LiteralPath $resolvedFixture -Recurse -Force
}
