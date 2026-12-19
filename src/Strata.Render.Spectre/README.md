# StandardBeagle.Strata.Render.Spectre

A [Spectre.Console](https://spectreconsole.net/) projection for
[Strata](https://github.com/standardbeagle/strata): turns a styled tree into an `IRenderable`
for inline console output.

```bash
dotnet add package StandardBeagle.Strata.Render.Spectre --prerelease
```

End-to-end: adapter → cascade → projection.

```csharp
using Spectre.Console;
using Spectre.Console.Rendering;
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

To honor layout (flexbox, grids, padding, sizes, `position`), register `LayoutProperties` and give
the projection the cell area (a height of `-1` is as tall as the content needs); it runs the Yoga layout pass and sizes every `auto` leaf by the text it
draws (`DrawnText`: tabs expanded, control characters replaced, a `Button`'s `[ … ]`):

```csharp
LayoutProperties.RegisterAll(registry);
var projection = new SpectreProjection();
AnsiConsole.Write(projection.Project(root, result, new Strata.Layout.Yoga.Size(80, -1)));
// or keep the rects: var layout = projection.ComputeLayout(root, result, size);
```

With a layout, the tree is composed on a grid of cells, each node at its rect: in-flow children
first, then each absolute child painted over them, in `z-index` order
(the later sibling on top among equals), so an overlay covers what is under it; inside a CSS
`border`, absolute children are placed from the inner edge of the border. A `Dialog`, `Modal`
or `Popup` is drawn the size of its box (rounded border, title in the top edge, a blank cell inside
the border), and `ComputeLayout` sizes that box for the frame: 2 cells on every edge on top of any
declared `padding` (a CSS `border` on the dialog counts as the first of them), and at least the
title's width plus 4.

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

What the projection draws: leaves show `TextSelector`'s text (by default `Underlying.ToString()`),
containers stack their children one per line. With a layout (`Project(root, styles, size)`) every
node is drawn at the rectangle the layout pass computed: flex rows side by side, padding, margins,
sizes, grids and `position: absolute` boxes, with `overflow: hidden`/`ellipsis` clipping and
`display: none` nodes left out. Partially transparent colors blend with the background behind them
(`TerminalBackground` stands for the terminal's own). The
[property reference](https://github.com/standardbeagle/strata/blob/main/docs/guide/properties.md) says which properties it reads.

Documentation: the [quickstart](https://github.com/standardbeagle/strata/blob/main/docs/guide/quickstart.md) and the
[JSON + Spectre tutorial](https://github.com/standardbeagle/strata/blob/main/docs/guide/tutorial-json-spectre.md).
