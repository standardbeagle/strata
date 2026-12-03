# Strata.PowerShell

Author a responsive terminal UI in PowerShell — the TUI equivalent of an HTA app.

```powershell
Import-Module Strata.PowerShell

$layout = Stack -Class 'main' {
    Text 'Ping Monitor' -Class 'h1'
    Card -Class 'host' { Text 'google.com  12ms  ▁▂▃▅▂▁' }
}
$layout | Show-StrataView -Stylesheet ./monitor.css
```

## Install

Requires **PowerShell 7.4 or later** (7.4 runs on .NET 8, 7.5 on .NET 9, 7.6 on .NET 10); the
module's assemblies target net8.0, so one build loads on all of them. The one exception is
`Show-StrataApp`, the full-screen Terminal.Gui host: Terminal.Gui 2.x ships net10.0 only, so it needs
**PowerShell 7.6+** and its assemblies sit in the module's `net10.0/` subfolder, loaded on first use
into a load context of their own (Terminal.Gui 2.6 is built against System.Text.Json 11, newer than
the one PowerShell 7.6 runs with).
Windows PowerShell 5.1 is not supported (`CompatiblePSEditions = 'Core'`).

From the PowerShell Gallery (each release tag publishes it; a prerelease needs `-Prerelease`):

```powershell
Install-PSResource Strata.PowerShell -Prerelease
Import-Module Strata.PowerShell
```

Each release tag's `publish` workflow run also carries `Strata.PowerShell-<version>.zip`, and every
CI run the `Strata.PowerShell` artifact. Unzip the `Strata.PowerShell` folder into a directory on
`$env:PSModulePath` (or anywhere, and import the `.psd1` by path):

```powershell
Expand-Archive Strata.PowerShell-0.1.0-alpha.6.zip -DestinationPath ($env:PSModulePath -split [IO.Path]::PathSeparator)[0]
Import-Module Strata.PowerShell
```

From a checkout, `dotnet build src/Strata.PowerShell/Strata.PowerShell.csproj` lays the module out in
`src/Strata.PowerShell/bin/Debug/net8.0/`: the manifest, this script module, `Strata.PowerShell.dll`
(which lets PowerShell find the module's dependencies in its folder) and every assembly the module
needs. `ModuleVersion` comes from the git tag (MinVer): tag `v0.1.0-alpha.6` gives `0.1.0` with
`Prerelease = 'alpha6'`, tag `v1.0.0-rc.1` gives `1.0.0` with `Prerelease = 'rc1'`, tag `v1.0.0`
gives `1.0.0` with no `Prerelease`. The Gallery compares prerelease labels as text, so `alpha10`
sorts before `alpha6`: keep a series' numbers to one digit or start a new label.

A Strata build for a newer .NET than the running PowerShell's (say a net10.0 `Strata.Dsl.dll` on
PowerShell 7.4) stops the import with a message naming both versions, instead of loading and then
failing every command with "Unable to find type".

### Publishing

`publish.yml` publishes the module on every `v*` tag, after nuget.org took the libraries:

1. `scripts/New-StrataModulePackage.ps1` packs the module folder with `Publish-PSResource` into a
   local repository, which checks the manifest the way the Gallery does (CI does this on every run).
2. The smoke jobs install that `.nupkg` with `Save-PSResource` and import and render with it on
   PowerShell 7.4, 7.5 and 7.6 (`scripts/Install-StrataModulePackage.ps1`, `scripts/Test-StrataModule.ps1`).
3. The `powershell gallery` job pushes the same `.nupkg` to the Gallery with the
   `PSGALLERY_API_KEY` repository secret (the Gallery has no trusted publishing). Without the secret
   it skips the push with a notice; the package stays in the run's artifacts, and can be pushed by
   hand: `dotnet nuget push Strata.PowerShell.<version>.nupkg --source https://www.powershellgallery.com/api/v2/package --api-key <key>`.

## Command names

