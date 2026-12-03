namespace Strata.Css.Tests;

using Strata.Core.Tests.TestFixtures;

/// <summary>
/// The of-type and nth-last pseudo-classes (Selectors 4 §13.3–13.4, "type" = the node's
/// <see cref="ITreeNode.Kind"/>) and the <c>~=</c> / <c>|=</c> attribute operators (§6.1). Each
/// selector is matched outside and inside a <see cref="TreeQueryScope"/> (the cascade's path).
/// </summary>
public sealed class OfTypeAndAttributeOperatorTests
{
    private static readonly CssSelectorLanguage Css = new();

    /// <summary>Indexes of the nodes <paramref name="selector"/> matches, both ways, which must agree.</summary>
    private static int[] Matching(string selector, IReadOnlyList<TestNode> nodes)
    {
        var sel = Css.Parse(selector);
        var plain = Enumerable.Range(0, nodes.Count).Where(i => sel.Matches(nodes[i], out _)).ToArray();
        int[] scoped;
        using (TreeQueryScope.Begin())
        {
            scoped = Enumerable.Range(0, nodes.Count).Where(i => sel.Matches(nodes[i], out _)).ToArray();
        }

        scoped.Should().Equal(plain, "the scoped (cascade) path must agree with the plain path");
        return plain;
    }

    /// <summary>A parent "P" with children of the given kinds; returns the children.</summary>
    private static TestNode[] Children(params string[] kinds)
    {
        var parent = new TestNode("P");
        var kids = kinds.Select(k => new TestNode(k)).ToArray();
        foreach (var k in kids)
        {
            parent.Add(k);
        }

        return kids;
    }

    // Children:              0  1  2  3  4  5  6
    private static TestNode[] Mixed() => Children("a", "b", "a", "a", "c", "b", "a");

    [Theory]
    [InlineData(":first-of-type", "0,1,4")]
    [InlineData(":last-of-type", "4,5,6")]
    [InlineData(":only-of-type", "4")]
    [InlineData("a:first-of-type", "0")]
    [InlineData("b:last-of-type", "5")]
    [InlineData(":nth-of-type(2)", "2,5")]
    [InlineData(":nth-of-type(odd)", "0,1,3,4")]
    [InlineData(":nth-of-type(even)", "2,5,6")]
    [InlineData("a:nth-of-type(n+3)", "3,6")]
    [InlineData(":nth-last-of-type(1)", "4,5,6")]
    [InlineData(":nth-last-of-type(2)", "1,3")]
    [InlineData("a:nth-last-of-type(-n+2)", "3,6")]
    [InlineData(":nth-last-child(1)", "6")]
    [InlineData(":nth-last-child(2n)", "1,3,5")]
    [InlineData(":nth-last-child(-n+3)", "4,5,6")]
    [InlineData(":nth-child(2):nth-of-type(1)", "1")]
    [InlineData(":not(:first-of-type)", "2,3,5,6")]
    public void Structural_pseudo_classes_count_the_right_siblings(string selector, string expected)
    {
        string.Join(",", Matching(selector, Mixed())).Should().Be(expected);
    }

    [Fact]
    public void Of_type_counts_the_primary_kind_not_the_kind_hierarchy()
    {
        // Selectors 4: "type" is the element's own name. A FileInfo and a DirectoryInfo share the
        // FileSystemInfo base, but each is first of its own type.
        var parent = new TestNode("Dir");
        var file = new TestNode("FileInfo", kindHierarchy: ["FileInfo", "FileSystemInfo"]);
        var dir = new TestNode("DirectoryInfo", kindHierarchy: ["DirectoryInfo", "FileSystemInfo"]);
        parent.Add(file).Add(dir);

        Matching("FileSystemInfo:first-of-type", [file, dir]).Should().Equal(0, 1);
        Matching("FileSystemInfo:nth-of-type(2)", [file, dir]).Should().BeEmpty();
    }

    [Fact]
    public void A_node_without_a_parent_is_first_last_and_only_of_its_type()
    {
        var root = new TestNode("a");
        foreach (var selector in new[] { ":first-of-type", ":last-of-type", ":only-of-type", ":nth-of-type(1)", ":nth-last-of-type(1)", ":nth-last-child(1)" })
        {
            Matching(selector, [root]).Should().Equal([0], selector);
        }

        Matching(":nth-of-type(2)", [root]).Should().BeEmpty();
    }

