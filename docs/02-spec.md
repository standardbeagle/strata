# Strata — Specification

**Status:** Draft v0.1
**Scope:** Public API contracts, selector grammars, cascade algorithm, file formats

This document defines the interfaces a v1.0 Strata implementation MUST satisfy. Tech design (algorithms, internal data structures) is in `03-tech-design.md`. Phasing is in `04-plan.md`.

## 1. Package layout

| Package | Purpose | Depends on |
|---|---|---|
| `Strata.Abstractions` | Interfaces only | — |
| `Strata.Core` | Cascade engine, registries, primitives | Abstractions |
| `Strata.Css` | CSS selector language | Core (ExCSS and System.Linq.Dynamic.Core were dropped — see note) |
| `Strata.JsonPath` | JSONPath selector language | Core, JsonPath.Net |
| `Strata.Behaviors` | Behavior lifecycle | Core, MS.Extensions.DI.Abstractions, System.Reactive |
| `Strata.Properties.Styling` | Common styling property descriptors | Core |
| `Strata.Layout.Yoga` | Yoga-backed layout pass | Core, Properties.Styling, Yoga.Net |
| `Strata.Render.Spectre` | Spectre.Console projection | Core, Layout.Yoga, Spectre.Console |
| `Strata.Render.TerminalGui` | Terminal.Gui v2 projection | Core, Layout.Yoga, Terminal.Gui |
| `Strata.Adapters.PSObject` | PSObject tree adapter | Abstractions, PowerShellStandard.Library |
| `Strata.Adapters.JsonNode` | JsonNode tree adapter | Abstractions |
| `Strata.Diagnostics` | Inspection, dumps, ETW | Core |

`Strata.Abstractions` and `Strata.Core` have **no third-party dependencies**.

> **Superseded (Phase 1):** `Strata.Css` no longer depends on **ExCSS** or
> **System.Linq.Dynamic.Core**. Tokenization, the selector/stylesheet parser, and the
> `[expr]` typed-predicate DSL are all hand-written and AOT-clean; predicate *evaluation*
> is gated behind the opt-in `CssPredicates.Enable()` reflection hook. The §3.1 typed-predicate
> prose below that still references Dynamic.Core describes the original design only.

## 2. Core abstractions

### 2.1 Tree

```csharp
namespace Strata;

public interface ITreeNode
{
    /// <summary>Type-like identity, analogous to CSS element name. Required.</summary>
    string Kind { get; }

    /// <summary>Optional unique identifier within the tree.</summary>
    string? Id { get; }

    /// <summary>Class labels for this node.</summary>
    IReadOnlySet<string> Classes { get; }

    /// <summary>Dynamic pseudo-states currently active on this node.</summary>
    IReadOnlySet<string> PseudoStates { get; }

    /// <summary>Parent node, or null at root.</summary>
    ITreeNode? Parent { get; }

    /// <summary>Ordered children. May be empty.</summary>
    IEnumerable<ITreeNode> Children { get; }

    /// <summary>Read a named attribute. Returns false if absent.</summary>
    bool TryGetAttribute(string name, out object? value);

    /// <summary>Original underlying object. Opaque to the engine.</summary>
    object? Underlying { get; }
}

public interface ITreeAdapter<TSource>
{
    ITreeNode Wrap(TSource source);
}
```

#### Identity semantics

Two `ITreeNode` instances representing the same logical node MUST compare equal via `Equals` and MUST produce the same `GetHashCode`. Adapters SHOULD return cached wrappers rather than fresh ones.

#### Pseudo-state mutation

Pseudo-states are mutable at runtime via an adapter-specific mechanism. The adapter is responsible for raising `INodeMutationSource` events (see 2.6) when a state toggles.

### 2.2 Selectors

```csharp
public interface ISelectorLanguage
{
    string Name { get; }
    ISelector Parse(string source);
}

public interface ISelector
{
    Specificity Specificity { get; }

    /// <summary>Does this selector match the given node?</summary>
    bool Matches(ITreeNode node, out MatchContext context);

    /// <summary>Enumerate all nodes in the tree rooted at root that match.</summary>
    IEnumerable<Match> Find(ITreeNode root);
}

public readonly record struct Specificity(int A, int B, int C) : IComparable<Specificity>
{
    public static Specificity Zero => default;
    public static Specificity operator +(Specificity x, Specificity y)
        => new(x.A + y.A, x.B + y.B, x.C + y.C);
}

public readonly record struct Match(ITreeNode Node, MatchContext Context);

public readonly struct MatchContext
{
    public IReadOnlyDictionary<string, object?> Captures { get; init; }
    public static MatchContext Empty { get; } = new() { Captures = EmptyDict.Instance };
}
```

Specificity is a 3-tuple ordered lexicographically. JSONPath specificity is defined in §3.2.

### 2.3 Rules and stylesheets

```csharp
public interface IRule
{
    ISelector Selector { get; }
    IReadOnlyList<Declaration> Declarations { get; }
    int SourceOrder { get; }
}

public readonly record struct Declaration(
    string Property,
    IPropertyValue Value,
    bool Important);

public interface IStylesheet
{
    IReadOnlyList<IRule> Rules { get; }
    /// <summary>Monotonically increasing version. Increments on any edit.</summary>
    int Version { get; }
}
```

