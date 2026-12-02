namespace Strata.Css.Tests;

using Strata.Core.Tests.TestFixtures;

/// <summary>
/// Selector behaviour that disagreed with a real engine (Chromium's <c>querySelectorAll</c> over
/// the same tree as an XML document) in the 2026-12 differential run. Each case is a minimal
/// repro of one class of mismatch, with the answer the browser and Selectors 4 give.
/// </summary>
public sealed class SelectorConformanceTests
{
    private static readonly CssSelectorLanguage Css = new();

    private static bool Match(string selector, ITreeNode node) => Css.Parse(selector).Matches(node, out _);

    /// <summary>Match both outside and inside a <see cref="TreeQueryScope"/> (the cascade's path).</summary>
    private static bool MatchBothWays(string selector, ITreeNode node)
    {
        var plain = Match(selector, node);
        bool scoped;
        using (TreeQueryScope.Begin())
        {
            scoped = Match(selector, node);
        }

        scoped.Should().Be(plain, "the scoped (cascade) path must agree with the plain path");
        return plain;
    }

    private static TestNode Chain(params TestNode[] nodes)
    {
        for (var i = 0; i + 1 < nodes.Length; i++)
        {
            nodes[i].Add(nodes[i + 1]);
        }

        return nodes[^1];
    }

    private static TestNode[] Siblings(TestNode parent, params string[] kinds)
    {
        var kids = kinds.Select(k => new TestNode(k)).ToArray();
        foreach (var k in kids)
        {
            parent.Add(k);
        }

        return kids;
    }

    [Fact]
    public void Descendant_combinator_tries_a_farther_ancestor_when_the_nearest_does_not_lead_to_a_match()
    {
        // A > B > B > D. "A > B D": the nearest B above D is the inner one, whose parent is not
        // A; the outer B (child of A) satisfies the selector. Before: no match (greedy).
        var d = Chain(new TestNode("A"), new TestNode("B"), new TestNode("B"), new TestNode("D"));
        MatchBothWays("A > B D", d).Should().BeTrue();
        MatchBothWays("A > B > B D", d).Should().BeTrue();
        MatchBothWays("A > B > B > B D", d).Should().BeFalse();
    }

    [Fact]
    public void General_sibling_combinator_tries_a_farther_sibling()
    {
        // X A B A C: "X + A ~ C" — the nearest A before C follows B, not X; the first A
        // follows X. Before: no match.
        var parent = new TestNode("P");
        var kids = Siblings(parent, "X", "A", "B", "A", "C");
        MatchBothWays("X + A ~ C", kids[4]).Should().BeTrue();
        MatchBothWays("B + A ~ C", kids[4]).Should().BeTrue();
        MatchBothWays("C + A ~ C", kids[4]).Should().BeFalse();
    }

    [Fact]
    public void Descendant_after_sibling_tries_a_farther_ancestor()
    {
        // P > [Q, A > [B > T]], plus an inner A without a preceding Q: "Q ~ A T" needs the outer A.
        var root = new TestNode("R");
        var q = new TestNode("Q");
        var outer = new TestNode("A");
        root.Add(q).Add(outer);
        var inner = new TestNode("A");
        outer.Add(inner);
        var t = new TestNode("T");
        inner.Add(t);
        MatchBothWays("Q ~ A T", t).Should().BeTrue();
        MatchBothWays("Q + A > A > T", t).Should().BeTrue();
    }

    [Fact]
    public void A_long_compound_chain_matches_without_exhausting_the_stack()
    {
        var selector = string.Join(" ", Enumerable.Repeat("A", 10_000));
        var leaf = Chain(new TestNode("A"), new TestNode("A"), new TestNode("A"));
        Match(selector, leaf).Should().BeFalse();
        Match("A A A", leaf).Should().BeTrue();
    }

    [Theory]
    [InlineData(":first-child", true)]
    [InlineData(":last-child", true)]
    [InlineData(":only-child", true)]
    [InlineData(":nth-child(1)", true)]
    [InlineData(":nth-child(odd)", true)]
    [InlineData(":nth-child(2)", false)]
    [InlineData(":nth-child(even)", false)]
    public void A_node_without_a_parent_is_first_last_and_only_among_its_siblings(string selector, bool expected)
    {
        // Selectors 4 §13.3: the tree-structural pseudo-classes count inclusive siblings and need
        // no parent; a browser's document element matches :first-child. Before: never matched.
        MatchBothWays(selector, new TestNode("Root")).Should().Be(expected);
    }

    [Theory]
    [InlineData("[t^=\"\"]")]
    [InlineData("[t$=\"\"]")]
    [InlineData("[t*=\"\"]")]
    [InlineData("[t^='']")]
    public void Substring_attribute_selector_with_an_empty_value_matches_nothing(string selector)
    {
        // Selectors 4 §6.2: "If val is the empty string then the selector does not represent
        // anything." Before: matched every node with the attribute.
        var node = new TestNode("A", attributes: new Dictionary<string, object?> { ["t"] = "foo" });
        Match("A" + selector, node).Should().BeFalse();
    }

    [Fact]
    public void Equality_with_an_empty_value_still_matches_an_empty_attribute()
    {
        var node = new TestNode("A", attributes: new Dictionary<string, object?> { ["t"] = string.Empty });
        Match("A[t=\"\"]", node).Should().BeTrue();
    }