    [Theory]
    [InlineData(":nth-of-type(1)", 0, 1, 0)]
    [InlineData(":nth-last-child(2)", 0, 1, 0)]
    [InlineData(":first-of-type", 0, 1, 0)]
    public void Specificity_is_one_pseudo_class(string selector, int a, int b, int c)
    {
        Css.Parse(selector).Specificity.Should().Be(new Specificity(a, b, c));
    }

    [Theory]
    [InlineData(":nth-of-type()")]
    [InlineData(":nth-last-of-type(x)")]
    [InlineData(":nth-last-child(2n of .a)")]
    [InlineData(":first-of-type(1)")]
    public void Invalid_forms_are_syntax_errors(string selector)
    {
        Action act = () => Css.Parse(selector);
        act.Should().Throw<CssParseException>();
    }

    [Fact]
    public void Of_type_selectors_have_sibling_position_reach()
    {
        foreach (var selector in new[] { ":first-of-type", ":last-of-type", ":only-of-type", ":nth-of-type(2)", ":nth-last-of-type(2)", ":nth-last-child(1)" })
        {
            ((ISummarizedSelector)Css.Parse(selector)).Summary.Reach.Should().Be(SelectorReach.SiblingPosition, selector);
        }
    }

    // ---------------------------------------------------------------- ~= and |=

    private static TestNode[] WithAttribute(params string?[] values)
    {
        var parent = new TestNode("P");
        var nodes = values.Select(v => new TestNode(
            "n",
            attributes: v is null ? null : new Dictionary<string, object?> { ["lang"] = v })).ToArray();
        foreach (var n in nodes)
        {
            parent.Add(n);
        }

        return nodes;
    }

    //                                                0       1        2      3        4           5     6      7
    private static TestNode[] Values() => WithAttribute("en", "en-US", "EN", "en us", "fr en\tde", "", "-x", null);

    [Theory]
    [InlineData("[lang~=en]", "0,3,4")]
    [InlineData("[lang~=\"en\"]", "0,3,4")]
    [InlineData("[lang~=de]", "4")]
    [InlineData("[lang~=EN]", "2")]
    [InlineData("[lang~=\"en us\"]", "")] // a word with whitespace matches nothing
    [InlineData("[lang~=\"\"]", "")] // the empty word matches nothing
    [InlineData("[lang|=en]", "0,1")]
    [InlineData("[lang|=\"en\"]", "0,1")]
    [InlineData("[lang|=en-US]", "1")]
    [InlineData("[lang|=EN]", "2")]
    [InlineData("[lang|=\"\"]", "5,6")] // exactly "" or starting with "-"
    [InlineData("[lang|=fr]", "")]
    public void Word_and_dash_prefix_operators_match_as_selectors_4_says(string selector, string expected)
    {
        string.Join(",", Matching(selector, Values())).Should().Be(expected);
    }

    [Fact]
    public void Word_operator_splits_at_every_css_whitespace_character()
    {
        var nodes = WithAttribute("a\nb", "a\rb", "a\fb", "a b");
        Matching("[lang~=b]", nodes).Should().Equal([0, 1, 2], "U+00A0 is not CSS whitespace");
    }

    [Fact]
    public void A_non_string_attribute_is_read_in_its_invariant_form()
    {
        var parent = new TestNode("P");
        var n = new TestNode("n", attributes: new Dictionary<string, object?> { ["v"] = 12 });
        parent.Add(n);
        Matching("[v|=\"12\"]", [n]).Should().Equal([0]);
        Matching("[v~=\"12\"]", [n]).Should().Equal([0]);
    }

    [Fact]
    public void New_operators_count_as_attribute_selectors_in_specificity()
    {
        Css.Parse("n[lang~=en]").Specificity.Should().Be(new Specificity(0, 1, 1));
        Css.Parse("[lang|=en]").Specificity.Should().Be(new Specificity(0, 1, 0));
    }
}
