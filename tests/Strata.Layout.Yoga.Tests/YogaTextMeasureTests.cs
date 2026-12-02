namespace Strata.Layout.Yoga.Tests;

using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;

/// <summary>
/// Text leaves are sized by their content in terminal cells when the layout pass is given a text
/// selector: width = widest line's cells, height = line count after wrapping to the width Yoga
/// allows.
/// </summary>
public sealed class YogaTextMeasureTests
{
    private static readonly Func<ITreeNode, string?> Text = n => ((LayoutTestNode)n).Text;

    private static LayoutResult Layout(string css, ITreeNode root, Size available, Func<ITreeNode, string?>? text = null)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var parsed = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css);
        parsed.Diagnostics.Should().BeEmpty();
        var cascade = new Cascade(registry).Compute(root, parsed.Stylesheet);
        return YogaLayoutPass.Compute(root, cascade, available, text ?? Text);
    }

    /// <summary>A column whose children keep their measured width (no stretch).</summary>
    private const string Column = "Root { display: flex; flex-direction: column; align-items: flex-start; }";

    private static LayoutTestNode Leaf(string text, string? id = null) => new("Leaf", id, text: text);

    [Fact]
    public void Plain_text_leaf_is_as_wide_as_its_text_and_one_line_tall()
    {
        var leaf = Leaf("hello");
        var root = new LayoutTestNode("Root").Add(leaf);

        Layout(Column, root, new Size(40, 10)).GetRect(leaf).Should().Be(new Rect(0, 0, 5, 1));
    }

    [Fact]
    public void Multi_line_text_takes_its_widest_line_and_one_row_per_line()
    {
        var leaf = Leaf("one\nthree\nxy");
        var root = new LayoutTestNode("Root").Add(leaf);

        Layout(Column, root, new Size(40, 10)).GetRect(leaf).Should().Be(new Rect(0, 0, 5, 3));
    }

    [Fact]
    public void Text_wraps_at_whitespace_under_a_constrained_width()
    {
        // "the quick brown fox" is 19 cells; the column is 10 wide.
        var leaf = Leaf("the quick brown fox");
        var root = new LayoutTestNode("Root").Add(leaf);

        Layout("Root { display: flex; flex-direction: column; align-items: flex-start; width: 10; }", root, new Size(40, 10))
            .GetRect(leaf).Should().Be(new Rect(0, 0, 9, 2), "\"the quick\" / \"brown fox\": the widest wrapped line is 9");
    }

    [Fact]
    public void Stretched_text_takes_the_container_width_and_its_wrapped_height()
    {
        var leaf = Leaf("the quick brown fox");
        var root = new LayoutTestNode("Root").Add(leaf);

        Layout("Root { display: flex; flex-direction: column; width: 10; }", root, new Size(40, 10))
            .GetRect(leaf).Should().Be(new Rect(0, 0, 10, 2));
    }

    [Fact]
    public void Wrap_nowrap_keeps_one_line_and_overflows()
    {
        var leaf = Leaf("the quick brown fox");
        var root = new LayoutTestNode("Root").Add(leaf);

        Layout(
            "Root { display: flex; flex-direction: column; align-items: flex-start; width: 10; wrap: nowrap; }",
            root,
            new Size(40, 10)).GetRect(leaf).Should().Be(new Rect(0, 0, 19, 1), "wrap inherits from the container");
    }

    [Fact]
    public void A_word_wider_than_the_line_is_folded()
    {
        var leaf = Leaf("abcdefghijkl");
        var root = new LayoutTestNode("Root").Add(leaf);

        Layout("Root { display: flex; flex-direction: column; align-items: flex-start; width: 5; }", root, new Size(40, 10))
            .GetRect(leaf).Should().Be(new Rect(0, 0, 5, 3), "abcde / fghij / kl");
    }

    [Theory]
    [InlineData("漢字", 4)]               // East Asian wide: 2 cells each
    [InlineData("ｈｉ", 4)]               // fullwidth Latin
    [InlineData("😀", 2)]                 // emoji presentation (astral, a surrogate pair)
    [InlineData("é", 1)]            // e + combining acute accent
    [InlineData("a漢😀é", 6)]
    public void Wide_characters_take_two_cells_and_combining_marks_none(string text, int width)
    {
        var leaf = Leaf(text);
        var root = new LayoutTestNode("Root").Add(leaf);

        Layout(Column, root, new Size(40, 10)).GetRect(leaf).Should().Be(new Rect(0, 0, width, 1));
    }

    [Fact]
    public void Wide_characters_never_split_across_a_wrap()
    {
        // 10 cells of wide characters in a 5-cell column: 2 fit per line (4 cells), never 2.5.
        var leaf = Leaf("漢字漢字漢");
        var root = new LayoutTestNode("Root").Add(leaf);

        Layout("Root { display: flex; flex-direction: column; align-items: flex-start; width: 5; }", root, new Size(40, 10))
            .GetRect(leaf).Should().Be(new Rect(0, 0, 4, 3));
    }

    [Fact]
    public void Tabs_measure_to_eight_cell_stops()
    {
        var leaf = Leaf("漢\tc");
        var root = new LayoutTestNode("Root").Add(leaf);

        Layout(Column, root, new Size(40, 10)).GetRect(leaf).Should().Be(new Rect(0, 0, 9, 1));
    }

    [Fact]
    public void Explicit_width_overrides_the_measurement_and_the_text_wraps_to_it()
    {
        var narrow = Leaf("hello world", "narrow");
        var wide = Leaf("hello world", "wide");
        var fixedHeight = Leaf("hello world", "short");
        var root = new LayoutTestNode("Root").Add(narrow).Add(wide).Add(fixedHeight);

        var layout = Layout(
            Column + " #narrow { width: 5; } #wide { width: 20; } #short { width: 5; height: 1; }",
            root,
            new Size(40, 10));

        layout.GetRect(narrow).Should().Be(new Rect(0, 0, 5, 2), "\"hello\" / \"world\"");
        layout.GetRect(wide).Should().Be(new Rect(0, 2, 20, 1));
        layout.GetRect(fixedHeight).Should().Be(new Rect(0, 3, 5, 1), "a declared height wins over the line count");
    }

    [Fact]
    public void Padding_surrounds_the_measured_text()
    {
        var leaf = Leaf("abc");
        var root = new LayoutTestNode("Root").Add(leaf);

        Layout(Column + " Leaf { padding: 1; }", root, new Size(40, 10)).GetRect(leaf).Should().Be(new Rect(0, 0, 5, 3));
    }

    [Fact]
    public void Nested_flex_row_of_text_leaves_lays_out_side_by_side()
    {
        var file = Leaf("File");
        var edit = Leaf("Edit");
        var view = Leaf("View");
        var bar = new LayoutTestNode("Bar").Add(file).Add(edit).Add(view);
        var body = Leaf("body text");
        var root = new LayoutTestNode("Root").Add(bar).Add(body);

        var layout = Layout(
            """
            Root { display: flex; flex-direction: column; }
            Bar { display: flex; flex-direction: row; gap: 1; }
            """,
            root,
            new Size(80, 24));

        layout.GetRect(bar).Should().Be(new Rect(0, 0, 80, 1), "the row is as tall as its tallest text");
        layout.GetRect(file).Should().Be(new Rect(0, 0, 4, 1));
        layout.GetRect(edit).Should().Be(new Rect(5, 0, 4, 1));
        layout.GetRect(view).Should().Be(new Rect(10, 0, 4, 1));
        layout.GetRect(body).Should().Be(new Rect(0, 1, 80, 1));
    }

    [Fact]
    public void Flex_grow_adds_to_the_measured_width()
    {
        var label = Leaf("Name:");
        var value = Leaf("x", "value");
        var row = new LayoutTestNode("Root").Add(label).Add(value);

        var layout = Layout("Root { display: flex; flex-direction: row; } #value { flex-grow: 1; }", row, new Size(20, 1));

        layout.GetRect(label).Should().Be(new Rect(0, 0, 5, 1));
        layout.GetRect(value).Should().Be(new Rect(5, 0, 15, 1));
    }

    [Fact]
    public void Without_a_text_selector_no_leaf_is_measured()
    {
        var leaf = Leaf("hello");
        var root = new LayoutTestNode("Root").Add(leaf);
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(Column).Stylesheet;

        YogaLayoutPass.Compute(root, new Cascade(registry).Compute(root, sheet), new Size(40, 10))
            .GetRect(leaf).Should().Be(new Rect(0, 0, 0, 0));
    }

    [Fact]
    public void A_leaf_the_selector_gives_no_text_is_not_measured()
    {
        var leaf = Leaf("hello");
        var root = new LayoutTestNode("Root").Add(leaf);

        Layout(Column, root, new Size(40, 10), _ => null).GetRect(leaf).Should().Be(new Rect(0, 0, 0, 0));
    }

    [Fact]
    public void Containers_are_sized_by_their_children_not_their_own_text()
    {
        var leaf = Leaf("ab");
        var inner = new LayoutTestNode("Box", text: "a much longer container text").Add(leaf);
        var root = new LayoutTestNode("Root").Add(inner);

        Layout(Column + " Box { display: flex; }", root, new Size(40, 10)).GetRect(inner).Should().Be(new Rect(0, 0, 2, 1));
    }

    [Theory]
    [InlineData("", null, 0, 0)]
    [InlineData("abc", null, 3, 1)]
    [InlineData("a\n", null, 1, 2)]
    [InlineData("  indented words", 10, 10, 2)]  // "  indented" / "words": indentation is drawn
    [InlineData("one two three", 7, 7, 2)]        // "one two" / "three"
    [InlineData("ab   cd", 3, 2, 2)]              // the spaces at a break are dropped
    [InlineData("a b c", 3, 3, 2)]           // no break at a no-break space: "a b" / "c"
    [InlineData("a\rb", null, 3, 1)]              // \r is not a line break: drawn as its stand-in
    public void Measure_counts_cells_and_wrapped_lines(string text, int? wrapWidth, int width, int height)
        => CellText.Measure(text, wrapWidth).Should().Be((width, height));

    [Fact]
    public void ExpandTabs_uses_cell_widths_for_the_tab_stop()
    {
        CellText.ExpandTabs("a\tb").Should().Be("a       b");
        CellText.ExpandTabs("漢\tc\td").Should().Be("漢      c       d");
        CellText.ExpandTabs("x\n\ty").Should().Be("x\n        y");
        CellText.ExpandTabs("\uD800\t").Should().Be("\uD800       ", "an unpaired surrogate passes through for the caller to escape");
    }
}
