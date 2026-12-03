# Quickstart

Strata takes a tree (your objects), a stylesheet (CSS selectors and declarations) and computes, for
every node, the value of every property, with the same cascade rules as CSS: specificity,
`!important`, source order and inheritance. A renderer then draws the tree with those values.

This page styles a small tree and prints it, first from C#, then from PowerShell.

## C#

### Install

.NET 8 or later:

```bash
dotnet new console -o StrataQuickstart && cd StrataQuickstart
dotnet add package StandardBeagle.Strata.Css --prerelease
dotnet add package StandardBeagle.Strata.Properties.Styling --prerelease
dotnet add package StandardBeagle.Strata.Adapters.JsonNode --prerelease
dotnet add package StandardBeagle.Strata.Render.Spectre --prerelease
```

`StandardBeagle.Strata.Core` (the cascade), `StandardBeagle.Strata.Layout.Yoga` (the layout pass) and
Spectre.Console come in as dependencies. The namespaces are `Strata.*`; only the package IDs carry
the `StandardBeagle.` prefix.

### The program

Replace `Program.cs` with this. It is
[`samples/Strata.Demo.Quickstart/Program.cs`](../../samples/Strata.Demo.Quickstart/Program.cs), which
CI builds and runs.

```csharp
using System.Text.Json.Nodes;
using Spectre.Console;
using Strata.Adapters.JsonNode;
using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;
using Strata.Render.Spectre;

// 1. A tree. The JsonNode adapter makes every JSON object a node; "$type" sets its Kind.
var json = JsonNode.Parse("""
    [
      { "$type": "Service", "Name": "api",    "Status": "up",   "Latency": 12 },
      { "$type": "Service", "Name": "worker", "Status": "up",   "Latency": 340 },
      { "$type": "Service", "Name": "cache",  "Status": "down", "Latency": 0 }
    ]
    """)!;
var root = new JsonTreeAdapter().Wrap(json);

// 2. A stylesheet. Attribute selectors read the JSON properties; each service is drawn as a grid
//    row whose cells are its property values.
const string css = """
    Service                 { display: grid; grid-template-columns: 8 6 5; color: green; }
    Service[Latency > 100]  { color: yellow; }
    Service[Status="down"]  { color: red; font-weight: bold; }
    """;

// 3. Register the styling and layout properties, parse the stylesheet and run the cascade.
var registry = StylingProperties.CreateRegistry();
LayoutProperties.RegisterAll(registry);
var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css).ThrowIfErrors();
var styles = new Cascade(registry).Compute(root, sheet);

// 4. Render 80 cells wide and as tall as it needs (-1). Each leaf (a JSON value) shows its value.
AnsiConsole.Write(new SpectreProjection().Project(root, styles, new Strata.Layout.Yoga.Size(80, -1)));

// 5. Ask the cascade why a node looks the way it does.
var cache = root.Children.Last();
var origin = styles.GetOrigin(cache, "color");
var winner = (CssSelector)origin.Rule!.Selector;
Console.WriteLine($"cache: color is {origin.Kind} by '{winner.Source}'");
```

### Run it

```bash
dotnet run
```

Output (shown without colors; on a terminal `api` is green, `worker` yellow and `cache` bold red):

```
api     up    12
worker  up    340
cache   down  0
cache: color is Declared by 'Service[Status="down"]'
```

### What happened

1. **The tree.** `JsonTreeAdapter.Wrap` turned the JSON array into an `ITreeNode` tree: the array is
   a node of kind `array`, each object a node of kind `Service` (from `"$type"`), and each property
   value a leaf of kind `value`. An object's properties are also its **attributes**, which is what
   `[Latency > 100]` and `[Status="down"]` read. Any object model can be a tree: implement
   `ITreeNode` (see the `StandardBeagle.Strata.Abstractions` README) or use the PSObject adapter.
