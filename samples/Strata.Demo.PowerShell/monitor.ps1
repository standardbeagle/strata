#!/usr/bin/env pwsh
# Strata PowerShell DSL demo: author a static layout and render it once.
#
# Run from the repo root after building the module:
#   dotnet build src/Strata.PowerShell/Strata.PowerShell.csproj
#   pwsh -NoProfile -File samples/Strata.Demo.PowerShell/monitor.ps1

. "$PSScriptRoot/bootstrap.ps1"

$layout = Stack -Class 'main' {
    Text 'Ping Monitor' -Class 'h1'
    Card -Class 'host' {
        Text 'google.com  12ms  ▁▂▃▅▂▁'
    }
}

$layout | Show-StrataView -Stylesheet "$PSScriptRoot/monitor.css"
