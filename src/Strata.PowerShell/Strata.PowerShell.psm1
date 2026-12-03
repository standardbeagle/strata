# Strata.PowerShell — DSL functions that build a Strata element tree and render it.
# Authoring model: pure-PowerShell functions over the Strata.Dsl C# node factory.

Set-StrictMode -Version Latest

# The Strata assemblies must target a .NET no newer than the one this PowerShell runs on. A
# net10.0 build loads by path on PowerShell 7.4 (.NET 8) without complaint, but none of its types
# resolve, so every command later fails with "Unable to find type [Strata.Dsl...]". Say so now.
# (Reads the System.Runtime reference from metadata: nothing in the assembly has to bind.)
foreach ($assemblyName in @('Strata.Dsl')) {
    $assembly = [System.AppDomain]::CurrentDomain.GetAssemblies() |
        Where-Object { $_.GetName().Name -eq $assemblyName } | Select-Object -First 1
    if (-not $assembly) {
        throw "Strata.PowerShell: $assemblyName.dll is not loaded. Import the module by its manifest (Strata.PowerShell.psd1), from a folder that holds the module's assemblies."
    }
    $runtimeRef = $assembly.GetReferencedAssemblies() | Where-Object { $_.Name -eq 'System.Runtime' } | Select-Object -First 1
    if ($runtimeRef -and $runtimeRef.Version.Major -gt [System.Environment]::Version.Major) {
        throw ("Strata.PowerShell: $assemblyName.dll ($($assembly.Location)) is built for .NET $($runtimeRef.Version.Major), " +
            "but PowerShell $($PSVersionTable.PSVersion) runs on .NET $([System.Environment]::Version.ToString(2)). " +
            "Use the packaged module (its assemblies target net8.0 and load on PowerShell 7.4 and later), " +
            "or a PowerShell whose .NET is $($runtimeRef.Version.Major) or newer.")
    }
}

# The full-screen host. Terminal.Gui 2.x ships a net10.0 build only, so Strata.Dsl.TerminalGui and
# its dependencies sit in the module's net10.0/ subfolder and load, into a load context of their own
# (ModuleAssemblyResolver.LoadTerminalGuiHost), the first time Show-StrataApp runs. Returns the host
# assembly: its types are looked up on it by name, since a [type] literal does not search that
# context.
function script:Import-StrataTerminalGui {
    if ([System.Environment]::Version.Major -lt 10) {
        throw ("Strata.PowerShell: Show-StrataApp needs PowerShell 7.6 or later (.NET 10): Terminal.Gui 2.x " +
            "has no build for .NET $([System.Environment]::Version.ToString(2)), which PowerShell $($PSVersionTable.PSVersion) runs on. " +
            "Show-StrataView and Start-StrataApp work on this PowerShell.")
    }
    try {
        [Strata.PSModule.ModuleAssemblyResolver]::LoadTerminalGuiHost()
    }
    catch [System.IO.FileNotFoundException] {
        throw "Strata.PowerShell: $($_.Exception.GetBaseException().Message) Import the built module (Strata.PowerShell.csproj's output)."
    }
}

$script:StrataHandlers = [System.Collections.Generic.Dictionary[string, scriptblock]]::new()
$script:StrataHandlerSeq = 0

# A stylesheet's problems (an unknown property, a bad value or selector) as warnings,
# `path:line:column: message` (the diagnostic's ToString(); its Source is $Path). Rendering still
# applies the rest of the sheet, as CSS does.
function script:Write-StylesheetWarnings([string]$Path) {
    foreach ($d in [Strata.Dsl.StrataConsole]::CheckStylesheet($Path)) {
        Write-Warning $d.ToString()
    }
}

# A store value as the store keeps it: hashtables, PSCustomObjects and arrays become JSON objects
# and arrays (a PSCustomObject would otherwise be stored as the text '@{a=1}').
function script:ConvertTo-StoreValue($Value) {
    if ($null -eq $Value -or $Value -is [string] -or $Value -is [ValueType]) { return , $Value }
    if ($Value -is [System.Text.Json.Nodes.JsonNode]) { return , $Value }
    if ($Value -is [System.Management.Automation.PSCustomObject] -or $Value -is [System.Collections.IDictionary] -or $Value -is [System.Collections.IEnumerable]) {
        return , [System.Text.Json.Nodes.JsonNode]::Parse((ConvertTo-Json -InputObject $Value -Depth 25 -Compress))
    }
    return , $Value
}

