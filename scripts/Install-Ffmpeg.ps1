# Without -AssetName the newest stable LGPL branch is used. BtbN removes older branches from its latest release.
param([string]$AssetName)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$toolRoot = Join-Path $taskRoot 'tools/ffmpeg'
if (Test-Path -LiteralPath (Join-Path $toolRoot 'bin/ffmpeg.exe')) { Write-Output 'Local FFmpeg already installed.'; exit 0 }
# Use BtbN's named tag. GitHub's latest-release redirect can temporarily point to
# a dated autobuild whose filenames do not match the stable branch manifest.
$source = 'https://github.com/BtbN/FFmpeg-Builds/releases/download/latest'
function Get-Download([string]$Name, [string]$OutFile) {
    for ($attempt = 1; ; $attempt++) {
        try { return Invoke-WebRequest "$source/$Name" -UseBasicParsing -OutFile $OutFile }
        catch { if ($attempt -eq 3) { throw }; Start-Sleep -Seconds (5 * $attempt) }
    }
}
$staging = Join-Path $taskRoot ('artifacts/ffmpeg-setup-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging -Force | Out-Null
$list = Join-Path $staging 'checksums.sha256'
Get-Download 'checksums.sha256' $list
$checksums = @{}
foreach ($line in Get-Content -LiteralPath $list) {
    $hash, $name = $line -split '\s+', 2
    if ($name) { $checksums[$name.TrimStart('*')] = $hash }
}
if (-not $AssetName) {
    $stable = '^ffmpeg-n(\d+\.\d+)-latest-win64-lgpl-\1\.zip$'
    $AssetName = $checksums.Keys | Where-Object { $_ -match $stable } |
        Sort-Object { [version]($_ -replace $stable,'$1') } -Descending | Select-Object -First 1
    if (-not $AssetName) { throw 'No stable Windows LGPL build found. Pass -AssetName explicitly.' }
}
if ($AssetName -notmatch '^ffmpeg-.+-win64-lgpl[^/\\]*\.zip$') { throw 'Only Windows LGPL assets are accepted.' }
$expectedHash = $checksums[$AssetName]
if (-not $expectedHash) { throw "Asset not found: $AssetName" }
$archive = Join-Path $staging $AssetName
Get-Download $AssetName $archive
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expectedHash) { throw 'SHA256 mismatch.' }
Expand-Archive -LiteralPath $archive -DestinationPath $staging
$expanded = Join-Path $staging ([IO.Path]::GetFileNameWithoutExtension($AssetName))
$executable = Join-Path $expanded 'bin/ffmpeg.exe'
$buildInfo = (& $executable -version 2>&1 | Out-String)
$licenseInfo = (& $executable -L 2>&1 | Out-String)
if ($buildInfo -match '--enable-(gpl|nonfree)(\s|$)' -or $licenseInfo -notmatch 'GNU Lesser General Public License') { throw 'Unexpected FFmpeg license configuration.' }
New-Item -ItemType Directory -Path $toolRoot -Force | Out-Null
Copy-Item -Path (Join-Path $expanded '*') -Destination $toolRoot -Recurse
$buildInfo | Set-Content -LiteralPath (Join-Path $toolRoot 'BUILDINFO.txt')
$licenseInfo | Set-Content -LiteralPath (Join-Path $toolRoot 'LICENSE-VERIFIED.txt')
@{ url="$source/$AssetName"; sha256=$expectedHash; installedUtc=[DateTime]::UtcNow.ToString('O') } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $toolRoot 'origin.json')
Write-Output "Installed verified LGPL FFmpeg at $toolRoot. Development use; redistribution needs corresponding sources and notices."
