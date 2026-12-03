using Strata.Core;

namespace Strata.Benchmarks;

/// <summary>
/// <c>--alloc-breakdown</c>: where a full cascade's allocations go, in bytes allocated on this
/// thread (deterministic, unlike timings): the walk and result table with an empty sheet, the
/// selector matching (measured inside every <see cref="ISelector.Matches"/> call), and the rest.
/// </summary>
internal static class AllocationBreakdown
{
    public static void Run(int nodes)
    {
        var registry = Workload.Registry();
        var sheet = Workload.Sheet(registry);
        var root = Workload.Tree(nodes);
        var engine = new Cascade(registry);
        var empty = new Stylesheet([], version: 1);
        var probe = new Probe();
        var counted = new Stylesheet(sheet.Rules.Select(r => (IRule)new Rule(new MeasuredSelector(r.Selector, probe), r.Declarations, r.SourceOrder)).ToList(), sheet.Version);

        foreach (var s in new IStylesheet[] { empty, sheet, counted })
        {
            engine.Compute(root, s);
            engine.Compute(root, s);
        }

        var emptyBytes = Measure(() => engine.Compute(root, empty));
        var fullBytes = Measure(() => engine.Compute(root, sheet));
        probe.Bytes = 0;
        probe.Calls = 0;
        var countedBytes = Measure(() => engine.Compute(root, counted));
        var row = Workload.MiddleRow(root);
        var prior = engine.Compute(root, sheet);
        var updateBytes = Measure(() =>
        {
            engine.Update(prior, [row.SetPseudoState("hovered", true)]);
            row.SetPseudoState("hovered", false);
        });

        Console.WriteLine($"nodes {root.DescendantsAndSelf().Count()}, rules {sheet.Rules.Count}");
        Console.WriteLine($"  Compute, empty sheet (walk + table):   {emptyBytes,12:N0} bytes");
        Console.WriteLine($"  Compute, 100-rule sheet:               {fullBytes,12:N0} bytes");
        Console.WriteLine($"    inside Matches ({probe.Calls:N0} calls):       {probe.Bytes,12:N0} bytes (measured run: {countedBytes:N0})");
        Console.WriteLine($"  Update, :hovered toggle on a row:      {updateBytes,12:N0} bytes");
    }

    private static long Measure(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private sealed class Probe
    {
        public long Bytes;
        public long Calls;
    }

    private sealed class MeasuredSelector(ISelector inner, Probe probe) : ISelector, ISummarizedSelector
    {
        public Specificity Specificity => inner.Specificity;

        public SelectorSummary Summary => (inner as ISummarizedSelector)?.Summary ?? SelectorSummary.Unknown;

        public bool Matches(ITreeNode node, out MatchContext context)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var matched = inner.Matches(node, out context);
            probe.Bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            probe.Calls++;
            return matched;
        }

        public IEnumerable<Match> Find(ITreeNode root) => inner.Find(root);
    }
}
