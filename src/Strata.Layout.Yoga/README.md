# StandardBeagle.Strata.Layout.Yoga

A [Yoga](https://www.yogalayout.dev/)-backed flexbox/grid layout pass for
[Strata](https://github.com/standardbeagle/strata) (via the pure-managed
[Yoga.Net](https://www.nuget.org/packages/Yoga.Net) port). Maps computed style onto a parallel
Yoga tree and computes terminal-cell rects, so `display: flex` / `display: grid` lay out against
character cells.

```bash
dotnet add package StandardBeagle.Strata.Layout.Yoga --prerelease
```

```csharp
using Strata.Layout.Yoga;

// After a cascade, build a parallel Yoga tree and compute rects. Pass the text the projection
// draws for each leaf so text leaves are sized by their content:
var projection = new SpectreProjection();
LayoutResult layout = YogaLayoutPass.Compute(root, cascadeResult, new Size(80, 24), projection.DrawnText);
// or, the same thing: projection.ComputeLayout(root, cascadeResult, new Size(80, 24))
Rect box = layout.GetRect(node);
// rects feed a layout-aware projection (e.g. the Spectre renderer)
AnsiConsole.Write(projection.Project(root, cascadeResult, layout));
```

Yoga returns float rects; the pass rounds each absolute edge to whole cells, so adjacent boxes
share exact boundaries.

**Text.** With a text selector, an `auto`-sized leaf is as wide as its widest line in terminal
cells and as tall as its line count. `CellText` does the measuring: East Asian wide characters and
emoji take 2 cells, combining marks 0, and tabs expand to 8-cell stops. When the width is
constrained (a stretched column child, a shrunk flex item, `max-width`) the text wraps at
whitespace to the cells available unless `wrap: nowrap` is in effect. A declared `width` or
`height` wins over the measurement. For example, with
`Root { display: flex; flex-direction: column; }` and
`Bar { display: flex; flex-direction: row; gap: 1; }`, a `Bar` holding the texts `File`, `Edit`
and `View` in an 80×24 area lays out as:

| node | rect (x, y, width, height) |
|---|---|
| `Bar` | 0, 0, 80, 1 |
| `File` | 0, 0, 4, 1 |
| `Edit` | 5, 0, 4, 1 |
| `View` | 10, 0, 4, 1 |

Without a text selector no node is measured: a leaf with no declared size has no content size
of its own.

The pass computes rectangles; a projection decides what to draw with them. The Spectre projection
uses them for grids and `position: absolute` children only (see the
[property reference](https://github.com/standardbeagle/strata/blob/main/docs/guide/properties.md)).