function script:Register-Handler([scriptblock]$Block) {
    $script:StrataHandlerSeq++
    $id = "h$($script:StrataHandlerSeq)"
    $script:StrataHandlers[$id] = $Block
    return $id
}

function Element {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Kind,
        [string]$Class,
        [string]$Id,
        [hashtable]$Attr,
        [Parameter(Position = 1)][scriptblock]$Children
    )
    $classes = $null
    if ($Class) { $classes = [string[]]@($Class -split '\s+' | Where-Object { $_ }) }

    $attrs = $null
    if ($Attr) {
        $attrs = [System.Collections.Generic.Dictionary[string, object]]::new()
        foreach ($key in $Attr.Keys) { $attrs[$key] = $Attr[$key] }
    }

    $node = [Strata.Dsl.StrataNode]::Create($Kind, $Id, $classes, $attrs)

    if ($Children) {
        foreach ($child in (& $Children)) {
            if ($child) { [void]$node.Add($child) }
        }
    }
    $node
}

function Stack {
    [CmdletBinding()]
    param([string]$Class, [string]$Id, [hashtable]$Attr, [Parameter(Position = 0)][scriptblock]$Children)
    Element -Kind 'Stack' -Class $Class -Id $Id -Attr $Attr -Children $Children
}

function Card {
    [CmdletBinding()]
    param([string]$Class, [string]$Id, [string]$BindClass, [hashtable]$Attr, [Parameter(Position = 0)][scriptblock]$Children)
    $merged = if ($Attr) { $Attr.Clone() } else { @{} }
    if ($BindClass) { $merged['bind-class'] = $BindClass }
    Element -Kind 'Card' -Class $Class -Id $Id -Attr $merged -Children $Children
}

function Text {
    [CmdletBinding()]
    param(
        [Parameter(Position = 0)][string]$Content,
        [string]$Bind,
        [string]$BindClass,
        [string]$Class,
        [string]$Id,
        [hashtable]$Attr
    )
    $merged = if ($Attr) { $Attr.Clone() } else { @{} }
    if ($Content) { $merged['text'] = $Content }
    if ($Bind) { $merged['bind-text'] = $Bind }
    if ($BindClass) { $merged['bind-class'] = $BindClass }
    Element -Kind 'Text' -Class $Class -Id $Id -Attr $merged
}

function Graph {
    [CmdletBinding()]
    param([string]$Bind, [string]$Class, [string]$Id, [hashtable]$Attr)
    $merged = if ($Attr) { $Attr.Clone() } else { @{} }
    if ($Bind) { $merged['bind-data'] = $Bind }
    Element -Kind 'Graph' -Class $Class -Id $Id -Attr $merged
}

# Whether Show-StrataView writes color: $true (forced), $false, or $null (let Spectre detect what the
# terminal supports). -ForceColor wins; otherwise NO_COLOR (https://no-color.org: any non-empty
# value), output sent down a pipeline, or a redirected standard output turn color off.
function script:Resolve-StrataColor([bool]$Force, [bool]$Piped, [string]$NoColor = $env:NO_COLOR,
    [bool]$Redirected = [Console]::IsOutputRedirected) {
    if ($Force) { return $true }
    if ($NoColor) { return $false }
    if ($Piped -or $Redirected) { return $false }
    return $null
}

function Show-StrataView {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, ValueFromPipeline)]$Layout,
        [Parameter(Mandatory)][string]$Stylesheet,
        # Write color and style escape sequences even when the output is piped or redirected or
        # NO_COLOR is set.
        [switch]$ForceColor
    )
    process {
        $path = (Resolve-Path -LiteralPath $Stylesheet).ProviderPath
        Write-StylesheetWarnings $path
        # Piped into another command: send the rendered lines down the pipeline, as text.
        $piped = $MyInvocation.PipelinePosition -lt $MyInvocation.PipelineLength
        $color = Resolve-StrataColor -Force $ForceColor.IsPresent -Piped $piped
        if ($piped) {
            $width = 80
            if (-not [Console]::IsOutputRedirected) {
                try { if ([Console]::WindowWidth -gt 0) { $width = [Console]::WindowWidth } } catch { }
            }
            [Strata.Dsl.StrataConsole]::RenderLines($Layout, $path, $width, [bool]$color)
        }
        else {
            [Strata.Dsl.StrataConsole]::RenderToConsole($Layout, $path, $color)
        }
    }
}