    [Fact]
    public void Has_is_anchored_at_the_element_being_tested()
    {
        // A > X > B: "X:has(A B)" asks for an A *inside* X with a B inside it. Before: matched,
        // because the inner selector was tested on its own and A (X's parent) satisfied it.
        var x = new TestNode("X");
        var b = new TestNode("B");
        new TestNode("A").Add(x);
        x.Add(b);
        MatchBothWays("X:has(A B)", x).Should().BeFalse();
        MatchBothWays("X:has(B)", x).Should().BeTrue();
    }

    [Fact]
    public void Has_accepts_a_leading_child_combinator()
    {
        var x = new TestNode("X");
        var mid = new TestNode("M");
        x.Add(mid);
        mid.Add(new TestNode("B"));
        MatchBothWays("X:has(> M)", x).Should().BeTrue();
        MatchBothWays("X:has(> B)", x).Should().BeFalse();
        MatchBothWays("X:has(> M > B)", x).Should().BeTrue();
        MatchBothWays("X:has(B)", x).Should().BeTrue();
    }

    [Fact]
    public void Has_accepts_leading_sibling_combinators()
    {
        var parent = new TestNode("P");
        var kids = Siblings(parent, "A", "B", "C");
        kids[2].Add(new TestNode("D"));
        MatchBothWays("A:has(+ B)", kids[0]).Should().BeTrue();
        MatchBothWays("A:has(+ C)", kids[0]).Should().BeFalse();
        MatchBothWays("A:has(~ C)", kids[0]).Should().BeTrue();
        MatchBothWays("A:has(+ B + C)", kids[0]).Should().BeTrue();
        MatchBothWays("A:has(~ C > D)", kids[0]).Should().BeTrue();
        MatchBothWays("A:has(~ C D)", kids[0]).Should().BeTrue();
        MatchBothWays("B:has(~ A)", kids[1]).Should().BeFalse();
    }

    [Fact]
    public void Has_accepts_a_relative_selector_list()
    {
        var x = new TestNode("X");
        x.Add(new TestNode("B"));
        MatchBothWays("X:has(> C, > B)", x).Should().BeTrue();
        MatchBothWays("X:has(> C, + B)", x).Should().BeFalse();
    }

    [Fact]
    public void Has_specificity_is_its_most_specific_argument()
        => Css.Parse(":has(> #a, .b)").Specificity.Should().Be(new Specificity(1, 0, 0));

    [Fact]
    public void Nth_child_offset_near_the_int_range_does_not_overflow()
    {
        // index - B with B = -2147483647 overflowed int and wrapped negative.
        var parent = new TestNode("P");
        var kids = Siblings(parent, "A", "A");
        Match(":nth-child(n-2147483647)", kids[1]).Should().BeTrue();
    }

    [Theory]
    [InlineData(":is(")]
    [InlineData(":not(")]
    [InlineData(":where(")]
    [InlineData(":has(")]
    public void Deeply_nested_functional_pseudo_classes_are_a_syntax_error_not_a_stack_overflow(string open)
    {
        // Before: 10,000 levels overflowed the stack, which kills the process.
        var selector = "A" + string.Concat(Enumerable.Repeat(open, 10_000)) + "A" + new string(')', 10_000);
        Action act = () => Css.Parse(selector);
        act.Should().Throw<CssParseException>().WithMessage("*nest more than*");
    }

    [Fact]
    public void Nesting_up_to_the_limit_still_parses_and_matches()
    {
        const int depth = 32; // SelectorParser.MaxNesting
        var selector = "A" + string.Concat(Enumerable.Repeat(":is(", depth)) + "A" + new string(')', depth);
        Match(selector, new TestNode("A")).Should().BeTrue();
    }

    [Theory]
    [InlineData(10_000)]
    [InlineData(300)]
    public void Deeply_nested_predicate_expressions_are_a_syntax_error_not_a_stack_overflow(int depth)
    {
        var parens = "A[" + new string('(', depth) + "x" + new string(')', depth) + " > 1 and y]";
        var nots = "A[" + string.Concat(Enumerable.Repeat("not ", depth)) + "x and y]";
        var chain = "A[" + string.Join(" and ", Enumerable.Repeat("x", depth)) + "]";
        var members = "A[x" + string.Concat(Enumerable.Repeat(".y", depth)) + " and y]";
        foreach (var selector in new[] { parens, nots, chain, members })
        {
            Action act = () => Css.Parse(selector);
            act.Should().Throw<CssParseException>().WithMessage("*nests more than*");
        }
    }

    [Fact]
    public void A_deeply_nested_selector_in_a_stylesheet_drops_only_its_rule()
    {
        var registry = new Strata.Core.PropertyRegistry();
        registry.Register(new StringPropertyDescriptor("color", "init", inherits: true));
        var parser = new CssStylesheetParser(Css, registry);
        var css = "A" + string.Concat(Enumerable.Repeat(":is(", 10_000)) + "A" + new string(')', 10_000)
            + " { color: red }\nB { color: blue }";
        var result = parser.Parse(css);
        result.Stylesheet.Rules.Should().ContainSingle();
        var diagnostic = result.Diagnostics.Should().ContainSingle().Subject;
        diagnostic.Message.Should().Contain("nest more than");
        diagnostic.Message.Length.Should().BeLessThan(200, "the 20k-character selector is quoted as an excerpt");
    }
}
