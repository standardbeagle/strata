# Changelog

All notable changes to Strata are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).
Packages are published to NuGet under the `StandardBeagle.Strata.*` prefix; the version is
derived from git tags via [MinVer](https://github.com/adamralph/minver) (tag prefix `v`).

## [Unreleased]

The public API is tracked and documented ahead of 1.0. Breaking changes are marked under **Changed**.

### Added

- **`JsonPathLimits`**: `new JsonPathSelectorLanguage(limits)` sets the bounds a JSONPath is checked
  against; the defaults are unchanged.
- **The `i` and `s` flags of attribute selectors** (`[lang=en i]`); `i` compares ASCII case-insensitively.
- `LengthSyntax.NoAuto`, and a `minimum` for `NumberPropertyDescriptor`.
- **Benchmark suite** (`benchmarks/Strata.Benchmarks`, BenchmarkDotNet 0.15.8, tech-design §10.4): a
  seeded 100-rule sheet (type, class, id, attribute, pseudo-state, structural, descendant, child,
  sibling, `:not`/`:is`/`:where` and `:has` selectors) over 1k/10k/100k-node trees; full re-cascade
  against `Cascade.Update` for a pseudo-state toggle, class toggle and attribute change, each checked
  against a fresh cascade before it is timed; the Spectre projection next to the cascade; the Yoga
  layout of a flexbox table. `--alloc-breakdown` prints where a cascade's bytes go. Results, machine
  and the command to reproduce: [docs/benchmarks.md](docs/benchmarks.md). A `benchmarks` workflow
  runs it on demand (`workflow_dispatch`), not on every push. `CascadeBudgetTests` keep the budgets
  with deterministic counts (bytes allocated, `Matches` calls), never timings.
- **`:has()` no longer makes every incremental update a full recompute.** `SelectorReach.Descendants`
  (`:has(x)`, `:has(> x)`) and `SelectorReach.FollowingSiblings` (`:has(+ x)`, `:has(~ x)`) replace
  `Unbounded` for a `:has()` whose argument reads only the anchor's descendants or later siblings
  (anything else, such as `:has(:is(.a .b))`, stays `Unbounded`). A class, pseudo-state or attribute
  change on N then recomputes N's ancestors (or earlier siblings) and follows the paths out of them
  whose source compound holds a `:has()` (`SelectorPath.SourceReadsBelow`, a new optional
  constructor parameter). An insertion or removal under such a sheet still recomputes the tree. On the
  benchmark tree a `:hovered` toggle went from re-matching all 16,050 candidate rules to 243.
- **Strata.PowerShell on the PowerShell Gallery.** `publish.yml` packs the module with
  `Publish-PSResource`, installs that package and smoke-tests it on PowerShell 7.4, 7.5 and 7.6 (Linux
  and Windows), then pushes it to the Gallery when the `PSGALLERY_API_KEY` secret is set (otherwise it
  skips with a notice). The manifest's `ReleaseNotes` points at the tag's CHANGELOG, `LicenseUri` at the
  repository's LICENSE, and it carries more search tags.
- **Release versioning dry run**: `scripts/check-release-version.sh <version>` packs everything with
  `MinVerVersionOverride` and checks the NuGet versions and the module's `ModuleVersion`/`Prerelease`;
  CI runs it for `1.0.0` (stable, no prerelease) and `1.0.0-rc.1` (module prerelease `rc1`).
- `SECURITY.md` (private reporting through GitHub security advisories), `CONTRIBUTING.md`, Dependabot
  (NuGet and GitHub Actions, weekly, grouped), issue and pull request templates.
- **User guide (`docs/guide/`)**: a quickstart (C# and PowerShell), a selector reference, a property
  reference and three tutorials (styling PowerShell output, JSON with Spectre and JSONPath, an
  interactive Terminal.Gui app). Each tutorial is a sample CI builds and runs:
  `samples/Strata.Demo.Quickstart`, `samples/Strata.Demo.JsonReport`,
  `samples/Strata.Demo.PowerShell/style-files.ps1`, and `samples/Strata.Demo.TerminalGui`, which
  gains selection (`:selected`, space) and a scripted headless mode (`--keys`). A test checks the
  property reference against the registered descriptors. The package READMEs link the guide and
  their examples compile.
- **Public API tracking.** Every packable library references `Microsoft.CodeAnalysis.PublicApiAnalyzers`
  (`Directory.Build.targets`) and carries `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`, one
  pair for both target frameworks (no surface differs between `net8.0` and `net10.0`). Until 1.0 the
  whole surface is in `Unshipped` and `Shipped` is empty, since nothing before 1.0 is a compatibility
  promise; releasing 1.0.0 moves it to `Shipped`, after which removing or changing a shipped member
  fails the build.
- **Every public type and member has XML docs.** `CS1591` is no longer suppressed for libraries (tests
  and samples still turn it off); docs give parameters, return values, exceptions thrown and, where
  it matters, thread-safety.
- **NuGet package validation** (`EnablePackageValidation`) on pack. There is no baseline version yet:
  the breaking changes below would only be suppressed against 0.1.0-alpha.6. 1.0.0 becomes the baseline.

- `SpectreProjection.TerminalBackground`: the terminal's background color, when known, for blending
  partially transparent colors with nothing opaque behind them. `CellText.Wrap` returns the lines a
  text is drawn as (the lines `CellText.Measure` counts). `Show-StrataView -ForceColor`, and
  `StrataConsole.RenderToConsole`/`RenderLines` behind it.

### Changed

- `padding` no longer takes `auto`, and `flex-grow`/`flex-shrink` no longer take negative numbers, as in
  CSS: the declaration is dropped with a diagnostic.
- `StrataElement` moves a child that already has a parent instead of listing it under both, and refuses
  to add an element under itself or one of its descendants.
- **Cascade performance** (results unchanged; the Update-equals-Compute property test and the AngleSharp
  differential test pass as before): a node's result keeps exact-size arrays instead of a list and a
  dictionary, and nodes that match the same rules share them; the walk reuses its work lists and, on
  a full cascade, the result table itself as its visited set; `TreeQueryScope` keeps the last closed
  scope's tables (capacity capped) for the thread's next query instead of regrowing them; the
  descendant-combinator memo reuses its scratch list; `CssSelector.Summary` is cached until its
  `PseudoClassRegistry` changes; incremental updates start a dependency path only at a node with the
  source compound's id and classes (a class the batch toggles counts as present), not every node of
  its kind. A 1k-node, 100-rule cascade takes 1.53 ms and allocates 750 KB, from 4.56 ms and 3.89 MB.
- CI builds and tests on macOS as well as Linux and Windows, and smoke-tests the module on Windows
  PowerShell 7.6 too. The module smoke jobs now install the Gallery package instead of importing the
  build output.
- **Breaking: `Try*` out parameters are nullable and annotated.** `IPropertyRegistry.TryGet` and
  `PropertyRegistry.TryGet` (`out IPropertyDescriptor?`), `ICommandRegistry.TryGet` and
  `CommandRegistry.TryGet` (`out CommandHandler?`), `KeyBindingMap.TryGetCommand` (`out string?`),
  `TerminalGuiProjection.TryGetView` (`out View?`) and `CascadeKeywordValue.TryParse`
  (`out CascadeKeywordValue?`) carry `[NotNullWhen(true)]`; `ICascadeResult.TryGetComputed` carries
  `[MaybeNullWhen(false)]`. Callers that test the result compile unchanged; an implementation of one
  of the interfaces must update its signature.
- **Breaking: overloads that only added a trailing argument are one method with an optional
  parameter** (source-compatible, binary-breaking): `EnumPropertyDescriptor(…, aliases = null)`,
  `LengthPropertyDescriptor(…, syntax = Negative | Fr)`, `SelectorSummary(…, paths = null,
  ancestors = null)`, `CssStylesheetParser(selectors, properties, options = null)` and
  `YogaLayoutPass.Compute(…, textSelector = null)`.
- **Breaking: `YogaLayoutPass` is a static class.** It had only static members.

Hardened for untrusted input: stylesheets, selectors and binding paths from a config file, and trees
from anywhere. Spec §5.6 lists what each API does with any input and every limit.

### Security

- **`[expr]` predicates can no longer call arbitrary methods.** Any public instance method of a node's
  underlying object, and of what its members return, could be called from a stylesheet once
  `CssPredicates.Enable()` was on: `[Handle.Kill()]`, `[Name.GetType().Assembly…]` into reflection,
  `[Name.PadLeft(2000000000)]` to exhaust memory. Calls are now limited to `ToString()`, `Equals(x)`,
  `CompareTo(x)` and pure, non-growing string methods (`StartsWith`, `Contains`, `Substring`,
  `ToLower`, `Trim`, …); any other call does not match.
- **JSONPath `match()` and `search()` run in linear time.** JsonPath.Net built a backtracking regex
  with no timeout from the pattern, which may come from the document: `match(@.s, '(a+)+')` against
  5000 `a`s and a `!` never finished. Strata registers both functions (process-wide, in JsonPath.Net's
  `FunctionRepository`) on the `RegexOptions.NonBacktracking` engine.
- **JSONPath paths are bounded before JsonPath.Net parses them** (`Strata.JsonPath`, and the
  `Strata.Dsl` binding paths): at most 12 nested `(`/`[` (its parser re-parses a nested filter once per
  alternative it tries, doubling per level, and recurses), 2 descendant segments, 64 logical
  operators, 128 segments, and a fan-out (product of `[a,b,…]` list sizes) of 16. Past a limit is a
  `FormatException`.

### Fixed

- **`[expr]` names read the node's attributes** (JSON properties, PowerShell properties, hashtable keys)
  before the members of the underlying object; NaN counts as false.
- `Specificity` orders extreme values correctly, a `default(MatchContext)` has empty captures, and a track
  list takes `none` in any case.
- `PsObjectTreeAdapter` may wrap and enumerate on several threads at once.
- The interactive Terminal.Gui host shows the stylesheet's diagnostics instead of dropping them.
- **An `[expr]` predicate that cannot be evaluated no longer throws out of the cascade.** A member the
  node's type lacks (`MissingMemberException`), a getter that throws, or a value that is not a number
  (`[Cpu > 5]` with `Cpu = "n/a"`) now makes the predicate not match; one selector meets many types.
- **An integer literal in an `[expr]` predicate is an `int` when it fits** (it was always a `long`,
  so `Name.Substring(0, 3)` found no method to call).
- **JSONPath evaluation no longer throws or overflows.** An invalid regex in `match()`/`search()`
  threw `TargetInvocationException` out of `Matches`/`Find` (now false, as RFC 9535 says), and `..`
  over a very deep document overflowed the stack (a document deeper than 256 levels now matches
  nothing). A malformed path that made JsonPath.Net throw something other than `PathParseException`
  is now a `FormatException` too.
- **`match()` anchors the whole pattern**: `ab|cd` matched any string starting `ab` or ending `cd`,
  and `ab` matched `"ab\n"` (four RFC compliance-suite cases that were listed divergences now pass).
- **Nested `:has()` is polynomial.** An inner `:has()` re-walked its subtree for every outer
  candidate, O(nodes<sup>levels</sup>), and outside a cascade even single-compound `:has()` was not
  memoised. Each (relative selector, anchor) is now answered once per `TreeQueryScope`, a walk under
  `:has()` stops at the anchor's parent, and `CssSelector.Matches` opens a scope for a selector that
  uses `:has()`.
- **`CssSelector.Find` answers sibling questions in O(1).** It opened no `TreeQueryScope`, so
  `:last-child`, `:nth-child()` and `+`/`~` walked the parent's children for every child (O(n²) over
  n siblings). The walk now runs inside one scope when the result is first enumerated.
- **A selector with many distinct compounds summarises in linear time** (its ancestor keys were
  de-duplicated with `List.Contains`, O(compounds²)).
- **A stylesheet reports at most `CssStylesheetParser.MaxDiagnostics` (1000) problems per source**,
  then one saying the rest were not reported: a megabyte of `;` made a million diagnostics.
- **`StrataStore.Set`/`Append` with a value that contains itself** (a hashtable holding itself)
  recursed until the process died; it, a value nested more than `StrataStore.MaxValueDepth` (64)
  deep, and a path of more than 64 segments (`a.a.a…` 100k long overflowed the stack inside
  System.Text.Json) are now an `ArgumentException` and leave the store unchanged.
- **`StrataBinder.Apply` walks the element tree iteratively** (it recursed per level), and a bound
  object too deep to serialize binds as empty text instead of throwing (the interactive host too).
- **`PsObjectTreeAdapter` trees stop at `MaxDepth` (1000) levels.** Following a long object chain
  went as deep as the graph, and the cycle check walked to the root for every child (O(depth²)).
- **The Spectre projection draws the layout it is given.** With a size or a `LayoutResult`, every
  node is drawn at its computed rectangle: `display: flex` rows side by side (they were one item per
  line), padding, margins, `width`/`height`, alignment and gaps (they were ignored outside dialogs
  and containers of absolute children), and `display: none` nodes are left out (they were drawn, with
  or without a layout). A `background` fills its whole box and `text-align` aligns every text leaf.
- **`overflow` is drawn** (it was parsed but never read): with a layout, `hidden` clips a node's text
  and its descendants to its padding box, and `ellipsis` also ends each cut line of its own text
  with `…`. Without a layout it has no effect.
- **Partially transparent colors blend** instead of drawing opaque (`rgba(255, 0, 0, 0.5)` was solid
  red), in both renderers: with the background behind them where it is known; with
  `TerminalBackground` (Spectre) or black (Terminal.Gui) otherwise; and in Spectre with neither, at
  least half opaque draws opaque and less draws nothing.
- **Terminal.Gui draws `font-weight`, `font-style`, `text-decoration` and `border`** (text styles on
  the view's attributes; the Border adornment in the `border-style`'s line style and `border-color`).
  A node without a background now shows its ancestor's instead of black.
- **`Show-StrataView` writes color only to a terminal**: piped into another command it sends plain
  text lines down the pipeline, and with `NO_COLOR` set or standard output redirected it writes plain
  text; `-ForceColor` keeps the escape sequences. The module registers the layout properties (each
  drew "Unknown property") and lays its output out across the console's width, as `Start-StrataApp`
  does; `Show-StrataApp` registers them too.

## [0.1.0-alpha.6] — 2026-12-02

CSS-wide keywords, of-type selectors, box shorthands, borders and flex-wrap; faster cascade updates on
sibling selectors and deep trees; absolute children overlay their container; Terminal.Gui 2.6.0; a packaged
PowerShell module for pwsh 7.4+; the 16 ANSI colour names keep the terminal's palette. Breaking changes are
marked under **Changed**.

### Added

- **`SelectorSummary.Paths` and `SelectorSummary.Ancestors` (Strata.Abstractions)**, with
  `SelectorPath`, `SelectorStep`, `SelectorCombinator` and `SelectorKeys`. A selector can say how
  its match reads other nodes (from a node satisfying a compound, steps by descendant, child, next
  sibling or later sibling to the subject, each landing on a node with the next compound's kind, id
  and classes) and which keys its subject's ancestors must carry. `CssSelector` describes both. The
  existing four-argument constructor is unchanged and describes neither.
- **CSS-wide keywords `initial`, `inherit`, `unset` and `revert` for every property** (CSS Cascade
  4 §7.3). `CssStylesheetParser` stores them as a `CascadeKeywordValue` (Strata.Abstractions)
  without calling the descriptor, and the cascade resolves them when a computed value is read:
  `inherit` takes the parent's computed value for any property (the initial value at the root),
  `unset` inherits an inherited property and resets any other, `initial` gives the descriptor's
  initial value. `revert` acts as `unset`: Strata has one cascade origin, so there is no
  user-agent or user style to roll back to. A keyword takes part in the cascade like any value
  (specificity, `!important`, order) and incremental updates need nothing extra.
- **Shorthand properties** (`IShorthandPropertyDescriptor`, Strata.Abstractions;
  `ShorthandValue`, `BoxShorthandPropertyDescriptor`, `ShorthandTokens`, Strata.Core). The parser
  stores a shorthand as one declaration per longhand, in place, so a later longhand overrides one
  side and a later shorthand resets them all; a longhand the value omits gets its initial value.
- **`padding` and `margin` take 1 to 4 values**, CSS order (all; top/bottom right/left; top
  right/left bottom; top right bottom left), and have per-side longhands `padding-top`,
  `padding-right`, `padding-bottom`, `padding-left` and the `margin-*` four. The Yoga layout pass
  applies each side.
- **Borders: `border-style`, `border-color` and the `border` shorthand.** `border-style` is
  `none` (initial), `solid`, `double`, `dashed`, `dotted`, or the terminal styles `rounded`,
  `heavy`, `ascii` (`hidden` reads as `none`; `groove`/`ridge`/`inset`/`outset` as `solid`). A
  border takes one cell on every side in the Yoga layout pass, and the Spectre projection draws it
  as a box around the node (dashed and dotted draw solid), in `border-color` or, when that is the
  initial `transparent`, the node's `color` (CSS's `currentcolor`). `border: <style> <color>
  <width>` in any order; a width is accepted and ignored except `0`, which draws no border. Not
  supported: per-side borders, `border-width`, `border-radius`, and drawing in the Terminal.Gui
  projection.