### 2.4 Properties

```csharp
public interface IPropertyDescriptor
{
    string Name { get; }
    Type ValueType { get; }
    bool Inherits { get; }
    IPropertyValue Initial { get; }

    /// <summary>Parse a textual value into the typed representation.</summary>
    IPropertyValue Parse(ReadOnlySpan<char> source);
}

public interface IPropertyValue
{
    Type Type { get; }
}

public interface IPropertyRegistry
{
    void Register(IPropertyDescriptor descriptor);
    bool TryGet(string name, [NotNullWhen(true)] out IPropertyDescriptor? descriptor);
    IEnumerable<IPropertyDescriptor> All { get; }
}
```

Property values MUST be either value types or interned reference types. Allocating per-cascade is forbidden for built-in property types.

### 2.5 Cascade

```csharp
public interface ICascade
{
    /// <summary>Initial computation against a tree and stylesheet.</summary>
    ICascadeResult Compute(ITreeNode root, IStylesheet stylesheet);

    /// <summary>Incremental update given a prior result and changes.</summary>
    ICascadeResult Update(
        ICascadeResult prior,
        IReadOnlyList<TreeChange> treeChanges,
        IStylesheet? newStylesheet = null);
}

public interface ICascadeResult
{
    int StylesheetVersion { get; }

    /// <summary>Resolved value for a property, including inheritance lookup.</summary>
    TValue GetComputed<TValue>(ITreeNode node, string property)
        where TValue : IPropertyValue;

    /// <summary>All rules that matched a node, ordered by precedence (winner first).</summary>
    IReadOnlyList<RuleApplication> GetMatchedRules(ITreeNode node);

    /// <summary>For diagnostics: explain why a property has its current value.</summary>
    PropertyOrigin GetOrigin(ITreeNode node, string property);
}

public readonly record struct RuleApplication(IRule Rule, MatchContext Context);

public readonly record struct PropertyOrigin(
    OriginKind Kind,           // Declared, Inherited, Initial
    IRule? Rule,               // when Declared
    ITreeNode? InheritedFrom); // when Inherited
```

### 2.6 Projections

```csharp
public interface IProjection<TOutput>
{
    TOutput Project(ITreeNode root, ICascadeResult cascade);
}
```

A projection is pure with respect to its inputs: given the same `(root, cascade)` pair, two calls MUST produce equivalent output. Side effects (e.g. attaching behaviors) are the responsibility of behavior attachment, not projection.

### 2.7 Tree mutation events (incremental updates)

```csharp
public interface INodeMutationSource
{
    IObservable<TreeChange> Changes { get; }
}

public abstract record TreeChange(ITreeNode Node)
{
    public sealed record Inserted(ITreeNode Node, ITreeNode? PreviousSibling)
        : TreeChange(Node);
    public sealed record Removed(ITreeNode Node) : TreeChange(Node);
    public sealed record ClassChanged(ITreeNode Node, string Class, bool Added)
        : TreeChange(Node);
    public sealed record PseudoStateChanged(ITreeNode Node, string State, bool Added)
        : TreeChange(Node);
    public sealed record AttributeChanged(ITreeNode Node, string Attribute)
        : TreeChange(Node);
}
```

Adapters that want incremental cascade implement `INodeMutationSource`. Adapters that don't are statically re-cascaded.

## 3. Selector languages

### 3.1 CSS subset (`Strata.Css`)

