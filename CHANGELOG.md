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
- `TerminalSignalGuard` (`Strata.Render.TerminalGui`): turns SIGINT/SIGTERM/SIGHUP/SIGQUIT into an
  orderly exit from the Terminal.Gui loop; used by `StrataInteractiveHost` and the sample.
- `StrataInteractiveHost.BindFieldValues`: a `TextField -Bind` field shows its store value.

### Fixed

- Property names are ASCII case-insensitive (`COLOR: red`).
- A comment inside a value, and `;`/`}` inside a quoted value, no longer break the declaration.
- Escapes in quoted attribute values (`[Name="a\"b"]`, `\41 `) per CSS Syntax 3.
- `#hex` colours rendered white/grey on 16-colour terminals (see `SpectreProjection.ColorSystem`).
- Sibling selectors were quadratic or worse: `:last-child`, `:first-child`, `:only-child`,
  `:nth-child`, `+` and `~` over 20k siblings took ~295 s; they are now linear during a cascade.
- Stack overflow on deep trees (20k levels): the cascade, `Find`, `:has()` and the Spectre
  projection of plain containers are iterative.
- `Strata.Dsl`: `StrataLiveHost` called `Console.Clear()` on a redirected non-ANSI console, which
  throws "The handle is invalid" on Windows; it now clears only an ANSI or real terminal.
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
