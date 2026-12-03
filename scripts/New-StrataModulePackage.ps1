#!/usr/bin/env pwsh
# Packs the built Strata.PowerShell module folder into the .nupkg the PowerShell Gallery would serve,
# with the same command that publishes it (Publish-PSResource), aimed at a local file repository.
# Publish-PSResource checks the manifest the way the Gallery does, so a manifest the Gallery would
# refuse fails here, on every CI run, not at release time. publish.yml pushes this exact file.
#
#   pwsh -NoProfile -File scripts/New-StrataModulePackage.ps1 -ModulePath module/Strata.PowerShell -OutputPath nupkg
#
# Writes the .nupkg path to the pipeline.

param(
    # The module folder (named Strata.PowerShell, holding Strata.PowerShell.psd1).
    [Parameter(Mandatory)][string]$ModulePath,
    # Directory that receives Strata.PowerShell.<version>.nupkg (created if missing).
    [Parameter(Mandatory)][string]$OutputPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$module = (Resolve-Path -LiteralPath $ModulePath).ProviderPath
if ((Split-Path -Leaf $module) -ne 'Strata.PowerShell') {
    throw "The module folder must be named Strata.PowerShell (got $module)."
}
New-Item -ItemType Directory -Force -Path $OutputPath | Out-Null
$out = (Resolve-Path -LiteralPath $OutputPath).ProviderPath

$repository = "StrataLocal$PID"
Register-PSResourceRepository -Name $repository -Uri $out -Trusted
try {
    Publish-PSResource -Path $module -Repository $repository
}
finally {
    Unregister-PSResourceRepository -Name $repository
}

$package = @(Get-ChildItem -LiteralPath $out -Filter 'Strata.PowerShell.*.nupkg')
if ($package.Count -ne 1) {
    throw "Expected one Strata.PowerShell .nupkg in $out, found $($package.Count)."
}
Write-Host "Packed $($package[0].Name)"
$package[0].FullName