2. **The stylesheet.** `CssStylesheetParser` parsed three rules against the registered properties.
   A property that is not registered, or a value its descriptor rejects, is a diagnostic; here
   `ThrowIfErrors()` turns the first one into an exception. Without it, bad declarations are dropped
   and the rest applies, as in a browser.
3. **The cascade.** For `cache`, both `Service` and `Service[Status="down"]` set `color`; the
   attribute selector is more specific (0,1,1 against 0,0,1), so it wins. `worker` matches
   `Service[Latency > 100]` instead. `color` and `font-weight` inherit, so the value leaves inside each
   service take its color.
4. **The renderer.** `SpectreProjection` draws leaves as text. Given a size it runs the layout pass,
   so `display: grid` draws each service as a row with three columns of 8, 6 and 5 cells.
5. **Why.** `GetOrigin` says whether a value was declared, inherited or initial, and which rule won.

### Next

- Change the stylesheet: try `Service:last-child { text-decoration: underline; }` or
  `Service[Name^="w"] { background: blue; }`. Everything you can write is in the
  [selector reference](selectors.md) and the [property reference](properties.md).
- Load the stylesheet from a file and print each problem with its line and column instead of
  throwing: `parser.Parse(File.ReadAllText(path), path)` returns the diagnostics alongside the sheet.
- The tutorials: [style PowerShell output](tutorial-powershell.md),
  [JSON with Spectre and JSONPath](tutorial-json-spectre.md),
  [an interactive Terminal.Gui app](tutorial-terminal-gui.md).

## PowerShell

The `Strata.PowerShell` module builds element trees with commands (`Stack`, `Card`, `Text`, …) and
renders them with a stylesheet. It needs PowerShell 7.4 or later.

### Install

From the PowerShell Gallery (release tags publish it there; a prerelease needs `-Prerelease`):

```powershell
Install-PSResource Strata.PowerShell -Prerelease
Import-Module Strata.PowerShell
```

Each release's `publish` workflow run also carries `Strata.PowerShell-<version>.zip`; unzip its
`Strata.PowerShell` folder into a directory on `$env:PSModulePath`. The
[module README](../../src/Strata.PowerShell/README.md#install) has the details.

From a clone of the repository, build it instead; the build output folder is the whole module:

```bash
dotnet build src/Strata.PowerShell/Strata.PowerShell.csproj
pwsh -NoProfile -File samples/Strata.Demo.PowerShell/monitor.ps1
```

### Style a tree

[`samples/Strata.Demo.PowerShell/monitor.ps1`](../../samples/Strata.Demo.PowerShell/monitor.ps1):

```powershell
$layout = Stack -Class 'main' {
    Text 'Ping Monitor' -Class 'h1'
    Card -Class 'host' {
        Text 'google.com  12ms  ▁▂▃▅▂▁'
    }
}

$layout | Show-StrataView -Stylesheet "$PSScriptRoot/monitor.css"
```

[`monitor.css`](../../samples/Strata.Demo.PowerShell/monitor.css):

```css
Text {
    color: white;
}

Text.h1 {
    color: brightcyan;
    font-weight: bold;
}

Card {
    color: brightgreen;
}
```

Output (on a terminal the heading is bold bright cyan and the host line white):

```
Ping Monitor
google.com  12ms  ▁▂▃▅▂▁
```

The host line is white, not green: `Card { color: brightgreen }` is inherited by the `Text` inside the
card, but `Text { color: white }` matches that `Text` directly, and a declared value always beats an
inherited one.

Each command creates an element: its kind is the command name (`Text`, `Card`), `-Class` sets its
classes, `-Id` its id and `-Attr @{ … }` its attributes. `Show-StrataView` cascades the tree against
the stylesheet and writes it once; `Start-StrataApp` redraws whenever a reactive store changes, and
`Show-StrataApp` runs a full-screen app (PowerShell 7.6+). See the
[module README](../../src/Strata.PowerShell/README.md) and the
[PowerShell tutorial](tutorial-powershell.md).