- **`flex-wrap: nowrap | wrap | wrap-reverse`** for `display: flex` containers, through the Yoga
  layout pass. A wrapping container's lines share its free cross space, as CSS's initial
  `align-content: normal` does (Yoga's default is `flex-start`).
- **Selectors `:first-of-type`, `:last-of-type`, `:only-of-type`, `:nth-of-type()`,
  `:nth-last-of-type()` and `:nth-last-child()`.** "Type" is the node's `Kind` (a kind-hierarchy
  entry does not make two kinds one type); a node without a parent is first, last and only of its
  type. Inside a cascade each parent's per-kind positions are computed once. They report
  `SelectorReach.SiblingPosition` for incremental updates.
- **Attribute operators `~=` (one of the value's whitespace-separated words) and `|=` (the value,
  or the value followed by `-`)**, with Selectors 4 edge cases: an empty word, or a word with
  whitespace, matches nothing.
- The AngleSharp differential test generates the new pseudo-classes and operators, so AngleSharp
  checks them on the same 10,000 random selectors.
- **The `Strata.PowerShell` module is built and smoke-tested.** `src/Strata.PowerShell/Strata.PowerShell.csproj`
  lays the module out in its build output: the manifest with `ModuleVersion` and `Prerelease` stamped
  from the git tag by MinVer (`v0.1.0-alpha.6` → `0.1.0` + `alpha6`), the script module, and every
  assembly it needs, all `net8.0`, so one build loads on PowerShell 7.4 (.NET 8), 7.5 (.NET 9) and
  7.6+ (.NET 10). A small `Strata.PowerShell.dll` (the manifest's `NestedModules`) lets PowerShell
  bind the Strata assemblies' dependencies from the module folder. CI builds it (`Strata.PowerShell`
  artifact) and imports it and renders with it on pwsh 7.4, 7.5 and 7.6 (and 7.4 on Windows); a
  release tag's `publish` run attaches `Strata.PowerShell-<version>.zip`. It is not pushed to a
  gallery: nuget.org is not a module repository and the PowerShell Gallery needs an API key the repo
  does not hold (the module README says how to publish by hand). The demos import the built module.
