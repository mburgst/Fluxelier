param([Parameter(Mandatory=$true)][string]$Url)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$report = Join-Path $taskRoot 'artifacts/youtube-online.json'
dotnet build (Join-Path $taskRoot 'VideoMixer.slnx') -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$executable = Join-Path $taskRoot 'src/VideoMixer.Desktop/bin/Release/net10.0/Fluxelier.exe'
$start = [Diagnostics.ProcessStartInfo]::new($executable)
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.WorkingDirectory = $taskRoot
$start.ArgumentList.Add('--youtube-smoke')
$start.ArgumentList.Add($Url)
$start.ArgumentList.Add($report)
$process = [Diagnostics.Process]::Start($start)
try {
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "YouTube network test failed. See $report" }
    Write-Output "YouTube import and cache reuse passed: $report"
} finally { $process.Dispose() }
