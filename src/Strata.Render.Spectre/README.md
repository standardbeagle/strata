# StandardBeagle.Strata.Render.Spectre

A [Spectre.Console](https://spectreconsole.net/) projection for
[Strata](https://github.com/standardbeagle/strata): turns a styled tree into an `IRenderable`
for inline console output.

```bash
dotnet add package StandardBeagle.Strata.Render.Spectre --prerelease
```

End-to-end: adapter → cascade → projection.

```csharp
using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;
using Strata.Render.Spectre;

var registry = StylingProperties.CreateRegistry();
var sheet    = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(cssText).ThrowIfErrors();
var result   = new Cascade(registry).Compute(root, sheet);

IRenderable view = new SpectreProjection().Project(root, result);
AnsiConsole.Write(view);
```

On a 16- or 8-color terminal, pass the console's color system so Strata picks the palette entry
and keeps hue (Spectre's own downgrade turns pastels grey: `#88ccff` → silver):

```csharp
var projection = new SpectreProjection { ColorSystem = AnsiConsole.Profile.Capabilities.ColorSystem };
```

Control characters in node text (ESC, BEL, CSI, …) are shown as visible stand-ins (`␛`), so data
cannot drive the terminal; set `EscapeControlCharacters = false` to opt out. Unstyled text keeps the
terminal's default color. Projection is iterative over plain containers, so deep trees do not
overflow the stack.

`root` is any `ITreeNode` — wrap your data with `StandardBeagle.Strata.Adapters.JsonNode`,
`StandardBeagle.Strata.Adapters.PSObject`, or your own adapter.
See the [docs](https://github.com/standardbeagle/strata/tree/main/docs).
