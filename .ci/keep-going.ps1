# Only for work branches: turns every failed group of the complete suite into an entry of the report instead of the end of the run.
$path = 'src/Fluxelier.Desktop/Diagnostics/SmokeTests/SmokeTest.cs'
$text = Get-Content $path -Raw
$start = $text.IndexOf('await Task.Delay(1500);')
$head = $text.Substring(0, $start)
$tail = $text.Substring($start)
$tail = [regex]::Replace($tail, '(?m)^(\s+)await (Verify\w+)\((.*)\);\s*?$',
  '$1try { AppLog.Write("GROUP $2"); await $2($3); } catch (Exception failure) { checks["FAILED $2 #" + checks.Count] = failure.ToString(); _engine.SetPerformanceLocked(false); _engine.StopAll(); foreach (var open in OwnedWindows.ToArray()) open.Close(); if (_outputSurface is null) OpenOutput(); }')
$head = $head.Replace('if (!condition) throw new InvalidOperationException("GPU smoke test failed: " + name);', 'if (!condition) { checks["FAILED suite · " + name] = data ?? false; return; }')
Set-Content $path ($head + $tail)
(Get-Content scripts/Verify.ps1 -Raw).Replace('WaitForExit(900000)', 'WaitForExit(1700000)') | Set-Content scripts/Verify.ps1
