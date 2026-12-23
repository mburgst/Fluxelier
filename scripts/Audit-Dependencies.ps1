$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$inventory = Join-Path $taskRoot 'docs/dependencies.csv'
$packageRoot = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget/packages' }
$json = dotnet list (Join-Path $taskRoot 'VideoMixer.slnx') package --include-transitive --format json
if ($LASTEXITCODE -ne 0) { throw 'Dependency discovery failed.' }
$projects = ($json | Out-String | ConvertFrom-Json).projects
$packages = foreach ($project in $projects) { foreach ($framework in $project.frameworks) { @($framework.topLevelPackages) + @($framework.transitivePackages) } }
$rows = foreach ($package in ($packages | Where-Object { $_ } | Sort-Object id -Unique)) {
    $id = $package.id.ToLowerInvariant()
    $specPath = Join-Path $packageRoot "$id/$($package.resolvedVersion)/$id.nuspec"
    [xml]$spec = Get-Content -LiteralPath $specPath -Raw
    $declared = $spec.package.metadata.license.InnerText
    $kind = $spec.package.metadata.license.type
    if ($kind -eq 'file') {
        $licenseFile = Join-Path (Split-Path $specPath) $declared
        $licenseText = Get-Content -LiteralPath $licenseFile -Raw
        if ($licenseText -match 'MIT License') { $declared = 'MIT (package file)' }
        elseif ($package.id -eq 'Avalonia.Angle.Windows.Natives' -and $licenseText -match 'Redistribution and use in source and binary forms') { $declared = 'BSD-3-Clause (ANGLE package file)' }
        else { $declared = 'REVIEW FILE: ' + $licenseFile }
    }
    if ([string]::IsNullOrEmpty($declared) -and $package.id -eq 'xunit.abstractions') { $declared = 'Apache-2.0 (upstream licenseUrl)' }
    [pscustomobject]@{ Package=$package.id; Version=$package.resolvedVersion; License=$declared; LicenseUrl=$spec.package.metadata.licenseUrl; Source=$spec.package.metadata.repository.url }
}
$rows | Export-Csv -LiteralPath $inventory -NoTypeInformation -Encoding utf8
Write-Output "Wrote $inventory. Native third-party notices require separate review; see THIRD_PARTY_NOTICES.md."
