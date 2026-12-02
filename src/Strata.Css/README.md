# StandardBeagle.Strata.Css

The CSS subset selector language for [Strata](https://github.com/standardbeagle/strata):
type, id, class, attribute (5 operators), the four combinators, and pseudo-classes
(`:not` `:is` `:where` `:has` `:nth-child` and friends). AOT- and trim-clean by default.

```bash
dotnet add package StandardBeagle.Strata.Css --prerelease
```

```csharp
using Strata.Css;

var language = new CssSelectorLanguage();
ISelector sel = language.Parse("Window > Process.highlighted:focused");

// Parse a whole stylesheet against a property registry. Like a browser, a bad declaration,
// selector or at-rule drops only itself; each is reported with its line and column:
var sheet = new CssStylesheetParser(language, registry).Parse(cssText, out var diagnostics);
foreach (var d in diagnostics) Console.Error.WriteLine(d); // "3:5: Unknown property 'colour'; ..."

// Or stop at the first problem (CssParseException with Line/Column):
var strict = new CssStylesheetParser(language, registry, new CssParseOptions { Strict = true });
```

A single numeric comparison (`Process[CPU > 50]`, `>=`, `<`, `<=`) is native: it reads the node's
attribute, needs no reflection and works without opt-in. Compound typed `[expr]` predicates
(e.g. `Process[CPU > 50 and Name.StartsWith("chr")]`) use reflection and are **opt-in** via
`CssPredicates.Enable()` — keeping the common path AOT-safe; without it, a stylesheet rule that
uses one is dropped with a diagnostic.

Sibling pseudo-classes and combinators (`:last-child`, `:nth-child`, `+`, `~`) are linear in the
number of siblings during a cascade (`TreeQueryScope` caches each parent's child list); matching,
`Find` and the cascade walk iteratively, so tree depth is not limited by the stack.
Selector grammar is documented in
[docs/02-spec.md §3.1](https://github.com/standardbeagle/strata/blob/main/docs/02-spec.md).
