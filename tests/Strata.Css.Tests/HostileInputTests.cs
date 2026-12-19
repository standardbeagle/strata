namespace Strata.Css.Tests;

using Strata.Core;
using Strata.Core.Tests.TestFixtures;
using Xunit.Abstractions;
using StringValue = Strata.Core.Tests.TestFixtures.StringValue;

/// <summary>
/// Selectors and stylesheets may come from a user's config file: no text may crash the process,
/// throw anything but the documented <see cref="CssParseException"/> (or, for a stylesheet, a
/// diagnostic), or cost more than its limits allow. Seeded mutation fuzzing of valid corpora,
/// generators of deep nesting, and work counted on instrumented trees (never timed).
/// </summary>
public sealed class HostileInputTests
{
    private static readonly CssSelectorLanguage Css = new();

    private readonly ITestOutputHelper _output;

    public HostileInputTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static readonly string[] SelectorCorpus =
    [
        "Process", "*", "#chrome-1234", "#1234", ".zombie.hot", "Row.a.b#x:focused",
        "[Name=\"chrome\"]", "[Name^='chr']", "[Name$=me]", "[Name*=\"ro\"]", "[Tags~=hot]",
        "[Lang|=en]", "[CPU]", "[CPU > 50]", "[CPU <= -0.5]", "[Id=5]", "[a=\"x\\\"y\"]",
        "Window > Process:focused", "Header + Row ~ Row", "A B C D", "A > B C + D ~ E",
        ":not(.a, .b)", ":is(A, B) > :where(.c)", "Pane:has(> Cell.hot, + Pane)", ":has(~ A B)",
        ":has(:has(.x))", ":nth-child(2n+1)", ":nth-last-of-type(-n+3)", ":nth-of-type(odd)",
        ":nth-child(-2147483648n-2147483648)", "Row:first-child:last-child:only-child",
        "A\\:b", "#\\31 23", "first\\ name", ":root :empty", ":first-of-type + :last-of-type",
        "Process[CPU > 50 and Name.StartsWith(\"chr\")]", "[Threads.Count > 10 or not (Name == \"x\")]",
        "A:is(:not(:where(B:has(> C:nth-child(3)))))",
    ];

    private static readonly string[] SheetCorpus =
    [
        "A { color: red; width: 3 }",
        "A, B > C, .x:hover { color: blue !important; width: auto; }",
        "/* c */ A /* d */ { color: /* e */ red } B{color:x}",
        "@media screen { A { color: red } } B { color: green }",
        "A { color: \"a;b}c\"; width: url(a}b); }",
        ":is(A, :not(.b)) :has(> C) { color: inherit; width: unset }",
        "A[x=\"}\"] { color: [}] } @import 'x'; C { width: 1 }",
        "A { color: red; ; ; width: } } ; B { color }",
        "Row:nth-child(2n+1) ~ Row + Row { color: revert; }",
        "A { color: red", "A { b { color: red } }", "\"unclosed { color: red }",
    ];

    /// <summary>A small tree with kinds, ids, classes, states and attributes for matching.</summary>
    private static TestNode Tree()
    {
        var root = new TestNode("Window", "w");
        var pane = new TestNode("Pane", null, ["a", "hot"], ["focused"], new Dictionary<string, object?> { ["Name"] = "chrome", ["CPU"] = 75.5 });
        root.Add(pane);
        root.Add(new TestNode("Pane", "p2", ["b"], attributes: new Dictionary<string, object?> { ["Tags"] = "hot cold", ["Lang"] = "en-US" }));
        for (var i = 0; i < 5; i++)
        {
            var row = new TestNode("Row", "r" + i, i % 2 == 0 ? ["x"] : null, attributes: new Dictionary<string, object?> { ["CPU"] = i * 20, ["Id"] = i });
            pane.Add(row);
            row.Add(new TestNode("Cell", null, i == 3 ? ["hot"] : null));
        }

        return root;
    }

