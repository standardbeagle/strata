@{
    RootModule           = 'Strata.PowerShell.psm1'
    # Stamped from the git tag (MinVer) into the built module by Strata.PowerShell.csproj; the
    # source copy keeps 0.0.0. The build matches this line exactly.
    ModuleVersion        = '0.0.0'
    GUID                 = 'b3f1c2a4-5d6e-47f8-9a0b-1c2d3e4f5a6b'
    Author               = 'StandardBeagle'
    CompanyName          = 'StandardBeagle'
    Copyright            = 'Copyright (c) 2026 Andy Brummer'
    Description          = 'Author responsive terminal UIs in PowerShell, rendered by Strata.'
    # 7.4 is the oldest PowerShell whose .NET (8) loads the module's net8.0 assemblies.
    PowerShellVersion    = '7.4'
    CompatiblePSEditions = @('Core')
    # Strata.Dsl.TerminalGui (net10.0 only, in net10.0/) is loaded by Show-StrataApp on PowerShell 7.6+.
    RequiredAssemblies   = @('Strata.Dsl.dll')
    # Binds the assemblies above to their dependencies in the module folder (ModuleAssemblyResolver).
    NestedModules        = @('Strata.PowerShell.dll')
    FunctionsToExport    = @('Element', 'Stack', 'Card', 'Text', 'Graph', 'Button', 'TextField', 'List', 'Show-StrataView', 'New-StrataStore', 'Update-StrataStore', 'Start-StrataApp', 'Register-StrataCommand', 'Show-StrataApp')
    CmdletsToExport      = @()
    VariablesToExport    = @()
    AliasesToExport      = @()
    PrivateData          = @{
        PSData = @{
            # Prerelease = ''
            Tags         = @('strata', 'tui', 'terminal', 'console', 'cli', 'dashboard', 'css', 'layout', 'PSEdition_Core', 'Windows', 'Linux', 'MacOS')
            LicenseUri   = 'https://github.com/standardbeagle/strata/blob/main/LICENSE'
            ProjectUri   = 'https://github.com/standardbeagle/strata'
            # A release build points this at the tag's CHANGELOG (StrataModuleReleaseNotes in the csproj).
            ReleaseNotes = 'https://github.com/standardbeagle/strata/blob/main/CHANGELOG.md'
        }
    }
}
