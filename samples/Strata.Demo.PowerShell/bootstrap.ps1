# Shared loader for the Strata PowerShell demos. Dot-source from a monitor script:
#   . "$PSScriptRoot/bootstrap.ps1"
#
# Imports the module as built by src/Strata.PowerShell/Strata.PowerShell.csproj: its output folder is
# the whole module (manifest, script module and every assembly it needs), net8.0, so it runs on
# PowerShell 7.4 and later. Build it first:
#   dotnet build src/Strata.PowerShell/Strata.PowerShell.csproj

$moduleDir = "$PSScriptRoot/../../src/Strata.PowerShell/bin/Debug/net8.0"
if (-not (Test-Path "$moduleDir/Strata.PowerShell.psd1")) {
    throw "Strata.PowerShell is not built: run 'dotnet build src/Strata.PowerShell/Strata.PowerShell.csproj' first."
}

Import-Module "$moduleDir/Strata.PowerShell.psd1" -Force
Import-Module "$PSScriptRoot/StrataTemplates.psm1" -Force

function Measure-Latency {
    param([Parameter(Mandatory)][string]$Target)
    try {
        $reply = Test-Connection -TargetName $Target -Count 1 -TimeoutSeconds 2 -ErrorAction Stop
        return [double]($reply.Latency | Select-Object -First 1)
    }
    catch {
        return $null  # unreachable this round; caller skips rather than fabricating a value
    }
}