    private static IEnumerable<ITreeNode> All(ITreeNode root)
    {
        var pending = new Stack<ITreeNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            yield return node;
            foreach (var child in node.Children)
            {
                pending.Push(child);
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Mutated_selectors_parse_or_throw_CssParseException_and_never_fail_to_match(int seed)
    {
        var tree = Tree();
        var nodes = All(tree).ToList();
        var parsed = 0;
        foreach (var input in Fuzz.Mutants(seed, SelectorCorpus, 2_500))
        {
            ISelector selector;
            try
            {
                selector = Css.Parse(input);
            }
            catch (CssParseException ex)
            {
                ex.Diagnostic.Offset.Should().BeInRange(0, input.Length, Fuzz.Show(input));
                continue;
            }
            catch (Exception ex)
            {
                throw new Xunit.Sdk.XunitException($"Parse({Fuzz.Show(input)}) threw {ex}");
            }

            parsed++;
            try
            {
                _ = ((ISummarizedSelector)selector).Summary;
                foreach (var node in nodes)
                {
                    selector.Matches(node, out _);
                }

                _ = selector.Find(tree).ToList();
                using (TreeQueryScope.Begin())
                {
                    foreach (var node in nodes)
                    {
                        selector.Matches(node, out _);
                    }
                }
            }
            catch (Exception ex)
            {
                throw new Xunit.Sdk.XunitException($"Matching {Fuzz.Show(input)} threw {ex}");
            }
        }

        _output.WriteLine($"seed {seed}: {parsed} of 2500 mutants parsed");
    }

    [Theory]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    public void Mutated_stylesheets_parse_with_diagnostics_and_cascade(int seed)
    {
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", "black", inherits: true));
        props.Register(new StringPropertyDescriptor("width", "auto", inherits: false));
        var parser = new CssStylesheetParser(Css, props);
        var tree = Tree();
        foreach (var input in Fuzz.Mutants(seed, SheetCorpus, 2_000))
        {
            try
            {
                var result = parser.Parse(input, "fuzz.css");
                foreach (var d in result.Diagnostics)
                {
                    d.Offset.Should().BeInRange(0, input.Length);
                    (d.Offset + d.Length).Should().BeLessThanOrEqualTo(input.Length);
                    d.Line.Should().BePositive();
                    d.Column.Should().BePositive();
                }

                var cascade = new Cascade(props).Compute(tree, result.Stylesheet);
                foreach (var node in All(tree))
                {
                    cascade.GetComputed<StringValue>(node, "color");
                }
            }
            catch (Exception ex)
            {
                throw new Xunit.Sdk.XunitException($"Parse({Fuzz.Show(input)}) threw {ex}");
            }
        }
    }

    [Theory]
    [InlineData(":is(", ")")]
    [InlineData(":not(", ")")]
    [InlineData(":where(", ")")]
    [InlineData(":has(", ")")]
    [InlineData(":has(> A:is(", "))")]
    public void Functional_pseudo_classes_nest_32_deep_and_no_deeper(string open, string close)
    {
        Fuzz.OnSmallStack(() =>
        {
            var ok = Css.Parse("A" + Fuzz.Nest(open, "B", close, 16));
            ok.Matches(Tree(), out _);
            Css.Parse("A" + Fuzz.Nest(":is(", "B", ")", 32)).Matches(Tree(), out _);

            foreach (var depth in new[] { 33, 1_000, 100_000 })
            {
                Action act = () => Css.Parse("A" + Fuzz.Nest(open, "B", close, depth));
                act.Should().Throw<CssParseException>().WithMessage("*nest more than 32 deep*");
            }
        });
    }

    [Theory]
    [InlineData("(", ")")]
    [InlineData("[", "]")]
    [InlineData("\"", "")]
    [InlineData(":nth-child(", ")")]
    [InlineData("[a=(", ")]")]
    [InlineData(".a ", "")]
    [InlineData("A > ", "")]
    public void Deeply_nested_or_unbalanced_selectors_are_errors_not_crashes(string open, string close)
    {
        Fuzz.OnSmallStack(() =>
        {
            foreach (var depth in new[] { 1, 300, 100_000 })
            {
                var input = "A" + Fuzz.Nest(open, "B", close, depth);
                try
                {
                    Css.Parse(input).Matches(Tree(), out _);
                }
                catch (CssParseException)
                {
                }
            }
        });
    }

    [Fact]
    public void Deeply_nested_stylesheet_blocks_are_diagnostics_not_crashes()
    {
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", "black", inherits: true));
        var parser = new CssStylesheetParser(Css, props);
        Fuzz.OnSmallStack(() =>
        {
            foreach (var (open, close) in new[] { ("{", "}"), ("(", ")"), ("[", "]"), ("A { color: (", ") }"), ("/*", ""), ("@x {", "}") })
            {
                var sheet = Fuzz.Nest(open, "A { color: red }", close, 100_000);
                parser.Parse(sheet).Diagnostics.Count.Should().BeLessThanOrEqualTo(CssStylesheetParser.MaxDiagnostics + 1);
            }
        });
    }

    [Fact]
    public void A_sheet_of_errors_reports_at_most_MaxDiagnostics_and_says_so()
    {
        // Before: one diagnostic per ';', so a megabyte of them cost ~100 MB of diagnostics.
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", "black", inherits: true));
        var result = new CssStylesheetParser(Css, props).Parse(new string(';', 100_000) + "A { color: red }");

        result.Diagnostics.Should().HaveCount(CssStylesheetParser.MaxDiagnostics + 1);
        result.Diagnostics[^1].Message.Should().Contain("More than 1000 problems");
        result.Stylesheet.Rules.Should().ContainSingle("parsing goes on past the last reported problem");
    }

    [Fact]
    public void A_selector_of_many_distinct_compounds_summarises_its_ancestors_once_each()
    {
        // Before: each ancestor key was de-duplicated with List.Contains, O(compounds²): 20k
        // distinct compounds were 2×10⁸ comparisons.
        const int n = 20_000;
        var source = string.Join(" ", Enumerable.Range(0, n).Select(i => ".c" + i));
        var selector = (ISummarizedSelector)Css.Parse(source);

        selector.Summary.Ancestors.Should().HaveCount(n - 1);
        selector.Summary.Paths.Should().BeNull("the paths of so long a selector are left undescribed");
    }

    // ---- :has() cost ----------------------------------------------------------------------

    [Theory]
    [InlineData("A:has(:has(:has(:has(.x))))")]
    [InlineData("A:has(A :has(A :has(A .x)))")]
    [InlineData("A:has(> A :has(A > A :has(A .x)))")]
    [InlineData("A:has(A A A .x)")]
    public void Nested_has_costs_polynomially_not_per_outer_candidate(string source)
    {
        // A chain of 150 A's with a sibling at each level; the leaf has class x. Each :has()
        // level is memoised per (relative selector, anchor), and a walk under :has() stops at the
        // anchor's parent, so the work is O(levels × nodes × depth). Before, an inner :has() re-walked
        // its subtree for every outer candidate (O(nodes^levels)), outside a cascade even for :has(.x).
        const int depth = 150;
        var counts = new Counts();
        var root = new CountingNode(counts, "A");
        var cursor = root;
        for (var i = 0; i < depth; i++)
        {
            var next = new CountingNode(counts, "A");
            cursor.Add(next);
            cursor.Add(new CountingNode(counts, "A"));
            cursor = next;
        }

        cursor.Add(new CountingNode(counts, "A", "x"));
        var nodes = 2 * depth + 2;
        var selector = Css.Parse(source);
        var budget = 40L * nodes * depth;

        selector.Matches(root, out _).Should().BeTrue();
        var single = counts.Total;
        counts.Reset();

        var found = selector.Find(root).Count();
        var find = counts.Total;
        counts.Reset();

        _output.WriteLine($"{source}: one Matches {single} steps, Find {find} steps ({found} found), budget {budget}");
        single.Should().BeLessThan(budget);
        find.Should().BeLessThan(budget);
    }

    [Fact]
    public void Find_answers_sibling_questions_from_one_scope()
    {
        // Before: Find opened no TreeQueryScope, so ":last-child" walked the parent's children
        // for every child: O(n²) over n siblings.
        const int n = 2_000;
        var counts = new Counts();
        var root = new CountingNode(counts, "Root");
        for (var i = 0; i < n; i++)
        {
            root.Add(new CountingNode(counts, "Row"));
        }

        Css.Parse("Row:last-child").Find(root).Should().ContainSingle();
        Css.Parse("Row:nth-child(2n) + Row").Find(root).Should().HaveCount(n / 2 - 1 + (n % 2));
        counts.ChildrenYielded.Should().BeLessThan(20L * n);
    }

    private sealed class Counts
    {
        public long ParentReads;
        public long ChildrenYielded;

        public long Total => ParentReads + ChildrenYielded;

        public void Reset() => ParentReads = ChildrenYielded = 0;
    }

    private sealed class CountingNode(Counts counts, string kind, string? cls = null) : ITreeNode
    {
        private readonly List<CountingNode> _children = new();
        private CountingNode? _parent;

        public string Kind { get; } = kind;

        public string? Id => null;

        public IReadOnlySet<string> Classes { get; } = cls is null ? new HashSet<string>() : new HashSet<string> { cls };

        public IReadOnlySet<string> PseudoStates { get; } = new HashSet<string>();

        public ITreeNode? Parent
        {
            get
            {
                counts.ParentReads++;
                return _parent;
            }
        }

        public IEnumerable<ITreeNode> Children
        {
            get
            {
                foreach (var child in _children)
                {
                    counts.ChildrenYielded++;
                    yield return child;
                }
            }
        }

        public object? Underlying => null;

        public void Add(CountingNode child)
        {
            child._parent = this;
            _children.Add(child);
        }

        public bool TryGetAttribute(string name, out object? value)
        {
            value = null;
            return false;
        }
    }
}
