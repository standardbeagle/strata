using Strata.Core;
using Strata.Css;
using Xunit.Abstractions;

namespace Strata.Interaction.Tests;

/// <summary>
/// A pseudo-state change re-cascades through <see cref="ICascade.Update"/>, not a full
/// <see cref="ICascade.Compute"/>: the session's result after the change equals a fresh compute
/// on the changed tree, and the pass makes fewer <see cref="ISelector.Matches"/> calls than a
/// compute does. Cost is counted in calls, never timed.
/// </summary>
public sealed class InteractiveSessionUpdateTests
{
    private const int RowCount = 50;

    private const string RowCss =
        "Table { command: \"navigate-down\" when \"key.j\"; command: \"navigate-up\" when \"key.k\"; } " +
        "Row { command: \"open\" when \"key.o\"; } " +
        "Row.odd { command: \"odd\" when \"key.d\"; } " +
        "#r7 { command: \"seven\" when \"key.7\"; } " +
        "Row:focused { command: \"noop\" when \"key.x\"; } " +
        "Row:selected { command: \"unselect\" when \"key.u\"; } " +
        "Row:focused + Row { command: \"next\" when \"key.n\"; } " +
        "Table:focused Row { command: \"inner\" when \"key.i\"; }";

    private readonly ITestOutputHelper _output;

    public InteractiveSessionUpdateTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void A_focus_move_updates_the_result_to_what_a_fresh_compute_gives()
    {
        var root = BuildTree(out var rows);
        var registry = Registry();
        var sheet = Parse(registry, RowCss);
        var cascade = new Cascade(registry);
        var commands = new CommandRegistry();
        using var input = new InputSource();
        using var session = new InteractiveSession(cascade, sheet, root, input, commands);
        var focus = new FocusController(rows, session.OnPseudoStateChanged);
        SampleCommands.RegisterNavigation(commands, focus);

        for (var press = 0; press < 3; press++)
        {
            input.Push(new HostEvent.Key("key.j", default));
            AssertSameAsFreshCompute(session.Cascade, root, new Cascade(registry).Compute(root, sheet));
        }

        focus.Focused.Should().BeSameAs(rows[2]);
        session.Cascade.GetMatchedRules(rows[2]).Should().Contain(a => a.Rule.SourceOrder == 4);
        session.Cascade.GetMatchedRules(rows[3]).Should().Contain(a => a.Rule.SourceOrder == 6, "Row:focused + Row matches the next row");
        session.Cascade.GetMatchedRules(rows[1]).Should().NotContain(a => a.Rule.SourceOrder == 4);
    }

    // Rules that read only the subject's own state: a pseudo-state change re-matches that node.
    private const string CompoundCss =
        "Table { command: \"navigate-down\" when \"key.j\"; } " +
        "Row { command: \"open\" when \"key.o\"; } " +
        "Row.odd { command: \"odd\" when \"key.d\"; } " +
        "#r7 { command: \"seven\" when \"key.7\"; } " +
        "Row:focused { command: \"noop\" when \"key.x\"; } " +
        "Row:selected { command: \"unselect\" when \"key.u\"; }";

    [Fact]
    public void A_pseudo_state_change_rematches_only_what_it_can_affect()
    {
        var (compute, toggle) = CountToggle(CompoundCss, row: 10);
        _output.WriteLine($"compound sheet: Compute {compute} Matches calls; one :selected toggle {toggle}");

        // Only the toggled row is re-matched against its candidate rules.
        toggle.Should().BeGreaterThan(0).And.BeLessThan(compute / 10);
    }

    [Fact]
    public void A_sibling_combinator_widens_the_update_to_the_following_siblings_only()
    {
        // "Row:focused + Row" reads the previous sibling, so a change re-matches the row and the
        // rows after it; rows before it keep their prior results.
        var (compute, early) = CountToggle(RowCss, row: 10);
        var (_, late) = CountToggle(RowCss, row: RowCount - 2);
        _output.WriteLine($"sibling sheet: Compute {compute} Matches calls; toggle on row 10: {early}; on row {RowCount - 2}: {late}");

        early.Should().BeLessThan(compute);
        late.Should().BeLessThan(compute / 10);
    }

    private (long Compute, long Toggle) CountToggle(string css, int row)
    {
        var root = BuildTree(out var rows);
        var registry = Registry();
        var counter = new Counter();
        var sheet = Counted(Parse(registry, css), counter);
        var commands = new CommandRegistry();
        using var input = new InputSource();

        using var session = new InteractiveSession(new Cascade(registry), sheet, root, input, commands);
        var computeCalls = counter.Calls;

        var selection = new SelectionController(session.OnPseudoStateChanged);
        counter.Calls = 0;
        selection.Toggle(rows[row]);
        var toggleCalls = counter.Calls;

        session.RecascadeCount.Should().Be(1);
        AssertSameAsFreshCompute(session.Cascade, root, new Cascade(registry).Compute(root, Parse(registry, css)));
        session.Cascade.GetMatchedRules(rows[row]).Should().Contain(a => a.Rule.SourceOrder == 5);
        return (computeCalls, toggleCalls);
    }

    [Fact]
    public void A_sheet_with_has_still_equals_a_fresh_compute()
    {
        var root = BuildTree(out var rows);
        var registry = Registry();
        const string css = RowCss + " Table:has(Row:selected) { command: \"bulk\" when \"key.b\"; }";
        var sheet = Parse(registry, css);
        var commands = new CommandRegistry();
        using var input = new InputSource();
        using var session = new InteractiveSession(new Cascade(registry), sheet, root, input, commands);
        var selection = new SelectionController(session.OnPseudoStateChanged);

        selection.Toggle(rows[3]);

        session.RecascadeCount.Should().Be(1);
        session.Cascade.GetMatchedRules(root).Should().Contain(a => a.Rule.SourceOrder == 8);
        AssertSameAsFreshCompute(session.Cascade, root, new Cascade(registry).Compute(root, sheet));
    }

    private static void AssertSameAsFreshCompute(ICascadeResult actual, ITreeNode root, ICascadeResult expected)
    {
        foreach (var node in Walk(root))
        {
            actual.GetMatchedRules(node).Select(a => a.Rule.SourceOrder)
                .Should().Equal(expected.GetMatchedRules(node).Select(a => a.Rule.SourceOrder), $"node {node.Kind}#{node.Id}");
        }
    }

    private static IEnumerable<ITreeNode> Walk(ITreeNode node)
    {
        yield return node;
        foreach (var child in node.Children)
        {
            foreach (var descendant in Walk(child))
            {
                yield return descendant;
            }
        }
    }

    private static IPropertyRegistry Registry() => InteractionProperties.CreateRegistry();

    private static IStylesheet Parse(IPropertyRegistry registry, string css)
        => new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css).ThrowIfErrors();

    private static IStylesheet Counted(IStylesheet sheet, Counter counter)
        => new Stylesheet(
            sheet.Rules.Select(r => (IRule)new Rule(new CountingSelector(r.Selector, counter), r.Declarations, r.SourceOrder)).ToList(),
            sheet.Version);

    private static InteractionTestNode BuildTree(out InteractionTestNode[] rows)
    {
        var table = new InteractionTestNode("Table");
        rows = new InteractionTestNode[RowCount];
        for (var i = 0; i < RowCount; i++)
        {
            rows[i] = new InteractionTestNode("Row", id: "r" + i, classes: i % 2 == 1 ? ["odd"] : null);
            table.Add(rows[i]);
        }

        return table;
    }

    private sealed class Counter
    {
        public long Calls;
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