- **ANSI color names keep their palette entry.** `ColorValue.AnsiIndex` (0–15) is set for the 16 ANSI
  names (`red`, `brightblue`, `gray`/`grey`, …; `ColorValue.Ansi(n)` builds one), and the Spectre
  projection hands that entry to Spectre instead of the VGA RGB, so the terminal's own theme picks
  the shade: `color: red` on a 24-bit console was `ESC[38;2;170;0;0m` and is now `ESC[38;5;1m` (Spectre
  writes palette colors in 8-bit form there; terminals draw entries 0–15 from their theme), and on a
  16-color console `ESC[31m`. Hex, `rgb()` and the other CSS keywords stay RGB (`#aa0000` is still
  `ESC[38;2;170;0;0m`). A name and its RGB value are now different `ColorValue`s (`red` ≠ `#aa0000`).
  The Terminal.Gui projection is unchanged: Terminal.Gui v2's `Color` is RGB only.

### Changed

- **`Cascade.Update` follows dependency paths** (spec §4.3). A change re-cascades the changed node
  and the nodes its selectors' paths reach, instead of every later sibling and its subtree whenever
  the sheet has a sibling combinator. A `:selected` toggle on row 10 of the 51-node table in
  `InteractiveSessionUpdateTests` (sheet with `Row:focused + Row`) re-matches rows 10 and 11: 11
  `Matches` calls, where it re-matched every row from 10 on (220 of a compute's 277). `.a ~ .b`
  re-matches only the later `.b` siblings (29 calls instead of 789 on 400 siblings); `A + B C` only
  the `C` cells under the next sibling (and the changed node's own, 41 calls instead of 357). Insertions also re-cascade the
  next sibling; removals, whose old position is not known, every remaining child a path's first sibling step admits. A sheet
  with a rule that does not describe its paths keeps the reach-based update. Results equal a fresh
  compute.
- **Deep trees cost O(nodes), not O(nodes × depth)** (spec §4.4), counted in ancestor steps and
  `Matches` calls: a result memoises inherited-value resolution (CSS-wide keywords included) per (node,
  property), thread-safely;
  the cascade keeps an exact ancestor filter of kinds, ids and classes and skips a rule like
  `.absent .x` without matching; inside a cascade the CSS matcher memoises "an ancestor matches the
  rest of the selector" for descendant combinators, and "a descendant matches" for a one-compound
  `:has(x)`. On a 1001-node chain: reading an inherited value on every node takes 1,000 ancestor
  steps instead of 500,500; a compute with `.top .x`, `.absent .x` and `.x .x .x` takes 5,001
  instead of 1,005,002 (and 1,999 `Matches` calls instead of 3,000); `N:has(.p)` enumerates 2,999
  children instead of 501,500.
- **Breaking: `padding` and `margin` are now shorthands.** The cascade stores only their longhands, so
  `GetComputed<LengthValue>(node, "padding")` no longer gives the padding (a shorthand's
  computed value is its `ShorthandValue` initial, and the cast fails): read `padding-top` and the
  other sides. A `Declaration("padding", …)` built in code is no longer read by the layout pass.
- **Breaking: `Show-Styled` is now `Show-StrataView`** (Strata.PowerShell), so every verb-noun command in the
  module carries the `Strata` prefix. ps-bash ships its own `Show-Styled`/`Format-Styled`, and
  importing both modules made one shadow the other. No alias keeps the old name.
- **Absolute children in the Spectre projection overlay the content** instead of being drawn on
  lines of their own below it. With a layout, a container with `position: absolute` children is
  composed on a grid of terminal cells: its in-flow children first (inside its cell `padding`), then
  each absolute child painted over them at its layout rect, in ascending `z-index` (the later
  sibling on top among equals). A badge at `top: 1; left: 5` now replaces the cells of row 1 from
  column 5; a popup dialog covers the rows under it. Cells are split by Unicode scalar with
  `CellText` widths, and painting over half of a wide character blanks its other half. Text is
  sanitised before it is painted, so control and bidi characters stay replaced. The grid is at least
  as tall as the container's box. In a container with a CSS `border` the grid is its padding box:
  absolute children overlay inside the border (`top`/`left` count from it) and the box is drawn the
  width the layout gave it.
- **A dialog's measured box is the panel drawn for it.** `SpectreProjection.ComputeLayout` reserves
  a `Dialog`/`Modal`/`Popup` node's frame: 2 cells on every edge (the border and a blank cell inside
  it) on top of any declared cell padding (per side), and a `min-width` of the title's width plus 4 so the
  title is not cut. Before, a dialog leaf was measured by its text alone, so `Delete file?` laid out
  12×1 while the panel drew 16×3 over the next sibling. With a layout the panel is drawn the size of
  the box (its `Width`), with the blank cell inside the border on every side and its content where
  the layout put it. A stylesheet that declares no layout property still gets a trivial layout and
  the unchanged document-order rendering. Pass `Project` the layout from `ComputeLayout`; a layout
  from `YogaLayoutPass` directly has no room for the frame. A CSS `border` on a dialog is not
  another ring: the layout pass's border cell is where the frame is drawn, so only the blank cell is
  added on top of it, and the frame stays rounded.
- **Terminal.Gui 2.6.0** (latest stable, MIT) replaces the `2.0.0-prealpha.216` pin. It ships
  `net10.0` only, so `Strata.Render.TerminalGui` and `Strata.Dsl.TerminalGui` now target `net10.0`
  only (PowerShell 7.6+). API moves: the instance application model (`Application.Create().Init()`,
  `app.Run(window)`, `app.RequestStop`, `app.Invoke`, `app.Dispose()` instead of
  `Application.Init/Run/Shutdown` and `Toplevel`), `Scheme` via `View.SetScheme` instead of
  `ColorScheme`, `SubViews`, `MoveSubViewToEnd`, `Button.Accepted`, and a list's `Accepted` (Enter)
  instead of `OpenSelectedItem`. A projected dialog `Window` is no longer flagged `Modal` (2.x makes
  a window modal only when it is run).
- **Strata.PowerShell keeps loading on PowerShell 7.4 and 7.5.** The module stays `net8.0`; the
  full-screen host (`Strata.Dsl.TerminalGui`, Terminal.Gui and its dependencies, all `net10.0`) is
  laid out in the module's `net10.0/` subfolder and loaded the first time `Show-StrataApp` runs,
  which needs PowerShell 7.6+ and on 7.4/7.5 stops with a message saying so. The host loads into an
  `AssemblyLoadContext` of its own (`ModuleAssemblyResolver.LoadTerminalGuiHost`), with every
  dependency bound up front: Terminal.Gui 2.6 references System.Text.Json and
  Microsoft.Extensions.* 11.0 and Wcwidth's net10.0 build, and PowerShell 7.6's default context
  holds the framework's System.Text.Json 10.0 and refuses an 11.0 reference. Strata's own
  assemblies and the framework's are shared with the module (the host takes Strata.Dsl's element
  and store, whose state is a `JsonObject`); the rest come from `net10.0/`. The manifest's
  `RequiredAssemblies` is `Strata.Dsl.dll` alone.
