param([string]$PythonExecutable = 'python', [string]$NodeExecutable = 'node')
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$toolRoot = Join-Path $taskRoot 'tools/youtube'
$pythonPath = (Get-Command $PythonExecutable -ErrorAction Stop).Source
$nodePath = (Get-Command $NodeExecutable -ErrorAction Stop).Source
& $pythonPath -I -c 'import sys; assert sys.version_info >= (3,11), "Python 3.11 or newer required"'
if ($LASTEXITCODE -ne 0) { throw 'Python 3.11+ is required.' }
$nodeVersion = (& $nodePath --version | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or $nodeVersion -notmatch '^v(\d+)\.' -or [int]$Matches[1] -lt 22) { throw 'Node.js 22+ is required.' }
if (-not (Test-Path -LiteralPath (Join-Path $toolRoot 'Scripts/python.exe'))) {
    & $pythonPath -I -m venv $toolRoot
    if ($LASTEXITCODE -ne 0) { throw 'Could not create isolated YouTube tools environment.' }
}
$runtime = Join-Path $toolRoot 'Scripts/python.exe'
& $runtime -I -m pip --isolated --disable-pip-version-check install --index-url https://pypi.org/simple --only-binary=:all: --no-deps --require-hashes -r (Join-Path $PSScriptRoot 'youtube-requirements.txt')
if ($LASTEXITCODE -ne 0) { throw 'Pinned YouTube tool installation failed.' }
$ytVersion = (& $runtime -I -m yt_dlp --ignore-config --version | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or $ytVersion -ne '2026.10.26') { throw 'Unexpected yt-dlp version.' }
$ejsVersion = (& $runtime -I -c 'import importlib.metadata; print(importlib.metadata.version("yt-dlp-ejs"))' | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or $ejsVersion -ne '0.8.0') { throw 'Unexpected EJS version.' }
@{ ytDlp=$ytVersion; ejs=$ejsVersion; python=$pythonPath; node=$nodePath; nodeVersion=$nodeVersion;
    requirementsSha256=(Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'youtube-requirements.txt')).Hash; installedUtc=[DateTime]::UtcNow.ToString('O') } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $toolRoot 'origin.json')
Write-Output "YouTube tools ready: yt-dlp $ytVersion, EJS $ejsVersion, Node $nodeVersion. No global Python packages changed."
