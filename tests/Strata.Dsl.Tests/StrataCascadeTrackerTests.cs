using FluentAssertions;
using Spectre.Console;
using Strata.Core;
using Strata.Css;
using Strata.Dsl;
using Xunit;
using Xunit.Abstractions;
using Rule = Strata.Core.Rule;

namespace Strata.Dsl.Tests;

/// <summary>
/// The DSL hosts repaint through <see cref="StrataCascadeTracker"/>: a full compute first, then an
/// incremental update with the changes the root recorded. Each update must equal a fresh compute,
/// and cost fewer <see cref="ISelector.Matches"/> calls (counted, never timed).
/// </summary>
public sealed class StrataCascadeTrackerTests
{
    private const string Css =
        "Text { color: white; } " +
        "Text.up { color: green; } " +
        "Text.down { color: red; } " +
        "Text:focused { font-weight: bold; } " +
        "Text[text=\"42\"] { font-style: italic; } " +
        "Stack > Text:last-child { text-decoration: underline; }";

    private readonly ITestOutputHelper _output;

    public StrataCascadeTrackerTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void The_root_records_nothing_until_a_host_starts_taking_changes()
    {
        var root = new StrataElement("Stack");
        root.Add(new StrataElement("Text"));

        root.TakeChanges().Should().BeNull("the first call starts recording");
        root.TakeChanges().Should().BeEmpty();
    }

    [Fact]
    public void The_root_records_every_mutation_in_its_tree_once()
    {
        var root = new StrataElement("Stack");
        var first = new StrataElement("Text");
        root.Add(first);
        root.TakeChanges();

        first.SetAttribute("text", "1");
        first.SetAttribute("text", "1");
        first.SetAttribute("data", new[] { 1d, 2d });
        first.SetAttribute("data", new[] { 1d, 2d });
        first.SetBoundClasses(["up"]);
        first.SetBoundClasses(["up"]);
        first.AddPseudoState("focused");
        first.AddPseudoState("focused");
        var second = new StrataElement("Text");
        root.Add(second);

        root.TakeChanges().Should().Equal(
            new TreeChange.AttributeChanged(first, "text"),
            new TreeChange.AttributeChanged(first, "data"),
            new TreeChange.ClassChanged(first, "up", Added: true),
            new TreeChange.PseudoStateChanged(first, "focused", Added: true),
            new TreeChange.Inserted(second, first));
        root.TakeChanges().Should().BeEmpty();
        first.TakeChanges().Should().BeNull("only a root records");
    }

    [Fact]
    public void Too_many_changes_between_takes_means_recompute()
    {
        var root = new StrataElement("Stack");
        var text = new StrataElement("Text");
        root.Add(text);
        root.TakeChanges();

        for (var i = 0; i <= StrataElement.MaxJournalLength; i++)
        {
            text.SetAttribute("text", i);
        }

        root.TakeChanges().Should().BeNull();
        text.SetAttribute("text", "again");
        root.TakeChanges().Should().ContainSingle();
    }

    [Fact]
    public void Each_refresh_after_the_first_updates_and_equals_a_fresh_compute()
    {
        var registry = DslStylesheet.CreateRegistry();
        var sheet = Parse(registry);
        var root = BuildTree(out var texts);
        var tracker = new StrataCascadeTracker(new Cascade(registry), sheet, root);

        tracker.Refresh();
        texts[5].SetBoundClasses(["up"]);
        texts[5].SetAttribute("text", "42");
        var result = tracker.Refresh();

        tracker.ComputeCount.Should().Be(1);
        tracker.UpdateCount.Should().Be(1);
        AssertSameAsFreshCompute(result, root, new Cascade(registry).Compute(root, sheet));
        result.GetMatchedRules(texts[5]).Select(a => a.Rule.SourceOrder).Should().Contain(new[] { 1, 4 });

        // A child appended by the author (not the binder) is recorded too: :last-child moves.
        var added = new StrataElement("Text");
        root.Add(added);
        texts[5].AddPseudoState("focused");
        result = tracker.Refresh();

        tracker.UpdateCount.Should().Be(2);
        AssertSameAsFreshCompute(result, root, new Cascade(registry).Compute(root, sheet));
        result.GetMatchedRules(added).Select(a => a.Rule.SourceOrder).Should().Contain(5);
        result.GetMatchedRules(texts[^1]).Select(a => a.Rule.SourceOrder).Should().NotContain(5);
    }

    [Fact]
    public void Moving_an_element_between_parents_updates_like_a_fresh_compute()
    {
        var registry = DslStylesheet.CreateRegistry();
        var sheet = Parse(registry);
        var root = new StrataElement("Stack");
        var left = BuildTree(out var texts);
        var right = new StrataElement("Stack");
        right.Add(new StrataElement("Text"));
        root.Add(left).Add(right);
        var tracker = new StrataCascadeTracker(new Cascade(registry), sheet, root);
        tracker.Refresh();

        // The last Text leaves `left` (its new last child gains :last-child) and becomes the last
        // child of `right`.
        right.Add(texts[^1]);
        var result = tracker.Refresh();

        tracker.UpdateCount.Should().Be(1);
        left.Children.Should().NotContain(texts[^1]);
        AssertSameAsFreshCompute(result, root, new Cascade(registry).Compute(root, sheet));
        result.GetMatchedRules(texts[^2]).Select(a => a.Rule.SourceOrder).Should().Contain(5);
    }

