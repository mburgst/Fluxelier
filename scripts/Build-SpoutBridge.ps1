param(
    [Parameter(Mandatory)][string]$Compiler,
    [Parameter(Mandatory)][string]$SdkArchive,
    [Parameter(Mandatory)][string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$spoutCommit = '6b68a5b4fdeca6130b851e5f9366467a844860e5'
$spoutHash = '933AE8753F3FDAAE5E8CF2CAD20783289C0E0BF64D9FC4E1ED01AD91E6FB235D'
if ((Get-FileHash -LiteralPath $SdkArchive -Algorithm SHA256).Hash -ne $spoutHash) {
    throw "Expected the pinned Spout SDK commit $spoutCommit."
}

$compilerPath = (Resolve-Path -LiteralPath $Compiler).Path
$projectRoot = Split-Path $PSScriptRoot -Parent
$buildFolder = Join-Path $projectRoot "artifacts/spout-sdk-$spoutCommit"
$sourceFolder = Join-Path $buildFolder "Spout2-$spoutCommit/SPOUTSDK"
Expand-Archive -LiteralPath $SdkArchive -DestinationPath $buildFolder -Force
$dx = Join-Path $sourceFolder 'SpoutDirectX/SpoutDX'
$common = Join-Path $sourceFolder 'SpoutGL'
$sources = @((Join-Path $projectRoot 'native/SpoutBridge/Bridge.cpp'), (Join-Path $dx 'SpoutDX.cpp'))
$sources += @('SpoutCopy', 'SpoutDirectX', 'SpoutFrameCount', 'SpoutSenderNames', 'SpoutSharedMemory', 'SpoutUtils') |
    ForEach-Object { Join-Path $common "$_.cpp" }

$linkFlags = @('-Wl,--no-insert-timestamp', '-Wl,--gc-sections', '-ld3d11', '-ldxgi', '-lwinmm', '-lole32', '-lshlwapi',
    '-lshell32', '-ladvapi32', '-luser32', '-lgdi32', '-lversion', '-lpsapi', '-luuid', '-lcomctl32')
& $compilerPath -std=c++17 -O2 -mssse3 -ffunction-sections -fdata-sections -shared -static -DSPOUT_BUILD_STATIC -DNOMINMAX -I $dx -I $common @sources -o $OutputPath @linkFlags
if ($LASTEXITCODE -ne 0) { throw "Spout bridge build failed with exit code $LASTEXITCODE." }
Get-FileHash -LiteralPath $OutputPath -Algorithm SHA256
