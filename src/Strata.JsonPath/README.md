# StandardBeagle.Strata.JsonPath

A [JSONPath (RFC 9535)](https://www.rfc-editor.org/rfc/rfc9535.html) selector language for
[Strata](https://github.com/standardbeagle/strata), backed by
[JsonPath.Net](https://www.nuget.org/packages/JsonPath.Net). It proves Strata's selector
languages are pluggable: the same cascade engine, a different selector syntax.

```bash
dotnet add package StandardBeagle.Strata.JsonPath --prerelease
```

```csharp
using Strata.JsonPath;

var language = new JsonPathSelectorLanguage();
ISelector admins = language.Parse("$.users[?@.role == 'admin']");
foreach (var match in admins.Find(root))      // root: a JsonTreeAdapter-wrapped document
    Console.WriteLine(match.Context.Captures["location"]);   // $['users'][0]
```

The selector evaluates against the `JsonNode` each tree node exposes as `Underlying`, so it works
with `StandardBeagle.Strata.Adapters.JsonNode` without depending on it. Each match's
`MatchContext.Captures` holds `location` (the normalized path) and `$0`, `$1`, … (its name and index
segments). Use a JSONPath selector in a `Rule` to style by position in the document.

Documentation: the JSONPath section of the [selector reference](https://github.com/standardbeagle/strata/blob/main/docs/guide/selectors.md) (forms,
captures, specificity) and the [JSON + Spectre tutorial](https://github.com/standardbeagle/strata/blob/main/docs/guide/tutorial-json-spectre.md).

## Licensing

Strata is MIT. It pins JsonPath.Net 2.2.0 and Json.More.Net 2.2.0, the last plain-MIT releases;
3.x is deliberately not used because its NuGet binaries carry the json-everything maintenance-fee EULA.
