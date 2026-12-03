# StandardBeagle.Strata.Adapters.JsonNode

Wraps `System.Text.Json.Nodes.JsonNode` as a [Strata](https://github.com/standardbeagle/strata)
tree, so cascade and projections operate over JSON. **No third-party dependencies.**

```bash
dotnet add package StandardBeagle.Strata.Adapters.JsonNode --prerelease
```

```csharp
using System.Text.Json.Nodes;
using Strata.Adapters.JsonNode;

JsonNode json = JsonNode.Parse("""[{ "$type": "Service", "$id": "api", "Status": "up" }]""")!;
ITreeNode root = new JsonTreeAdapter().Wrap(json);
// root.Kind == "array"; its child has Kind "Service", Id "api" and the attribute Status = "up".
// Hand `root` to Cascade.Compute and a projection.
```

| JSON | Node |
|---|---|
| object | `Kind` = its `"$type"` string, else `object`; `Id` = its `"$id"` string; attributes = its properties; children = its property values, except `$type`, `$id` and nulls |
| array | `Kind` = `array`; children = its elements, except nulls |
| string, number, boolean | `Kind` = `value`, no children; a projection draws its value |

Attribute values are unwrapped: strings, `bool`, `int`/`long`/`double`, or the `JsonNode` for an
object or array. The adapter caches wrappers, so the same `JsonNode` gives the same node. Nodes have
no classes and no pseudo-states. `Underlying` is the `JsonNode`, which is what
`StandardBeagle.Strata.JsonPath` selectors evaluate against.

Documentation: the [quickstart](https://github.com/standardbeagle/strata/blob/main/docs/guide/quickstart.md) styles JSON; the
[JSON + Spectre tutorial](https://github.com/standardbeagle/strata/blob/main/docs/guide/tutorial-json-spectre.md) adds JSONPath rules.
