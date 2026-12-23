#requires -Version 7.2
param([Parameter(Mandatory)][string]$Compiler)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$compilerPath = (Resolve-Path -LiteralPath $Compiler).Path
$source = Join-Path $projectRoot 'native/VirtualCamera'
$output = Join-Path $projectRoot 'src/VideoMixer.Desktop/VirtualCameraNative/Fluxelier.VirtualCamera.dll'
New-Item -ItemType Directory -Force (Split-Path $output -Parent) | Out-Null
$inputs = 'Camera.cpp', 'MediaSource.cpp', 'ProgramFrames.cpp', 'Camera.def' | ForEach-Object { Join-Path $source $_ }
& $compilerPath -std=c++20 -O2 -Wall -Wextra -Werror -DWINVER=0x0A00 -D_WIN32_WINNT=0x0A00 -DNOMINMAX `
    -ffunction-sections -fdata-sections -shared -static '-Wl,--no-insert-timestamp' '-Wl,--gc-sections' `
    @inputs -o $output -lmfplat -lmf -lmfreadwrite -lmfuuid -lksuser -luuid -lole32 -ladvapi32
if ($LASTEXITCODE -ne 0) { throw "Virtual camera build failed with exit code $LASTEXITCODE." }
Get-FileHash -LiteralPath $output -Algorithm SHA256
