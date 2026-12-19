# Tutorial: style PowerShell cmdlet output

This tutorial takes the objects a cmdlet returns (`Get-ChildItem`), turns each into an element with
classes and attributes, and styles the result with a stylesheet: colors by file type, bold for large
files, underline for names with a given prefix. The script is
[`samples/Strata.Demo.PowerShell/style-files.ps1`](../../samples/Strata.Demo.PowerShell/style-files.ps1);
CI runs it on PowerShell 7.4, 7.5 and 7.6.

Requirements: PowerShell 7.4 or later and the `Strata.PowerShell` module (see the
[quickstart](quickstart.md#powershell) to install or build it).

## 1. From objects to elements

The module's commands build a tree of elements. Each element has a kind (the command name), classes
(`-Class`), an id (`-Id`) and attributes (`-Attr`), and those are what selectors match. So the job is
to decide which facts about each object the stylesheet should see:

```powershell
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
```

- The text an element shows is its first argument. Formatting it (`-f`) is ordinary PowerShell.
- The class is the extension without its dot (`ps1`, `css`, `psm1`), so the stylesheet can say
  `Text.css`.
- The attributes keep their types: `Length` stays a number, so `[Length > 2000]` compares numbers,
  not strings.

## 2. The stylesheet

[`files.css`](../../samples/Strata.Demo.PowerShell/files.css):

```css
Stack.listing { border: rounded gray; }

Text       { color: white; }
Text.title { color: brightcyan; font-weight: bold; }

Text.ps1   { color: green; }
Text.psm1  { color: brightgreen; }
Text.css   { color: magenta; }

/* Attribute selectors: a prefix match on the name, a numeric comparison on the size. */
Text[Name^="Strata"]  { text-decoration: underline; }
Text[Length > 2000]   { font-weight: bold; }
```

Each property is decided separately. A `.ps1` file larger than 2000 bytes gets `color` from
`Text.ps1` and `font-weight` from `Text[Length > 2000]`; nothing conflicts, so both apply. Where two
rules set the same property, the more specific selector wins (`Text.ps1` beats `Text`), then the
later rule.

`border` on the `Stack` draws a rounded box around the whole listing, in `gray`.

## 3. Render

```powershell
# 3. Cascade the elements against the stylesheet and write them to the console.
$layout | Show-StrataView -Stylesheet "$PSScriptRoot/files.css"
```

Run it from a clone, after building the module:

```bash
dotnet build src/Strata.PowerShell/Strata.PowerShell.csproj
pwsh -NoProfile -File samples/Strata.Demo.PowerShell/style-files.ps1
```

With the module installed instead, pass its folder: `-ModulePath <folder>`. `-Path` lists another
directory.

Output on Linux (PowerShell 7.6) redirected to a file, so without color; the sizes are the sample
files' sizes in this release. The output is laid out across the console's width (80 cells when it is
not a terminal), and the `Stack` is a block, as wide as that, so its border spans the width:

```
╭──────────────────────────────────────────────────────────────────────────────╮
│17 files in Strata.Demo.PowerShell                                            │
│bootstrap.ps1           1,166 bytes                                           │
│convert-images.ps1      2,423 bytes                                           │
│dashboard.css             313 bytes                                           │
│db-query.ps1            1,012 bytes                                           │
│DemoHelpers.psm1        2,221 bytes                                           │
│demos.css                 864 bytes                                           │
│dev-pipeline.ps1        2,925 bytes                                           │
│files.css                 562 bytes                                           │
│monitor.css               195 bytes                                           │
│monitor.ps1               534 bytes                                           │
│ping-monitor.ps1        1,623 bytes                                           │
│ping-plus.ps1           2,481 bytes                                           │
│port-scan.ps1           2,835 bytes                                           │
│query.css                 343 bytes                                           │
│StrataTemplates.psm1      720 bytes                                           │
│style-files.ps1         1,430 bytes                                           │
│uptime-monitor.ps1      1,622 bytes                                           │
╰──────────────────────────────────────────────────────────────────────────────╯
```

`Show-StrataView` writes color only to a terminal. Piped into another command it sends the rendered
lines down the pipeline as plain text, and with `NO_COLOR` set or standard output redirected it writes
plain text; `-ForceColor` keeps the escape sequences. With `ESC` for the escape character,
`$layout | Show-StrataView -Stylesheet files.css -ForceColor | Select-Object -First 4` gives the
lines below. `38;5;N` selects palette color N: 2 green, 8 gray, 14 bright cyan; `1;` is bold:

```
ESC[38;5;8m╭──────────────────────────────────────────────────────────────────────────────╮ESC[0m
ESC[38;5;8m│ESC[0mESC[1;38;5;14m17 files in Strata.Demo.PowerShellESC[0m                                            ESC[38;5;8m│ESC[0m
ESC[38;5;8m│ESC[0mESC[38;5;2mbootstrap.ps1           1,166 bytesESC[0m                                           ESC[38;5;8m│ESC[0m
ESC[38;5;8m│ESC[0mESC[1;38;5;2mconvert-images.ps1      2,423 bytesESC[0m                                           ESC[38;5;8m│ESC[0m
```

## 4. When the stylesheet has a mistake

A typo does not stop the render. Like a browser, Strata drops the bad declaration, applies the rest,
and `Show-StrataView` writes a warning with the file, line and column. With this stylesheet saved as
`/tmp/typo.css` and `Stack { Text 'hello' -Class title } | Show-StrataView -Stylesheet /tmp/typo.css`:

```css
Text { colr: red; }
Text.title { color: brightcyan }
```

```
WARNING: /tmp/typo.css:1:8: Unknown property 'colr'
hello
```

Layout properties (`display`, `width`, `padding`, `grid-template-columns`, …) are registered too, and
the output is laid out across the console's width. With `/tmp/layout.css`:

```css
Stack { display: flex; flex-direction: row; gap: 2; }
Text { width: 12; padding-left: 1; color: green; }
```

`Stack { Text 'one'; Text 'two'; Text 'three' } | Show-StrataView -Stylesheet /tmp/layout.css` draws
the texts side by side:

```
 one           two           three
```

A selector the module cannot use drops its whole rule, with a warning. A single comparison such as
`[Length > 2000]` is an ordinary attribute selector, but a typed `[expr]` predicate with `and`/`or` is
not enabled in the module:

```
WARNING: /tmp/expr.css:1:1: Selector 'Text[Length > 1 and Length < 5]' uses an [expr] predicate, which needs CssPredicates.Enable()
hello
```

## What the module supports

- Elements: `Stack`, `Card`, `Text`, `Graph` (a sparkline), `Element -Kind <any>`, and for full-screen
  apps `Button`, `TextField`, `List`.
- Properties: the styling set (`color`, `background`, `font-weight`, `font-style`, `text-decoration`,
  `border`, …), the layout set (`display`, `width`, `padding`, `gap`, …) and `command`. See the
  [property reference](properties.md).
- Selectors: everything in the [selector reference](selectors.md) except typed `[expr]` predicates
  (shown above).

## Where to go next

- A dashboard that redraws as data changes: `New-StrataStore`, `Update-StrataStore` and
  `Start-StrataApp` in the [module README](../../src/Strata.PowerShell/README.md), and
  `samples/Strata.Demo.PowerShell/ping-monitor.ps1`.
- A full-screen app with buttons and text fields: `Show-StrataApp` and
  `samples/Strata.Demo.PowerShell/db-query.ps1` (PowerShell 7.6+).
- The same ideas from C#: the [Terminal.Gui tutorial](tutorial-terminal-gui.md).
