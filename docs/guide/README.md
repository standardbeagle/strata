# Strata guide

Strata styles any tree of objects with CSS-style selectors and a cascade, then hands the computed
values to a renderer. These pages are for people using it; the numbered documents in `docs/` are the
design (specification, technical design, plan).

| Page | What it covers |
|---|---|
| [Quickstart](quickstart.md) | Install, style a tree, render it: C# and the PowerShell module |
| [Selector reference](selectors.md) | Every CSS selector, combinator, pseudo-class and attribute operator, the `[expr]` predicate DSL, JSONPath selectors, specificity, and what is not supported |
| [Property reference](properties.md) | Every property: values, initial value, inheritance, which renderer draws it; CSS-wide keywords; shorthands |
| [Tutorial: style PowerShell output](tutorial-powershell.md) | Turn a cmdlet's objects into elements and style them with a stylesheet |
| [Tutorial: JSON with Spectre and JSONPath](tutorial-json-spectre.md) | Render a JSON document, styled by CSS and by JSONPath rules |
| [Tutorial: an interactive Terminal.Gui app](tutorial-terminal-gui.md) | Focus, selection and stylesheet-bound keys in a full-screen app |

Each tutorial is a program under [`samples/`](../../samples) that CI builds and runs, and every output
shown in these pages was captured by running it.

## Packages

| Package | Use it for |
|---|---|
| `StandardBeagle.Strata.Abstractions` | The contracts: `ITreeNode`, `ISelector`, `IPropertyDescriptor`, `ICascadeResult`, `IProjection<T>` |
| `StandardBeagle.Strata.Core` | The cascade engine (`Cascade`, `PropertyRegistry`, `Rule`, `Stylesheet`) |
| `StandardBeagle.Strata.Css` | CSS selectors and the stylesheet parser |
| `StandardBeagle.Strata.JsonPath` | JSONPath selectors |
| `StandardBeagle.Strata.Properties.Styling` | The styling and layout properties |
| `StandardBeagle.Strata.Layout.Yoga` | The flexbox/grid layout pass, in terminal cells |
| `StandardBeagle.Strata.Render.Spectre` | Inline console output through Spectre.Console |
| `StandardBeagle.Strata.Render.TerminalGui` | Full-screen output through Terminal.Gui 2 (`net10.0`) |
| `StandardBeagle.Strata.Interaction` | The `command:` property, input events, focus and selection |
| `StandardBeagle.Strata.Adapters.JsonNode` | `System.Text.Json` nodes as a tree |
| `StandardBeagle.Strata.Adapters.PSObject` | PowerShell objects as a tree |
| `StandardBeagle.Strata.Dsl`, `StandardBeagle.Strata.Dsl.TerminalGui` | The element model and hosts behind the PowerShell module |

All packages are prereleases: add `--prerelease` to `dotnet add package`. Libraries target `net8.0`
and `net10.0`, except the two Terminal.Gui packages (`net10.0` only).
