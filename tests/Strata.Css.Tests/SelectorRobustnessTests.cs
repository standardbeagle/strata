namespace Strata.Css.Tests;

using Strata.Core;
using Strata.Core.Tests.TestFixtures;

/// <summary>
/// Selector behaviour found wrong by the 2026-11 evaluation: match-time throws, string escapes,
/// numeric attribute comparison, quadratic sibling matching and recursion depth.
/// </summary>
public sealed class SelectorRobustnessTests
{
    private static readonly CssSelectorLanguage Css = new();

    private static bool Match(string selector, ITreeNode node) => Css.Parse(selector).Matches(node, out _);

    [Fact]
    public void Unknown_pseudo_class_is_rejected_at_parse_time_with_its_position()
    {
        Action act = () => Css.Parse("Process > Row:bogus");
        act.Should().Throw<FormatException>().WithMessage("*:bogus*position 13*");
    }

    [Fact]
    public void Unknown_pseudo_class_nested_in_not_is_rejected_at_parse_time()
    {
        Action act = () => Css.Parse("Row:not(:bogus)");
        act.Should().Throw<FormatException>().WithMessage("*:bogus*");
    }

    [Fact]
    public void Quoted_attribute_value_unescapes_css_escapes()
    {
        var node = new TestNode("A", attributes: new Dictionary<string, object?> { ["N"] = "a\"b" });
        Match("""A[N="a\"b"]""", node).Should().BeTrue();

        var hex = new TestNode("A", attributes: new Dictionary<string, object?> { ["N"] = "Ab" });
        Match("""A[N="\41 b"]""", hex).Should().BeTrue();
    }

    [Theory]
    [InlineData("[CPU > 50]", 75.5, true)]
    [InlineData("[CPU > 50]", 10, false)]
    [InlineData("[CPU >= 50]", 50, true)]
    [InlineData("[CPU < 50]", 49.9, true)]
    [InlineData("[CPU <= 50]", 51, false)]
    [InlineData("[CPU > -1.5]", 0, true)]
    [InlineData("[CPU > 50]", "75", true)]
    [InlineData("[CPU > 50]", "n/a", false)]
    public void Numeric_attribute_comparison_works_without_enabling_typed_predicates(string selector, object value, bool expected)
    {
        // TestNode.Underlying is the node itself, which has no CPU member: a typed-predicate
        // (reflection) evaluation could never match, so a match proves the attribute path.
        var node = new TestNode("Row", attributes: new Dictionary<string, object?> { ["CPU"] = value });
        Match("Row" + selector, node).Should().Be(expected);
    }

    public static TheoryData<string, object, bool> ExactComparisons => new()
    {
        // 2^53 + 1: a double cannot hold it, and rounds it to 2^53.
        { "[id=9007199254740992]", 9007199254740993L, false },
        { "[id=9007199254740993]", 9007199254740993L, true },
        { "[id>9007199254740992]", 9007199254740993L, true },
        { "[id<=9007199254740992]", 9007199254740993L, false },
        { "[id<-9007199254740992]", -9007199254740993L, true },
        { "[id<18446744073709551615]", ulong.MaxValue - 1, true },
        { "[id=18446744073709551615]", ulong.MaxValue, true },
        { "[id>9007199254740992]", "9007199254740993", true },
        { "[id=9007199254740992]", 9007199254740993m, false },
        { "[id>0.1]", 0.10000000000000000001m, true },

        // Unchanged: how the number is written does not matter, and a double compares as one.
        { "[id=5]", 5.00m, true },
        { "[id=5.0]", 5, true },
        { "[id=0.1]", 0.1, true },
        { "[id=0.1]", 0.1m, true },
        { "[id=1000]", "1e3", true },
        { "[id>0]", 1e300, true },
        { "[id>0.00000000000000000000000000000000001]", 0, false },
        { "[id=0.00000000000000000000000000000000001]", 0, false },
        { "[id<=0]", double.NaN, false },
        { "[id>=0]", double.NaN, false },
        { "[id<=0]", float.NaN, false },
    };

