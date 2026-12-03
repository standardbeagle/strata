#!/usr/bin/env pwsh
# Tutorial: style a cmdlet's output with the Strata.PowerShell module.
# docs/guide/tutorial-powershell.md walks through this file.
#
#   dotnet build src/Strata.PowerShell/Strata.PowerShell.csproj
#   pwsh -NoProfile -File samples/Strata.Demo.PowerShell/style-files.ps1
#
# -ModulePath imports the module from a folder instead (CI passes the built module's folder).
# -Path lists another directory.

param(
    [string]$Path = $PSScriptRoot,
    [string]$ModulePath
)

if ($ModulePath) {
    Import-Module (Join-Path $ModulePath 'Strata.PowerShell.psd1') -Force
}
else {
    . "$PSScriptRoot/bootstrap.ps1"
}

# 1. Run the cmdlet. Its objects are plain PowerShell objects.
$files = Get-ChildItem -LiteralPath $Path -File | Sort-Object Name

# 2. Turn each object into an element. -Class gives CSS classes, -Attr gives attributes that
#    attribute selectors read ([Length > 2000], [Name^="Strata"]).
$layout = Stack -Class 'listing' {
    Text "$($files.Count) files in $(Split-Path -Leaf $Path)" -Class 'title'
    foreach ($file in $files) {
        $line = '{0,-22} {1,6:N0} bytes' -f $file.Name, $file.Length
        Text $line -Class $file.Extension.TrimStart('.') -Attr @{
            Name   = $file.Name
            Length = $file.Length
        }
    }
}

# 3. Cascade the elements against the stylesheet and write them to the console.
$layout | Show-StrataView -Stylesheet "$PSScriptRoot/files.css"