The CSS selector grammar is a subset of [Selectors Level 4](https://drafts.csswg.org/selectors-4/) with one addition (typed predicates) and several omissions.

#### Supported

| Form | Example | Notes |
|---|---|---|
| Type | `Process` | Matches `Kind == "Process"`. Case-sensitive. |
| Universal | `*` | Matches any kind. |
| Id | `#chrome-1234` | Matches `Id == "chrome-1234"`. |
| Class | `.zombie` | Matches `Classes.Contains("zombie")`. |
| Attribute equal | `[Name="chrome"]` | String equality. |
| Attribute starts | `[Name^="chr"]` | |
| Attribute ends | `[Name$="me"]` | |
| Attribute contains | `[Name*="rom"]` | |
| Attribute word | `[Tags~="hot"]` | One of the value's words, split at CSS whitespace (space, tab, LF, CR, FF). An empty word, or one containing whitespace, matches nothing. |
| Attribute dash-prefix | `[Lang\|="en"]` | Exactly the value, or the value followed by `-` (`en`, `en-US`). `[a\|=""]` matches `""` and values starting with `-`. |
| Attribute exists | `[CPU]` | Attribute is present (any value). |
| Attribute compare | `[CPU > 50]`, `[CPU <= 0.5]` | `>` `>=` `<` `<=` against a number, read through `TryGetAttribute` (CLR numerics, or text that parses in the invariant culture). No reflection, so it needs no opt-in. An attribute that is missing or not a number does not match. With `CssPredicates.Enable()`, a node with no such attribute is tested against `Underlying` instead. `[CPU = 50]` compares numerically too. |
| **Typed predicate** | `[CPU > 50 and Name.StartsWith("chr")]` | See below. |
| Pseudo-class | `:focused`, `:not(...)`, `:has(...)`, `:nth-child(n)` | Registry-extensible. |
| Descendant combinator | `Window Process` | Space. |
| Child combinator | `Window > Process` | |
| Adjacent sibling | `Header + Row` | |
| General sibling | `Header ~ Row` | |
| Selector list | `Process, Thread` | Comma-separated. Each contributes its own match. |

#### Typed predicate extension

The `[expr]` form is overloaded. A single `IDENT op NUMBER` comparison is the native attribute compare above. If the expression contains an operator other than the string operators above (`=`, `^=`, `$=`, `*=`, `~=`, `|=`), or contains identifiers other than the attribute name on the left, it is parsed as a **predicate expression** and compiled via `System.Linq.Dynamic.Core` against the underlying object's type at adapter registration time.

```css
Process[CPU > 50]
Process[Threads.Count > 10 and Name != "System"]
File[Length > 1024 * 1024]
```

The expression's free identifiers are resolved against the `Underlying` object's properties. Type info comes from the adapter (which declares the source type at registration). If `Underlying` is dynamically typed (e.g. `PSObject`), property access goes through `PSObject.Properties`.

Compilation happens at stylesheet parse time. A compiled predicate is cached per `(selector, expected type)` pair.

A predicate that cannot be evaluated against a node (a member its type lacks, a getter that throws, a
value that is not a number) does not match that node. Method calls are limited to pure ones (§5.6).

#### Pseudo-classes

Built-in:

- `:focused` — `PseudoStates.Contains("focused")`
- `:selected` — `PseudoStates.Contains("selected")`
- `:hovered` — `PseudoStates.Contains("hovered")`; `:hover` is the CSS spelling of the same state
- `:focus` — the CSS spelling of `:focused`
- `:root` — `Parent == null`
- `:empty` — `!Children.Any()`
- `:first-child`, `:last-child`, `:only-child`
- `:nth-child(an+b)`, `:nth-last-child(an+b)` (counted from the last sibling)
- `:first-of-type`, `:last-of-type`, `:only-of-type`, `:nth-of-type(an+b)`,
  `:nth-last-of-type(an+b)` — counted among the siblings with the same `Kind` (the node's own
  kind: a kind-hierarchy entry does not make two kinds one type)
- `:not(s1, s2, ...)` — negation
- `:has(rs1, rs2, ...)` — a relative selector list, anchored at the element tested (Selectors 4
  §4.5): `:has(> a)` (child), `:has(+ a)`, `:has(~ a)`, `:has(a b)` (an `a` inside the element with
  a `b` inside it). Nested `:has()` is accepted, though CSS forbids it.
- `:is(s1, s2, ...)` — match any of the inner selectors (specificity = max)
- `:where(s1, s2, ...)` — like `:is` but specificity = 0

Custom pseudo-classes are registered through `IPseudoClassRegistry`:

```csharp
public interface IPseudoClassRegistry
{
    void Register(string name, Func<ITreeNode, bool> predicate);
    void RegisterFunctional(
        string name,
        Func<ITreeNode, string?, bool> predicate);
}
```

A functional pseudo-class takes an argument string: `:has-cpu-over("50")`.

The tree-structural pseudo-classes count a node's *inclusive* siblings (Selectors 4 §13.3), so a
node without a parent is first, last and only: the root matches `:first-child`, `:only-child`,
`:nth-child(1)` and the `-of-type` forms, as a browser's document element does. Combinators backtrack as in a browser: in
`A > B D`, any `B` ancestor of `D` whose parent is an `A` will do, not only the nearest `B`.
`[attr^=""]`, `[attr$=""]` and `[attr*=""]` match nothing (Selectors 4 §6.2).

Functional pseudo-classes (`:not`, `:is`, `:where`, `:has`) nest at most 32 deep, and an `[expr]`
predicate at most 256 levels; deeper is a syntax error. Parsing and matching recurse per level, and
a stack overflow cannot be caught, so the bound keeps hostile input from taking the process down.
See §5.6 for the other limits and what each API does with untrusted input.

An unknown pseudo-class is a selector syntax error at **parse** time (`CssParseException`, with its
position), including inside `:not()`/`:is()`/`:where()`/`:has()`. A pseudo-class must therefore be
registered before the sheet that uses it is parsed.

#### Not supported (initial release)

- Pseudo-elements (`::before`, `::marker`, etc.)
- `:scope`, `:host`, `:slotted`, `:part`
- `:lang`, `:dir`
- Logical combinators in attribute selectors (`[a=b], [c=d]` inside `[]`)
- Namespace prefixes
- Case-insensitive attribute matching `[attr=value i]` and the `s` flag (deferred)
- `:nth-child(an+b of S)` and `:nth-last-child(an+b of S)`
- Forgiving selector lists: an invalid item inside `:is()`/`:where()` makes the whole selector
  invalid (CSS drops just the item)
- Escapes in identifiers (`.a\:b`, `#\31 23`); escapes work in quoted attribute values
- Case-insensitive pseudo-class names (`:FIRST-CHILD`); names are matched as written

#### Specificity computation

| Component | Increments |
|---|---|
| `#id` | A |
| `.class`, `[attr...]`, `:pseudo-class` | B |
| Type, `*` (universal counts as 0) | C |
| `:not(s)`, `:is(s1,...)` | max of inner |
| `:where(...)` | 0 |
| `:has(rs1, ...)` | max of inner |

### 3.2 JSONPath subset (`Strata.JsonPath`)

Based on [RFC 9535](https://www.rfc-editor.org/rfc/rfc9535.html). Implemented via `JsonPath.Net` for parsing.

#### Supported

| Form | Example |
|---|---|
| Root | `$` |
| Child name | `$.users` or `$['users']` |
| Array index | `$[0]`, `$[-1]` |
| Wildcard | `$.users[*]` |
| Slice | `$.items[0:10:2]` |
| Filter | `$.users[?(@.role == 'admin')]` |
| Descendant | `$..tasks` |

#### Captures

Each `*`, slice, or filter binds the matched node and its path key into `MatchContext.Captures`:

```jsonpath
$.routes[?(@.path == @path)]
```

→ `Captures` contains `{ "path": "<actual path>", "$1": <node> }` for use by projections (routing parameter extraction).

#### Specificity mapping

JSONPath has no native specificity. Strata defines:

- A: count of literal child name steps
- B: count of filter expressions and attribute predicates
- C: count of wildcard / slice / descendant steps

Within a tied specificity, JSONPath selectors lose to CSS selectors by convention. This is a stable, documented choice — JSONPath is generally used in single-language stylesheets and the loss only matters if both languages are mixed.

## 4. Cascade algorithm

For a node N and stylesheet S:

1. Compute matched rules: `M = { r ∈ S.Rules | r.Selector.Matches(N) }`.
2. For each declaration `d` across all `r ∈ M`, group by `d.Property`.
3. For each property group, select the winning declaration:
   - Important declarations beat non-important.
   - Within importance, higher `Specificity` wins.
   - Within specificity, larger `r.SourceOrder` wins.
   - Within one rule, the later declaration wins (CSS Cascade 4 §6.1, order of appearance):
     `A { color: red; color: blue; }` is blue.
4. For inheritable properties with no winner: look up parent's computed value (recursively, up to root). If still none: use `IPropertyDescriptor.Initial`.
5. For non-inheritable properties with no winner: use `IPropertyDescriptor.Initial`.

### 4.1 Right-to-left subject-first matching

Implementations MUST evaluate compound selectors right-to-left (subject-first). The "subject" is the rightmost compound selector in a complex selector. For example, in `Window > Process[CPU > 50]:focused`:

- Subject: `Process[CPU > 50]:focused`
- Combinator: `>`
- Context: `Window`

Matching evaluates the subject first against the candidate node, then walks ancestors/siblings as the combinator demands. This avoids the pathological cost of left-to-right walking on deep trees.

### 4.2 Subject-based rule indexing

The cascade engine MUST maintain a rule index keyed by the subject's primary criterion (in priority order: `Id`, first `Class`, `Kind`). When computing matches for a node, it MUST consult only buckets that could match.

This is the standard browser CSS engine optimization. Without it, every node would test every rule.

A selector exposes its subject's keys by implementing the optional `ISummarizedSelector` (`SelectorSummary`: `Kind`, `Id`, `Classes`, `Reach`). Each key is a necessary condition for a match. Selectors that don't implement it (e.g. JSONPath) go in the universal bucket and are tested against every node. A node's candidates are the universal bucket plus the buckets for its id, each of its classes, and its `Kind` and `IKindHierarchy` entries; they are tested in stylesheet order, so the matched rules and their precedence are exactly what testing every rule gives. The index is built once per stylesheet and cached against the stylesheet reference and `Version`.

### 4.3 Incremental updates

`Cascade.Update(prior, changes)` takes changes that have already been applied to the tree under the prior result's root (a move is a `Removed` then an `Inserted`). What a change re-cascades depends on what the stylesheet's selectors read.

**Dependency paths.** A selector MAY describe, in its `SelectorSummary.Paths`, every way its match reads a node other than the subject: a path starts at a node satisfying a compound (`Source`) and steps (descendant, child, next sibling, later sibling) to the subject, each step landing on a node that satisfies the next compound's kind, id and classes (`SelectorKeys`). `A > B + C` has the paths `B + C` and `A > B + C`; a selector nested in `:is()`/`:not()`/`:where()` adds its own paths, continued from the compound it sits in (`x:is(.p + *) y` has `x y` and `.p + x y`). CSS selectors describe their paths. When every rule does, the cascade merges them into one trie keyed by the source compound's keys (a path starts only at a node with the source's kind, id and classes; kinds and ids never change, and a class the batch toggles counts as present) and re-cascades:

| Change | Re-cascade scope |
|---|---|
| `ClassChanged`, `PseudoStateChanged`, `AttributeChanged` on N | N, and every node reached by following the paths whose source keys N satisfies out of N. `A + B`: N's next sibling, if it is a `B`. `A ~ .b`: N's later siblings with class `b`. `A + B C`: the `C` descendants of N's next sibling. `A C`: N's `C` descendants. |
| `Inserted` N | N's subtree; N's paths as for a changed node; N's next sibling as reached by every path's `+` step (its previous sibling changed); every child of N's parent under sibling position (`:nth-child`, `:nth-last-child`, `:first-child`, `:last-child`, `:only-child` and the `-of-type` forms, which count same-kind siblings; kinds never change, so only an insertion or removal moves them); the parent as a changed node under child presence (`:empty`) |
| `Removed` N | Drop the results of N's subtree. Conservative, since the old position is not known: every remaining child of the old parent that a path's `+` step admits (any source kind), or that a `+` or `~` step out of N's kind admits, is taken as reached by that step. Sibling position and child presence as for an insertion. |
| `ClassChanged`, `PseudoStateChanged`, `AttributeChanged` on N, under `:has()` | also each ancestor of N (`SelectorReach.Descendants`: `:has(x)`, `:has(> x)`) and each earlier sibling of N and of its ancestors (`SelectorReach.FollowingSiblings`: `:has(+ x)`, `:has(~ x)`), as changed nodes: the compound holding the `:has()` reads their descendants or later siblings |
| `Inserted` or `Removed`, under `:has()` | the whole tree (what is below a node is read, not described) |
| any, when a selector's reach is unbounded | the whole tree: a caller-registered pseudo-class, a `:has()` whose argument reads outside the anchor's descendants and later siblings (`:has(:is(.a .b))`), a selector with no summary (JSONPath), or removal of the root |

Also conservative: which of a node's states a compound reads is not tracked, so a pseudo-state change on a `Pane` follows every path out of a `Pane` compound whatever its pseudo-classes. If some rule does not describe its paths, the cascade falls back to `SelectorReach` (the union over all rules): a changed N re-cascades N; plus N's descendants if any selector reads ancestors (descendant/child combinators); plus N's later siblings (and their descendants) if any selector reads preceding siblings (`+`, `~`); a removal re-cascades every remaining child of the old parent under preceding siblings or sibling position.

The cascade engine MUST not re-evaluate rules whose subjects can't be affected by the change. Inherited values need no separate invalidation: a result resolves inheritance from the nearest declaring ancestor on read, memoised per result.

### 4.4 Deep trees

Costs that grow with depth are bounded:

- **Inherited values.** A result memoises, per (ancestor, property), the nearest ancestor that declares the property, so reading a property on every node costs O(nodes) ancestor steps, not O(nodes × depth). The memo is thread-safe: a result may be read concurrently.
- **Ancestor filter.** While cascading, the engine counts the kinds, ids and classes of the current node's ancestors. A rule whose selector needs an ancestor key none of them has (`SelectorSummary.Ancestors`: the compounds left of a descendant or child combinator) is rejected without calling `Matches`. Class keys are used only when the ancestors' class sets are ordinal `HashSet<string>`s.
- **Descendant combinators.** Inside a cascade (a `TreeQueryScope`), "does this node or an ancestor match the rest of the selector" is memoised per node and selector position, so each descendant combinator costs O(1) amortised instead of a walk to the root per candidate.
- **`:has()` with one compound** (`:has(.p)`): "this node or a descendant matches" is memoised per node inside a cascade, so testing every ancestor of a deep node walks the subtree once. Other relative selectors walk the subtree per anchor.

## 5. Stylesheet syntax

### 5.1 File format

Strata uses a CSS-like syntax. Files are UTF-8, `.strata` or `.css` (callers' choice — they're parsed identically).

```
selector-list {
    property: value;
    property: value !important;
    behavior: name1, name2;
}

/* Comments are C-style. */
```

### 5.2 Selector list

Comma-separated selectors share a declaration block. Each contributes its own rule with its own specificity.

```
Process, Thread {
    color: white;
}
```

is equivalent to two separate rules.

### 5.3 Property values

Values are parsed per `IPropertyDescriptor.Parse`, except the CSS-wide keywords (below). Common forms (defined in `Strata.Properties.Styling`):

| Type | Examples |
|---|---|
| Color | `red`, `#ff0000`, `#f008`, `rgb(255,0,0)`, `rgba(255,0,0,0.5)`, `rgb(100% 0% 0% / 50%)` |
| Length | `10` (cells), `auto`, `25%`, `1fr` (grid track lists only) |
| Enum | `block`, `flex`, `grid`, `none` |
| Ident list | `kill, meter` (used for `behavior:`) |
| String | `"hello"` |

Whitespace between tokens is insignificant. Property names are ASCII case-insensitive (`COLOR`
is `color`). Comments may appear anywhere whitespace may, including inside a value. A `;` or `}`
inside a quoted string does not end the declaration. Values reach `IPropertyDescriptor.Parse`
verbatim (quotes included).

Color names are case-insensitive: the 16 ANSI names (`red`, `brightred` / `bright-red`, …, plus
`gray`/`grey`) are the terminal palette: each keeps its palette entry (`ColorValue.AnsiIndex`), which
a projection asks the terminal for, so the terminal's theme picks the shade (the Spectre projection
writes SGR 31 or `38;5;1` for `red`, never RGB; `#aa0000` stays RGB); every other CSS Color 4 keyword (`orange`, `purple`,
`rebeccapurple`, …) carries its CSS value; `transparent` means "no color". The initial `color` is
`transparent` — the terminal's own default foreground — so unstyled text emits no color. Keyword
properties accept CSS spellings: `font-weight: 100`–`500`/`lighter` → `normal`,
`600`–`900`/`bolder` → `bold`; `font-style: oblique` → `italic`;
`text-decoration: line-through` → `strikethrough`. Parsed keywords are canonical lowercase.

`rgb()`/`rgba()` take either CSS Color 4 syntax (commas, or spaces with `/ alpha`), numbers or
percentages; out-of-range channels and alpha clamp as in CSS. `hsl()`, `hwb()`, `currentColor` and
the other colour functions are not supported: the declaration is dropped with a diagnostic.
Lengths follow CSS ranges: sizes (`width`, `min-*`, `max-*`, `flex-basis`), `padding`, gaps and grid
tracks cannot be negative; `margin` and the insets can. `max-width`/`max-height` accept `none`. A
value out of range, `fr` outside a track list, or a non-finite number is an invalid value.

**CSS-wide keywords** (CSS Cascade 4 §7.3). `initial`, `inherit`, `unset` and `revert` (ASCII
case-insensitive) are valid for every property and never reach its descriptor: the declaration
stores a `CascadeKeywordValue`, which takes part in the cascade like any value (specificity,
`!important`, order) and is resolved when the computed value is read:

| Keyword | Computed value |
|---|---|
| `initial` | The descriptor's `Initial`. |
| `inherit` | The parent's computed value, for any property (inherited or not); the initial value at the root. |
| `unset` | `inherit` for an inherited property, `initial` for any other. |
| `revert` | Same as `unset`: Strata has one cascade origin, so there is no user-agent or user style to roll back to (as a browser's author-origin `revert` behaves when neither sets the property). |

`revert-layer` is not a keyword (there are no layers) and goes to the descriptor like any text.
`GetOrigin` reports a keyword as `Declared` by the rule that declared it. The additive `command:`
property (Interaction) ignores a keyword.

**Shorthands.** A descriptor that implements `IShorthandPropertyDescriptor` names its longhands and
expands a value into one value per longhand; the stylesheet parser stores those longhand
declarations in place (same `!important`), so a later longhand overrides one side of an earlier
shorthand and a later shorthand resets every side, as in CSS. A longhand the value omits gets its
initial value. A CSS-wide keyword on a shorthand applies to every longhand. The cascade stores only
longhands: read `padding-left`, not `padding`. Built-in shorthands:

| Shorthand | Longhands | Value |
|---|---|---|
| `padding` | `padding-top`, `-right`, `-bottom`, `-left` | 1 to 4 lengths: all sides; top/bottom right/left; top right/left bottom; top right bottom left. Not negative. |
| `margin` | `margin-top`, `-right`, `-bottom`, `-left` | As `padding`; negative and `auto` allowed. |
| `border` | `border-style`, `border-color` | A style, a color and a width, each optional, any order. A width (`thin`, `medium`, `thick`, a number of cells) changes nothing (a terminal border is one cell) unless it is `0`, which sets `border-style: none`, as a zero-width border draws nothing in CSS. |

**Borders.** `border-style` is `none` (initial), `solid`, `double`, `dashed`, `dotted`, or one of the
terminal styles `rounded`, `heavy`, `ascii`; `hidden` reads as `none` and `groove`, `ridge`, `inset`,
`outset` read as `solid`. Any style but `none` takes one cell on every side in the layout pass. The
Spectre projection draws it as a box around the node (`dashed`/`dotted` draw solid: Spectre has no
dashed box) in `border-color`, whose initial `transparent` means the node's `color` (CSS's initial
`currentcolor`). A `Dialog`/`Modal`/`Popup` keeps its own rounded frame. Not supported: per-side
borders (`border-top`, …), `border-width`, `border-radius`. The Terminal.Gui projection draws it as the view's
Border adornment in the matching line style (`ascii` as single lines).

**`flex-wrap`** (`nowrap` initial, `wrap`, `wrap-reverse`) applies to `display: flex` containers. A
wrapping container's lines share its free cross space equally — CSS's initial
`align-content: normal`, which Strata does not otherwise expose (Yoga's own default is
`flex-start`). `flex-flow` is not supported.

### 5.4 At-rules

Not supported in v1. Reserved for future media-query equivalent. An at-rule is skipped (through its
`;` or its `{…}` block) with a diagnostic.

### 5.5 Error recovery

`CssStylesheetParser` follows CSS Syntax 3 error recovery: an invalid part drops only itself.

| Problem | Dropped |
|---|---|
| Unknown property, invalid value, missing `:` | That declaration |
| Bad selector (syntax error, unknown pseudo-class) in a selector list | The whole rule (CSS drops a list with any invalid selector) |
| `[expr]` predicate while `CssPredicates` is not enabled | The whole rule |
| At-rule | The at-rule |
| Rule still open at end of file | Nothing — it is closed, as CSS does |
| A stray `;` or `}` between rules | Only itself (CSS makes it part of the next rule's selector, which drops that rule; Strata reports it and keeps the rule) |

Blocks nest as in CSS: a `(…)` or `[…]` block runs to its own closer, so a `}` inside one
(`url(a}b)`, `[}]`) does not end the rule — and an unclosed `(` or `[` runs to the end of the
text. Not recognised: the HTML comment tokens `<!--` and `-->` (CSS ignores them between rules;
Strata reads them as part of a selector). Diagnostics count lines at LF, CRLF and CR; a form feed
is not a line break there (CSS treats it as one).

`Parse(css, sourceName)` returns a `CssParseResult`: the `Stylesheet` built from everything that
parsed, and its `Diagnostics`, one per problem in source order:

```csharp
public sealed record CssDiagnostic(
    string? Source, int Line, int Column, int Offset, int Length,
    CssDiagnosticSeverity Severity, string Message, string? Recovery);
```

`Line` and `Column` are 1-based and `Offset`/`Length` mark the offending text, all in UTF-16 code
units of that source. `Message` states only the problem (`Unknown property 'colr'`); `Recovery`
says what the parser did (`the declaration was ignored`). A selector or value quoted in a message
is cut to 80 characters with an ellipsis. `ToString()` is `source:line:column: message`
(`line:column: message` without a source). `HasErrors` is true when any diagnostic is an `Error`,
and `ThrowIfErrors()` throws a `CssParseException` for the first one or returns the stylesheet.

`Parse(IEnumerable<CssSource>)` parses several sources into one stylesheet whose order of
appearance is source order, then position, as the CSS cascade orders several sheets: at equal
specificity a later source wins. Each source is parsed on its own (a rule left open at the end of
one cannot swallow the next), and each diagnostic names its source.

With `new CssParseOptions { Strict = true }` the first problem throws a `CssParseException`
instead (for tests, CI, linters); its `Diagnostic` has no `Recovery`, and it keeps `Line`,
`Column`, `Position` and `Reason`. A declaration of a property in
`CssParseOptions.IgnoredProperties` (ASCII case-insensitive) is dropped without a diagnostic, for a
sheet that carries properties another consumer reads.

### 5.6 Untrusted input

Stylesheets, selectors and binding paths may come from a user's config file, and trees (JSON,
PowerShell objects) from anywhere. No input may take the process down (a stack overflow cannot be
caught), run without bound, or fail with anything but the documented error:

| API | Contract for any input |
|---|---|
| `CssStylesheetParser.Parse` | Never throws (outside `Strict`): every problem is a diagnostic, at most `CssStylesheetParser.MaxDiagnostics` (1000) per source plus one saying the rest were not reported. Linear in the text. A descriptor's `Parse` may throw `FormatException`, `ArgumentException` or `OverflowException` for a bad value; anything else it throws is a bug in the descriptor and propagates. |
| `CssSelectorLanguage.Parse` / `ParseList` | Returns a selector or throws `CssParseException`. |
| `CssSelector.Matches` / `Find`, the cascade | Never throw because of the tree's data. An `[expr]` predicate that cannot be evaluated against a node (a missing member, a getter that throws, a value that is not a number) does not match it. |
| `JsonPathSelectorLanguage.Parse` | Returns a selector or throws `FormatException`. |
| `JsonPathSelector.Matches` / `Find` | Never throw; a document deeper than 256 levels, or one the path cannot be evaluated against, matches nothing. |
| `StrataBinder.Apply` | Throws `FormatException` for a bad binding path; binds nothing from a state deeper than 256 levels. |
| `StrataStore.Set` / `Append` | Throw `ArgumentException` for a value that contains itself or nests dictionaries/sequences more than `StrataStore.MaxValueDepth` (64) deep, or for a path of more than 64 segments; the store is unchanged. |
| `PsObjectTreeAdapter` | A cyclic object graph wraps as a finite tree (a child already on the path from the root is not listed); a node `PsObjectTreeAdapter.MaxDepth` (1000) levels down lists no children. |
| `JsonTreeAdapter` | A `JsonNode` tree cannot be cyclic; any depth is walked iteratively. |

Limits (a deeper or larger input is rejected as the table above says: a syntax error, or an `ArgumentException` for the store):

| Input | Limit | Why |
|---|---|---|
| `:not()`/`:is()`/`:where()`/`:has()` nesting | 32 | parsing and matching recurse per level |
| `[expr]` predicate nesting (parentheses, `not`, operands, member chains) | 256 | parsing and evaluation recurse per level |
| JSONPath `(`/`[` nesting | 12 | JsonPath.Net recurses, and re-parses a nested filter once per alternative it tries (time doubles per level) |
| JSONPath descendant segments (`..`), filters included | 2 | each multiplies the work by the document's size |
| JSONPath logical operators (`&&`, `\|\|`, `!`) | 64 | evaluation recurses per operator |
| JSONPath segments (`.` and `[`), filters included | 128 | evaluation nests an enumerator per segment |
| JSONPath fan-out: product of bracketed selector-list sizes (`[a,b,c]` is 3) | 16 | a list of n selectors multiplies the result by n |
| JSON document depth for JSONPath evaluation | 256 | JsonPath.Net's `..` recurses per level |
| `StrataStore` value nesting, and store path segments | 64 each | converting recurses per level; System.Text.Json walks a node's parents recursively |

Costs that are bounded rather than limited:

- **`[expr]` method calls.** Only `ToString()`, `Equals(x)` and `CompareTo(x)` on any receiver, and on
  a string `StartsWith`, `EndsWith`, `Contains`, `IndexOf`, `LastIndexOf`, `Equals`, `CompareTo`,
  `ToLower`, `ToUpper`, `ToLowerInvariant`, `ToUpperInvariant`, `Trim`, `TrimStart`, `TrimEnd`,
  `Substring`, `ToString`: pure, and none returns a longer string. Any other call does not match, so
  a stylesheet cannot call `Kill()`, reach reflection through `GetType()`, or allocate with
  `PadLeft(2000000000)`.
- **`:has()`.** Memoised per (relative selector, anchor) inside a `TreeQueryScope` (a cascade, a
  `Find`, or one `Matches` call of a selector that uses `:has()`), and a walk under `:has()` never
  climbs above the anchor's parent, so nesting costs O(levels × nodes × depth), not
  O(nodes<sup>levels</sup>).
- **`Find`** runs inside one `TreeQueryScope`, so sibling questions cost O(1) each.
- **JSONPath `match()`/`search()`** run on .NET's `RegexOptions.NonBacktracking` engine (linear in
  the input; patterns may come from the document). The first `JsonPathSelectorLanguage.Parse`
  registers them in JsonPath.Net's static `FunctionRepository`, replacing its backtracking versions
  process-wide. An invalid I-Regexp makes them false (RFC 9535 §2.4.6–7), and `match()` anchors the
  whole pattern (`ab|cd` matches only `ab` or `cd`; `ab` does not match `"ab\n"`).
- **A PowerShell object graph that shares an object under several parents** (a DAG) unfolds into a
  tree with one node per path, which can be exponentially larger than the graph: the child accessor
  decides what is listed.

## 6. Interactions (Phase 5+)

**Superseded — see `docs/05-interaction-redesign.md` for the canonical spec.** The sections below describe the original imperative-lifecycle design; the replacement uses a `command:` property and selector-bound `IObservable<HostEvent>` subscriptions with command-name → handler dispatch. The original text is retained for context only.

### 6.1 Behavior contract

```csharp
public interface IBehavior
{
    void Attach(IBehaviorContext context);
    void Detach();
}

public interface IBehaviorContext
{
    ITreeNode Node { get; }
    IServiceProvider Services { get; }
    IObservable<NodeEvent> Events { get; }
    ICommandRegistry Commands { get; }
    IDisposable Subscribe<T>(Action<T> handler) where T : NodeEvent;
}

public abstract record NodeEvent
{
    public sealed record KeyPress(ConsoleKeyInfo Key) : NodeEvent;
    public sealed record FocusChanged(bool Focused) : NodeEvent;
    public sealed record CommandInvoked(string Command, object? Argument) : NodeEvent;
    public sealed record Tick(TimeSpan Delta) : NodeEvent;
    public sealed record Custom(string Name, object? Payload) : NodeEvent;
}
```

### 6.2 Behavior resolution

Behaviors are resolved by name from a DI container using **Microsoft.Extensions.DependencyInjection keyed services**:

```csharp
services.AddKeyedTransient<IBehavior, KillProcessBehavior>("kill");
services.AddKeyedTransient<IBehavior, ResourceMeterBehavior>("meter");
```

A stylesheet declaration `behavior: kill, meter;` resolves to two attached instances per matching node.

### 6.3 Lifecycle

When a node's `behavior` property cascade result changes:

1. For each name newly present, instantiate via DI, call `Attach`.
2. For each name newly absent, call `Detach`, dispose.
3. Names present in both: leave undisturbed.

A behavior instance is scoped to a `(node, behavior-name)` pair. The same name on two nodes produces two instances.

### 6.4 Commands

Behaviors publish commands during `Attach`:

```csharp
context.Commands.Publish(new Command(
    Name: "kill",
    Binding: KeyBinding.Parse("k"),
    Handler: () => Process.GetProcessById(...).Kill()));
```

Commands are scoped to their publishing behavior and disappear on `Detach`.

## 7. Versioning

- `Strata.Abstractions`: SemVer; breaking changes are major. Frozen after v1.0 except by explicit RFC.
- `Strata.Core`: SemVer; breaking changes are major.
- Implementation packages: SemVer; minor bumps may add property descriptors, projections.
- Selector languages: each is its own package, versioned independently. CSS subset MUST be backward-compatible across minor versions.
- The `.strata` stylesheet format is versioned via `@strata 1.0;` header (planned for v1.1; v1.0 is implicit).

## 8. Diagnostics surface

```csharp
public interface IStrataInspector
{
    /// <summary>Produces a human-readable per-node dump.</summary>
    string Dump(ITreeNode root, ICascadeResult result);

    /// <summary>Explain why a property has its current value.</summary>
    string Explain(ITreeNode node, string property, ICascadeResult result);

    /// <summary>Emit ETW/EventSource events for a cascade run.</summary>
    IDisposable Trace(ICascade cascade);
}
```

The `Dump` and `Explain` outputs are stable enough for golden-file tests in downstream projects.
