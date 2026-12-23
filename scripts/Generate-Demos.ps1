param()
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
Push-Location $taskRoot
try {
    dotnet run --project src/VideoMixer.DemoAssets -c Release -- (Join-Path $taskRoot 'samples/demos')
    if ($LASTEXITCODE -ne 0) { throw 'Demo generation failed.' }
    Copy-Item -LiteralPath (Join-Path $taskRoot 'LICENSE') -Destination (Join-Path $taskRoot 'samples/demos/LICENSE.txt') -Force
} finally { Pop-Location }
