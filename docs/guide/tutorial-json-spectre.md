# Tutorial: render a JSON document with Spectre, styled by CSS and JSONPath

This tutorial renders a service-status report from a JSON file to the console. CSS rules style the
document by the kind of each object; JSONPath rules style it by **where things are** in the
document ("the latency field of every service", "the services slower than 200 ms"), which CSS cannot
express. The program is [`samples/Strata.Demo.JsonReport`](../../samples/Strata.Demo.JsonReport);
CI builds and runs it.

```bash
dotnet add package StandardBeagle.Strata.Adapters.JsonNode --prerelease
dotnet add package StandardBeagle.Strata.JsonPath --prerelease
dotnet add package StandardBeagle.Strata.Css --prerelease
dotnet add package StandardBeagle.Strata.Properties.Styling --prerelease
dotnet add package StandardBeagle.Strata.Render.Spectre --prerelease
```

## 1. The document as a tree

[`status.json`](../../samples/Strata.Demo.JsonReport/status.json):

```json
{
  "$type": "Report",
  "title": "Service status",
  "services": [
    { "$type": "Service", "name": "api",    "status": "up",   "latency": 12 },
    { "$type": "Service", "name": "worker", "status": "up",   "latency": 340 },
    { "$type": "Service", "name": "cache",  "status": "down", "latency": 0 },
    { "$type": "Service", "name": "search", "status": "up",   "latency": 85 }
  ],
  "alerts": [
    { "$type": "Alert", "level": "error", "text": "cache: connection refused" },
    { "$type": "Alert", "level": "info",  "text": "worker: queue depth 1200" }
  ]
}
```

```csharp
var json = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "status.json")))!;
var root = new JsonTreeAdapter().Wrap(json);
```

`JsonTreeAdapter` turns every JSON object, array and value into a node:

- an object's `Kind` is its `"$type"` (`Report`, `Service`, `Alert`), its properties are its
  attributes (`Service[status="down"]` reads them), and its property values are its children;
- an array's `Kind` is `array`;
- a string or number is a leaf whose `Kind` is `value`. A projection draws a leaf's text, which by
  default is the JSON value.

So the `worker` service is a `Service` node with three `value` children: `"worker"`, `"up"` and
`340`.

## 2. CSS rules

[`report.css`](../../samples/Strata.Demo.JsonReport/report.css):

```css
/* Each service and alert is one row: a grid whose cells are its property values. */
Service { display: grid; grid-template-columns: 8 6 7; column-gap: 2; color: green; }
Alert   { display: grid; grid-template-columns: 6 30; column-gap: 2; color: gray; }

/* The title is the only value directly under the report. */
Report > value { font-weight: bold; text-decoration: underline; }

Service[status="down"] { color: red; font-weight: bold; }
```

`display: grid` makes each service one row with a column per property. `color` inherits, so the
values in a row take their service's color.

The layout properties live in a separate set from the styling properties, so register both before
parsing:

```csharp
var registry = StylingProperties.CreateRegistry();
LayoutProperties.RegisterAll(registry);

var parsed = new CssStylesheetParser(new CssSelectorLanguage(), registry)
    .Parse(File.ReadAllText(Path.Combine(dir, "report.css")), "report.css");
foreach (var problem in parsed.Diagnostics)
{
    Console.Error.WriteLine(problem);
}
```

A mistake in the file (`colr: red`) does not stop the program: that declaration is dropped and
reported as `report.css:line:column: Unknown property 'colr'`, and the rest applies.

## 3. JSONPath rules

CSS can say "every `value` under a `Service`", but not "the `latency` value": the value nodes carry
no name a CSS selector can see. JSONPath addresses them by path. The sample keeps its JSONPath rules
as data:

```csharp
var jsonPath = new JsonPathSelectorLanguage();
var pathRules = new (string Path, (string Property, string Value)[] Declarations)[]
{
    ("$.services[*].latency", [("text-align", "right")]),
    ("$.services[?@.latency > 200]", [("color", "yellow")]),
    ("$.alerts[?@.level == 'error']", [("color", "red"), ("font-weight", "bold")]),
};
```

`CssStylesheetParser` only reads CSS selectors, so a JSONPath rule is built directly: a `Rule` is a
selector, its declarations and its position in the sheet. Each declaration's value is parsed by the
property's own descriptor, exactly as the CSS parser would:

