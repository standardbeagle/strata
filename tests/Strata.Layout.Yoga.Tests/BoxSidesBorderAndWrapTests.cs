namespace Strata.Layout.Yoga.Tests;

using Strata.Core;
using Strata.Core.Properties;
using Strata.Css;
using Strata.Properties.Styling;

/// <summary>
/// The <c>padding</c>/<c>margin</c> shorthands and their per-side longhands, the one-cell
/// <c>border</c>, and <c>flex-wrap</c>, through CSS → cascade → <see cref="YogaLayoutPass"/>. The
/// expected rects are what a browser lays out for the same CSS with 1 cell = 1px.
/// </summary>
public sealed class BoxSidesBorderAndWrapTests
{
    private static (LayoutResult Layout, ICascadeResult Cascade) Layout(string css, ITreeNode root, Size available, bool measureText = false)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var parsed = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css);
        parsed.Diagnostics.Should().BeEmpty();
        var cascade = new Cascade(registry).Compute(root, parsed.Stylesheet);
        var layout = measureText
            ? YogaLayoutPass.Compute(root, cascade, available, n => ((LayoutTestNode)n).Text)
            : YogaLayoutPass.Compute(root, cascade, available);
        return (layout, cascade);
    }

    /// <summary>A 20×10 flex row (#outer) holding one growing child (#inner); returns the child's rect.</summary>
    private static Rect InnerRect(string css)
    {
        var inner = new LayoutTestNode("Box", id: "inner");
        var root = new LayoutTestNode("Box", id: "outer").Add(inner);
        var (layout, _) = Layout(
            "#outer { display: flex; flex-direction: row; width: 20; height: 10; } #inner { flex-grow: 1; } " + css,
            root,
            new Size(40, 20));
        return layout.GetRect(inner);
    }

    [Theory]
    [InlineData("#outer { padding: 1; }", 1, 1, 18, 8)]
    [InlineData("#outer { padding: 1 2; }", 2, 1, 16, 8)]
    [InlineData("#outer { padding: 1 2 3; }", 2, 1, 16, 6)]
    [InlineData("#outer { padding: 1 2 3 4; }", 4, 1, 14, 6)]
    [InlineData("#outer { padding-top: 2; padding-left: 3; }", 3, 2, 17, 8)]
    [InlineData("#outer { padding: 1; padding-left: 5; }", 5, 1, 14, 8)]
    [InlineData("#outer { padding-left: 5; padding: 1; }", 1, 1, 18, 8)]
    [InlineData("#outer { padding: 1 !important; } #outer { padding-left: 5; }", 1, 1, 18, 8)]
    [InlineData("#inner { margin: 1 2 3 4; }", 4, 1, 14, 6)]
    [InlineData("#inner { margin: 0 0 0 auto; width: 4; flex-grow: 0; }", 16, 0, 4, 10)]
    [InlineData("#inner { margin-right: -2; }", 0, 0, 22, 10)]
    public void Padding_and_margin_take_one_to_four_values_and_per_side_longhands(string css, int x, int y, int width, int height)
    {
        InnerRect(css).Should().Be(new Rect(x, y, width, height));
    }

    [Theory]
    [InlineData("padding: 1 2 3 4 5", "Invalid value for 'padding': 'padding' takes 1 to 4 values, not 5")]
    [InlineData("padding: 1 -1", "Invalid value for 'padding': '-1': 'padding-right' cannot be negative")]
    [InlineData("margin: 1 x", "Invalid value for 'margin': 'x' is not a valid length for property 'margin-right'")]
    [InlineData("padding: auto", "Invalid value for 'padding': 'auto': 'padding-top' does not take 'auto'")]
    [InlineData("padding: 1 AUTO", "Invalid value for 'padding': 'AUTO': 'padding-right' does not take 'auto'")]
    public void An_invalid_shorthand_drops_the_whole_declaration(string declaration, string message)
    {
        var registry = StylingProperties.CreateRegistry();
        var parsed = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse($"a {{ {declaration}; }}");

        parsed.Diagnostics.Should().ContainSingle().Which.Message.Should().Be(message);
        parsed.Stylesheet.Rules.SelectMany(r => r.Declarations).Should().BeEmpty("no side is set by an invalid shorthand");
    }

    [Fact]
    public void A_shorthand_is_stored_as_its_longhands_in_place()
    {
        var registry = StylingProperties.CreateRegistry();
        var parsed = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse("a { padding: 1 2 !important; margin: inherit; }");

        parsed.Stylesheet.Rules.Single().Declarations.Select(d => $"{d.Property}={Show(d.Value)}{(d.Important ? "!" : string.Empty)}")
            .Should().Equal(
                "padding-top=1!", "padding-right=2!", "padding-bottom=1!", "padding-left=2!",
                "margin-top=inherit", "margin-right=inherit", "margin-bottom=inherit", "margin-left=inherit");

        static string Show(IPropertyValue v) => v is LengthValue l ? l.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : v.ToString()!;
    }

    [Fact]
    public void Keywords_on_a_shorthand_reach_every_side()
    {
        var child = new LayoutTestNode("Box", id: "child");
        var root = new LayoutTestNode("Box", id: "parent").Add(child);
        var (_, cascade) = Layout(
            "#parent { padding: 1 2 3 4; } #child { padding: 9; } #child { padding: inherit; padding-top: initial; }",
            root,
            new Size(40, 20));

        string Side(string property) => cascade.GetComputed<LengthValue>(child, property).Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        new[] { Side("padding-top"), Side("padding-right"), Side("padding-bottom"), Side("padding-left") }
            .Should().Equal("0", "2", "3", "4");
    }

    // ---------------------------------------------------------------- border

    [Theory]
    [InlineData("#outer { border: solid; }", 1, 1, 18, 8)]
    [InlineData("#outer { border-style: double; }", 1, 1, 18, 8)]
    [InlineData("#outer { border: rounded; padding: 1 2; }", 3, 2, 14, 6)]
    [InlineData("#outer { border: 0 solid; }", 0, 0, 20, 10)] // a zero width draws no border
    [InlineData("#outer { border: solid; border-style: none; }", 0, 0, 20, 10)]
    [InlineData("#outer { border-style: hidden; }", 0, 0, 20, 10)]
    public void A_border_takes_one_cell_on_every_side(string css, int x, int y, int width, int height)
    {
        InnerRect(css).Should().Be(new Rect(x, y, width, height));
    }

    [Fact]
    public void A_bordered_text_leaf_is_its_text_plus_the_border()
    {
        var leaf = new LayoutTestNode("Leaf", text: "abc");
        var root = new LayoutTestNode("Root").Add(leaf);
        var (layout, _) = Layout(
            "Root { display: flex; flex-direction: column; align-items: flex-start; } Leaf { border: solid; }",
            root,
            new Size(40, 10),
            measureText: true);

        layout.GetRect(leaf).Should().Be(new Rect(0, 0, 5, 3));
    }

    // ---------------------------------------------------------------- flex-wrap

    /// <summary>A 10×4 flex row of three 4-cell items that do not shrink: two fit on a line.</summary>
    private static Rect[] WrapRects(string wrapCss)
    {
        var root = new LayoutTestNode("Row", id: "row");
        for (var i = 0; i < 3; i++)
        {
            root.Add(new LayoutTestNode("Item"));
        }

        var (layout, _) = Layout(
            "#row { display: flex; flex-direction: row; width: 10; height: 4; " + wrapCss + " } Item { width: 4; flex-shrink: 0; }",
            root,
            new Size(40, 20));
        return root.Children.Select(layout.GetRect).ToArray();
    }

    [Fact]
    public void Nowrap_is_the_default_and_keeps_one_overflowing_line()
    {
        var expected = new[] { new Rect(0, 0, 4, 4), new Rect(4, 0, 4, 4), new Rect(8, 0, 4, 4) };
        WrapRects(string.Empty).Should().Equal(expected);
        WrapRects("flex-wrap: nowrap;").Should().Equal(expected);
    }

    [Fact]
    public void Wrap_breaks_items_into_lines_that_share_the_cross_space()
    {
        // align-content: normal (CSS's initial value) stretches the two lines to 2 cells each, and
        // align-items: stretch stretches the items to their line.
        WrapRects("flex-wrap: wrap;").Should().Equal(new Rect(0, 0, 4, 2), new Rect(4, 0, 4, 2), new Rect(0, 2, 4, 2));
    }

    [Fact]
    public void Wrap_reverse_stacks_lines_from_the_cross_end()
    {
        WrapRects("flex-wrap: wrap-reverse;").Should().Equal(new Rect(0, 2, 4, 2), new Rect(4, 2, 4, 2), new Rect(0, 0, 4, 2));
    }

    [Fact]
    public void Wrap_in_a_column_breaks_into_columns()
    {
        var root = new LayoutTestNode("Col", id: "col");
        for (var i = 0; i < 3; i++)
        {
            root.Add(new LayoutTestNode("Item"));
        }

        var (layout, _) = Layout(
            "#col { display: flex; flex-direction: column; flex-wrap: wrap; width: 10; height: 5; } Item { height: 2; flex-shrink: 0; }",
            root,
            new Size(40, 20));

        root.Children.Select(layout.GetRect).Should().Equal(new Rect(0, 0, 5, 2), new Rect(0, 2, 5, 2), new Rect(5, 0, 5, 2));
    }

    [Fact]
    public void Flex_wrap_does_nothing_outside_a_flex_container()
    {
        var root = new LayoutTestNode("Box", id: "box");
        for (var i = 0; i < 2; i++)
        {
            root.Add(new LayoutTestNode("Item"));
        }

        var (layout, _) = Layout(
            "#box { display: block; flex-wrap: wrap; width: 10; height: 4; } Item { width: 4; height: 1; }",
            root,
            new Size(40, 20));

        root.Children.Select(layout.GetRect).Should().Equal(new Rect(0, 0, 4, 1), new Rect(0, 1, 4, 1));
    }

    [Theory]
    [InlineData("flex-wrap: wraps")]
    [InlineData("flex-wrap: 1")]
    public void An_unknown_flex_wrap_value_is_invalid(string declaration)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var parsed = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse($"a {{ {declaration}; }}");

        parsed.Diagnostics.Should().ContainSingle().Which.Message.Should().StartWith("Invalid value for 'flex-wrap'");
    }

    [Theory]
    [InlineData("flex-grow: -1", "flex-grow")]
    [InlineData("flex-shrink: -0.5", "flex-shrink")]
    [InlineData("padding-left: auto", "padding-left")]
    public void A_value_css_does_not_allow_is_invalid(string declaration, string property)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var parsed = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse($"a {{ {declaration}; }}");

        parsed.Diagnostics.Should().ContainSingle().Which.Message.Should().StartWith($"Invalid value for '{property}'");
        parsed.Stylesheet.Rules.SelectMany(r => r.Declarations).Should().BeEmpty();
    }

    [Theory]
    [InlineData("flex-grow: 0")]
    [InlineData("flex-shrink: 0")]
    [InlineData("margin: auto")]
    [InlineData("grid-template-columns: NONE")]
    public void A_value_css_allows_is_valid(string declaration)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var parsed = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse($"a {{ {declaration}; }}");

        parsed.Diagnostics.Should().BeEmpty();
    }
}
