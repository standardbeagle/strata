#!/usr/bin/env pwsh
# Smoke test for the built Strata.PowerShell module: import it from its folder in a clean session,
# check what it exports, and render a styled layout. CI runs it on every PowerShell the module
# supports (7.4 on .NET 8, 7.5 on .NET 9, 7.6 on .NET 10).
#
#   dotnet build src/Strata.PowerShell/Strata.PowerShell.csproj -c Release
#   pwsh -NoProfile -File scripts/Test-StrataModule.ps1 -ModulePath src/Strata.PowerShell/bin/Release/net8.0
#
# Exits non-zero (a terminating error) on any failure. The rendered view goes to stdout; it holds
# the line "strata-smoke-ok", which the caller can check.

param(
    [Parameter(Mandatory)][string]$ModulePath,
    # Fail unless this is that PowerShell (major.minor) on that .NET major: a CI job meant to test
    # 7.4 on .NET 8 must not pass by running some other pwsh.
    [string]$ExpectedPowerShell,
    [int]$ExpectedRuntimeMajor
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$manifestPath = Join-Path (Resolve-Path -LiteralPath $ModulePath).ProviderPath 'Strata.PowerShell.psd1'
Write-Host "PowerShell $($PSVersionTable.PSVersion) on .NET $([System.Environment]::Version)"
if ($ExpectedPowerShell -and "$($PSVersionTable.PSVersion.Major).$($PSVersionTable.PSVersion.Minor)" -ne $ExpectedPowerShell) {
    throw "Expected PowerShell $ExpectedPowerShell, running $($PSVersionTable.PSVersion)."
}
if ($ExpectedRuntimeMajor -and [System.Environment]::Version.Major -ne $ExpectedRuntimeMajor) {
    throw "Expected .NET $ExpectedRuntimeMajor, running $([System.Environment]::Version)."
}

$manifest = Test-ModuleManifest -Path $manifestPath
Write-Host "Manifest: Strata.PowerShell $($manifest.Version) $($manifest.PrivateData.PSData['Prerelease'])"
if ($manifest.Version -eq [version]'0.0.0') {
    throw 'ModuleVersion was not stamped from MinVer (still 0.0.0).'
}

Import-Module $manifestPath -Force
$module = Get-Module Strata.PowerShell

$expected = @('Button', 'Card', 'Element', 'Graph', 'List', 'New-StrataStore', 'Register-StrataCommand',
    'Show-StrataApp', 'Show-StrataView', 'Stack', 'Start-StrataApp', 'Text', 'TextField', 'Update-StrataStore')
$exported = @($module.ExportedFunctions.Keys | Sort-Object)
$diff = Compare-Object -ReferenceObject $expected -DifferenceObject $exported
if ($diff) {
    throw "Exported functions differ from the expected set: $($diff | Out-String)"
}

$dsl = [Strata.Dsl.StrataConsole].Assembly
$runtime = ($dsl.GetReferencedAssemblies() | Where-Object Name -eq 'System.Runtime').Version
Write-Host "Strata.Dsl $($dsl.GetName().Version) (System.Runtime $runtime) from $($dsl.Location)"

$css = Join-Path ([System.IO.Path]::GetTempPath()) "strata-smoke-$PID.css"
Set-Content -LiteralPath $css -Value "Text { color: green; } Text.h1 { font-weight: bold; }"
try {
    # Touches Strata.Dsl, Strata.Core, Strata.Css, Spectre.Console and Yoga: dependencies the module
    # folder supplies, resolved by name only when first used.
    $layout = Stack {
        Text 'Strata smoke test' -Class 'h1'
        Card { Text 'strata-smoke-ok' }
    }
    $layout | Show-StrataView -Stylesheet $css

    $store = New-StrataStore @{ latency = 0; history = @() }
    Update-StrataStore $store -Append '$.history' -Value 12 -Cap 4
    Update-StrataStore $store -Set '$.latency' -Value 12

    # The full-screen host (net10.0/: Terminal.Gui 2.x is net10.0 only) loads on .NET 10, into a
    # load context of its own, without starting the loop; on an older .NET, Show-StrataApp says it
    # needs PowerShell 7.6. Types are looked up by name on the loaded assemblies: a [type] literal
    # does not search the host's context.
    $loadHost = { Import-StrataTerminalGui }
    if ([System.Environment]::Version.Major -ge 10) {
        $hostAssembly = & $module $loadHost
        $context = [System.Runtime.Loader.AssemblyLoadContext]::GetLoadContext($hostAssembly)
        $hostDir = [System.IO.Path]::GetFullPath((Join-Path $module.ModuleBase 'net10.0'))
        $loaded = @{}
        foreach ($assembly in $context.Assemblies) { $loaded[$assembly.GetName().Name] = $assembly }
        foreach ($name in 'Strata.Dsl.TerminalGui', 'Strata.Render.TerminalGui', 'Terminal.Gui', 'Wcwidth') {
            if (-not $loaded.ContainsKey($name)) { throw "$name was not loaded into the host's context ($($context.Name))." }
            if (-not $loaded[$name].Location.StartsWith($hostDir, [System.StringComparison]::Ordinal)) {
                throw "$name loaded from $($loaded[$name].Location), not the module's net10.0 folder."
            }
            Write-Host "$name $($loaded[$name].GetName().Version) from $($loaded[$name].Location)"
        }
        # Shared with the module: Strata.Dsl (the host's API takes its element and store) and the
        # framework's System.Text.Json (the store's state), whatever version Terminal.Gui references.
        $shared = @{ 'Strata.Dsl' = [Strata.Dsl.StrataConsole].Assembly; 'System.Text.Json' = [System.Text.Json.Nodes.JsonObject].Assembly }
        foreach ($name in $shared.Keys) {
            if ($context.LoadFromAssemblyName([System.Reflection.AssemblyName]::new($name)) -ne $shared[$name]) {
                throw "$name is not shared between the host's context and the module's."
            }
        }
        if (-not $loaded['Terminal.Gui'].GetType('Terminal.Gui.Views.Window', $true)) { throw 'Terminal.Gui.Views.Window did not resolve.' }
        if (-not $hostAssembly.GetType('Strata.Dsl.TerminalGui.StrataInteractiveHost', $true)) { throw 'StrataInteractiveHost did not resolve.' }

        # With stdio redirected (CI) Show-StrataApp projects the app into Terminal.Gui views once and
        # returns, without entering the full-screen loop: proof the host runs, not just loads.
        if ([Console]::IsOutputRedirected -or [Console]::IsInputRedirected) {
            $app = Stack -Class 'root' { Text 'strata-host-ok'; Button 'Go' -OnSelect { } }
            $summary = Show-StrataApp -Layout $app -Store $store -Stylesheet $css
            Write-Host $summary
            if ("$summary" -notlike 'Strata interactive (headless): projected * views*') { throw "Show-StrataApp returned '$summary'." }
        }
    }
    else {
        $refused = $false
        try { & $module $loadHost } catch { $refused = "$_" -like '*PowerShell 7.6*' }
        if (-not $refused) { throw 'Show-StrataApp should refuse to load Terminal.Gui on .NET < 10 with a message naming PowerShell 7.6.' }
    }
}
finally {
    Remove-Item -LiteralPath $css -ErrorAction SilentlyContinue
}

Write-Host 'Strata.PowerShell smoke test passed.'
