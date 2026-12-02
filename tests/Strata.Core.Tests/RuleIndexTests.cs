namespace Strata.Core.Tests;

using Strata.Core.Tests.TestFixtures;

/// <summary>
/// The cascade's subject-keyed rule index: a node is tested only against rules whose summary
/// keys it could satisfy, and the outcome is what testing every rule gives.
/// </summary>
public sealed class RuleIndexTests
{
    private static Cascade NewEngine()
    {
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", initial: "black", inherits: true));
        return new Cascade(props);
    }

    private static Stylesheet SheetOf(params ISelector[] selectors)
        => new(selectors.Select((s, i) => (IRule)new Rule(s, new[] { new Declaration("color", new StringValue("r" + i), false) }, i)).ToList(), version: 1);

    [Fact]
    public void Only_rules_keyed_to_the_node_are_tested()
    {
        var calls = new List<string>();
        var node = new TestNode("Process", id: "p1", classes: new[] { "hot" });
        var sheet = SheetOf(
            new KeyedSelector(calls, "by-id", id: "p1"),
            new KeyedSelector(calls, "other-id", id: "p2"),
            new KeyedSelector(calls, "by-class", cls: "hot"),
            new KeyedSelector(calls, "other-class", cls: "cold"),
            new KeyedSelector(calls, "by-kind", kind: "Process"),
            new KeyedSelector(calls, "other-kind", kind: "Window"),
            new KeyedSelector(calls, "universal"));

        var result = NewEngine().Compute(node, sheet);

        calls.Should().Equal("by-id", "by-class", "by-kind", "universal");
        result.GetMatchedRules(node).Select(r => r.Rule.SourceOrder).Should().Equal(6, 4, 2, 0);
    }

    [Fact]
    public void Kind_hierarchy_entries_find_their_rules_once()
    {
        var calls = new List<string>();
        var node = new TestNode("FileInfo", kindHierarchy: new[] { "FileInfo", "FileSystemInfo", "FileSystemInfo" });
        var sheet = SheetOf(
            new KeyedSelector(calls, "base", kind: "FileSystemInfo"),
            new KeyedSelector(calls, "leaf", kind: "FileInfo"));

        var result = NewEngine().Compute(node, sheet);

        calls.Should().Equal("base", "leaf");
        result.GetMatchedRules(node).Should().HaveCount(2);
    }

    [Fact]
    public void A_class_set_with_its_own_comparer_still_finds_its_rules()
    {
        var calls = new List<string>();
        var node = new CaseInsensitiveNode("Row", "HOT");
        var sheet = SheetOf(new KeyedSelector(calls, "hot", cls: "hot"));

        NewEngine().Compute(node, sheet).GetMatchedRules(node).Should().HaveCount(1);
    }

    [Fact]
    public void A_new_stylesheet_version_rebuilds_the_index()
    {
        var calls = new List<string>();
        var node = new TestNode("Process");
        var rules = new List<IRule> { new Rule(new KeyedSelector(calls, "window", kind: "Window"), Array.Empty<Declaration>(), 0) };
        var sheet = new MutableSheet(rules);
        var engine = NewEngine();
        engine.Compute(node, sheet).GetMatchedRules(node).Should().BeEmpty();

        rules.Add(new Rule(new KeyedSelector(calls, "process", kind: "Process"), Array.Empty<Declaration>(), 1));
        sheet.Version++;

        engine.Compute(node, sheet).GetMatchedRules(node).Should().HaveCount(1);
    }

    /// <summary>Matches by its keys, testing classes through the node's own set.</summary>
    private sealed class KeyedSelector(List<string> calls, string name, string? kind = null, string? id = null, string? cls = null)
        : ISelector, ISummarizedSelector
    {
        public Specificity Specificity => Specificity.Zero;

        public SelectorSummary Summary => new(kind, id, cls is null ? null : new[] { cls }, SelectorReach.None);

        public bool Matches(ITreeNode node, out MatchContext context)
        {
            calls.Add(name);
            context = MatchContext.Empty;
            return (kind is null || node.Kind == kind || (node is IKindHierarchy h && h.KindHierarchy.Contains(kind)))
                && (id is null || node.Id == id)
                && (cls is null || node.Classes.Contains(cls));
        }

        public IEnumerable<Match> Find(ITreeNode root) => throw new NotSupportedException();
    }

    private sealed class MutableSheet(List<IRule> rules) : IStylesheet
    {
        public IReadOnlyList<IRule> Rules => rules;

        public int Version { get; set; } = 1;
    }

    private sealed class CaseInsensitiveNode(string kind, string cls) : ITreeNode
    {
        public string Kind => kind;

        public string? Id => null;

        public IReadOnlySet<string> Classes { get; } = new SortedSet<string>(new[] { cls }, StringComparer.OrdinalIgnoreCase);

        public IReadOnlySet<string> PseudoStates { get; } = new HashSet<string>();

        public ITreeNode? Parent => null;

        public IEnumerable<ITreeNode> Children => Array.Empty<ITreeNode>();

        public object? Underlying => null;

        public bool TryGetAttribute(string name, out object? value)
        {
            value = null;
            return false;
        }
    }
}
