namespace Strata.Css.Tests;

using Strata.Benchmarks;
using Strata.Core;
using Xunit.Abstractions;

/// <summary>
/// The tech-design §10.4 budgets on the benchmark workload (a seeded process-explorer tree and a
/// 100-rule sheet mixing every selector form, <c>:has()</c> included), checked with deterministic
/// counts, never wall-clock time: bytes allocated on this thread
/// (<see cref="GC.GetAllocatedBytesForCurrentThread"/>) and <see cref="ISelector.Matches"/> calls.
/// The timings are in docs/benchmarks.md; these keep a change from quietly undoing them.
/// </summary>
public sealed class CascadeBudgetTests
{
    private readonly ITestOutputHelper _output;

    public CascadeBudgetTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void A_full_cascade_of_1k_nodes_and_100_rules_allocates_under_1_MB()
    {
        var registry = Workload.Registry();
        var sheet = Workload.Sheet(registry);
        var root = Workload.Tree(1_000);
        var engine = new Cascade(registry);
        engine.Compute(root, sheet); // the rule index, built once per stylesheet
        engine.Compute(root, sheet);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = engine.Compute(root, sheet);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        GC.KeepAlive(result);
        _output.WriteLine($"Compute, {sheet.Rules.Count} rules x {root.DescendantsAndSelf().Count()} nodes: {bytes:N0} bytes");
        bytes.Should().BeLessThan(1_000_000);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_pseudo_state_toggle_rematches_a_small_part_of_the_tree(bool withHas)
    {
        var registry = Workload.Registry();
        var counter = new Counter();
        var sheet = Counted(Workload.Sheet(registry, withHas: withHas), counter);
        var root = Workload.Tree(1_000);
        var row = Workload.MiddleRow(root);
        var engine = new Cascade(registry);

        var prior = engine.Compute(root, sheet);
        var computeCalls = counter.Calls;

        counter.Calls = 0;
        var before = GC.GetAllocatedBytesForCurrentThread();
        var updated = engine.Update(prior, [row.SetPseudoState("hovered", true)]);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        var updateCalls = counter.Calls;

        Equivalence.FirstDifference(engine.Compute(root, sheet), updated, root).Should().BeNull();
        _output.WriteLine($"has={withHas}: Compute {computeCalls} Matches calls; :hovered toggle {updateCalls} calls, {bytes:N0} bytes");

        // The row, its cells and labels, its neighbours; with :has() also its table, panel and
        // app (and what their paths reach). Before :has() was bounded, a sheet with it re-matched
        // the whole tree.
        (updateCalls * 10).Should().BeLessThan(computeCalls);
        bytes.Should().BeLessThan(200_000);
    }

    private static IStylesheet Counted(IStylesheet sheet, Counter counter)
        => new Stylesheet(sheet.Rules.Select(r => (IRule)new Rule(new CountingSelector(r.Selector, counter), r.Declarations, r.SourceOrder)).ToList(), sheet.Version);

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
