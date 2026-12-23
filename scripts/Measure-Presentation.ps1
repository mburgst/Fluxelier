#requires -Version 7.2
[CmdletBinding()]
param(
    [string]$Executable,
    [string]$BaselineExecutable,
    [string]$Fixture,
    [ValidateRange(1, 3)][int]$PairCount = 1
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (!$Executable) { $Executable = Join-Path $repo 'src/VideoMixer.Desktop/bin/Release/net10.0/Fluxelier.exe' }
$Executable = (Resolve-Path -LiteralPath $Executable).Path
if ($BaselineExecutable) { $BaselineExecutable = (Resolve-Path -LiteralPath $BaselineExecutable).Path }
$ffmpeg = $env:VIDEOMIXER_FFMPEG
if (!$ffmpeg -or !(Test-Path -LiteralPath $ffmpeg -PathType Leaf)) { $ffmpeg = Join-Path $repo 'tools/ffmpeg/bin/ffmpeg.exe' }
if (!(Test-Path -LiteralPath $ffmpeg -PathType Leaf)) {
    $ffmpeg = (Get-Command ffmpeg.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
}
if (!$ffmpeg) { throw 'Configure the repository FFmpeg before measuring.' }
$ffmpeg = (Resolve-Path -LiteralPath $ffmpeg).Path
$ffmpegVersion = @(& $ffmpeg -version)
if ($LASTEXITCODE -ne 0 -or $ffmpegVersion.Count -eq 0) { throw 'FFmpeg version query failed.' }

$run = Join-Path $repo ('artifacts/performance/presentation-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$fixtureArguments = $null
if ($Fixture) {
    $Fixture = (Resolve-Path -LiteralPath $Fixture).Path
} else {
    $Fixture = Join-Path $run 'presentation-1080p30.mp4'
    $fixtureArguments = @(
        '-hide_banner', '-loglevel', 'error', '-nostdin', '-n', '-filter_threads', '1',
        '-f', 'lavfi', '-i', 'testsrc2=size=1920x1080:rate=30', '-map', '0:v:0', '-frames:v', '900',
        '-c:v', 'mpeg4', '-threads:v', '1', '-q:v', '4', '-g', '30', '-bf', '0', '-pix_fmt', 'yuv420p',
        '-an', '-sn', '-dn', '-map_metadata', '-1', '-fflags', '+bitexact', '-flags:v', '+bitexact', $Fixture
    )
    & $ffmpeg @fixtureArguments
    if ($LASTEXITCODE -ne 0) { throw "Fixture generation failed. Run directory: $run" }
}
[ordered]@{
    ffmpegVersion = $ffmpegVersion[0]
    ffmpegSha256 = (Get-FileHash -LiteralPath $ffmpeg -Algorithm SHA256).Hash
    fixture = $Fixture
    fixtureSha256 = (Get-FileHash -LiteralPath $Fixture -Algorithm SHA256).Hash
    arguments = $fixtureArguments
    executable = $Executable
    baselineExecutable = $BaselineExecutable
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $run 'fixture.json') -Encoding utf8

function Measure-FeedRun([string]$App, [string]$Label) {
    $profile = Join-Path $run "$Label-profile"
    $localData = Join-Path $profile 'AppData/Local'
    New-Item -ItemType Directory -Path $localData | Out-Null
    $report = Join-Path $run "$Label.json"
    $start = [Diagnostics.ProcessStartInfo]::new($App)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $start.WorkingDirectory = $run
    $start.Environment['VIDEOMIXER_FFMPEG'] = $ffmpeg
    $start.Environment['USERPROFILE'] = $profile
    $start.Environment['LOCALAPPDATA'] = $localData
    $start.Environment['APPDATA'] = Join-Path $profile 'AppData/Roaming'
    foreach ($argument in @('--presentation-benchmark', $report, $Fixture)) { $start.ArgumentList.Add($argument) }
    Write-Host "Measuring $Label with 1, 4 and 8 feeds. Report: $report"
    $process = [Diagnostics.Process]::Start($start)
    try {
        if (!$process.WaitForExit(300000)) { throw "Presentation benchmark timed out. Report: $report" }
        if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $report -PathType Leaf)) {
            throw "Presentation benchmark exited with code $($process.ExitCode). Report: $report"
        }
    } finally {
        if (!$process.HasExited) {
            $process.Kill($true)
            [void]$process.WaitForExit(5000)
        }
        $process.Dispose()
    }
    $result = Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
    if ($result.passed -ne $true -or ($result.cases.feeds -join ',') -ne '1,4,8') { throw "Incomplete presentation benchmark. Report: $report" }
    foreach ($case in $result.cases) {
        foreach ($cycle in $case.cycles) {
            [pscustomobject]@{
                Run = $Label
                Feeds = $case.feeds
                Transition = $cycle.transition
                'Fade callback ms' = [Math]::Round(($cycle.fade.render.maximumMilliseconds | Measure-Object -Maximum).Maximum, 1)
                'Prep callback ms' = [Math]::Round(($cycle.preload.render.maximumMilliseconds | Measure-Object -Maximum).Maximum, 1)
                'Fade source ms' = [Math]::Round(($cycle.fade.source.maximumMilliseconds | Measure-Object -Maximum).Maximum, 1)
                'Prep source ms' = [Math]::Round(($cycle.preload.source.maximumMilliseconds | Measure-Object -Maximum).Maximum, 1)
                'Ready ms' = [Math]::Round($cycle.preloadMilliseconds, 1)
                'Sync ms' = [Math]::Round($cycle.fadeEndMediaSyncMilliseconds, 2)
                'Scratch sets' = $cycle.showTargetAllocations
            }
        }
    }
}

$rows = if (!$BaselineExecutable) {
    Measure-FeedRun $Executable 'candidate'
} else {
    for ($pair = 1; $pair -le $PairCount; $pair++) {
        if ($pair % 2 -eq 1) {
            Measure-FeedRun $BaselineExecutable "baseline-$pair"
            Measure-FeedRun $Executable "candidate-$pair"
        } else {
            Measure-FeedRun $Executable "candidate-$pair"
            Measure-FeedRun $BaselineExecutable "baseline-$pair"
        }
    }
}
$rows | Export-Csv -LiteralPath (Join-Path $run 'summary.csv') -NoTypeInformation
$rows | Format-Table -AutoSize
Write-Output "Reports: $run"
