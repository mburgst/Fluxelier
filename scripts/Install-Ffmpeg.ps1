# Without -AssetName the newest stable LGPL branch is used. BtbN removes older branches from its latest release.
param([string]$AssetName)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$toolRoot = Join-Path $taskRoot 'tools/ffmpeg'
if (Test-Path -LiteralPath (Join-Path $toolRoot 'bin/ffmpeg.exe')) { Write-Output 'Local FFmpeg already installed.'; exit 0 }
# Anonymous API calls share a low rate limit per address. CI passes its own token.
$headers = if ($env:GH_TOKEN) { @{ Authorization = "Bearer $env:GH_TOKEN" } } else { @{} }
$release = Invoke-RestMethod 'https://api.github.com/repos/BtbN/FFmpeg-Builds/releases/latest' -Headers $headers
if (-not $AssetName) {
    $stable = '^ffmpeg-n(\d+\.\d+)-latest-win64-lgpl-\1\.zip$'
    $AssetName = $release.assets.name | Where-Object { $_ -match $stable } |
        Sort-Object { [version]($_ -replace $stable,'$1') } -Descending | Select-Object -First 1
    if (-not $AssetName) { throw 'No stable Windows LGPL build found. Pass -AssetName explicitly.' }
}
if ($AssetName -notmatch '^ffmpeg-.+-win64-lgpl[^/\\]*\.zip$') { throw 'Only Windows LGPL assets are accepted.' }
$asset = $release.assets | Where-Object name -eq $AssetName
if (-not $asset) { throw "Asset not found: $AssetName" }
$checksumAsset = $release.assets | Where-Object name -eq 'checksums.sha256'
$checksums = (Invoke-WebRequest $checksumAsset.browser_download_url).Content
if ($checksums -is [byte[]]) { $checksums = [Text.Encoding]::UTF8.GetString($checksums) }
$line = ($checksums -split "`n") | Where-Object { $_ -match ([regex]::Escape($AssetName) + '$') } | Select-Object -First 1
if (-not $line) { throw 'No checksum for requested asset.' }
$expectedHash = ($line -split '\s+')[0]
$staging = Join-Path $taskRoot ('artifacts/ffmpeg-setup-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging -Force | Out-Null
$archive = Join-Path $staging $AssetName
Invoke-WebRequest $asset.browser_download_url -OutFile $archive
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
@{ url=$asset.browser_download_url; sha256=$expectedHash; releaseId=$release.id; published=$release.published_at; installedUtc=[DateTime]::UtcNow.ToString('O') } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $toolRoot 'origin.json')
Write-Output "Installed verified LGPL FFmpeg at $toolRoot. Development use; redistribution needs corresponding sources and notices."
