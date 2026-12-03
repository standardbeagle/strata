namespace Strata.Layout.Yoga.Tests;

using Strata.Core;
using Strata.Core.Tests.TestFixtures;
using Strata.Css;
using Strata.Properties.Styling;

/// <summary>
/// Every styling and layout property value parser (colors, lengths, enums, numbers, track lists,
/// the box and border shorthands), fed seeded mutations of valid values through the stylesheet
/// parser: a bad value is a diagnostic, never an exception, and whatever parses cascades and lays
/// out without throwing.
/// </summary>
public sealed class PropertyValueFuzzTests
{
    private static readonly string[] Declarations =
    [
        "color: red", "color: #ff8800", "color: #f80", "color: rgb(1, 2, 3)", "color: rgba(1,2,3,0.5)",
        "background: hsl(120, 50%, 50%)", "color: none", "background: transparent", "color: bright-blue",
        "color: #12345678", "color: rgb(300, -1, 2.5)",
        "font-weight: bold", "font-style: italic", "text-decoration: underline", "text-align: right",
        "overflow: hidden", "wrap: nowrap",
        "padding: 1", "padding: 1 2", "padding: 1 2 3", "padding: 1 2 3 4", "padding-left: 3",
        "margin: -1 auto", "margin: 0 0 0 auto", "margin-top: 50%",
        "border: solid red 1", "border: rounded", "border: 0", "border-style: double", "border-color: blue",
        "display: flex", "display: grid", "flex-direction: column", "flex-wrap: wrap-reverse",
        "align-items: center", "justify-content: space-between", "position: absolute",
        "flex-grow: 2", "flex-shrink: 0.5", "z-index: -3", "flex-basis: 10",
        "width: 50%", "height: 10", "min-width: auto", "max-width: none", "max-height: 99999999999",
        "top: -2", "left: 1.5", "gap: 1", "row-gap: 2", "column-gap: 0",
        "grid-template-columns: 1fr 2fr 10", "grid-template-rows: auto 1fr", "grid-template-columns: repeat(3, 1fr)",
        "width: 1e308", "height: -0", "flex-grow: NaN", "width: 2147483648",
    ];

    private static readonly string[] Corpus = BuildCorpus();

    private static string[] BuildCorpus()
    {
        var sheets = new List<string>();
        for (var i = 0; i < Declarations.Length; i += 3)
        {
            var block = string.Join("; ", Declarations.Skip(i).Take(3));
            sheets.Add($"Box {{ {block} }}");
        }

        sheets.Add("#outer { display: flex; width: 20; height: 10 } #inner { flex-grow: 1 }");
        return sheets.ToArray();
    }

    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    public void Mutated_values_are_diagnostics_and_what_parses_cascades_and_lays_out(int seed)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var parser = new CssStylesheetParser(new CssSelectorLanguage(), registry);
        var properties = Declarations.Select(d => d[..d.IndexOf(':')]).Distinct().ToArray();
        var inner = new LayoutTestNode("Box", id: "inner", text: "hello world");
        var root = new LayoutTestNode("Box", id: "outer").Add(inner).Add(new LayoutTestNode("Box"));

        foreach (var input in Fuzz.Mutants(seed, Corpus, 2_000))
        {
            try
            {
                var parsed = parser.Parse(input);
                var cascade = new Cascade(registry).Compute(root, parsed.Stylesheet);
                foreach (var property in properties)
                {
                    cascade.GetComputed<IPropertyValue>(inner, property);
                }

                YogaLayoutPass.Compute(root, cascade, new Size(40, 20), n => ((LayoutTestNode)n).Text);
            }
            catch (Exception ex)
            {
                throw new Xunit.Sdk.XunitException($"{Fuzz.Show(input)} threw {ex}");
            }
        }
    }

    [Theory]
    [InlineData("color: rgb(", ")")]
    [InlineData("grid-template-columns: repeat(2, ", ")")]
    [InlineData("padding: ", " 1")]
    [InlineData("border: ", " solid")]
    public void Deeply_nested_or_long_values_are_diagnostics(string open, string close)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var parser = new CssStylesheetParser(new CssSelectorLanguage(), registry);
        Fuzz.OnSmallStack(() =>
        {
            foreach (var depth in new[] { 2, 1_000, 100_000 })
            {
                var parsed = parser.Parse("Box { " + Fuzz.Nest(open, "1", close, depth) + " }");
                parsed.Stylesheet.Should().NotBeNull();
            }
        });
    }
}
