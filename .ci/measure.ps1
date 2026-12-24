$ErrorActionPreference = 'Continue'
Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null; Start-Sleep 2
dotnet tool install -g dotnet-trace | Out-Null
dotnet build .ci/profile/profile.csproj -c Release -o "$env:RUNNER_TEMP/profile" -v q 2>&1 | Select-Object -Last 3
$exe = Resolve-Path src/Fluxelier.Desktop/bin/Release/net10.0/Fluxelier.exe
$ff = Resolve-Path tools/ffmpeg/bin/ffmpeg.exe
$env:VIDEOMIXER_FFMPEG = "$ff"
$video = "$env:RUNNER_TEMP/v.mp4"
& $ff -hide_banner -loglevel error -y -f lavfi -i 'testsrc2=size=1920x1080:rate=30' -frames:v 360 -c:v mpeg4 -q:v 4 -g 30 -pix_fmt yuv420p $video
function Trace($name, $arguments, $delay) {
  $env:LOCALAPPDATA = "$env:RUNNER_TEMP/profile-$name"; New-Item -ItemType Directory $env:LOCALAPPDATA -Force | Out-Null
  $p = if ($arguments) { Start-Process $exe -ArgumentList $arguments -PassThru } else { Start-Process $exe -PassThru }
  Start-Sleep $delay
  $cpu = $p.TotalProcessorTime.TotalSeconds
  $trace = "$env:RUNNER_TEMP/$name.nettrace"
  & "$HOME/.dotnet/tools/dotnet-trace" collect -p $p.Id --duration 00:00:20 -o $trace --providers 'Microsoft-Windows-DotNETRuntime:0x1C14FCCBD:5,Microsoft-DotNETCore-SampleProfiler:0:5' 2>&1 | Select-Object -Last 1
  $p.Refresh(); "@@ $name CPU $([Math]::Round(($p.TotalProcessorTime.TotalSeconds - $cpu)/20,2)) Kerne, Private $([int]($p.PrivateMemorySize64/1MB)) MB"
  if (!$p.HasExited) { $p.Kill($true) }
  & "$env:RUNNER_TEMP/profile/profile.exe" $trace 28
}
Trace 'idle' $null 14
Trace 'eight' @('--performance-benchmark', "$env:RUNNER_TEMP/b.json", $video, '40', '--eight-layers', '--preview=adaptive') 16