- **Breaking: `TerminalSignalGuard.Install(IApplication app)`** replaces the parameterless `Install()`, which
  stopped the static `Application`.
- Package pins: `Wcwidth` 5.0.2 (Terminal.Gui 2.6 needs ≥ 5.0.2; `CellText` calls its `int`
  overload, which every target has), `Microsoft.Extensions.DependencyInjection.Abstractions` 11.0.0
  (Terminal.Gui 2.6 needs ≥ 11.0.0). The `System.Text.Json` 8.0.5 security pin is removed:
  Terminal.Gui 2.6 brings 11.0.0.

### Fixed

- **Importing Strata.PowerShell with Strata assemblies built for a newer .NET than the running
  PowerShell's fails with a message naming both versions** (a net10.0 `Strata.Dsl.dll` on pwsh 7.4,
  for instance). Before, the import succeeded and every command then failed with "Unable to find
  type [Strata.Dsl…]". The manifest also declares `CompatiblePSEditions = 'Core'`.

## [0.1.0-alpha.5] — 2026-12-02

Layout measures text, and the cascade indexes rules and updates incrementally. Projections lay out
with the text they draw, and the interactive hosts re-cascade only what a change can affect.

### Added

- **`ISummarizedSelector`, `SelectorSummary` and `SelectorReach` (Strata.Abstractions).** An optional
  capability a selector implements to say, without matching, what its subject compound requires
  (`Kind`, `Id`, `Classes`) and which other nodes a match reads (`Reach`: ancestors, preceding
  siblings, sibling position, child presence, or unbounded). `CssSelector` implements it; a selector
  that doesn't (JSONPath) keeps working, unindexed and with full-tree updates.
- **The cascade indexes rules by subject** (tech-design §2.1). Each rule is bucketed by its subject's
  id, else first class, else type; rules with no key or no summary are universal. A node is tested only
  against its candidates, in stylesheet order, so results and precedence are identical to testing
  every rule. The index is cached per stylesheet reference and `Version`. On a 1000-node tree with a
  200-rule sheet, `Compute` makes 22,836 `Matches` calls instead of 200,000.
- **`Cascade.Update` applies tree changes** instead of throwing `NotImplementedException`. It
  re-cascades only the nodes a change can affect given the stylesheet's `SelectorReach` (spec §4.3)
  and falls back to a full recompute for `:has()`, caller-registered pseudo-classes, selectors without
  a summary, and removal of the root. A move is reported as `Removed` then `Inserted`.
  `PseudoClassRegistry.Register` marks the name as caller-defined (unbounded reach), so replacing a
  built-in stays correct.
- **The Yoga layout pass measures text.** `YogaLayoutPass.Compute(root, cascade, available,
  textSelector)` takes the projection's text selector and gives every leaf it returns text for a
  Yoga measure function, so an `auto`-sized text leaf is as wide as its widest line in terminal
  cells and as tall as its line count. Before, a text leaf without a declared `width`/`height` laid
  out with no content size (0×0 in a `flex-start` column). East Asian wide characters and emoji
  count 2 cells, combining marks 0, tabs expand to 8-cell stops. Under a constrained width (a
  stretched column child, a shrunk flex item, `max-width`) the text wraps at whitespace, folding a
  word longer than the line, and the height counts the wrapped lines; `wrap: nowrap` keeps one line
  per `\n`. A declared `width` or `height` still wins. The three-argument `Compute` is unchanged
  and measures nothing.
