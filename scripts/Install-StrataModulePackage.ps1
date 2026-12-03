#!/usr/bin/env pwsh
# Installs Strata.PowerShell from a directory holding its .nupkg (see New-StrataModulePackage.ps1)
# the way a user gets it from the Gallery (Save-PSResource), so the smoke test runs on the files a
# user would get, not on the build output.
#
#   pwsh -NoProfile -File scripts/Install-StrataModulePackage.ps1 -PackagePath nupkg -Destination installed
#
# Writes the installed module folder (the one holding Strata.PowerShell.psd1) to the pipeline.

param(
    [Parameter(Mandatory)][string]$PackagePath,
    [Parameter(Mandatory)][string]$Destination
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$source = (Resolve-Path -LiteralPath $PackagePath).ProviderPath
New-Item -ItemType Directory -Force -Path $Destination | Out-Null
$target = (Resolve-Path -LiteralPath $Destination).ProviderPath

$repository = "StrataLocal$PID"
Register-PSResourceRepository -Name $repository -Uri $source -Trusted
try {
    Save-PSResource -Name Strata.PowerShell -Repository $repository -Prerelease -Path $target -TrustRepository
}
finally {
    Unregister-PSResourceRepository -Name $repository
}

$manifest = @(Get-ChildItem -LiteralPath (Join-Path $target 'Strata.PowerShell') -Recurse -Filter 'Strata.PowerShell.psd1')
if ($manifest.Count -ne 1) {
    throw "Expected one installed Strata.PowerShell.psd1 under $target, found $($manifest.Count)."
}
Write-Host "Installed to $($manifest[0].DirectoryName)"
$manifest[0].DirectoryName
