namespace Strata.Css.Tests;

using Strata.Core;
using Strata.Core.Tests.TestFixtures;
using Xunit.Abstractions;
using StringValue = Strata.Core.Tests.TestFixtures.StringValue;

/// <summary>
/// What a cascade costs on wide and deep trees, counted, never timed: <see cref="ISelector.Matches"/>
/// calls, <see cref="ITreeNode.Parent"/> reads (ancestor steps) and children enumerated. Each test
/// also checks the result against a fresh compute or the expected styles, so a cheaper pass is
/// never a wrong one.
/// </summary>
public sealed class CascadeCostTests
{
    private static readonly CssSelectorLanguage Css = new();

    private readonly ITestOutputHelper _output;

    public CascadeCostTests(ITestOutputHelper output)
    {
        _output = output;
    }

    // ---- Update with sibling combinators ----------------------------------------------------

    [Fact]
    public void Adjacent_sibling_update_rematches_the_row_and_the_next_row_only()
    {
        // 51 rows; "Row:focused + Row" reads the previous row. Toggling row 10 can change row 10
        // and row 11, nothing else. Before, every row after row 10 was re-matched.
        var table = new TestNode("Table");
        var rows = Enumerable.Range(0, 51).Select(i => new TestNode("Row", "r" + i, i % 2 == 1 ? ["odd"] : null)).ToArray();
        foreach (var row in rows)
        {
            table.Add(row);
        }

        var counter = new Counter();
        var sheet = Counted(Sheet(
            "Table { width: t } Row { width: r } Row.odd { width: o } #r7 { width: s } " +
            "Row:focused { color: f } Row:focused + Row { color: n }"), counter);
        var engine = new Cascade(Registry());
        var prior = engine.Compute(table, sheet);
        var compute = counter.Calls;

        counter.Calls = 0;
        var updated = engine.Update(prior, [rows[10].SetPseudoState("focused", true)]);
        var toggle = counter.Calls;

        AssertSame(engine.Compute(table, sheet), updated, Nodes(table));
        updated.GetComputed<StringValue>(rows[11], "color").Text.Should().Be("n");
        _output.WriteLine($"51 rows: Compute {compute} Matches calls; focus toggle on row 10: {toggle}");

        // Row 10 and row 11, each against its Row, Row.odd?, :focused and "+" candidates.
        toggle.Should().BeLessThanOrEqualTo(8);
    }

    [Fact]
    public void General_sibling_update_rematches_only_later_siblings_its_subject_admits()
    {
        // 400 siblings, every 40th with class "b". ".a ~ .b" can change only the later ".b"
        // siblings of a node whose "a" class changes.
        var root = new TestNode("List");
        var items = Enumerable.Range(0, 400).Select(i => new TestNode("Item", null, i % 40 == 0 ? ["b"] : null)).ToArray();
        foreach (var item in items)
        {
            root.Add(item);
        }

        var counter = new Counter();
        var sheet = Counted(Sheet("Item { width: i } Item:focused { width: f } .a ~ .b { color: after }"), counter);
        var engine = new Cascade(Registry());
        var prior = engine.Compute(root, sheet);
        var compute = counter.Calls;

        counter.Calls = 0;
        var updated = engine.Update(prior, [items[10].SetClass("a", true)]);
        var toggle = counter.Calls;

        AssertSame(engine.Compute(root, sheet), updated, Nodes(root));
        updated.GetComputed<StringValue>(items[40], "color").Text.Should().Be("after");
        _output.WriteLine($"400 siblings: Compute {compute} Matches calls; class toggle on item 10: {toggle}");

        // Item 10 (2 candidates) and the 9 later ".b" items (3 each). Before: all 390 later items.
        toggle.Should().BeLessThanOrEqualTo(2 + (9 * 3));
    }