    [Theory]
    [MemberData(nameof(ExactComparisons))]
    public void Numeric_attribute_comparison_is_exact_for_integers_and_decimals(string selector, object value, bool expected)
    {
        // Before: both sides were converted to double, so neighbouring 64-bit ids were equal.
        var node = new TestNode("Row", attributes: new Dictionary<string, object?> { ["id"] = value });
        Match("Row" + selector, node).Should().Be(expected);
    }

    [Fact]
    public void Numeric_attribute_comparison_counts_as_one_attribute_selector()
        => Css.Parse("Row[CPU > 50]").Specificity.Should().Be(new Specificity(0, 1, 1));

    [Theory]
    [InlineData("Row:last-child")]
    [InlineData("Row:first-child")]
    [InlineData("Row:only-child")]
    [InlineData("Row:nth-child(odd)")]
    [InlineData("Row + Row")]
    [InlineData("Other ~ Row")]
    public void Sibling_selectors_enumerate_each_parent_a_bounded_number_of_times(string selector)
    {
        // Before: each node re-enumerated its parent's children (O(n) per node, O(n^2) per
        // cascade — 295 s at 20k siblings). A cascade must look at each child list O(1) times.
        const int n = 1_000;
        var root = new CountingNode("Root");
        for (var i = 0; i < n; i++)
        {
            root.Add(new CountingNode("Row"));
        }

        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", "black", inherits: false));
        var sheet = new CssStylesheetParser(Css, props).Parse(selector + " { color: red; }").Stylesheet;
        var result = new Cascade(props).Compute(root, sheet);

        // Force a few reads so the result is used.
        result.GetComputed<StringValue>((ITreeNode)root.Kids[n - 1], "color");

        root.ChildrenEnumerated.Should().BeLessThan(20 * n);
    }

    [Fact]
    public void Find_on_a_very_deep_tree_does_not_overflow_the_stack()
    {
        var (root, leaf) = Chain(100_000);
        var selector = Css.Parse("N:empty");
        Match? found = null;
        RunOnSmallStack(() => found = selector.Find(root).Single());
        found!.Value.Node.Should().BeSameAs(leaf);
    }

    [Fact]
    public void Has_on_a_very_deep_tree_does_not_overflow_the_stack()
    {
        var (root, _) = Chain(100_000);
        var selector = Css.Parse("N:has(N:empty)");
        var matched = false;
        RunOnSmallStack(() => matched = selector.Matches(root, out _));
        matched.Should().BeTrue();
    }

    private static (TestNode Root, TestNode Leaf) Chain(int depth)
    {
        var root = new TestNode("N");
        var cursor = root;
        for (var i = 0; i < depth; i++)
        {
            var child = new TestNode("N");
            cursor.Add(child);
            cursor = child;
        }

        return (root, cursor);
    }

    private static void RunOnSmallStack(Action action)
    {
        Exception? error = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            },
            maxStackSize: 256 * 1024);
        thread.Start();
        thread.Join();
        error.Should().BeNull();
    }

    /// <summary>A node that counts how many children its <see cref="Children"/> enumerations yield.</summary>
    private sealed class CountingNode(string kind) : ITreeNode
    {
        private readonly List<CountingNode> _children = new();

        public List<CountingNode> Kids => _children;

        public long ChildrenEnumerated { get; private set; }

        public string Kind { get; } = kind;

        public string? Id => null;

        public IReadOnlySet<string> Classes { get; } = new HashSet<string>();

        public IReadOnlySet<string> PseudoStates { get; } = new HashSet<string>();

        public ITreeNode? Parent { get; private set; }

        public IEnumerable<ITreeNode> Children
        {
            get
            {
                foreach (var c in _children)
                {
                    ChildrenEnumerated++;
                    yield return c;
                }
            }
        }

        public object? Underlying => null;

        public void Add(CountingNode child)
        {
            child.Parent = this;
            _children.Add(child);
        }

        public bool TryGetAttribute(string name, out object? value)
        {
            value = null;
            return false;
        }
    }
}
