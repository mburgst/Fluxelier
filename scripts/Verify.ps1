# -Gpu adds the GPU and UI suite. -GpuOnly runs it alone against an existing Release build.
param([switch]$Gpu, [switch]$GpuOnly)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
Push-Location $taskRoot
try {
    if (-not $GpuOnly) {
        dotnet restore Fluxelier.slnx --locked-mode
        if ($LASTEXITCODE -ne 0) { throw 'Package restore failed.' }
        dotnet build Fluxelier.slnx -c Release --no-restore
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
        if (-not (Test-Path -LiteralPath 'tools/ffmpeg/bin/ffmpeg.exe')) { & ./scripts/Install-Ffmpeg.ps1 }
        dotnet test tests/Fluxelier.Tests/Fluxelier.Tests.csproj -c Release --no-build
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }
    if ($Gpu -or $GpuOnly) {
        New-Item -ItemType Directory -Path artifacts -Force | Out-Null
        & ./tools/ffmpeg/bin/ffmpeg.exe -hide_banner -loglevel error -f lavfi -i 'testsrc2=size=640x360:rate=30' -t 3 -an -c:v mpeg4 -q:v 3 -y artifacts/demo-video.mp4
        if ($LASTEXITCODE -ne 0) { throw 'Video fixture failed.' }
        & ./tools/ffmpeg/bin/ffmpeg.exe -hide_banner -loglevel error -f lavfi -i 'color=c=0x77E7BB:s=320x180' -frames:v 1 -y artifacts/demo-image.png
        if ($LASTEXITCODE -ne 0) { throw 'Image fixture failed.' }
        & ./tools/ffmpeg/bin/ffmpeg.exe -hide_banner -loglevel error -f lavfi -i 'testsrc=size=160x90:rate=10' -t 1 -y artifacts/demo-animation.gif
        if ($LASTEXITCODE -ne 0) { throw 'GIF fixture failed.' }
        $report = Join-Path $taskRoot 'artifacts/gpu-smoke.json'
        Remove-Item -LiteralPath $report -ErrorAction SilentlyContinue
        $exe = Join-Path $taskRoot 'src/Fluxelier.Desktop/bin/Release/net10.0/Fluxelier.exe'
        $smokeProcess = Start-Process -FilePath $exe -ArgumentList "--smoke-test `"$report`"" -WindowStyle Hidden -PassThru
        # Keep the same bounded budget as the published-runtime suite. Software rendering needs more than six minutes.
        if (-not $smokeProcess.WaitForExit(900000)) { $smokeProcess.Kill($true); throw 'GPU smoke test timed out.' }
        $result = if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report -Raw | ConvertFrom-Json }
        if ($smokeProcess.ExitCode -ne 0 -or -not $result.passed) { throw "GPU smoke test failed. $($result.error) See $report" }
        Write-Output "GPU smoke test passed with $(@($result.checks.PSObject.Properties).Count) checks. Report: $report"
    }
} finally { Pop-Location }
