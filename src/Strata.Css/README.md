# StandardBeagle.Strata.Css

The CSS subset selector language for [Strata](https://github.com/standardbeagle/strata):
type, id, class, attribute (`=` `^=` `$=` `*=` `~=` `|=`, presence and numeric comparison), the
four combinators, and pseudo-classes (`:not` `:is` `:where` `:has`, `:nth-child`/`:nth-last-child`,
the `-of-type` family and friends). Stylesheets accept the CSS-wide keywords (`initial`,
`inherit`, `unset`, `revert`) for every property and expand shorthand properties into their
longhands. AOT- and trim-clean by default.

```bash
dotnet add package StandardBeagle.Strata.Css --prerelease
```

```csharp
using Strata.Css;

var language = new CssSelectorLanguage();
ISelector sel = language.Parse("Window > Process.highlighted:focused");

// Parse a whole stylesheet against a property registry. Like a browser, a bad declaration,
// selector or at-rule drops only itself; each is reported with its source, line and column:
var parser = new CssStylesheetParser(language, registry);
CssParseResult result = parser.Parse(cssText, "theme.css");
IStylesheet sheet = result.Stylesheet;
foreach (var d in result.Diagnostics)
    Console.Error.WriteLine(d); // "theme.css:3:5: Unknown property 'colour'"
// d.Recovery says what the parser did ("the declaration was ignored"); d.Offset/d.Length mark the text.

// Treat any problem as fatal (CssParseException for the first, after collecting them all):
IStylesheet checkedSheet = parser.Parse(cssText, "theme.css").ThrowIfErrors();

// Several sheets in cascade order (a later source wins at equal specificity), each problem named
// by its source:
var all = parser.Parse(new[] { new CssSource(builtInCss, "built-in"), new CssSource(userCss, "user.css") });

// Or stop at the very first problem; skip properties another consumer reads, silently:
var strict = new CssStylesheetParser(language, registry, new CssParseOptions
{
    Strict = true,
    IgnoredProperties = new HashSet<string> { "command" },
});
```

A single numeric comparison (`Process[CPU > 50]`, `>=`, `<`, `<=`) is native: it reads the node's
attribute, needs no reflection and works without opt-in. Compound typed `[expr]` predicates
(e.g. `Process[CPU > 50 and Name.StartsWith("chr")]`) use reflection and are **opt-in** via
`CssPredicates.Enable()` — keeping the common path AOT-safe; without it, a stylesheet rule that
uses one is dropped with a diagnostic.

Sibling pseudo-classes and combinators (`:last-child`, `:nth-child`, `+`, `~`) are linear in the
number of siblings during a cascade (`TreeQueryScope` caches each parent's child list); matching,
`Find` and the cascade walk iteratively, so tree depth is not limited by the stack.
Every selector, pseudo-class and attribute operator, the `[expr]` grammar, specificity and what is
not supported: the [selector reference](https://github.com/standardbeagle/strata/blob/main/docs/guide/selectors.md). Properties and values: the
[property reference](https://github.com/standardbeagle/strata/blob/main/docs/guide/properties.md).