- **`SpectreProjection.ComputeLayout(root, cascade, size)` and `Project(root, cascade, size)`.** The
  projection runs the Yoga layout pass itself, measuring each leaf by `DrawnText(node)`: the text it
  draws (tabs expanded, control characters replaced, a `Button`'s `[ … ]` chrome), so boxes fit what
  is drawn. An absolute child anchored with `right`/`bottom` and no declared size now ends at its
  container's edge: before, unmeasured (0×0), its text started on the edge and spilled past it. The
  Spectre sample's dashboard uses it.
- **`StrataElement.TakeChanges()` and `StrataCascadeTracker` (Strata.Dsl).** A root element records
  every mutation in its tree as a `TreeChange` once a host starts taking them (inserted children,
  attribute writes that change a value, bound classes, pseudo-states); `StrataCascadeTracker`
  computes once and then calls `Cascade.Update` with those changes. More than 4096 changes between
  takes, or a root with a parent, mean a full compute.
- **`TreeChange`-driven re-cascades in the interactive hosts.** `InteractiveSession.OnPseudoStateChanged`
  updates the previous result with the reported change instead of a full `Compute`;
  `RecascadeCount` still counts one pass per change. `StrataLiveHost` and `StrataInteractiveHost`
  repaint through a `StrataCascadeTracker`, and the Terminal.Gui sample's focus sink updates too.
  Results equal a fresh compute.
- **`CellText`** (`Strata.Layout.Yoga`): `Width`, `ExpandTabs` and `Measure` for text in terminal
  cells. `Strata.Layout.Yoga` now depends on `Wcwidth` 2.0.0 (MIT, the Spectre.Console org's
  East Asian Width tables), the version Terminal.Gui already pulls in.

### Changed

- `StrataElement.SetAttribute` with a value equal to the current one (arrays compared element by
  element) leaves the element unchanged and records no change.
- The Spectre projection expands tabs with `CellText.ExpandTabs`, so its tab stops and the layout
  pass's measurement agree. Text before a tab is measured per code point, and a control
  character in it counts as the 1-cell stand-in the projection draws for it.

## [0.1.0-alpha.4] — 2026-12-02

Fixes from the 2026-11 format evaluation and a conformance deep dive (selectors and cascade checked against
Chromium and AngleSharp, JSONPath against the RFC 9535 compliance suite, layout against Yoga's fixtures).
Several change behaviour, and `CssStylesheetParser.Parse` has a new shape; see **Changed**.

### Changed

- **Breaking: `CssStylesheetParser.Parse` returns a `CssParseResult`, and stylesheet parsing
  recovers from errors, as CSS does.** An unknown property, an invalid value, a bad selector, an
  unknown pseudo-class or an at-rule now drops only that declaration or rule; the rest of the sheet
  applies. Before, any of these threw for the whole sheet. Keeping `IStylesheet Parse(string)` with
  the new meaning would have let callers that relied on the throw compile unchanged and lose their
  error reporting, so the signature changed instead: such a caller no longer compiles.
  `IStylesheet Parse(string)` and `Parse(string, out IReadOnlyList<CssDiagnostic>)` are gone.
  - `Parse(string css, string? sourceName = null)` returns `CssParseResult`: `Stylesheet`,
    `Diagnostics`, `HasErrors`, and `ThrowIfErrors()`, which throws a `CssParseException` for the
    first error or returns the stylesheet.
  - `Parse(IEnumerable<CssSource>)` parses several sources into one stylesheet in cascade order
    (source order, then position: at equal specificity a later source wins). Each source is parsed
    on its own, so an unclosed rule cannot swallow the next one. This replaces renumbering rules by
    hand with `Stylesheet.OrderRules`.
  - `CssDiagnostic(Source, Line, Column, Offset, Length, Severity, Message, Recovery)`. `Message`
    is only the problem (`Unknown property 'colr'`); `Recovery` is what the parser did (`the
    declaration was ignored`). `ToString()` is `source:line:column: message`. A quoted selector or
    value is cut to 80 characters: a diagnostic used to repeat a selector of any length.
  - `CssParseOptions { Strict = true }` still throws at the first problem. `CssParseException` now
    carries the `Diagnostic` (`Line`, `Column`, `Position` and `Reason` remain), and its message no
    longer says the part "was ignored". `CssParseException.ToDiagnostic()` is replaced by `Diagnostic`.
  - `CssParseOptions.IgnoredProperties` drops declarations of the named properties (ASCII
    case-insensitive) without a diagnostic, for a sheet that also carries properties another
    consumer reads, such as `command:`.

  Migration:

  ```csharp
  // Before
  IStylesheet sheet = parser.Parse(css);                          // threw on a bad sheet
  IStylesheet sheet = parser.Parse(css, out var diagnostics);

  // After
  IStylesheet sheet = parser.Parse(css).ThrowIfErrors();          // still throws on a bad sheet
  var result = parser.Parse(css, "theme.css");                    // or: recover and report
  foreach (var d in result.Diagnostics) Console.Error.WriteLine(d); // theme.css:3:5: Unknown property 'colr'
  IStylesheet sheet = result.Stylesheet;

  // Several sheets, built-in first
  var rules = new List<IRule>();                                  // before
  foreach (var css in sheets) rules.AddRange(parser.Parse(css, out _).Rules);
  var sheet = new Stylesheet(Stylesheet.OrderRules(rules), version: 1);
  var sheet = parser.Parse(new[] { new CssSource(builtIn, "built-in"), new CssSource(user, "user.css") })
      .ThrowIfErrors();                                           // after
  ```

- **Later declaration in one rule wins** (CSS Cascade 4 order of appearance):
  `A { color: red; color: blue; }` is blue. The first one won before.
- **The initial `color` is `transparent`** (the terminal's default foreground). Unstyled text no
  longer carries SGR 37 (grey, unreadable on light themes). Projections already treat a transparent
  color as "no color".
- **Unknown pseudo-classes fail at parse time** with their position (`CssParseException`), including
  inside `:not()`/`:is()`/`:where()`/`:has()`, instead of throwing during the first render.
- **Parsed keyword values are canonical** (`BOLD` → `bold`), so projections compare them reliably.
- **`:has()` is anchored at the element tested, and takes relative selectors** (Selectors 4):
  `X:has(A B)` needs the `A` inside `X`; before, an `A` anywhere above satisfied it. New:
  `:has(> a)`, `:has(+ a)`, `:has(~ a)` and lists, `:has(> a, + b)`. Specificity is the most
  specific argument.
- **A node without a parent matches `:first-child`, `:last-child`, `:only-child` and
  `:nth-child(1)`** (Selectors 4 counts inclusive siblings; a browser's root element matches).
  Before, the root never matched them.
- **`CssSelectorLanguage.Parse` rejects an `[expr]` predicate while `CssPredicates` is off**
  (`CssParseException` with its position), as its contract says ("nothing that parses can fail
  later at match time"); it threw on the first `Matches` instead. Typos such as `[Name==x]` or
  `[CPU >= high]` read as `[expr]`, so they now fail where they are written. The stylesheet parser
  already dropped such rules.
- **`[a^=""]`, `[a$=""]` and `[a*=""]` match nothing** (Selectors 4 §6.2); they matched every node
  with the attribute.
- **`rgb()`/`rgba()` follow CSS Color 4** (`ColorValue.Parse`): the space syntax with a slash alpha
  (`rgb(255 0 0 / 50%)`), percentage channels and alpha, fractional channels (rounded), `none`, and
  `rgb()`/`rgba()` with or without alpha. Out-of-range channels and alpha now clamp as CSS does
  (`rgb(300,0,0)` is `rgb(255,0,0)`; it was rejected). `rgba(…, NaN)` and `rgba(…, 1.)`, which used
  to parse (as alpha 0 and 1), are rejected. `hsl()`, `hwb()`, `currentColor` and the other colour
  functions remain unsupported and are rejected with a diagnostic.
- **Lengths and numbers are range-checked as in CSS.** `NaN`, `Infinity` and overflowing numbers
  are rejected everywhere (they reached Yoga as undefined sizes). Negative `width`, `height`,
  `min-*`/`max-*`, `flex-basis`, `padding`, gaps and grid tracks are rejected, and `fr` outside a
  track list (`width: 1fr`, which was silently `auto`); `margin` and `top`/`right`/`bottom`/`left`
  stay signed. `auto` is case-insensitive and `max-width`/`max-height` accept `none`. New
  `LengthSyntax` flags on `LengthPropertyDescriptor` choose the forms a property accepts; the old
  constructor still accepts everything.
- **`text-align` inherits**, as in CSS: `Table { text-align: right }` right-aligns its grid columns.
- **`row-gap` and `column-gap` start as `auto`** ("not set") so that an explicit `row-gap: 0`
  overrides a `gap`; before, only a non-zero longhand took effect.
- `Strata.Dsl`: `StrataStore.Set` to the value already there raises no `Changed`, so a live
  dashboard redraws only when its state changed, not on every write of an unchanged reading.
- `Strata.Adapters.PSObject`: a PSObject listed twice under one parent (or under two parents) is two
  nodes with the right `Parent`, so `:last-child`, `+` and `~` are correct; root wrappers are still
  cached per object.
- `SpectreProjection.ColorSystem` (16/8 colours): a colour keeps its hue sector. The 16 ANSI names
  map to their own palette entry; other colours go to the palette hue nearest their own, then to
  its dark or bright entry. Nearest-RGB sent 111 of a 672-colour test grid a whole sector away
  (`#ffc0c0` pink to yellow, `#c0c0ff` lavender to magenta); none are now more than 30° off.
- **Terminal.Gui: static text no longer takes focus** (`TerminalGuiProjection`). Only `Button`,
  `TextField`, `List` and dialog views are focusable by default, so Tab moves between controls and
  a form starts on its first control, not its heading. A host whose plain rows should take
  Terminal.Gui focus sets the new `Focusable` predicate (the Show-Processes sample does).
- `TerminalGuiInputSource`: named keys carry their modifiers (`key.ctrl+ArrowDown`,
  `key.shift+tab`, `key.ctrl+space`, `key.alt+enter`); before, any modifier on a named key made it
  unmappable. Shift is named for named keys only (letters stay caps-folded). New names:
  `backspace`, `delete`, `insert`, `home`, `end`, `pageup`, `pagedown`, `f1`–`f12`.
- **Full-screen hosts consume only keys a `command:` binding used** (`StrataInteractiveHost`, the
  Show-Processes sample). They used to mark every mappable key handled, which swallowed Tab,
  Enter and the arrows: in `db-query.ps1` focus could not reach the query field or the Run button.
  New: `InteractionHost.DispatchCount`, `StrataInteractiveHost.RouteKey`.
- **`Strata.JsonPath` and `Strata.Dsl` use JsonPath.Net 2.2.0** (was 1.1.6), which brings
  Json.More.Net 2.2.0; both stay plain MIT. No Strata API changes; the RFC 9535 Compliance Test
  Suite result is unchanged (726 of 738 through Strata, 732 for JsonPath.Net alone). Fixes from the
  library: a nodelist function used as an existence test works, nodelist functions nest,
  and a path printed as text, as in the `location` capture, escapes the characters RFC 9535
  requires. JsonPath.Net 3.x is deliberately not used: its NuGet binaries carry the json-everything
  maintenance-fee EULA.

### Added

- Native numeric attribute comparisons `[CPU > 50]`, `>=`, `<`, `<=` (and `[CPU = 50]` compared
  numerically), read through `TryGetAttribute`: AOT-safe, no `CssPredicates.Enable()` needed. With
  `[expr]` enabled, a node without the attribute falls back to `Underlying` as before.
- `:hover` and `:focus`, the CSS spellings of `:hovered` and `:focused`.
- All CSS Color 4 named colours (`orange`, `purple`, `rebeccapurple`, …), case-insensitive colour
  names, `bright-red`-style hyphenated names, `#rgba`, and `transparent`. The 16 ANSI names keep
  their terminal-palette values.
- CSS keyword spellings: `font-weight: 100`–`900`/`bolder`/`lighter`, `font-style: oblique`,
  `text-decoration: line-through`. `EnumPropertyDescriptor` takes an optional alias map.
- `SpectreProjection.ColorSystem`: on a Standard (16) or Legacy (8) colour terminal Strata picks the
  palette entry itself, preserving hue (`#88ccff` → bright cyan, not silver).
- `SpectreProjection.EscapeControlCharacters` (default on): control characters in node text are
  shown as visible stand-ins instead of reaching the terminal (no retitling or clearing from data).
- `TreeQueryScope` (`Strata.Abstractions`): a per-thread cache of child lists used by the cascade
  for sibling queries; available to custom pseudo-classes.
- `PsObjectTreeAdapter.BareTypeName`.
- `Strata.Layout.Yoga.Tests` runs the 244 cases of upstream Yoga's Chrome-generated fixture suite
  (gentest) that Strata's properties can express.
- `TerminalSignalGuard` (`Strata.Render.TerminalGui`): turns SIGINT/SIGTERM/SIGHUP/SIGQUIT into an
  orderly exit from the Terminal.Gui loop; used by `StrataInteractiveHost` and the sample.
- `StrataInteractiveHost.BindFieldValues`: a `TextField -Bind` field shows its store value.
- `Strata.Dsl`: `StrataStore.Batch()` groups mutations into one `Changed` (one frame per sample,
  never a frame with half a sample applied); `ping-monitor.ps1` uses it.
- `Strata.Dsl`: stylesheet diagnostics. `StrataConsole.CheckStylesheet(path)` returns each problem
  with its line and column; `Show-Styled`, `Start-StrataApp` and `Show-StrataApp` write each as a
  warning (`path:line:column: message`); `StrataLiveHost.Diagnostics` holds them and every live frame
  lists them under the UI (a warning printed once would be cleared by the next frame).
- CSS escapes in identifiers (CSS Syntax 3): `[first\ name="Ada"]`, `[a\.b]`, `.md\:wide`,
  `[\32 fa]`. They are how a selector names a JSON key or property with a space or a dot; before,
  any backslash in an identifier was a parse error or silently became a typed predicate.
- An id may start with a digit, as in a CSS hash token: `#1234` selects a process by its id
  (`#\31 234` works too).

### Fixed

- Combinators did not backtrack: `A > B D` failed when the nearest `B` above `D` was not a child of
  `A`, even if a farther one was; likewise `X + A ~ C`. Found by a differential run against
  Chromium (7,200 random selectors over random trees): Strata now agrees on every valid selector it
  supports, and on 11,308 cascaded values (importance, specificity, order, inheritance).
- Stack overflow (which kills the process) on deeply nested selectors (`:is(:is(…` 10k deep) and
  `[expr]` predicates (`[((((…`, long `not`/`and`/member chains). Nesting is now bounded (32
  functional pseudo-classes, 256 expression levels) and a deeper one is a syntax error that drops
  only its rule.
- `:nth-child(n-2147483647)` overflowed and matched nothing.
- A `}` inside a `(…)` or `[…]` block in a declaration (`url(a}b)`, `x: [}]`) ended the rule there
  (CSS Syntax 3 nests blocks), so the rest of the rule was misread as new rules.
- `Strata.JsonPath`: `Find` mapped each result back with a recursive search from the root (O(nodes)
  per result, and a stack overflow on a deep tree); it now indexes the tree once, iteratively.
  `Matches` evaluated the whole path once per node asked (O(n²) per cascade); inside a
  `TreeQueryScope` (as in a cascade) it now evaluates once per root.

- `Strata.Layout.Yoga`: percentage `padding`/`margin`/`gap`, negative `margin` and `margin: auto`
  were parsed and then ignored by the layout pass; they now apply (an auto margin centres a flex
  item). A lone `min-*`/`max-*` declaration no longer leaves the layout trivial.
- `Strata.Layout.Yoga`: a nested box could be placed a cell outside its parent (and over its
  parent's next sibling) when sizes were fractional, because Yoga rounds each offset relative to its
  parent and the pass summed those. Yoga's rounding is now off and every absolute edge is rounded to
  the nearest cell, so boxes share exact boundaries at every depth.
- `Strata.Layout.Yoga`: `fr` tracks in `grid-template-columns`/`-rows` collapsed to zero; they now
  share the container's free space (after fixed and percentage tracks and gaps), resolved by a
  second layout pass for grids that use `fr`.
- Property names are ASCII case-insensitive (`COLOR: red`).
- A comment inside a value, and `;`/`}` inside a quoted value, no longer break the declaration.
- Escapes in quoted attribute values (`[Name="a\"b"]`, `\41 `) per CSS Syntax 3.
- `[ok=true]` never matched a boolean attribute (a JSON `true`, a PowerShell `$true`): the value was
  compared as `True`. Booleans now read as `true`/`false`, and `[ok=True]` still matches.
- `#hex` colours rendered white/grey on 16-colour terminals (see `SpectreProjection.ColorSystem`).
- Sibling selectors were quadratic or worse: `:last-child`, `:first-child`, `:only-child`,
  `:nth-child`, `+` and `~` over 20k siblings took ~295 s; they are now linear during a cascade.
- Stack overflow on deep trees (20k levels): the cascade, `Find`, `:has()` and the Spectre
  projection of plain containers are iterative.
- `Strata.Dsl`: `StrataLiveHost` called `Console.Clear()` on a redirected non-ANSI console, which
  throws "The handle is invalid" on Windows; it now clears only an ANSI or real terminal.
- `Strata.Dsl`: a mistake in the author's CSS file was dropped without a word (the DSL used
  `Parse(css)`, which discards diagnostics); see the diagnostics under **Added**. The console and live
  hosts now also accept the `command:` property, as the interactive host does.
- Packaging: published PDBs carried the CI runner's paths (`/home/runner/work/strata/strata/src/…`)
  instead of `/_/src/…`: `ContinuousIntegrationBuild` was passed only to the no-build pack step.
  It is now set for any GitHub Actions or Azure Pipelines build.
- `Strata.Dsl`: `Update-StrataStore -Value (Get-Date)` threw "Invalid cast from 'DateTime' to
  'Double'"; arrays, hashtables and PSCustomObjects were stored as the text `System.Object[]` /
  `@{a=1}`. Dates are stored as ISO 8601 text and collections as JSON arrays and objects; a
  `JsonNode` from another document is copied instead of throwing "node already has a parent".
- `Strata.Adapters.PSObject`: an array-valued `class` property (`object[]`) was ignored; generic
  types got a garbage `Kind` (cut inside the generic argument's assembly name); an `Id` getter
  that threw failed the whole wrap.
- Spectre: a dialog `Title` was parsed as Spectre markup, so `[red]` restyled the border and a
  stray `[` or `]` threw out of the render; its control characters were also written raw. Titles are
  now escaped like node text.
- Spectre: control-character escaping missed the bidi embedding/override/isolate controls
  (U+202A–U+202E, U+2066–U+2069, "Trojan Source") and unpaired surrogates; they become U+FFFD.
- Spectre: a tab in node text broke column and border alignment (Spectre counts it as zero cells,
  the terminal jumps to the next tab stop). Tabs expand to 8-cell stops.
- `InteractionHost`: a long-lived subscription handed its handler the cascade from when it was
  created, and kept that cascade (and nodes removed since) alive; handlers now get the latest one.
  `Reconcile` walks the tree iteratively (a 20k-deep tree overflowed the stack).
- Terminal.Gui: an underscore in projected text or a dialog title was read as a hotkey marker and
  hidden (`snake_case` drew as `snakecase`).
- Terminal.Gui: a `:focused` row drew half inverted (text cyan-on-black, rest of the row
  black-on-cyan): the focus attribute inverted colours the stylesheet had already set for focus.
- Terminal.Gui: a node moved to another parent kept its view under the old one; a leaf that gained
  children stayed a `Label` (stale text, children drawn inside it); removing a subtree could
  dispose a view twice.
- `TerminalGuiInputSource`: a key outside the Basic Multilingual Plane (emoji) was truncated to a
  private-use character.
- Full-screen apps killed by a signal (`kill`, SIGINT, a closed terminal) left the terminal in the
  alternate screen with echo off, mouse tracking on and the cursor hidden. They now leave the loop
  and restore it.
- Terminal.Gui: a `TextField -Bind` field started empty and never showed store writes; a re-render
  now updates it only when the bound value changed, so typing is not overwritten.
- `StrataInteractiveHost`: a widget whose view was rebuilt lost its event wiring, and wired elements
  were kept forever.
- Spectre: a `display: grid` container took only its column count from `grid-template-columns`;
  Spectre sized each column to its content and ignored `column-gap`. Fixed (cell) tracks now set the
  column width and `column-gap` the space between columns.
- `Strata.Adapters.PSObject`: a hashtable's or ordered dictionary's keys were not attributes
  (`@{ Cpu = 71 }` never matched `[Cpu > 50]`, and its `Name` key gave no id). Keys are now read
  first, as `$h.Key` does in PowerShell. An attribute whose getter throws (a ScriptProperty, a
  disposed object) reads as absent instead of aborting the cascade.
- `Strata.Adapters.PSObject`: a CIM instance's kind was `CimInstance#root/cimv2/Win32_Process`, which
  no selector can name; it is now the CIM class (`Win32_Process`), and the kind hierarchy is the CIM
  class chain (`Win32_Process`, `CIM_Process`, …, `CimInstance`).
- `Strata.Adapters.PSObject`: a child accessor that follows an object graph with a cycle
  (`$a.Child = $b; $b.Child = $a`) made an endless tree. A child that is already on the path from
  the root is now left out; the same object under two siblings is still listed under both.
- `Strata.Adapters.JsonNode`: wrapping a member on its own (`adapter.Wrap(doc["a"])`) before walking
  the document cached a parentless wrapper that the walk then handed out, so `object > object` and
  sibling selectors failed depending on wrap order; a node moved to another parent kept its old
  `Parent`. Roots and children are now cached apart, and a moved node gets a new wrapper.

## [0.1.0-alpha.3] — 2026-12-01

The same library as 0.1.0-alpha.2, which failed to publish: its NuGet push step was rejected
(an expired API key).

### Changed

- Packages publish through NuGet trusted publishing: the workflow exchanges its OIDC token for a
  short-lived key, replacing the `NUGET_API_KEY` secret.

## [0.1.0-alpha.2] — 2026-11-30

### Added

- **PowerShell DSL & reactive live dashboards** (`Strata.Dsl` + the `Strata.PowerShell` module) —
  author a responsive TUI in a `.ps1`, the terminal equivalent of an HTA app:
  - **DSL element model** — `StrataElement` (a mutable, reference-stable `ITreeNode`), the
    `StrataNode` factory, and pure-PowerShell composition functions (`Stack`, `Card`, `Text`,
    `Graph`, `Element`) that build a styled element tree with scriptblock nesting.
  - **Render facade** — `StrataConsole.Render` / `Show-Styled` cascade a layout against a CSS file
    and render once via the Spectre projection.
  - **Reactive store** — `StrataStore` holds state as a `JsonObject` with dotted-path `Set`/`Append`
    (+front-trim cap for scrolling history) and a `Changed` event; `New-StrataStore` /
    `Update-StrataStore` expose it to PowerShell.
  - **Data binding** — `StrataBinder` resolves `bind-text` / `bind-data` (JSONPath, via JsonPath.Net)
    against store state, writing `text` / `data` attributes in place.
  - **Graph widget** — a `Graph` element renders its bound numeric series as a block-character
    sparkline (`Sparkline`); the `StrataText` selector is shared by both render paths.
  - **Live host** — `StrataLiveHost` / `Start-StrataApp` re-bind, re-cascade, and redraw the console
    on every store change, driving live monitoring dashboards from an author-owned sampling loop.
  - **Templates** — reusable layouts are PowerShell functions returning parameterized subtrees;
    `samples/Strata.Demo.PowerShell` ships a `HostCard` template reused across `ping-monitor.ps1`
    and `uptime-monitor.ps1`.
  - **Data-bound CSS classes** — `Text`/`Card -BindClass '$.status'` binds a store value to an
    element's class set (`StrataBinder` resolves `bind-class`; `StrataElement.SetBoundClasses`
    merges over static classes). A store value can drive styling — e.g. `.up`/`.down`/`.ok`/`.fail`
    color a status line green/red without per-value markup.
  - **Interactive Terminal.Gui apps** (`Strata.Dsl.TerminalGui` + `Show-StrataApp`) — full-screen
    apps with focusable `Button` (`-OnSelect`), two-way-bound `TextField` (`-Bind`/`-OnChange`), and
    scrollable/selectable `List` (`-Bind`/`-OnEnter`), driven by the reactive store. `StrataElement`
    implements `IPseudoStateMutable` so the existing `FocusController`/`SelectionController` toggle
    `:focused`/`:selected` on DSL elements. CSS `command:` keymaps register via
    `Register-StrataCommand`. Sample: `samples/Strata.Demo.PowerShell/db-query.ps1`.
- **Native widgets & overlay layout** — kind-aware projection of interactive controls and
  floating surfaces, in both renderers:
  - **Button** — a node of kind `Button` projects to a native control: a Terminal.Gui `Button`
    (focusable, raises `Accept` on Enter/Space) and, in Spectre, bracket chrome (`[ Label ]`).
    Its `:focused` styling still cascades.
  - **Popup / modal / dialog** — a node of kind `Dialog` / `Modal` / `Popup` projects to a
    bordered, titled, centered surface: a modal Terminal.Gui `Window`, or a Spectre `Panel`.
    The title comes from a `Title` attribute, falling back to the node kind.
  - **`z-index` property** (`LayoutProperties.ZIndex`) — paint/stacking order for overlapping
    absolutely-positioned and overlay siblings; higher paints frontmost. Both projections
    composite by ascending z-index (stable, so equal z keeps document order).
  - **Absolute positioning in Terminal.Gui** — `position: absolute` children are placed at their
    `top` / `left` insets (and `width` / `height` when given) instead of vertical-stacking, so the
    full-screen projection supports floating layout, not only a vertical stack.
- **`ICascadeResult.TryGetComputed`** — non-throwing computed-value lookup, letting a projection
  read optional layout properties (`position`, `z-index`, insets) without requiring the host to
  have registered the layout descriptor set.
- **Type selectors match by object-type hierarchy** (`IKindHierarchy`) — a type selector matches a
  node whose kind derives from the named kind, not only an exact kind match.

### Fixed

- `StandardBeagle.Strata.Adapters.PSObject` no longer hands consumers `PowerShellStandard.Library`
  (the 5.1 reference `System.Management.Automation`) as a runtime dependency: it is compile-only
  (`PrivateAssets=all`); the hosting PowerShell supplies the real assembly.
- The PowerShell-module tests run on Windows: their runspace sets execution policy Bypass, where the
  machine policy (Restricted on the GitHub Windows runners) refused to load `Strata.PowerShell.psm1`,
  and a failed `Import-Module` now fails the test instead of running the script without the module.

## [0.1.0-alpha.1] — first prerelease

The initial public prerelease: the selector → cascade → projection engine, proven end-to-end
through Phases 0–9 (11 packages).

### Added

- **Abstractions** — `ITreeNode` / `ITreeAdapter<TSource>`, `ISelector` / `ISelectorLanguage`,
  `Specificity`, `IRule` / `IStylesheet`, `IPropertyDescriptor` / `IPropertyValue` /
  `IPropertyRegistry`, `ICascade` / `ICascadeResult`, `IProjection<TOutput>`, and the
  `TreeChange` mutation model. No third-party dependencies. (Phase 0)
- **Tree adapters** — `Strata.Adapters.PSObject` (PowerShell `PSObject`, with class/id/
  pseudo-state selector hooks) and `Strata.Adapters.JsonNode` (`System.Text.Json` `JsonNode`),
  validated by a shared selector-equivalence test. (Phase 0)
- **CSS selector language** (`Strata.Css`) — type, universal, id, class, the five attribute
  operators, the four combinators, selector lists, and pseudo-classes `:not` / `:is` /
  `:where` / `:has` / `:nth-child` / `:focused` / `:selected` / `:hovered` / `:expanded` /
  `:root` / `:empty` / `:first-child` / `:last-child` / `:only-child`, plus a custom
  `IPseudoClassRegistry`. Specificity computed per spec. (Phase 1)
- **Typed `[expr]` predicates** — a hand-written, AOT-clean predicate DSL, with reflection-based
  evaluation gated behind the opt-in `CssPredicates.Enable()`. (Phase 1)
- **Cascade engine** (`Strata.Core`) — matched-rule resolution by importance, then specificity,
  then source order; iterative inheritance lookup; initial-value fallback; origin diagnostics;
  and stylesheet hot-reload on `Version` change. (Phase 2)
- **Built-in styling properties** (`Strata.Properties.Styling`) — `color`, `background`,
  `font-weight`, `font-style`, `text-decoration`, `wrap`, `overflow`, `padding`, `margin`,
  via `StylingProperties.RegisterAll` / `CreateRegistry`. (Phase 3)
- **Spectre.Console projection** (`Strata.Render.Spectre`) — `SpectreProjection :
  IProjection<IRenderable>`, AOT-verified end-to-end. (Phase 3)
- **Yoga layout** (`Strata.Layout.Yoga`) — `YogaLayoutPass` maps computed style onto a parallel
  Yoga tree (Yoga.Net 3.2, flex + grid) and computes terminal-cell rects. (Phase 4)
- **Interactions** (`Strata.Interaction`) — selector-bound model: the `command:` property,
  `IInputSource` / `HostEvent`, `ICommandRegistry`, focus/selection controllers toggling
  `:focused` / `:selected`, and a subscription-diff dispatcher over System.Reactive. (Phases 5–6)
- **Terminal.Gui v2 projection** (`Strata.Render.TerminalGui`) — `TerminalGuiProjection :
  IProjection<View>` with React-style reconciliation across cascade runs, plus
  `TerminalGuiInputSource`. (Phase 7)
- **JSONPath selector language** (`Strata.JsonPath`) — `JsonPathSelectorLanguage` (RFC 9535 via
  JsonPath.Net), proving pluggable selector languages over the one cascade engine. (Phase 9)
- A `text-align` styling property with Spectre grid column alignment.
- Libraries multi-target `net8.0;net10.0`; everything is Native-AOT/trim clean by default.
  Terminal.Gui pulls System.Text.Json 8.0.4 transitively; pinned up to the patched 8.0.5
  (advisory GHSA-8g4q-xg66-9fp4).

### Changed

- The `[expr]` predicate evaluator briefly used **System.Linq.Dynamic.Core**, then replaced it
  with a hand-written, AOT-clean DSL (P1.7b). **ExCSS** — the originally planned tokenizer —
  was never adopted; the selector/stylesheet parser is hand-written. Neither package is
  referenced by any project.

[Unreleased]: https://github.com/standardbeagle/strata/compare/v0.1.0-alpha.6...HEAD
[0.1.0-alpha.6]: https://github.com/standardbeagle/strata/compare/v0.1.0-alpha.5...v0.1.0-alpha.6
[0.1.0-alpha.5]: https://github.com/standardbeagle/strata/compare/v0.1.0-alpha.4...v0.1.0-alpha.5
[0.1.0-alpha.4]: https://github.com/standardbeagle/strata/compare/v0.1.0-alpha.3...v0.1.0-alpha.4
[0.1.0-alpha.3]: https://github.com/standardbeagle/strata/compare/v0.1.0-alpha.2...v0.1.0-alpha.3
[0.1.0-alpha.2]: https://github.com/standardbeagle/strata/compare/v0.1.0-alpha.1...v0.1.0-alpha.2
[0.1.0-alpha.1]: https://github.com/standardbeagle/strata/releases/tag/v0.1.0-alpha.1
