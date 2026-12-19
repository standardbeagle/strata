# Property reference

A property exists in a stylesheet only if its descriptor is registered in the `IPropertyRegistry`
the parser and the cascade use. Strata ships three sets:

| Set | Register with | Package |
|---|---|---|
| Styling (color, text, box) | `StylingProperties.CreateRegistry()` or `StylingProperties.RegisterAll(registry)` | `StandardBeagle.Strata.Properties.Styling` |
| Layout (flexbox, grid, sizing, position) | `LayoutProperties.RegisterAll(registry)` | `StandardBeagle.Strata.Properties.Styling` |
| Interaction (`command`) | `InteractionProperties.RegisterAll(registry)` | `StandardBeagle.Strata.Interaction` |

A declaration of an unregistered property is dropped with the diagnostic
`Unknown property 'name'`. The PowerShell module registers all three sets, and lays its output out
across the console's width.

The tables below list every registered property, taken from the descriptors in
`src/Strata.Properties.Styling` and `src/Strata.Interaction`
(`tests/Strata.Render.Spectre.Tests/PropertyGuideTests.cs` fails if a descriptor and this page
disagree on a name, an initial value or inheritance).

**Renderer** says which code reads the computed value:

- **Spectre**: `SpectreProjection` (`StandardBeagle.Strata.Render.Spectre`), inline console output.
  "With layout" means one of the `Project` overloads that takes a size or a `LayoutResult`: every
  node is then drawn at the rectangle the layout pass computed, so every **Layout** property is drawn
  as laid out. Without a layout (or when no node declares a layout property) nodes are drawn one per
  line in document order.
- **Terminal.Gui**: `TerminalGuiProjection` (`StandardBeagle.Strata.Render.TerminalGui`), full screen.
- **Layout**: `YogaLayoutPass` (`StandardBeagle.Strata.Layout.Yoga`), which computes a rectangle in
  cells for every node. Spectre with layout draws these rectangles; Terminal.Gui reads only the layout
  properties its column names.

## Value syntax

| Type | Accepts |
|---|---|
| color | The 16 ANSI names `black`, `red`, `green`, `yellow`, `blue`, `magenta`, `cyan`, `white`, `gray`/`grey`/`brightblack`, `brightred` … `brightwhite` (also spelled `bright-red`); every other CSS Color 4 keyword (`orange`, `rebeccapurple`, …); `transparent`; `#rgb`, `#rgba`, `#rrggbb`, `#rrggbbaa`; `rgb()`/`rgba()` with commas or spaces and `/ alpha`, numbers or percentages (out-of-range values clamp). Names are case-insensitive. |
| length | A number of terminal cells (`2`, `0.5`), a percentage (`50%`), or `auto`. Some properties also take negative numbers or `none`; see the table. |
| track list | Space-separated lengths, where `fr` is allowed: `24 1fr 2fr`. `none` is the empty list. No `repeat()`. |
| number | A finite number (`1`, `-3`, `1.5`). |
| keyword | One of the listed words, case-insensitive; stored in its canonical lower-case spelling. |

The ANSI names are palette entries, not RGB values: `red` asks the terminal for its color 1, so the
terminal theme picks the shade (Spectre writes SGR `31`, or `38;5;1` on a 256-color terminal, never
RGB). This differs from browser CSS,
where `white` is `#ffffff` and `gray` is `#808080`; in Strata `white` is palette entry 7 and `gray`
entry 8. Any other keyword or hex value is an RGB color. `hsl()`, `hwb()`, `currentColor` and other
color functions are not supported: the declaration is dropped.

An alpha of 0 (`transparent`, `#0000`) means "no color": the terminal's default shows through. A
partial alpha is blended (source-over) with the color behind it, since a cell holds one opaque
color: `rgba(255, 0, 0, 0.5)` over a `#0000ff` background draws `#800080`.

