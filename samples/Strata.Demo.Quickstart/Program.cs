// Quickstart: style a tree with CSS and render it to the console.
// docs/guide/quickstart.md walks through this file.
using System.Text.Json.Nodes;
using Spectre.Console;
using Strata.Adapters.JsonNode;
using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;
using Strata.Render.Spectre;

// 1. A tree. The JsonNode adapter makes every JSON object a node; "$type" sets its Kind.
var json = JsonNode.Parse("""
    [
      { "$type": "Service", "Name": "api",    "Status": "up",   "Latency": 12 },
      { "$type": "Service", "Name": "worker", "Status": "up",   "Latency": 340 },
      { "$type": "Service", "Name": "cache",  "Status": "down", "Latency": 0 }
    ]
    """)!;
var root = new JsonTreeAdapter().Wrap(json);

// 2. A stylesheet. Attribute selectors read the JSON properties; each service is drawn as a grid
//    row whose cells are its property values.
const string css = """
    Service                 { display: grid; grid-template-columns: 8 6 5; color: green; }
    Service[Latency > 100]  { color: yellow; }
    Service[Status="down"]  { color: red; font-weight: bold; }
    """;

// 3. Register the styling and layout properties, parse the stylesheet and run the cascade.
var registry = StylingProperties.CreateRegistry();
LayoutProperties.RegisterAll(registry);
var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css).ThrowIfErrors();
var styles = new Cascade(registry).Compute(root, sheet);

// 4. Render 80 cells wide and as tall as it needs (-1). Each leaf (a JSON value) shows its value.
AnsiConsole.Write(new SpectreProjection().Project(root, styles, new Strata.Layout.Yoga.Size(80, -1)));

// 5. Ask the cascade why a node looks the way it does.
var cache = root.Children.Last();
var origin = styles.GetOrigin(cache, "color");
var winner = (CssSelector)origin.Rule!.Selector;
Console.WriteLine($"cache: color is {origin.Kind} by '{winner.Source}'");
