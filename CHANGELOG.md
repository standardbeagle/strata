# Changelog

All notable changes to Strata are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).
Packages are published to NuGet under the `StandardBeagle.Strata.*` prefix; the version is
derived from git tags via [MinVer](https://github.com/adamralph/minver) (tag prefix `v`).

## [Unreleased]

Fixes from the 2026-11 format evaluation. Several change behaviour; see **Changed**.

### Changed

- **Stylesheet parsing recovers from errors, as CSS does** (`CssStylesheetParser`). An unknown
  property, an invalid value, a bad selector, an unknown pseudo-class or an at-rule now drops only
  that declaration or rule; the rest of the sheet applies. Before, any of these rejected the whole
  sheet with no location. Each problem is reported with its line and column through the new
  `Parse(css, out IReadOnlyList<CssDiagnostic>)`. **`Parse(css)` no longer throws on a bad sheet;**
  callers that relied on that pass `new CssParseOptions { Strict = true }`, which throws a
  `CssParseException` (`Line`, `Column`, `Position`, `Reason`) at the first problem.
- **Later declaration in one rule wins** (CSS Cascade 4 order of appearance):
  `A { color: red; color: blue; }` is blue. The first one won before.
- **The initial `color` is `transparent`** (the terminal's default foreground). Unstyled text no
  longer carries SGR 37 (grey, unreadable on light themes). Projections already treat a transparent
  color as "no color".
- **Unknown pseudo-classes fail at parse time** with their position (`CssParseException`), including
  inside `:not()`/`:is()`/`:where()`/`:has()`, instead of throwing during the first render.
- **Parsed keyword values are canonical** (`BOLD` → `bold`), so projections compare them reliably.
- `Strata.Dsl`: `StrataStore.Set` to the value already there raises no `Changed`, so a live
  dashboard redraws only when its state changed, not on every write of an unchanged reading.
- `Strata.Adapters.PSObject`: a PSObject listed twice under one parent (or under two parents) is two
  nodes with the right `Parent`, so `:last-child`, `+` and `~` are correct; root wrappers are still
  cached per object.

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

[Unreleased]: https://github.com/standardbeagle/strata/compare/v0.1.0-alpha.2...HEAD
[0.1.0-alpha.2]: https://github.com/standardbeagle/strata/compare/v0.1.0-alpha.1...v0.1.0-alpha.2
[0.1.0-alpha.1]: https://github.com/standardbeagle/strata/releases/tag/v0.1.0-alpha.1
