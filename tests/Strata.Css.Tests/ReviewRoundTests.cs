namespace Strata.Css.Tests;

using Strata.Core.Tests.TestFixtures;

/// <summary>
/// Regressions from the pre-1.0 review: attribute case flags, predicates over a node's attributes,
/// and numeric promotion in predicates.
/// </summary>
public sealed class ReviewRoundTests
{
    static ReviewRoundTests()
    {
        CssPredicates.Enable();
    }

    private static readonly CssSelectorLanguage Css = new();

    private static TestNode Node(params (string Name, object? Value)[] attributes)
        => new("n", attributes: attributes.ToDictionary(a => a.Name, a => a.Value));

    private static bool Match(string selector, ITreeNode node) => Css.Parse(selector).Matches(node, out _);

    // ------------------------------------------------------------------ [a=b i] / [a=b s]

    [Theory]
    [InlineData("[lang=en i]", "0,1,2")]
    [InlineData("[lang=EN i]", "0,1,2")]
    [InlineData("[lang=\"eN\" I]", "0,1,2")]
    [InlineData("[lang=en s]", "0")]
    [InlineData("[lang=en S]", "0")]
    [InlineData("[lang=en]", "0")]
    [InlineData("[lang^=E i]", "0,1,2,3")]
    [InlineData("[lang$=N-us i]", "3")]
    [InlineData("[lang*=N i]", "0,1,2,3")]
    [InlineData("[lang~=EN i]", "0,1,2")]
    [InlineData("[lang|=EN i]", "0,1,2,3")]
    [InlineData("[lang=é i]", "")] // ASCII case-insensitivity only: É is not é
    [InlineData("[lang=É i]", "5")]
    public void Case_flag_compares_ascii_case_insensitively(string selector, string expected)
    {
        //                      0     1     2     3        4    5
        var values = new[] { "en", "EN", "En", "en-US", "fr", "É" };
        var nodes = values.Select(v => Node(("lang", v))).ToArray();
        var sel = Css.Parse(selector);
        string.Join(",", Enumerable.Range(0, nodes.Length).Where(i => sel.Matches(nodes[i], out _)))
            .Should().Be(expected);
    }

    [Fact]
    public void Case_flag_counts_as_one_attribute_selector()
    {
        Css.Parse("n[lang=en i]").Specificity.Should().Be(new Specificity(0, 1, 1));
    }

    [Fact]
    public void An_unknown_case_flag_says_so()
    {
        var act = () => Css.Parse("[lang=en x]");
        act.Should().Throw<CssParseException>()
            .Which.Message.Should().Contain("modifier 'x'").And.Contain("'i'");
    }

    // ------------------------------------------------------------------ [expr] reads attributes

    [Fact]
    public void A_compound_predicate_reads_the_nodes_attributes()
    {
        // TestNode's Underlying is itself, which has no Cpu or Name property: only the attributes
        // can answer. Before, and/or forced reflection over Underlying and nothing matched.
        var hot = Node(("Cpu", 71), ("Name", "chrome"));
        var cold = Node(("Cpu", 2), ("Name", "chrome"));

        Match("[Cpu > 50 and Name == \"chrome\"]", hot).Should().BeTrue();
        Match("[Cpu > 50 and Name == \"chrome\"]", cold).Should().BeFalse();
        Match("[Cpu > 50 or Name.StartsWith(\"chr\")]", cold).Should().BeTrue();
        Match("[not (Cpu > 50) and Name != null]", cold).Should().BeTrue();
    }

    [Fact]
    public void An_attribute_shadows_a_property_of_the_underlying_object()
    {
        // TestNode has a Kind property ("n"); the attribute of that name wins.
        var node = Node(("Kind", "attr"));
        Match("[Kind == \"attr\" or Kind == \"x\"]", node).Should().BeTrue();
        Match("[Kind == \"n\" or Kind == \"x\"]", node).Should().BeFalse();
    }

    [Fact]
    public void A_member_of_a_dictionary_attribute_reads_its_key()
    {
        var node = Node(("Owner", new Dictionary<string, object?> { ["Name"] = "ada", ["Age"] = 36L }));
        Match("[Owner.Name == \"ada\" and Owner.Age >= 36]", node).Should().BeTrue();
        Match("[Owner.Name == \"bob\" or Owner.Age < 36]", node).Should().BeFalse();
    }

    [Fact]
    public void A_missing_name_still_does_not_match()
    {
        Match("[Nope > 1 and Nope < 5]", Node(("Cpu", 3))).Should().BeFalse();
    }

    // ------------------------------------------------------------------ numeric promotion

    [Theory]
    [InlineData(5, true)]
    [InlineData(5L, true)]
    [InlineData(5.0, true)]
    [InlineData(5.0f, true)]
    [InlineData((short)5, true)]
    [InlineData((byte)5, true)]
    [InlineData(5u, true)]
    [InlineData(5ul, true)]
    [InlineData(6L, false)]
    [InlineData(5.5, false)]
    public void Numbers_of_any_type_compare_by_value(object value, bool equalsFive)
    {
        var node = Node(("v", value));
        Match("[v == 5 and v >= 5]", node).Should().Be(equalsFive);
        Match("[v != 5 or v < 5]", node).Should().Be(!equalsFive);
        Match("[v.Equals(5) and v.CompareTo(5) == 0]", node).Should().Be(equalsFive);
        Match("[v == 5.0 and v <= 5.0]", node).Should().Be(equalsFive);
    }

    [Fact]
    public void Decimal_compares_with_integers_and_doubles()
    {
        var node = Node(("v", 2.5m));
        Match("[v > 2 and v < 3]", node).Should().BeTrue();
        Match("[v == 2.5 and v != 2]", node).Should().BeTrue();
    }

    [Fact]
    public void Large_longs_compare_exactly_not_through_double()
    {
        // 2^53 + 1 is not a double; through double it would equal 2^53.
        var node = Node(("v", 9007199254740993L));
        Match("[v > 9007199254740992 and v == 9007199254740993]", node).Should().BeTrue();
        Match("[v == 9007199254740992 or v < 9007199254740993]", node).Should().BeFalse();
    }

    [Fact]
    public void Ulong_above_long_range_compares_correctly()
    {
        var node = Node(("v", ulong.MaxValue));
        Match("[v > 9223372036854775807 and v > 0]", node).Should().BeTrue();
        Match("[v < 0 or v == -1]", node).Should().BeFalse();
    }

    [Fact]
    public void Nan_is_unequal_and_unordered()
    {
        var node = Node(("v", double.NaN));
        Match("[v != 1 and v != v]", node).Should().BeTrue();
        Match("[v == v or v < 1 or v >= 1]", node).Should().BeFalse();
    }
}
