namespace Strata.Layout.Yoga.Tests;

using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;

public sealed class YogaLayoutPassTests
{
    private static ICascadeResult Style(string css, ITreeNode root)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var parser = new CssStylesheetParser(new CssSelectorLanguage(), registry);
        var stylesheet = parser.Parse(css);
        return new Cascade(registry).Compute(root, stylesheet);
    }

    [Fact]
    public void Flex_row_splits_available_width_between_grow_children()
    {
        var root = new LayoutTestNode("Row", id: "row")
            .Add(new LayoutTestNode("Cell", id: "a"))
            .Add(new LayoutTestNode("Cell", id: "b"));

        var cascade = Style(
            """
            #row { display: flex; flex-direction: row; }
            Cell { flex-grow: 1; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(30, 3));

        var a = result.GetRect(root.Children.First());
        var b = result.GetRect(root.Children.Last());

        a.X.Should().Be(0);
        a.Width.Should().Be(15);
        b.X.Should().Be(15);
        b.Width.Should().Be(15);
        a.Right.Should().Be(b.X, "adjacent boxes must share an exact integer boundary (no sub-cell drift)");
    }

    [Fact]
    public void Fixed_width_child_takes_its_declared_cells()
    {
        var root = new LayoutTestNode("Row")
            .Add(new LayoutTestNode("Cell", id: "fixed"))
            .Add(new LayoutTestNode("Cell", id: "rest"));

        var cascade = Style(
            """
            Row { display: flex; flex-direction: row; }
            #fixed { width: 8; }
            #rest { flex-grow: 1; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(20, 1));

        result.GetRect(root.Children.First()).Width.Should().Be(8);
        result.GetRect(root.Children.Last()).Width.Should().Be(12);
    }

    [Fact]
    public void Grid_template_columns_places_cells_at_track_offsets()
    {
        var root = new LayoutTestNode("Grid", id: "grid")
            .Add(new LayoutTestNode("Cell"))
            .Add(new LayoutTestNode("Cell"))
            .Add(new LayoutTestNode("Cell"))
            .Add(new LayoutTestNode("Cell"));

        // Two columns (10, 20 cells), implicit two rows.
        var cascade = Style(
            """
            #grid { display: grid; grid-template-columns: 10 20; grid-template-rows: 2 2; width: 30; height: 4; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(30, 4));
        var cells = root.Children.ToList();

        // Row-major fill: c0=(0,0) c1=(10,0) c2=(0,2) c3=(10,2).
        result.GetRect(cells[0]).X.Should().Be(0);
        result.GetRect(cells[1]).X.Should().Be(10);
        result.GetRect(cells[1]).Width.Should().Be(20);
        result.GetRect(cells[2]).Y.Should().Be(2);
        result.GetRect(cells[3]).X.Should().Be(10);
        result.GetRect(cells[3]).Y.Should().Be(2);
    }

    [Fact]
    public void Fractional_widths_round_to_cells_without_drift()
    {
        // 3 equal flex children over 10 cells => 3.33 each. Edges must round so the row
        // remains exactly 10 cells wide with no gaps or overlaps.
        var root = new LayoutTestNode("Row")
            .Add(new LayoutTestNode("Cell"))
            .Add(new LayoutTestNode("Cell"))
            .Add(new LayoutTestNode("Cell"));

        var cascade = Style(
            """
            Row { display: flex; flex-direction: row; }
            Cell { flex-grow: 1; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(10, 1));
        var cells = root.Children.ToList();

        var r0 = result.GetRect(cells[0]);
        var r1 = result.GetRect(cells[1]);
        var r2 = result.GetRect(cells[2]);

        r0.X.Should().Be(0);
        r1.X.Should().Be(r0.Right, "no gap between cell 0 and cell 1");
        r2.X.Should().Be(r1.Right, "no gap between cell 1 and cell 2");
        r2.Right.Should().Be(10, "the row spans exactly the available width");
    }

    [Fact]
    public void Absolute_positioned_child_uses_inset_offsets()
    {
        var root = new LayoutTestNode("Panel", id: "panel")
            .Add(new LayoutTestNode("Float", id: "float"));

        var cascade = Style(
            """
            #panel { display: flex; width: 40; height: 10; }
            #float { position: absolute; top: 2; left: 5; width: 6; height: 1; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(40, 10));
        var floatRect = result.GetRect(root.Children.First());

        floatRect.X.Should().Be(5);
        floatRect.Y.Should().Be(2);
        floatRect.Width.Should().Be(6);
        floatRect.Height.Should().Be(1);
    }

    [Fact]
    public void Gap_inserts_space_between_flex_items()
    {
        var root = new LayoutTestNode("Row")
            .Add(new LayoutTestNode("Cell", id: "a"))
            .Add(new LayoutTestNode("Cell", id: "b"));

        var cascade = Style(
            """
            Row { display: flex; flex-direction: row; column-gap: 2; }
            #a { width: 4; }
            #b { width: 4; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(20, 1));

        result.GetRect(root.Children.First()).Right.Should().Be(4);
        result.GetRect(root.Children.Last()).X.Should().Be(6, "a 2-cell gap separates the two 4-cell items");
    }

    [Fact]
    public void Nested_children_get_absolute_coordinates()
    {
        var inner = new LayoutTestNode("Cell", id: "inner");
        var root = new LayoutTestNode("Outer", id: "outer")
            .Add(new LayoutTestNode("Mid", id: "mid").Add(inner));

        var cascade = Style(
            """
            #outer { display: flex; flex-direction: column; padding: 1; width: 20; height: 10; }
            #mid { display: flex; flex-direction: column; flex-grow: 1; }
            #inner { flex-grow: 1; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(20, 10));

        // outer padding=1 pushes mid (and thus inner) to (1,1) absolute.
        result.GetRect(inner).X.Should().Be(1);
        result.GetRect(inner).Y.Should().Be(1);
    }

    [Fact]
    public void Tree_with_no_layout_properties_is_trivial()
    {
        var root = new LayoutTestNode("Window")
            .Add(new LayoutTestNode("Process"))
            .Add(new LayoutTestNode("Process"));

        var cascade = Style("Process { color: red; }", root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(80, 24));

        result.Trivial.Should().BeTrue();
    }

    [Fact]
    public void Display_declaration_makes_layout_non_trivial()
    {
        var root = new LayoutTestNode("Window")
            .Add(new LayoutTestNode("Process"));

        var cascade = Style("Window { display: flex; }", root);

        YogaLayoutPass.Compute(root, cascade, new Size(80, 24)).Trivial.Should().BeFalse();
    }

    [Fact]
    public void Percent_margin_and_padding_apply()
    {
        // Both used to parse and then be dropped by the layout pass (only positive cells applied).
        var inner = new LayoutTestNode("Cell", id: "inner");
        var root = new LayoutTestNode("Outer", id: "outer").Add(inner);

        var cascade = Style(
            """
            #outer { display: flex; width: 40; height: 10; padding: 10%; }
            #inner { margin: 5%; flex-grow: 1; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(40, 10));

        // CSS: percentages of padding and margin resolve against the containing block's width.
        // padding 10% of 40 = 4; inner's containing block is outer's 32-cell content box, 5% = 1.6.
        result.GetRect(inner).X.Should().Be(6);
        result.GetRect(inner).Y.Should().Be(6);
    }

    [Fact]
    public void Negative_margin_pulls_a_sibling_back()
    {
        var root = new LayoutTestNode("Row")
            .Add(new LayoutTestNode("Cell", id: "a"))
            .Add(new LayoutTestNode("Cell", id: "b"));

        var cascade = Style(
            """
            Row { display: flex; flex-direction: row; }
            #a { width: 4; }
            #b { width: 4; margin: -1; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(20, 3));

        result.GetRect(root.Children.Last()).X.Should().Be(3, "a -1 margin overlaps the previous box by one cell");
    }

    [Fact]
    public void Auto_margin_centers_a_flex_item()
    {
        var root = new LayoutTestNode("Row").Add(new LayoutTestNode("Cell", id: "a"));

        var cascade = Style(
            """
            Row { display: flex; flex-direction: row; width: 20; height: 5; }
            #a { width: 4; height: 1; margin: auto; }
            """, root);

        var rect = YogaLayoutPass.Compute(root, cascade, new Size(20, 5)).GetRect(root.Children.First());

        rect.X.Should().Be(8);
        rect.Y.Should().Be(2);
    }

    [Fact]
    public void Explicit_zero_row_gap_overrides_gap()
    {
        var root = new LayoutTestNode("Col")
            .Add(new LayoutTestNode("Cell", id: "a"))
            .Add(new LayoutTestNode("Cell", id: "b"));

        var cascade = Style(
            """
            Col { display: flex; flex-direction: column; gap: 2; row-gap: 0; }
            Cell { height: 1; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(10, 10));

        result.GetRect(root.Children.Last()).Y.Should().Be(1);
    }

    [Fact]
    public void Max_width_alone_makes_layout_non_trivial_and_none_is_accepted()
    {
        var root = new LayoutTestNode("Window", id: "w")
            .Add(new LayoutTestNode("Process", id: "p"))
            .Add(new LayoutTestNode("Process", id: "q"));

        var cascade = Style("#p { max-width: 5; } #q { max-width: none; }", root);
        var result = YogaLayoutPass.Compute(root, cascade, new Size(80, 24));

        result.Trivial.Should().BeFalse();
        result.GetRect(root.Children.First()).Width.Should().Be(5);
        result.GetRect(root.Children.Last()).Width.Should().Be(80);
    }

    [Theory]
    [InlineData("width: -5")]
    [InlineData("height: -1")]
    [InlineData("padding: -1")]
    [InlineData("gap: -2")]
    [InlineData("flex-basis: -3")]
    [InlineData("width: 1fr")]
    [InlineData("max-width: 1fr")]
    [InlineData("width: NaN")]
    [InlineData("width: Infinity")]
    [InlineData("flex-grow: NaN")]
    [InlineData("grid-template-columns: 10 -5")]
    public void Out_of_range_lengths_are_dropped_with_a_diagnostic(string declaration)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var parser = new CssStylesheetParser(new CssSelectorLanguage(), registry);

        parser.Parse($"Cell {{ {declaration}; }}", out var diagnostics);

        diagnostics.Should().ContainSingle();
    }

    [Theory]
    [InlineData("margin: -1")]
    [InlineData("left: -2")]
    [InlineData("max-width: none")]
    [InlineData("width: AUTO")]
    public void Css_valid_lengths_parse(string declaration)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var parser = new CssStylesheetParser(new CssSelectorLanguage(), registry);

        parser.Parse($"Cell {{ {declaration}; }}", out var diagnostics);

        diagnostics.Should().BeEmpty();
    }

    [Theory]
    [InlineData("10.5")]
    [InlineData("2.5")]
    [InlineData("33.3")]
    public void Nested_fractional_boxes_stay_inside_their_parent(string width)
    {
        // Summing Yoga's per-parent rounded offsets put the empty last child of #b one cell past
        // #b's right edge (10.5: #b = [11,21), child at 22) and past the start of #c.
        var b2 = new LayoutTestNode("Cell", id: "b2");
        var b = new LayoutTestNode("Cell", id: "b").Add(new LayoutTestNode("Cell", id: "b1")).Add(b2);
        var c = new LayoutTestNode("Cell", id: "c");
        var root = new LayoutTestNode("Row", id: "r")
            .Add(new LayoutTestNode("Cell", id: "a"))
            .Add(b)
            .Add(c);

        var cascade = Style(
            $$"""
            Row, Cell { display: flex; flex-direction: row; }
            #r { width: 100; height: 3; }
            #a, #b, #b1 { width: {{width}}; }
            #b2, #c { flex-grow: 1; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(100, 3));
        var rb = result.GetRect(b);
        var rb2 = result.GetRect(b2);

        rb2.X.Should().BeInRange(rb.X, rb.Right);
        rb2.Right.Should().BeLessThanOrEqualTo(rb.Right);
        result.GetRect(c).X.Should().Be(rb.Right);
    }

    [Fact]
    public void Fr_grid_tracks_share_the_free_space()
    {
        // fr tracks used to map to auto, so every fr column collapsed to zero width.
        var root = new LayoutTestNode("Grid", id: "grid");
        for (var i = 0; i < 6; i++)
        {
            root.Add(new LayoutTestNode("Cell"));
        }

        var cascade = Style(
            """
            #grid { display: grid; grid-template-columns: 10 1fr 2fr; column-gap: 1; width: 42; padding: 1; }
            Cell { height: 1; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(80, 10));
        var cells = root.Children.Select(result.GetRect).ToList();

        // Content box 40; free = 40 - 10 - 2 gaps = 28 → 1fr = 9.33, 2fr = 18.67.
        cells.Select(c => c.X).Should().Equal(1, 12, 22, 1, 12, 22);
        cells.Select(c => c.Width).Should().Equal(10, 9, 19, 10, 9, 19);
        cells.Select(c => c.Y).Should().Equal(1, 1, 1, 2, 2, 2);
    }

    [Fact]
    public void Nested_fr_grids_resolve()
    {
        var inner = new LayoutTestNode("Grid", id: "inner").Add(new LayoutTestNode("Cell")).Add(new LayoutTestNode("Cell"));
        var root = new LayoutTestNode("Grid", id: "outer").Add(new LayoutTestNode("Cell")).Add(inner);

        var cascade = Style(
            """
            #outer { display: grid; grid-template-columns: 1fr 1fr; width: 40; }
            #inner { display: grid; grid-template-columns: 1fr 3fr; }
            Cell { height: 1; }
            """, root);

        var result = YogaLayoutPass.Compute(root, cascade, new Size(40, 5));
        var innerCells = inner.Children.Select(result.GetRect).ToList();

        result.GetRect(inner).X.Should().Be(20);
        result.GetRect(inner).Width.Should().Be(20);
        innerCells[0].Width.Should().Be(5);
        innerCells[1].X.Should().Be(25);
        innerCells[1].Width.Should().Be(15);
    }
}
