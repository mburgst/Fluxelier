#requires -Version 7.2
param([switch]$Gpu)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
[xml]$props = Get-Content -LiteralPath (Join-Path $taskRoot 'Directory.Build.props') -Raw
$releaseVersion = [string]$props.Project.PropertyGroup.Version
if ($releaseVersion -notmatch '^\d+\.\d+\.\d+$') { throw 'Set a three-part release Version in Directory.Build.props.' }
$releaseProduct = [string]$props.Project.PropertyGroup.Product
if ($releaseProduct -notmatch '^[A-Za-z][A-Za-z0-9]*$') { throw 'Product must be a simple filename-safe name.' }
$releaseName = "$releaseProduct-$releaseVersion-win-x64"
$releasesRoot = Join-Path $taskRoot 'artifacts/releases'
$destination = Join-Path $releasesRoot $releaseName
$zipDestination = $destination + '.zip'
if ((Test-Path -LiteralPath $destination) -or (Test-Path -LiteralPath $zipDestination)) {
    throw "Release $releaseVersion already exists. Keep it intact and increment Version for a new build."
}
& (Join-Path $PSScriptRoot 'Verify.ps1')
$stageId = '.staging-' + [Guid]::NewGuid().ToString('N')
$stageRoot = Join-Path $releasesRoot $stageId
$publishRoot = Join-Path $stageRoot $releaseName
New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null
try {
    dotnet publish (Join-Path $taskRoot 'src/Fluxelier.Desktop/Fluxelier.Desktop.csproj') --no-restore -p:PublishProfile=Windows-x64 -o $publishRoot
    if ($LASTEXITCODE -ne 0) { throw 'Release publish failed.' }
    if (!(Test-Path -LiteralPath (Join-Path $publishRoot 'Fluxelier.VirtualCamera.dll') -PathType Leaf)) {
        throw 'The bundled virtual camera component is missing. Build it with Build-VirtualCamera.ps1.'
    }
    # The node launcher shares the same managed/native files; only its apphost,
    # assembly and runtime/dependency manifests are additional files.
    dotnet publish (Join-Path $taskRoot 'src/Fluxelier.Node/Fluxelier.Node.csproj') --no-restore -c Release -r win-x64 --self-contained false -p:DebugType=none -p:DebugSymbols=false -o $publishRoot
    if ($LASTEXITCODE -ne 0) { throw 'Node launcher publish failed.' }
    # Dependencies also ship symbols, linker libraries, a macOS MIDI library and a preview build of
    # Windows MIDI Services. MidiService uses WinMM, so that preview component is never loaded.
    # Keep runtime files for this x64 distribution. Development files remain in bin/obj.
    Get-ChildItem -LiteralPath $publishRoot -File -Recurse | Where-Object {
        $_.Extension -in @('.pdb','.dylib','.so','.lib') -or $_.Name -like 'Windows.Devices.Midi2.*'
    } | ForEach-Object { Remove-Item -LiteralPath $_.FullName }
    foreach ($name in @('LICENSE','THIRD_PARTY_NOTICES.md')) { Copy-Item -LiteralPath (Join-Path $taskRoot $name) -Destination $publishRoot }
    Copy-Item -LiteralPath (Join-Path $taskRoot 'licenses') -Destination $publishRoot -Recurse
    Copy-Item -LiteralPath (Join-Path $taskRoot 'docs') -Destination $publishRoot -Recurse
    Copy-Item -LiteralPath (Join-Path $taskRoot 'README.md') -Destination (Join-Path $publishRoot 'PROJECT_README.md')
    Copy-Item -LiteralPath (Join-Path $taskRoot 'docs/RELEASE_README.txt') -Destination (Join-Path $publishRoot 'START_HERE.txt')
    New-Item -ItemType Directory -Path (Join-Path $publishRoot 'artwork') -Force | Out-Null
    foreach ($asset in @('app.ico','app-256.png')) {
        Copy-Item -LiteralPath (Join-Path $taskRoot "src/Fluxelier.Desktop/Assets/Branding/$asset") -Destination (Join-Path $publishRoot 'artwork')
    }
    New-Item -ItemType Directory -Path (Join-Path $publishRoot 'setup') -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Install-Ffmpeg.ps1') -Destination (Join-Path $publishRoot 'setup')
    $assets = Get-Content -LiteralPath (Join-Path $taskRoot 'src/Fluxelier.Desktop/obj/project.assets.json') -Raw | ConvertFrom-Json
    $dependencies = foreach ($entry in $assets.libraries.PSObject.Properties | Where-Object { $_.Value.type -eq 'package' }) {
        [ordered]@{ Package=$entry.Name; Sha512=$entry.Value.sha512 }
    }
    $dependencies | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $publishRoot 'dependencies.json') -Encoding utf8
    & (Join-Path $PSScriptRoot 'Verify-Release.ps1') -Directory $publishRoot -Gpu:$Gpu
    $checks = Get-Content -LiteralPath (Join-Path $taskRoot 'artifacts/release-verification.json') -Raw | ConvertFrom-Json
    if (-not $checks.Passed -or $checks.Checks.Version -ne $releaseVersion -or $checks.Checks.Product -ne $releaseProduct) { throw 'Published product, version or verification result is inconsistent.' }
    # Do not put developer-machine paths from the diagnostics report into the public package.
    $files = @(Get-ChildItem -LiteralPath $publishRoot -File -Recurse | Sort-Object FullName | ForEach-Object {
        [ordered]@{ Path=[IO.Path]::GetRelativePath($publishRoot,$_.FullName).Replace('\','/'); Bytes=$_.Length; Sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
    })
    [ordered]@{
        Product=$releaseProduct; Version=$releaseVersion; RuntimeIdentifier='win-x64'; Executable="$releaseProduct.exe"; NodeExecutable="$releaseProduct.Node.exe"; SelfContained=$false
        Framework='Microsoft.NETCore.App'; MinimumRuntime='10.0.0'; RollForward='LatestPatch'
        SdkUsed=(& dotnet --version | Out-String).Trim(); BuiltUtc=[DateTimeOffset]::UtcNow.ToString('O')
        RuntimeOnlyVerified=$true; MissingRuntimeVerified=$true; GpuVerified=[bool]$Gpu; Files=$files
    } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $publishRoot 'release-manifest.json') -Encoding utf8
    $archive = Join-Path $stageRoot ($releaseName + '.zip')
    [IO.Compression.ZipFile]::CreateFromDirectory($publishRoot, $archive, [IO.Compression.CompressionLevel]::Optimal, $true)
    $archiveHash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
    $hashFile = Join-Path $stageRoot ($releaseName + '.zip.sha256')
    [IO.File]::WriteAllText($hashFile, "$archiveHash  $releaseName.zip`n")
    Move-Item -LiteralPath $publishRoot -Destination $destination
    Move-Item -LiteralPath $archive -Destination $zipDestination
    Move-Item -LiteralPath $hashFile -Destination ($zipDestination + '.sha256')
    Write-Output "Release ready: $destination\$releaseProduct.exe"
    Write-Output "Archive: $zipDestination"
} finally {
    $resolvedStage = [IO.Path]::GetFullPath($stageRoot)
    if ([IO.Path]::GetDirectoryName($resolvedStage) -ne [IO.Path]::GetFullPath($releasesRoot) -or [IO.Path]::GetFileName($resolvedStage) -ne $stageId) {
        throw 'Unsafe release staging cleanup path.'
    }
    if (Test-Path -LiteralPath $resolvedStage) { Remove-Item -LiteralPath $resolvedStage -Recurse -Force }
}