    [Fact]
    public void Adjacent_sibling_then_descendant_update_rematches_the_next_siblings_subtree_only()
    {
        // "Pane:focused + Pane Cell": a focus change on pane 3 can change the cells under pane 4.
        var root = new TestNode("Root");
        var panes = new List<TestNode>();
        for (var p = 0; p < 20; p++)
        {
            var pane = new TestNode("Pane");
            for (var c = 0; c < 10; c++)
            {
                pane.Add(new TestNode("Cell"));
            }

            root.Add(pane);
            panes.Add(pane);
        }

        var counter = new Counter();
        var sheet = Counted(Sheet("Cell { width: c } Pane:focused { width: f } Pane:focused + Pane Cell { color: hot }"), counter);
        var engine = new Cascade(Registry());
        var prior = engine.Compute(root, sheet);
        var compute = counter.Calls;

        counter.Calls = 0;
        var updated = engine.Update(prior, [panes[3].SetPseudoState("focused", true)]);
        var toggle = counter.Calls;

        AssertSame(engine.Compute(root, sheet), updated, Nodes(root));
        updated.GetComputed<StringValue>(panes[4].ChildNodes[0], "color").Text.Should().Be("hot");
        _output.WriteLine($"20 panes x 10 cells: Compute {compute} Matches calls; focus toggle on pane 3: {toggle}");

        // Pane 3 (1 candidate), pane 4's 10 cells and pane 3's own 10 cells (2 candidates each:
        // pane 3 is also a "Pane" whose cells the descendant step reads, and which of its states
        // the compound reads is not tracked). Before: pane 3 and every later pane, with their
        // subtrees.
        toggle.Should().BeLessThanOrEqualTo(1 + (20 * 2));
    }

    // ---- deep trees ---------------------------------------------------------------------------

    private const int Depth = 1000;

    [Fact]
    public void Reading_an_inherited_value_on_every_node_of_a_deep_tree_is_linear_in_ancestor_steps()
    {
        var counts = new NodeCounts();
        var (root, nodes) = Chain(counts, Depth, i => i == 0 ? ["top"] : ["x"]);
        var result = new Cascade(Registry()).Compute(root, Sheet(".top { color: red }"));

        counts.ParentReads = 0;
        foreach (var node in nodes)
        {
            result.GetComputed<StringValue>(node, "color").Text.Should().Be("red");
        }

        var reads = counts.ParentReads;
        counts.ParentReads = 0;
        foreach (var node in nodes)
        {
            result.GetOrigin(node, "color").InheritedFrom.Should().BeSameAs(node == root ? null : root);
        }

        var again = counts.ParentReads;
        _output.WriteLine($"chain of {nodes.Count}: inherited reads took {reads} ancestor steps, re-reading origins {again}");

        // One step per node (each asks its parent, which is then known). Before: the sum of the
        // depths, about 500,000.
        reads.Should().BeLessThanOrEqualTo(2L * nodes.Count);
        again.Should().BeLessThanOrEqualTo(2L * nodes.Count);
    }

    [Fact]
    public void Descendant_selectors_on_a_deep_tree_are_linear_in_ancestor_steps_and_skip_absent_ancestors()
    {
        var counts = new NodeCounts();
        var (root, nodes) = Chain(counts, Depth, i => i == 0 ? ["top"] : ["x"]);
        var counter = new Counter();

        // ".top .x" matches every node below the root: each asks whether an ancestor is ".top".
        // ".absent .x" matches nothing, and no ancestor has class "absent".
        var sheet = Counted(Sheet(".top .x { width: under } .absent .x { width: never } .x .x .x { color: deep }"), counter);
        counts.ParentReads = 0;
        var result = new Cascade(Registry()).Compute(root, sheet);
        var steps = counts.ParentReads;

        result.GetComputed<StringValue>(nodes[^1], "width").Text.Should().Be("under");
        result.GetComputed<StringValue>(nodes[2], "color").Text.Should().Be("black");
        result.GetComputed<StringValue>(nodes[3], "color").Text.Should().Be("deep");
        _output.WriteLine($"chain of {nodes.Count}: Compute took {steps} ancestor steps and {counter.Calls} Matches calls");

        // Before: every ".x" node walked to the root for each of the three rules (about 1.5
        // million steps) and ".absent .x" was matched on every node.
        steps.Should().BeLessThanOrEqualTo(10L * nodes.Count);
        // ".absent .x" is rejected on every node without matching, and ".x .x .x" on the root's
        // child, whose only ancestor has no class "x".
        counter.Calls.Should().Be((2L * (nodes.Count - 1)) - 1);
    }

    [Fact]
    public void Has_on_a_deep_tree_is_linear_in_children_enumerated()
    {
        var counts = new NodeCounts();
        var (root, nodes) = Chain(counts, Depth, i => i == Depth ? ["p"] : null);
        var sheet = Sheet("N:has(.p) { width: holder }");

        counts.ChildrenYielded = 0;
        var result = new Cascade(Registry()).Compute(root, sheet);
        var yielded = counts.ChildrenYielded;

        result.GetComputed<StringValue>(root, "width").Text.Should().Be("holder");
        result.GetComputed<StringValue>(nodes[^2], "width").Text.Should().Be("holder");
        result.GetComputed<StringValue>(nodes[^1], "width").Text.Should().Be("auto");
        _output.WriteLine($"chain of {nodes.Count}: N:has(.p) Compute enumerated {yielded} children");

        // Before: each node walked its whole subtree, about 500,000 children.
        yielded.Should().BeLessThanOrEqualTo(5L * nodes.Count);
    }