The module's verb-noun commands all carry the `Strata` noun prefix (`Show-StrataView`,
`Start-StrataApp`, `New-StrataStore`, …). The static render command was `Show-Styled` before
0.1.0-alpha.6; it was renamed because [ps-bash](https://github.com/standardbeagle/ps-bash) ships its
own `Show-Styled` and `Format-Styled` (built on the Strata libraries), and importing both modules
made one shadow the other. No alias keeps the old name.

## Functions

### Layout
- `Stack` / `Card` — container elements; take a child scriptblock.
- `Text` — leaf element; positional content becomes the `text` attribute, or `-Bind '$.path'`
  binds it to store state.
- `Graph -Bind '$.history'` — sparkline widget bound to a numeric array in store state.
- `Element -Kind <name>` — generic escape hatch for any element kind.

### Static render
- `Show-StrataView -Stylesheet <path>` — cascade the layout against a CSS file, lay it out across
  the console's width and render it once. Color is written only to a terminal: piped into another
  command it sends plain text lines down the pipeline, and with `NO_COLOR` set or standard output
  redirected it writes plain text. `-ForceColor` writes the escape sequences anyway.

### Reactive live dashboards
- `New-StrataStore @{ ... }` — create a reactive state store from a hashtable.
- `Update-StrataStore $store -Set '$.latency' -Value 12` — set a value.
- `Update-StrataStore $store -Append '$.history' -Value 12 -Cap 40` — append to a capped array
  (scrolling history).
- `Start-StrataApp -Layout $layout -Store $store -Stylesheet ./dashboard.css` — attach a live host
  that re-binds and redraws every time the store changes (a write of the value already there is not
  a change; `$store.Batch()` groups writes into one redraw). Drive your own sampling loop and push
  updates; the dashboard reacts.

```powershell
$store  = New-StrataStore @{ host = 'google.com'; latency = 0; history = @() }
$layout = Stack {
    Text 'Ping Monitor' -Class 'h1'
    Card { Graph -Bind '$.history'; Text -Bind '$.latency' -Class 'metric' }
}
$app = Start-StrataApp -Layout $layout -Store $store -Stylesheet ./dashboard.css
while ($true) {
    $ms = (Test-Connection google.com -Count 1).Latency
    $batch = $store.Batch()   # one redraw for both writes
    try {
        Update-StrataStore $store -Append '$.history' -Value $ms -Cap 40
        Update-StrataStore $store -Set    '$.latency' -Value $ms
    }
    finally { $batch.Dispose() }
    Start-Sleep 1
}
```

### Stylesheet problems

A mistake in the CSS file (an unknown property, a bad value or selector) does not stop the render:
as in a browser, that declaration or rule is dropped and the rest applies. `Show-StrataView`,
`Start-StrataApp` and `Show-StrataApp` write each problem as a warning, `path:line:column: message`,
and a live dashboard lists them under every frame until the file is fixed.

### Interactive apps (full-screen Terminal.Gui)
- `Button 'Run' -OnSelect { param($ctx) ... }` — focusable button; handler gets `$ctx.Store/.Element/.Value`.
- `TextField -Bind '$.query' -OnChange { ... }` — text input, two-way bound to store state.
- `List -Bind '$.rows' -OnEnter { param($ctx) ... }` — scrollable, selectable list bound to an array.
- `Register-StrataCommand -Name '<name>' -Action { param($ctx) ... }` — handler for a CSS
  `command: "<name>" when "key.…"` keymap.
- `Show-StrataApp -Layout $layout -Store $store -Stylesheet ./app.css` — blocks on the full-screen
  Terminal.Gui loop (Tab/arrows move focus, Enter activates, Esc quits). Headless-safe. PowerShell
  7.6+ only (Terminal.Gui 2.x is net10.0 only); on 7.4/7.5 it stops with a message saying so.

See `samples/Strata.Demo.PowerShell/db-query.ps1`.

### Templates
A reusable layout is a function returning a parameterized subtree — see
`samples/Strata.Demo.PowerShell/StrataTemplates.psm1` (`HostCard`), reused across the ping and
uptime monitor samples.

Rendering uses the Spectre live-redraw loop (ideal for monitoring dashboards). For interactive
full-screen apps with focus and keyboard input, use `Show-StrataApp` — see the **Interactive apps**
section above and `samples/Strata.Demo.PowerShell/db-query.ps1`.

## Documentation

- [Quickstart](https://github.com/standardbeagle/strata/blob/main/docs/guide/quickstart.md#powershell):
  install the module and style a first tree.
- [Tutorial: style PowerShell cmdlet output](https://github.com/standardbeagle/strata/blob/main/docs/guide/tutorial-powershell.md):
  `Get-ChildItem` objects as elements with classes and attributes, styled by a stylesheet.
- [Selector reference](https://github.com/standardbeagle/strata/blob/main/docs/guide/selectors.md) and
  [property reference](https://github.com/standardbeagle/strata/blob/main/docs/guide/properties.md).
  The module registers the styling, layout and interaction (`command`) properties.