```csharp
var rules = new List<IRule>(parsed.Stylesheet.Rules);
foreach (var (path, declarations) in pathRules)
{
    var values = declarations.Select(d => Declare(d.Property, d.Value)).ToList();
    rules.Add(new Strata.Core.Rule(jsonPath.Parse(path), values, rules.Count));
}

var sheet = new Stylesheet(Stylesheet.OrderRules(rules), version: 1);
var styles = new Cascade(registry).Compute(root, sheet);

Declaration Declare(string property, string value)
{
    if (!registry.TryGet(property, out var descriptor))
    {
        throw new InvalidOperationException($"Unknown property '{property}'.");
    }

    return new Declaration(property, descriptor.Parse(value), Important: false);
}
```

(`Strata.Core.Rule` is written out because Spectre.Console also has a `Rule` type.)

The JSONPath rules come after the CSS rules, so they win a tie. They rarely need to:
`$.services[?@.latency > 200]` has specificity (1,1,0) (a name step and a filter), which beats
`Service` at (0,0,1). See [selector reference: JSONPath specificity](selectors.md#specificity-1).

## 4. Render

```csharp
var projection = new SpectreProjection();
AnsiConsole.Write(projection.Project(root, styles, new Strata.Layout.Yoga.Size(60, -1)));
```

Passing a size runs the layout pass and draws every node at the rectangle it computed: the grids'
columns, padding, widths. Without a size the projection draws every leaf on its own line.

Finally the sample prints what each JSONPath rule matched, from the `location` capture every match
carries:

```csharp
foreach (var (path, _) in pathRules)
{
    foreach (var match in jsonPath.Parse(path).Find(root))
    {
        Console.WriteLine($"{path,-32} {match.Context.Captures["location"]}");
    }
}
```

## 5. Run it

`dotnet run --project samples/Strata.Demo.JsonReport | cat` (piped, so without colors):

```
Service status
api       up           12
worker    up          340
cache     down          0
search    up           85
error   cache: connection refused
info    worker: queue depth 1200

$.services[*].latency            $['services'][0]['latency']
$.services[*].latency            $['services'][1]['latency']
$.services[*].latency            $['services'][2]['latency']
$.services[*].latency            $['services'][3]['latency']
$.services[?@.latency > 200]     $['services'][1]
$.alerts[?@.level == 'error']    $['alerts'][0]
```

On a color terminal the same run writes these escape sequences (captured through `script`, with
`ESC` for the escape character):

```
ESC[1;4mService statusESC[0m
ESC[38;5;2mapiESC[0m       ESC[38;5;2mupESC[0m           ESC[38;5;2m12ESC[0m
ESC[38;5;3mworkerESC[0m    ESC[38;5;3mupESC[0m          ESC[38;5;3m340ESC[0m
ESC[1;38;5;1mcacheESC[0m     ESC[1;38;5;1mdownESC[0m          ESC[1;38;5;1m0ESC[0m
ESC[38;5;2msearchESC[0m    ESC[38;5;2mupESC[0m           ESC[38;5;2m85ESC[0m
ESC[1;38;5;1merrorESC[0m   ESC[1;38;5;1mcache: connection refusedESC[0m     
ESC[38;5;8minfoESC[0m    ESC[38;5;8mworker: queue depth 1200ESC[0m      
```

Reading the colors against the rules:

- `api` and `search` are green (`Service`).
- `worker` is yellow: `$.services[?@.latency > 200]` beats `Service`.
- `cache` is bold red: `Service[status="down"]` (0,1,1) beats `Service` (0,0,1).
- The latency column is right-aligned by `$.services[*].latency`: with a layout the Spectre projection
  aligns each text leaf in its box by its `text-align`.
- The `error` alert is bold red from its JSONPath rule; the `info` alert stays gray.
- The title is bold and underlined (`Report > value`).

## Where to go next

- Every JSONPath form, the captures and the specificity mapping: [selector reference](selectors.md#jsonpath-selectors).
- Which properties the Spectre projection draws, with and without a layout: [property reference](properties.md).
- A JSONPath router instead of a stylesheet: [`samples/Strata.Demo.RouterProjection`](../../samples/Strata.Demo.RouterProjection).
