// Tutorial: render a JSON document with Spectre, styled by CSS and JSONPath rules.
// docs/guide/tutorial-json-spectre.md walks through this file.
using System.Text.Json.Nodes;
using Spectre.Console;
using Strata;
using Strata.Adapters.JsonNode;
using Strata.Core;
using Strata.Css;
using Strata.JsonPath;
using Strata.Properties.Styling;
using Strata.Render.Spectre;

var dir = AppContext.BaseDirectory;
var json = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "status.json")))!;
var root = new JsonTreeAdapter().Wrap(json);

// The styling and layout properties (grid needs the layout set).
var registry = StylingProperties.CreateRegistry();
LayoutProperties.RegisterAll(registry);

// CSS rules from a file. Any problem is reported with its line and column; the rest still applies.
var parsed = new CssStylesheetParser(new CssSelectorLanguage(), registry)
    .Parse(File.ReadAllText(Path.Combine(dir, "report.css")), "report.css");
foreach (var problem in parsed.Diagnostics)
{
    Console.Error.WriteLine(problem);
}

// JSONPath rules address nodes by where they are in the document, which CSS cannot:
// "the latency field of every service", "the services slower than 200 ms".
var jsonPath = new JsonPathSelectorLanguage();
var pathRules = new (string Path, (string Property, string Value)[] Declarations)[]
{
    ("$.services[*].latency", [("text-align", "right")]),
    ("$.services[?@.latency > 200]", [("color", "yellow")]),
    ("$.alerts[?@.level == 'error']", [("color", "red"), ("font-weight", "bold")]),
};

var rules = new List<IRule>(parsed.Stylesheet.Rules);
foreach (var (path, declarations) in pathRules)
{
    var values = declarations.Select(d => Declare(d.Property, d.Value)).ToList();
    rules.Add(new Strata.Core.Rule(jsonPath.Parse(path), values, rules.Count));
}

var sheet = new Stylesheet(Stylesheet.OrderRules(rules), version: 1);
var styles = new Cascade(registry).Compute(root, sheet);

// Render with the layout pass so the grids get their columns. The default text of a node is its
// JSON value; containers draw only their children.
var projection = new SpectreProjection();
AnsiConsole.Write(projection.Project(root, styles, new Strata.Layout.Yoga.Size(60, 20)));

// What did each JSONPath rule match? The captures name the slice.
Console.WriteLine();
foreach (var (path, _) in pathRules)
{
    foreach (var match in jsonPath.Parse(path).Find(root))
    {
        Console.WriteLine($"{path,-32} {match.Context.Captures["location"]}");
    }
}

// Each property's descriptor parses its value text, exactly as the CSS parser would.
Declaration Declare(string property, string value)
{
    if (!registry.TryGet(property, out var descriptor))
    {
        throw new InvalidOperationException($"Unknown property '{property}'.");
    }

    return new Declaration(property, descriptor.Parse(value), Important: false);
}