    [Fact]
    public void A_rebind_rematches_only_the_rebound_element()
    {
        // No combinators or structural pseudo-classes: a change re-matches its node only.
        const string compoundCss =
            "Text { color: white; } Text.up { color: green; } Text.down { color: red; } " +
            "Text:focused { font-weight: bold; } Text[text=\"42\"] { font-style: italic; }";
        var registry = DslStylesheet.CreateRegistry();
        var counter = new Counter();
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(compoundCss).ThrowIfErrors();
        var root = BuildTree(out var texts);
        var tracker = new StrataCascadeTracker(new Cascade(registry), Counted(sheet, counter), root);

        tracker.Refresh();
        var computeCalls = counter.Calls;
        counter.Calls = 0;
        texts[5].SetBoundClasses(["up"]);
        texts[5].SetAttribute("text", "42");
        var result = tracker.Refresh();
        var updateCalls = counter.Calls;
        _output.WriteLine($"Compute: {computeCalls} Matches calls; class + attribute change: {updateCalls}");

        AssertSameAsFreshCompute(result, root, new Cascade(registry).Compute(root, sheet));
        updateCalls.Should().BeGreaterThan(0).And.BeLessThan(computeCalls / 10);
    }

    [Fact]
    public void A_tracked_subtree_root_always_computes()
    {
        var registry = DslStylesheet.CreateRegistry();
        var outer = new StrataElement("Stack");
        var inner = BuildTree(out var texts);
        outer.Add(inner);
        var tracker = new StrataCascadeTracker(new Cascade(registry), Parse(registry), inner);

        tracker.Refresh();
        texts[0].SetBoundClasses(["down"]);
        var result = tracker.Refresh();

        tracker.ComputeCount.Should().Be(2);
        tracker.UpdateCount.Should().Be(0);
        result.GetMatchedRules(texts[0]).Select(a => a.Rule.SourceOrder).Should().Contain(2);
    }

    [Fact]
    public void The_live_host_updates_on_a_store_change_and_paints_what_a_fresh_compute_gives()
    {
        var cssPath = Path.Combine(Path.GetTempPath(), "strata-tracker-" + Guid.NewGuid().ToString("N") + ".css");
        File.WriteAllText(cssPath, Css);
        try
        {
            var store = StrataStore.FromJson("""{ "v": 1, "trend": "up" }""");
            var root = new StrataElement("Stack");
            var bound = new StrataElement("Text", attributes: new Dictionary<string, object?>
            {
                ["bind-text"] = "$.v",
                ["bind-class"] = "$.trend",
            });
            root.Add(bound);
            root.Add(new StrataElement("Text", attributes: new Dictionary<string, object?> { ["text"] = "static" }));

            var writer = new StringWriter();
            var console = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Ansi = AnsiSupport.No,
                ColorSystem = ColorSystemSupport.NoColors,
                Out = new AnsiConsoleOutput(writer),
            });
            using var host = StrataLiveHost.Attach(root, cssPath, store, console);

            store.Set("$.v", 42);
            store.Set("$.trend", "down");

            host.Tracker.ComputeCount.Should().Be(1);
            host.Tracker.UpdateCount.Should().Be(2);
            var registry = DslStylesheet.CreateRegistry();
            AssertSameAsFreshCompute(host.Tracker.Current!, root, new Cascade(registry).Compute(root, Parse(registry)));
            host.Tracker.Current!.GetMatchedRules(bound).Select(a => a.Rule.SourceOrder).Should().Equal(4, 2, 0);
            writer.ToString().Should().Contain("42");
        }
        finally
        {
            File.Delete(cssPath);
        }
    }

    private static StrataElement BuildTree(out StrataElement[] texts)
    {
        var root = new StrataElement("Stack");
        texts = new StrataElement[40];
        for (var i = 0; i < texts.Length; i++)
        {
            texts[i] = new StrataElement("Text", attributes: new Dictionary<string, object?> { ["text"] = i.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            root.Add(texts[i]);
        }

        return root;
    }

    private static void AssertSameAsFreshCompute(ICascadeResult actual, ITreeNode root, ICascadeResult expected)
    {
        var pending = new Stack<ITreeNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            actual.GetMatchedRules(node).Select(a => a.Rule.SourceOrder)
                .Should().Equal(expected.GetMatchedRules(node).Select(a => a.Rule.SourceOrder));
            foreach (var child in node.Children)
            {
                pending.Push(child);
            }
        }
    }

    private static IStylesheet Parse(IPropertyRegistry registry)
        => new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(Css).ThrowIfErrors();

    private static IStylesheet Counted(IStylesheet sheet, Counter counter)
        => new Stylesheet(
            sheet.Rules.Select(r => (IRule)new Rule(new CountingSelector(r.Selector, counter), r.Declarations, r.SourceOrder)).ToList(),
            sheet.Version);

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