function New-StrataStore {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][hashtable]$InitialState)
    $json = $InitialState | ConvertTo-Json -Depth 25 -Compress
    [Strata.Dsl.StrataStore]::FromJson($json)
}

function Update-StrataStore {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][Strata.Dsl.StrataStore]$Store,
        [string]$Set,
        [string]$Append,
        $Value,
        [int]$Cap = 0
    )
    if (-not $Set -and -not $Append) {
        throw "Update-StrataStore requires -Set or -Append."
    }
    $Value = ConvertTo-StoreValue $Value
    if ($Set) { $Store.Set($Set, $Value) }
    if ($Append) { $Store.Append($Append, $Value, $Cap) }
}

function Start-StrataApp {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][Strata.Dsl.StrataElement]$Layout,
        [Parameter(Mandatory)][Strata.Dsl.StrataStore]$Store,
        [Parameter(Mandatory)][string]$Stylesheet
    )
    $path = (Resolve-Path -LiteralPath $Stylesheet).ProviderPath
    Write-StylesheetWarnings $path
    [Strata.Dsl.StrataLiveHost]::Attach($Layout, $path, $Store)
}

function Button {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Label,
        [scriptblock]$OnSelect,
        [string]$Class, [string]$Id, [hashtable]$Attr
    )
    $merged = if ($Attr) { $Attr.Clone() } else { @{} }
    $merged['text'] = $Label
    if ($OnSelect) { $merged['on-select'] = Register-Handler $OnSelect }
    Element -Kind 'Button' -Class $Class -Id $Id -Attr $merged
}

function TextField {
    [CmdletBinding()]
    param(
        [string]$Bind,
        [scriptblock]$OnChange,
        [string]$Class, [string]$Id, [hashtable]$Attr
    )
    $merged = if ($Attr) { $Attr.Clone() } else { @{} }
    if ($Bind) { $merged['bind-value'] = $Bind }
    if ($OnChange) { $merged['on-change'] = Register-Handler $OnChange }
    Element -Kind 'TextField' -Class $Class -Id $Id -Attr $merged
}

function List {
    [CmdletBinding()]
    param(
        [string]$Bind,
        [scriptblock]$OnEnter,
        [string]$Class, [string]$Id, [hashtable]$Attr
    )
    $merged = if ($Attr) { $Attr.Clone() } else { @{} }
    if ($Bind) { $merged['bind-data'] = $Bind }
    if ($OnEnter) { $merged['on-enter'] = Register-Handler $OnEnter }
    Element -Kind 'List' -Class $Class -Id $Id -Attr $merged
}

function Register-StrataCommand {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][scriptblock]$Action
    )
    $script:StrataHandlers["cmd:$Name"] = $Action
}

function Show-StrataApp {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][Strata.Dsl.StrataElement]$Layout,
        [Parameter(Mandatory)][Strata.Dsl.StrataStore]$Store,
        [Parameter(Mandatory)][string]$Stylesheet
    )
    $hostAssembly = Import-StrataTerminalGui
    $hostType = $hostAssembly.GetType('Strata.Dsl.TerminalGui.StrataInteractiveHost', $true)
    $eventType = $hostAssembly.GetType('Strata.Dsl.TerminalGui.StrataUiEvent', $true)
    $path = (Resolve-Path -LiteralPath $Stylesheet).ProviderPath
    Write-StylesheetWarnings $path
    $handlers = $script:StrataHandlers
    $dispatch = {
        param($id, $ev)
        $block = $null
        if ($handlers.TryGetValue($id, [ref]$block)) {
            & $block $ev
        }
    }.GetNewClosure()
    $action = $dispatch -as [System.Action[string, object]].GetGenericTypeDefinition().MakeGenericType([string], $eventType)
    $commandNames = [string[]]@($script:StrataHandlers.Keys | Where-Object { $_ -like 'cmd:*' } | ForEach-Object { $_.Substring(4) })
    $hostType::Run($Layout, $path, $Store, $action, $commandNames)
}

Export-ModuleMember -Function Element, Stack, Card, Text, Graph, Button, TextField, List, Show-StrataView, New-StrataStore, Update-StrataStore, Start-StrataApp, Register-StrataCommand, Show-StrataApp