    [Fact]
    public void Update_on_a_deep_tree_equals_compute()
    {
        var counts = new NodeCounts();
        var (root, nodes) = Chain(counts, 300, i => i % 3 == 0 ? ["x", "t"] : ["x"]);
        var sheet = Sheet(".t .x { width: a } .t > .x:focused { color: b } .x:focused .x { color: c } .t + .x { width: n }");
        var engine = new Cascade(Registry());
        var current = engine.Compute(root, sheet);

        foreach (var i in new[] { 299, 150, 1, 0, 77 })
        {
            current = engine.Update(current, [nodes[i].SetPseudoState("focused", true)]);
            AssertSame(engine.Compute(root, sheet), current, nodes);
        }
    }

    // ---- helpers -----------------------------------------------------------------------------

    private static PropertyRegistry Registry()
    {
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", initial: "black", inherits: true));
        props.Register(new StringPropertyDescriptor("width", initial: "auto", inherits: false));
        return props;
    }

    private static IStylesheet Sheet(string css)
        => new CssStylesheetParser(Css, Registry()).Parse(css).ThrowIfErrors();

    private static IStylesheet Counted(IStylesheet sheet, Counter counter)
        => new Stylesheet(sheet.Rules.Select(r => (IRule)new Rule(new CountingSelector(r.Selector, counter), r.Declarations, r.SourceOrder)).ToList(), sheet.Version);

    private static IEnumerable<ITreeNode> Nodes(ITreeNode root)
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

    private static void AssertSame(ICascadeResult expected, ICascadeResult actual, IEnumerable<ITreeNode> nodes)
    {
        foreach (var node in nodes)
        {
            actual.GetMatchedRules(node).Select(r => r.Rule.SourceOrder)
                .Should().Equal(expected.GetMatchedRules(node).Select(r => r.Rule.SourceOrder));
            foreach (var prop in new[] { "color", "width" })
            {
                actual.GetComputed<StringValue>(node, prop).Text.Should().Be(expected.GetComputed<StringValue>(node, prop).Text);
                actual.GetOrigin(node, prop).InheritedFrom.Should().BeSameAs(expected.GetOrigin(node, prop).InheritedFrom);
            }
        }
    }

    // A chain root -> n1 -> ... -> n(depth): depth + 1 nodes of kind N.
    private static (CountingNode Root, List<CountingNode> Nodes) Chain(NodeCounts counts, int depth, Func<int, string[]?> classes)
    {
        var nodes = new List<CountingNode>();
        CountingNode? parent = null;
        for (var i = 0; i <= depth; i++)
        {
            var node = new CountingNode(counts, "N", classes(i));
            parent?.Add(node);
            nodes.Add(node);
            parent = node;
        }

        return (nodes[0], nodes);
    }

    private sealed class Counter
    {
        public long Calls;
    }

    private sealed class NodeCounts
    {
        public long ParentReads;
        public long ChildrenYielded;
    }

    /// <summary>A node that counts reads of <see cref="Parent"/> and children enumerated.</summary>
    private sealed class CountingNode(NodeCounts counts, string kind, string[]? classes) : ITreeNode
    {
        private readonly List<CountingNode> _children = new();
        private readonly HashSet<string> _pseudoStates = new();
        private CountingNode? _parent;

        public string Kind { get; } = kind;

        public string? Id => null;

        public IReadOnlySet<string> Classes { get; } = new HashSet<string>(classes ?? []);

        public IReadOnlySet<string> PseudoStates => _pseudoStates;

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

        public TreeChange SetPseudoState(string state, bool on)
        {
            if (on)
            {
                _pseudoStates.Add(state);
            }
            else
            {
                _pseudoStates.Remove(state);
            }

            return new TreeChange.PseudoStateChanged(this, state, on);
        }

        public bool TryGetAttribute(string name, out object? value)
        {
            value = null;
            return false;
        }
    }

    private sealed class CountingSelector(ISelector inner, Counter counter) : ISelector, ISummarizedSelector
    {
        public Specificity Specificity => inner.Specificity;

        public SelectorSummary Summary => (inner as ISummarizedSelector)?.Summary ?? SelectorSummary.Unknown;

        public bool Matches(ITreeNode node, out MatchContext context)
        {
            counter.Calls++;
            return inner.Matches(node, out context);
        }

        public IEnumerable<Match> Find(ITreeNode root) => inner.Find(root);
    }
}