- **Spectre with layout**: a background blends with whatever background is already painted in its
  cells (an ancestor's, or an earlier box it covers); a text or border color with the background of
  its cell.
- **Spectre without layout**: a text color blends with the node's own background; nothing else is
  painted behind a node.
- **Terminal.Gui**: a background blends with its ancestors' backgrounds, a text or border color with
  the node's background. A node without a background shows its nearest ancestor's.
- **Nothing behind it**: Terminal.Gui draws black behind everything, so blends with black. Spectre
  cannot know the terminal's background: set `SpectreProjection.TerminalBackground` to blend with
  it; left unset, a color with alpha 0.5 or more draws opaque and one below 0.5 is left out (the
  terminal's default shows).

## Styling properties

| Property | Values | Initial | Inherited | Renderer |
|---|---|---|---|---|
| `color` | color | `transparent` (the terminal's default foreground) | yes | Spectre; Terminal.Gui |
| `background` | color | `transparent` (no background) | no | Spectre (behind the text; with layout, over the whole box); Terminal.Gui |
| `font-weight` | `normal`, `bold`; `100`–`500` and `lighter` read as `normal`, `600`–`900` and `bolder` as `bold` | `normal` | yes | Spectre; Terminal.Gui |
| `font-style` | `normal`, `italic`; `oblique` reads as `italic` | `normal` | yes | Spectre; Terminal.Gui |
| `text-decoration` | `none`, `underline`, `strikethrough`; `line-through` reads as `strikethrough` | `none` | yes | Spectre; Terminal.Gui |
| `text-align` | `left`, `right`, `center` | `left` | yes | Spectre with layout: aligns each line of a text leaf in its content box |
| `wrap` | `wrap`, `nowrap` | `wrap` | yes | Layout: whether a text leaf's measured height counts wrapped lines. Spectre with layout: whether its text wraps to the box |
| `overflow` | `visible`, `hidden`, `ellipsis` | `visible` | no | Spectre with layout: `visible` lets text spill past the box; `hidden` clips the node's text and all its descendants to its padding box; `ellipsis` clips the same way and ends each of the node's own cut lines with `…`. Without a layout it has no effect |
| `padding-top`, `padding-right`, `padding-bottom`, `padding-left` | length, not negative | `0` | no | Layout; Spectre with layout. Without a layout Spectre draws it only inside a `Dialog`/`Modal`/`Popup` |
| `margin-top`, `margin-right`, `margin-bottom`, `margin-left` | length, negative allowed | `0` | no | Layout; Spectre with layout |
| `border-style` | `none`, `solid`, `double`, `dashed`, `dotted`, `rounded`, `heavy`, `ascii`; `hidden` reads as `none`; `groove`, `ridge`, `inset`, `outset` read as `solid` | `none` | no | Spectre: a box around the node (`dashed` and `dotted` draw solid). Terminal.Gui: the view's border (`ascii` draws single lines). Layout: one cell on every side. A `Dialog`/`Modal`/`Popup` keeps its own frame |
| `border-color` | color | `transparent`, which draws the border in the node's `color` | no | Spectre; Terminal.Gui |

`text-decoration` inherits here, unlike CSS. CSS draws an ancestor's decoration through its
descendants' text; a terminal can only do that by inheriting, so in Strata a descendant can turn it
off with `none`.

### Shorthands

A shorthand is expanded by the stylesheet parser into its longhands, with the same `!important`. A
later longhand overrides one side of an earlier shorthand, and a later shorthand resets every side.
The cascade stores only longhands: read `padding-left`, not `padding` (reading `padding` throws
`InvalidCastException`).

| Shorthand | Sets | Value |
|---|---|---|
| `padding` | `padding-top`, `-right`, `-bottom`, `-left` | 1 to 4 lengths, in CSS order: all; top/bottom right/left; top right/left bottom; top right bottom left |
| `margin` | `margin-top`, `-right`, `-bottom`, `-left` | the same; negative values allowed |
| `border` | `border-style`, `border-color` | a style, a color and a width, each optional, in any order. A terminal border is one cell wide, so a width (`thin`, `medium`, `thick`, a number) changes nothing unless it is `0`, which sets `border-style: none`. An omitted part is reset to its initial value. |

## Layout properties

None of these inherit.

| Property | Values | Initial | Renderer |
|---|---|---|---|
| `display` | `block`, `flex`, `grid`, `none` | `block` | Layout; Spectre with layout. Spectre without a layout also leaves out `display: none` nodes |
| `flex-direction` | `row`, `row-reverse`, `column`, `column-reverse` | `row` | Layout; Spectre with layout |
| `flex-wrap` | `nowrap`, `wrap`, `wrap-reverse` | `nowrap` | Layout; Spectre with layout |
| `align-items` | `stretch`, `flex-start`, `center`, `flex-end`, `baseline` | `stretch` | Layout; Spectre with layout |
| `justify-content` | `flex-start`, `center`, `flex-end`, `space-between`, `space-around`, `space-evenly` | `flex-start` | Layout; Spectre with layout |
| `flex-grow` | number | `0` | Layout; Spectre with layout |
| `flex-shrink` | number | `1` | Layout; Spectre with layout |
| `flex-basis` | length, not negative | `auto` | Layout; Spectre with layout |
| `width`, `height` | length, not negative | `auto` | Layout; Spectre with layout. Terminal.Gui: cells, for `position: absolute` nodes and dialogs |
| `min-width`, `min-height` | length, not negative | `auto` | Layout; Spectre with layout |
| `max-width`, `max-height` | length, not negative, or `none` | `auto` (`none`) | Layout; Spectre with layout |
| `position` | `static`, `relative`, `absolute` | `static` | Layout; Spectre with layout, which paints `absolute` children after (over) their in-flow siblings. Terminal.Gui places `absolute` children at `top`/`left` |
| `top`, `right`, `bottom`, `left` | length, negative allowed | `auto` | Layout; Spectre with layout. Terminal.Gui: `top` and `left`, in cells |
| `z-index` | number | `0` | Spectre with layout and Terminal.Gui: paint order of overlapping siblings (higher on top) |
| `gap` | length, not negative | `0` | Layout; Spectre with layout |
| `row-gap`, `column-gap` | length, not negative | `auto` (unset, so `gap` applies) | Layout; Spectre with layout |
| `grid-template-columns` | track list | none | Layout; Spectre with layout |
| `grid-template-rows` | track list | none | Layout; Spectre with layout |

`display: grid` is laid out as a wrapping flex row: each child gets the width of its column's track
and the height of its row's track, and a new row starts after the last column, so cells flow row by row. Spanning and named lines are not
supported. `flex`, `flex-flow`, `align-content`, `align-self`, `order` and `grid-area` are not
properties in Strata.

With a layout the Spectre projection draws each node at its computed rectangle: its background over
the whole box, then its border, then its text (a leaf, inside its border and padding, wrapped to the
content width) or its children (in document order, then `position: absolute` children by
`z-index`). Text that does not fit spills past the box unless `overflow` says otherwise. Read the
rectangles from `ComputeLayout` (or `YogaLayoutPass.Compute`) if you draw them yourself.

## Interaction property

| Property | Values | Initial | Inherited | Read by |
|---|---|---|---|---|
| `command` | one or more `"name" when "event"` items, comma-separated | none | no | `InteractionHost` |

```css
Table           { command: "navigate-down" when "key.j", "navigate-up" when "key.k"; }
Process:focused { command: "toggle-select" when "key.space"; }
```

`command` is **additive**, unlike every other property: every matching rule contributes its
bindings, and none overrides another. Both names must be quoted. The event names a host's input
source produces; `TerminalGuiInputSource` produces `key.<name>` (`key.j`, `key.space`, `key.enter`,
`key.ArrowDown`, `key.ctrl+c`, `key.shift+tab`, `key.f1`, …). When an event fires, the host calls the
handler registered under the command's name once for every node that carries a matching binding,
with that node as `CommandContext.Node`. The [Terminal.Gui tutorial](tutorial-terminal-gui.md) shows
the whole loop.

## CSS-wide keywords

`initial`, `inherit`, `unset` and `revert` (any case) are valid for every property and never reach
its descriptor. They take part in the cascade like any value (specificity, `!important`, order) and
resolve when the computed value is read:

| Keyword | Computed value |
|---|---|
| `initial` | The property's initial value |
| `inherit` | The parent's computed value, for any property, inherited or not; the initial value at the root |
| `unset` | `inherit` for an inherited property, `initial` for the others |
| `revert` | Same as `unset`: Strata has one cascade origin, so there is no user-agent style to fall back to |

A keyword on a shorthand applies to every longhand. `revert-layer` is not a keyword (there are no
layers) and is handed to the descriptor like any other text. `GetOrigin` reports a keyword as
`Declared` by the rule that declared it. `command` ignores keywords.

## Declarations

- `!important` beats every normal declaration, whatever the specificity.
- Property names are case-insensitive (`COLOR: red` works). Values are passed to the descriptor as
  written, quotes included.
- A declaration that does not parse is dropped with a diagnostic naming the file, line and column;
  the rest of the rule still applies:

  ```
  s.css:1:58: Unknown property 'colr'
  s.css:1:76: Invalid value for 'color': Hex color '#12345' must have 3, 4, 6, or 8 digits
  ```

- At-rules (`@media`, `@import`, …) are skipped with a diagnostic.

## Writing your own property

A property is an `IPropertyDescriptor`: a name, whether it inherits, an initial value and a `Parse`
method. `Strata.Core.Properties` has ready-made descriptors to build on:
`EnumPropertyDescriptor`, `LengthPropertyDescriptor`, `NumberPropertyDescriptor`,
`TrackListPropertyDescriptor`, and `BoxShorthandPropertyDescriptor` for a four-sided shorthand.

```csharp
registry.Register(new EnumPropertyDescriptor(
    "icon", initial: "none", inherits: false, allowedValues: ["none", "folder", "file"]));
```

`Parse` throws `FormatException` for an invalid value; the stylesheet parser turns that into a
diagnostic and drops the declaration. Read the value with `GetComputed<EnumValue>(node, "icon")`.
