# Selector reference

Strata has two selector languages. Both produce an `ISelector`, so either can drive the cascade:

- **CSS** (`StandardBeagle.Strata.Css`, `CssSelectorLanguage`): a subset of
  [Selectors Level 4](https://drafts.csswg.org/selectors-4/) plus a typed-predicate extension. This
  is the language stylesheets are written in.
- **JSONPath** (`StandardBeagle.Strata.JsonPath`, `JsonPathSelectorLanguage`):
  [RFC 9535](https://www.rfc-editor.org/rfc/rfc9535.html) paths over trees that wrap
  `System.Text.Json` nodes.

Everything on this page was checked against the 0.1.0-alpha.6 code. Specificities in the tables are
the values the parser reports (`ISelector.Specificity`).

## How a node looks to a selector

A selector never sees your objects directly. It sees an `ITreeNode`:

| Node member | Selected by | Where it comes from |
|---|---|---|
| `Kind` | type selector `Process` | The adapter: a JSON object's `"$type"` (else `object`, `array`, `value`, `null`); a PSObject's type name; a DSL element's kind (`Text`, `Card`, …). |
| `Id` | `#id` | JSON `"$id"`; a PSObject's `Id` or `Name` property; the DSL's `-Id`. |
| `Classes` | `.class` | Your adapter or node. The JSON adapter gives none; the DSL's `-Class`. |
| `TryGetAttribute(name)` | `[name…]` | JSON object properties; PSObject properties; the DSL's `-Attr` hashtable. |
| `PseudoStates` | `:focused`, `:selected`, … | Set at run time, for example by `FocusController`. |
| `Parent`, `Children` | combinators, structural pseudo-classes | The tree. |

A node that implements `IKindHierarchy` also matches a type selector for any entry of its
`KindHierarchy` (for example a `FileInfo` node listing `FileInfo FileSystemInfo` matches
`FileSystemInfo`). `samples/Strata.Demo.Spectre/filesystem.css` uses this.

## CSS selectors

### Simple selectors

| Selector | Example | Matches | Specificity |
|---|---|---|---|
| Type | `Process` | `Kind == "Process"` (case-sensitive), or a `KindHierarchy` entry | (0,0,1) |
| Universal | `*` | any node | (0,0,0) |
| Id | `#chrome` | `Id == "chrome"` | (1,0,0) |
| Class | `.zombie` | `Classes` contains `zombie` | (0,1,0) |
| Attribute | `[CPU]`, `[Name="chrome"]` | see below | (0,1,0) |
| Pseudo-class | `:focused` | see below | (0,1,0) |

A backslash escapes a character in a name: `.a\:b` matches the class `a:b`.

### Attribute selectors

The attribute is read with `ITreeNode.TryGetAttribute`. A missing attribute never matches (with one
exception for comparisons, below).

| Form | Example | Matches when the value… |
|---|---|---|
| `[a]` | `[CPU]` | exists (any value, even null) |
| `[a=v]` | `[Status="running"]`, `[Status=running]` | equals `v`. Numbers are formatted in the invariant culture; a bare number (`[Id=5]`) also compares numerically; a boolean reads as `true`/`false`, case-insensitively, so `[ok=true]` matches a JSON `true` and PowerShell's `$true`. |
| `[a^=v]` | `[Name^="chr"]` | starts with `v` |
| `[a$=v]` | `[Name$=".exe"]` | ends with `v` |
| `[a*=v]` | `[Name*="rom"]` | contains `v` |
| `[a~=v]` | `[Tags~="hot"]` | has `v` as one of its whitespace-separated words |
| `[a\|=v]` | `[Lang\|="en"]` | is `v` or starts with `v-` (`en`, `en-US`) |
| `[a > n]`, `>=`, `<`, `<=` | `[CPU > 50]`, `[Latency <= 0.5]` | is a number (a CLR number, or text that parses in the invariant culture) in that range |

String comparisons are ordinal (case-sensitive). As in CSS, `^=`, `$=` and `*=` with an empty value
match nothing, and `~=` with an empty word or a word containing whitespace matches nothing.

The numeric comparison is native: it reads the attribute, needs no reflection and works under
Native AOT. If the attribute is missing and typed predicates are enabled (next section), the
comparison is tried against the node's `Underlying` object instead.

### Typed predicates: the `[expr]` DSL

When the bracket holds more than one attribute test, Strata parses it as an expression and evaluates
it against the node's **`Underlying` object** by reflection:

```css
Process[CPU > 50 and Name.StartsWith("chr")] { color: red; }
Proc[Tags.Length >= 2]                        { font-weight: bold; }
Proc[not (Cpu < 10) or Name == null]          { color: yellow; }
```

Reflection is not trim-safe, so this is **opt-in**. Call once at startup:

```csharp
CssPredicates.Enable();
```

Without it, parsing a selector that holds a typed predicate throws `CssParseException`
(`… is an [expr] predicate, which needs CssPredicates.Enable()`), and the stylesheet parser drops
the rule with a diagnostic.

Grammar:

```
expr       := or_expr
or_expr    := and_expr ( 'or' and_expr )*
and_expr   := unary ( 'and' unary )*
unary      := 'not' unary | comparison
comparison := primary ( ('==' | '!=' | '<' | '<=' | '>' | '>=') primary )?
primary    := atom ( '.' IDENT ( '(' args? ')' )? )*
atom       := NUMBER | STRING | 'true' | 'false' | 'null' | IDENT | '(' expr ')'
```

- Identifiers are public instance properties of the `Underlying` object, looked up
  case-insensitively. `a.b` reads a property of a property; `a.M(x)` calls a public instance method.
- Equality is `==` (a single `=` is an error). Numbers of any CLR numeric type compare by value.
  `<`, `>` and friends convert both sides to numbers (a string must parse as one).
- `and`, `or`, `not`, `true`, `false`, `null` are lower-case keywords.
- There is no arithmetic: `[Length > 1024 * 1024]` is a syntax error. Write the number out.
- Expressions nest at most 256 levels.

**Limits.** The predicate reflects over the `Underlying` object's CLR type. That works for plain
.NET objects (a custom `ITreeNode` whose `Underlying` is your class). It does **not** see JSON
properties (the JSON adapter's `Underlying` is a `JsonObject`) or PowerShell's adapted and script
properties (the PSObject adapter's `Underlying` is the base object): an identifier that is not a CLR
property makes the predicate not match. For those trees use the native attribute forms, which read
the same values through `TryGetAttribute`.

A predicate that cannot be evaluated against a node (a missing member, a getter that throws, a
value that is not a number) does not match it. Method calls are limited to `ToString()`,
`Equals(x)`, `CompareTo(x)` and pure string methods (`StartsWith`, `EndsWith`, `Contains`,
`IndexOf`, `Substring`, `ToLower`, `Trim`, …), so a stylesheet from an untrusted source cannot act
on the objects it styles (spec §5.6).

### Pseudo-classes

| Pseudo-class | Matches |
|---|---|
| `:focused`, `:focus` | `PseudoStates` contains `focused` |
| `:selected` | `PseudoStates` contains `selected` |
| `:hovered`, `:hover` | `PseudoStates` contains `hovered` |
| `:expanded` | `PseudoStates` contains `expanded` |
| `:root` | the node has no parent |
| `:empty` | the node has no children |
| `:first-child`, `:last-child`, `:only-child` | position among its siblings |
| `:nth-child(An+B)`, `:nth-last-child(An+B)` | position, counted from the first or the last sibling; also `odd`, `even` |
| `:first-of-type`, `:last-of-type`, `:only-of-type` | position among siblings of the same `Kind` |
| `:nth-of-type(An+B)`, `:nth-last-of-type(An+B)` | the same, counted among siblings of the same `Kind` |
| `:not(s1, s2, …)` | matches none of the selectors |
| `:is(s1, s2, …)` | matches any of the selectors |
| `:where(s1, s2, …)` | like `:is`, with zero specificity |
| `:has(rs1, rs2, …)` | some node reached by the relative selector matches: `:has(.p)` (a descendant), `:has(> a)` (a child), `:has(+ a)`, `:has(~ a)` (a later sibling) |

As in a browser, a node without a parent counts as the first, last and only child, so the root
matches `:first-child`, `:only-child` and `:nth-child(1)`.

`:not`, `:is`, `:where` and `:has` nest at most 32 deep. Nested `:has()` is accepted (CSS forbids it).

**Unknown pseudo-classes are errors at parse time**, including inside `:not()` and friends, so a
custom one must be registered before the stylesheet is parsed:

```csharp
var pseudos = PseudoClassRegistry.CreateDefault();
pseudos.Register("stale", node => node.TryGetAttribute("text", out var t) && t?.ToString() == "old");
var language = new CssSelectorLanguage(pseudos);   // T:stale now parses and matches
```

Only simple (argument-less) pseudo-classes can be registered. A pseudo-class registered this way
makes the incremental cascade (`Cascade.Update`) re-match the whole tree on every change, because
Strata cannot know what the predicate reads.

### Combinators

| Combinator | Example | Matches `C` when |
|---|---|---|
| descendant (space) | `Window Process` | some ancestor is a `Window` |
| child `>` | `Window > Process` | the parent is a `Window` |
| next sibling `+` | `Header + Row` | the previous sibling is a `Header` |
| later sibling `~` | `Header ~ Row` | some earlier sibling is a `Header` |

Matching backtracks as in a browser: in `A > B D`, any `B` ancestor of `D` whose parent is an `A`
will do, not only the nearest `B`.

### Selector lists

In a stylesheet, `Process, Thread { … }` is two rules that share a declaration block; each has its own
specificity. If any selector in the list is invalid the whole rule is dropped, as in CSS.
`CssSelectorLanguage.Parse` takes one selector; `ParseList` takes a comma-separated list.

### Specificity

Specificity is `(A, B, C)`, compared left to right:

| Component | Adds |
|---|---|
| `#id` | A |
| `.class`, `[attribute]`, `[expr]`, `:pseudo-class` | B |
| type selector | C |
| `*` | nothing |
| `:not(…)`, `:is(…)`, `:has(…)` | the largest specificity among their arguments |
| `:where(…)` | nothing |

| Selector | Specificity |
|---|---|
| `Window > Process.hot:focused` | (0,2,2) |
| `Process:not(.a, #b)` | (1,0,1) |
| `Process:is(.a, #b)` | (1,0,1) |
| `Process:where(.a, #b)` | (0,0,1) |
| `Card:has(> Text.h1)` | (0,1,2) |
| `A + B ~ C` | (0,0,3) |
| `:nth-child(2n+1)` | (0,1,0) |

The cascade picks the winning declaration for each property in this order: `!important` beats
normal; then higher specificity; then the later rule; within one rule, the later declaration.

### Not supported

Each of these is rejected with a `CssParseException` (the stylesheet parser reports it and drops
the rule) unless noted:

| Browser CSS | Strata |
|---|---|
| Pseudo-elements: `::before`, `::marker`, … | error: `Pseudo-elements (::name) are not supported` |
| `:scope`, `:host`, `:slotted`, `:part` | error: unknown pseudo-class |
| `:lang()`, `:dir()` | error: unknown functional pseudo-class |
| Link, form and UI states: `:visited`, `:checked`, `:disabled`, `:focus-within`, … | error: unknown pseudo-class. Register your own if your nodes carry such a state. |
| Case flags `[a=b i]`, `[a=b s]` | error (the message reads as a predicate error) |
| Namespaces `ns\|Type` | error |
| `:nth-child(An+B of S)` | error |
| Forgiving lists in `:is()`/`:where()` | one invalid item makes the whole selector invalid (CSS drops only the item) |
| Case-insensitive pseudo-class names `:FIRST-CHILD` | error: names match as written |
| Column combinator `\|\|`, `>>` | error |
| Arithmetic in `[expr]` | error |

## JSONPath selectors

`JsonPathSelectorLanguage` compiles an RFC 9535 path (via JsonPath.Net 2.2.0). It works on any tree
whose nodes expose a `System.Text.Json.Nodes.JsonNode` as `ITreeNode.Underlying`, which the
`JsonTreeAdapter` does. A node whose `Underlying` is not a `JsonNode` never matches.

```csharp
var language = new JsonPathSelectorLanguage();
ISelector admins = language.Parse("$.users[?@.role == 'admin']");
foreach (var match in admins.Find(root))
    Console.WriteLine(match.Context.Captures["location"]);   // $['users'][0]
```

A path must start with `$`; anything else throws `FormatException`.

Results over this document:

```json
{ "users": [ { "$type": "user", "role": "admin", "name": "Ada" },
             { "$type": "user", "role": "user",  "name": "Boris" } ],
  "settings": { "theme": "dark" } }
```

| Path | Form | Matches | Specificity |
|---|---|---|---|
| `$` | root | the document | (0,0,0) |
| `$.users`, `$['users']` | name | the array | (1,0,0) |
| `$.users[0]`, `$.users[-1]` | index | Ada; Boris | (2,0,0) |
| `$.users[*]` | wildcard | both users | (1,0,1) |
| `$.users[0:2]` | slice | both users | (1,0,1) |
| `$.users[?@.role == 'admin']` | filter | Ada | (1,1,0) |
| `$.users[?(@.role == 'admin')]` | filter, legacy parentheses | Ada | (1,1,0) |
| `$..name` | descendant | both `name` values | (1,0,0) |
| `$.settings.theme` | names | `"dark"` | (2,0,0) |

### Captures

Every match carries `MatchContext.Captures`:

- `location`: the normalized path of the matched node, such as `$['users'][0]['name']`.
- `$0`, `$1`, …: the name and index segments of that path, in order (`users`, `0`, `name`).
  Names are strings, indexes are `int`.

### Specificity

JSONPath has no specificity of its own. Strata counts:

- **A**: name selectors (`.users`, `['users']`) and index selectors (`[0]`);
- **B**: filter selectors (`[?…]`);
- **C**: wildcards (`[*]`, `.*`) and slices (`[0:2]`).

The descendant operator `..` adds nothing itself; its segment's selector counts as usual.

The two languages measure different things, so comparing a CSS specificity with a JSONPath one is
deterministic but not meaningful: `$.users` (1,0,0) outranks the CSS class selector `.user`
(0,1,0). In a stylesheet that mixes them, make the intended winner clear on its own terms, or rely
on rule order.

### Using JSONPath in a stylesheet

`CssStylesheetParser` reads CSS selectors only. To mix in JSONPath rules, build `Rule`s yourself and
merge them with the parsed sheet; the [JSON + Spectre tutorial](tutorial-json-spectre.md) does
exactly that.

### What JSONPath cannot do here

- Match a JSON `null` (a tree node cannot carry one): RFC test cases that expect `null` in the
  result fail.
- Read pseudo-states, classes or ids: a JSONPath only sees the JSON document.
- Re-match incrementally: a JSONPath rule makes `Cascade.Update` re-cascade the whole tree.

Strata runs the RFC 9535 compliance suite: 732 of 738 cases pass
(`tests/Strata.JsonPath.Tests/RfcComplianceSuiteTests.cs` lists the others and why).
