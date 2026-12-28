namespace Strata.Css.Tests;

using System.Text;
using Strata.Core;
using Strata.Core.Tests.TestFixtures;
using Xunit.Abstractions;
using StringValue = Strata.Core.Tests.TestFixtures.StringValue;

/// <summary>
/// The cascade's rule index and incremental update, checked against references on seeded random
/// trees, stylesheets and tree changes: an indexed <see cref="Cascade.Compute"/> must equal a scan
/// of every rule, and <see cref="Cascade.Update"/> after any batch of changes must equal a fresh
/// <see cref="Cascade.Compute"/> on the changed tree, node for node. Nothing here measures time;
/// cost is counted in <see cref="ISelector.Matches"/> calls.
/// </summary>
public sealed class CascadeIndexAndUpdateTests
{
    private const int Seed = 20261203;

    private static readonly CssSelectorLanguage Css = new();
    private static readonly string[] Kinds = ["a", "b", "c"];
    private static readonly string[] Classes = ["p", "q", "r"];
    private static readonly string[] Ids = ["x", "y"];
    private static readonly string[] Props = ["color", "width"];

    // Each reads something different besides the subject's own state.
    private static readonly string[] Pseudos =
    [
        ":focused", ":hovered", ":first-child", ":last-child", ":only-child", ":empty",
        ":nth-child(2n+1)", ":nth-child(2)", ":not(.p)", ":is(.q, b)", ":where(.r > *)",
        ":not(a ~ .p)", ":is(.p + *)", ":root",
        ":first-of-type", ":nth-last-of-type(2)", ":nth-last-child(1)",
        ":last-of-type", ":only-of-type", ":nth-of-type(2n)", ":not(:first-of-type)",
        ":is(:last-of-type + *)",
    ];

    private static readonly string[] HasPseudos =
    [
        ":has(.p)", ":has(> b)", ":has(+ .q)", ":has(~ c .r)",
        ":has(> b:first-child)", ":has(.p:not(.q))", ":has(.q:has(+ b))", ":has(~ .p:focused)",
        ":has(:is(.p c))", ":has(> .q + .r)", ":has(b:hovered > .p)",
    ];

    private readonly ITestOutputHelper _output;

    public CascadeIndexAndUpdateTests(ITestOutputHelper output)
    {
        _output = output;
    }

    public enum SheetShape
    {
        /// <summary>Compounds only: a change touches only its node.</summary>
        NoCombinators,

        /// <summary>Combinators and structural pseudo-classes, no <c>:has()</c>.</summary>
        Structural,

        /// <summary>Some rules use <c>:has()</c>: a structure change recomputes the whole tree, a
        /// state change the ancestors' and earlier siblings' reach.</summary>
        WithHas,

        /// <summary>As <see cref="WithHas"/>, changing only classes, pseudo-states and
        /// attributes, so every update takes the bounded <c>:has()</c> path.</summary>
        WithHasStateChanges,

        /// <summary>Some rules come from a language with no summary: universal, unbounded.</summary>
        WithOpaque,

        /// <summary>Mostly <c>+</c> and <c>~</c> (and their mixes with descendant combinators)
        /// on wide trees, where updates follow dependency paths rather than every later sibling.</summary>
        Siblings,
    }

    [Theory]
    [InlineData(SheetShape.NoCombinators)]
    [InlineData(SheetShape.Structural)]
    [InlineData(SheetShape.WithHas)]
    [InlineData(SheetShape.WithHasStateChanges)]
    [InlineData(SheetShape.WithOpaque)]
    [InlineData(SheetShape.Siblings)]
    public void Indexed_compute_equals_a_scan_of_every_rule_and_update_equals_compute(SheetShape shape)
    {
        var rnd = new Random(Seed + (int)shape);
        var engine = new Cascade(Registry());
        int batches = 0, changes = 0;

        for (var t = 0; t < 60; t++)
        {
            var root = shape == SheetShape.Siblings ? GenWideTree(rnd, rnd.Next(5, 40)) : GenTree(rnd, rnd.Next(5, 40));
            var sheet = GenSheet(rnd, shape, rnd.Next(5, 40));
            var linear = Opaque(sheet);

            var current = engine.Compute(root, sheet);
            AssertSame(engine.Compute(root, linear), current, Attached(root), $"tree {t}: indexed vs linear");
            AssertMatchesAreExactlyTheMatchingRules(sheet, current, Attached(root), $"tree {t}");

            for (var b = 0; b < 12; b++)
            {
                var detached = new List<TestNode>();
                var batch = Mutate(rnd, root, rnd.Next(1, 5), detached, stateOnly: shape == SheetShape.WithHasStateChanges);
                current = engine.Update(current, batch);
                batches++;
                changes += batch.Count;

                var context = $"tree {t} batch {b}: {Describe(batch)}";
                var fresh = engine.Compute(root, sheet);
                AssertSame(fresh, current, Attached(root), context);
                AssertMatchesAreExactlyTheMatchingRules(sheet, current, Attached(root), context);
                AssertInheritance(current, Attached(root), context);
                AssertSame(engine.Compute(root, linear), fresh, Attached(root), context + " (linear)");
                foreach (var gone in detached.Where(n => !IsAttached(n, root)))
                {
                    current.GetMatchedRules(gone).Should().BeEmpty(context + ": a removed node keeps no results");
                }
            }
        }

        _output.WriteLine($"{shape}: {batches} batches, {changes} changes");
    }

    [Theory]
    [InlineData(SheetShape.Structural)]
    [InlineData(SheetShape.Siblings)]
    [InlineData(SheetShape.WithHas)]
    [InlineData(SheetShape.WithHasStateChanges)]
    public void Update_equals_compute_on_deep_trees(SheetShape shape)
    {
        // Depth >= 200: a spine with short side branches, so descendant combinators, inherited
        // values and :has() all reach far, and the ancestor filter and matcher memos are used.
        var rnd = new Random(Seed + 100 + (int)shape);
        var engine = new Cascade(Registry());
        for (var t = 0; t < 6; t++)
        {
            var root = GenDeepTree(rnd, rnd.Next(200, 260));
            var sheet = GenSheet(rnd, shape, rnd.Next(10, 40));
            var current = engine.Compute(root, sheet);
            AssertMatchesAreExactlyTheMatchingRules(sheet, current, Attached(root), $"deep tree {t}");
            AssertInheritance(current, Attached(root), $"deep tree {t}");

            for (var b = 0; b < 8; b++)
            {
                var detached = new List<TestNode>();
                var batch = Mutate(rnd, root, rnd.Next(1, 5), detached, stateOnly: shape == SheetShape.WithHasStateChanges);
                current = engine.Update(current, batch);
                var context = $"deep tree {t} batch {b}: {Describe(batch)}";
                AssertSame(engine.Compute(root, sheet), current, Attached(root), context);
                AssertMatchesAreExactlyTheMatchingRules(sheet, current, Attached(root), context);
                AssertInheritance(current, Attached(root), context);
            }
        }
    }

    [Theory]
    [InlineData("a", "", "")]
    [InlineData("a + b", "a + b", "")]
    [InlineData("a > b + c", "b + c | a > b + c", "a")]
    [InlineData("x:is(.p + *) y", "x y | .p + x y", "x")]
    [InlineData("a ~ b:not(c > d)", "a ~ b | c > b", "")]
    [InlineData("a > b + c .d", "c .d | b + c .d | a > b + c .d", "c a")]
    [InlineData(".p ~ *", ".p ~ *", "")]
    public void Css_selectors_describe_their_dependency_paths(string source, string paths, string ancestors)
    {
        var summary = ((ISummarizedSelector)Css.Parse(source)).Summary;
        string.Join(" | ", summary.Paths!.Select(p => p.ToString())).Should().Be(paths);
        string.Join(" ", summary.Ancestors.Select(k => k.Kind ?? string.Join(".", k.Classes))).Should().Be(ancestors);
    }

    [Fact]
    public void Index_cuts_matches_calls_on_a_representative_sheet()
    {
        var (root, nodes) = WideTree(new Random(Seed), 1000);
        var counter = new Counter();
        var sheet = Counted(RepresentativeSheet(), counter);
        var engine = new Cascade(Registry());

        var indexed = engine.Compute(root, sheet);
        var indexedCalls = counter.Calls;

        counter.Calls = 0;
        var linear = engine.Compute(root, Opaque(sheet));
        var linearCalls = counter.Calls;

        AssertSame(linear, indexed, nodes, "representative");
        linearCalls.Should().Be(sheet.Rules.Count * nodes.Count);
        _output.WriteLine($"Compute, {sheet.Rules.Count} rules x {nodes.Count} nodes: linear {linearCalls}, indexed {indexedCalls} Matches calls");
        (indexedCalls * 5).Should().BeLessThan(linearCalls);
    }

    [Fact]
    public void Update_recomputes_only_the_changed_nodes_reach()
    {
        var (root, nodes) = WideTree(new Random(Seed), 1000);
        var counter = new Counter();
        var sheet = Counted(RepresentativeSheet(), counter);
        var engine = new Cascade(Registry());
        var prior = engine.Compute(root, sheet);
        var computeCalls = counter.Calls;

        // A pseudo-state toggle on a leaf: the sheet has descendant and sibling combinators, so
        // the leaf and its later siblings are recomputed, nothing else.
        var leaf = nodes.Last(n => !n.ChildNodes.Any());
        counter.Calls = 0;
        var updated = engine.Update(prior, [leaf.SetPseudoState("focused", true)]);
        var leafCalls = counter.Calls;
        AssertSame(engine.Compute(root, sheet), updated, nodes, "leaf toggle");

        // A class toggle on a node three levels down that is its parent's last child: its subtree
        // (about 20 nodes) and no later siblings.
        var mid = nodes.First(n => n.Parent is TestNode { Parent: { Parent: not null } } parent
            && n.ChildNodes.Count > 0 && ReferenceEquals(parent.ChildNodes[^1], n));
        counter.Calls = 0;
        updated = engine.Update(updated, [mid.SetClass("c3", !mid.Classes.Contains("c3"))]);
        var midCalls = counter.Calls;
        AssertSame(engine.Compute(root, sheet), updated, nodes, "mid toggle");

        _output.WriteLine($"Compute {computeCalls}; Update after a leaf pseudo-state toggle {leafCalls}, after a mid-level class toggle {midCalls} Matches calls");
        (leafCalls * 100).Should().BeLessThan(computeCalls);
        (midCalls * 20).Should().BeLessThan(computeCalls);
    }

    [Fact]
    public void Update_with_has_recomputes_only_the_changed_nodes_ancestors_reach()
    {
        // 40 tables of 25 rows of 4 cells; "Row:has(.error)" and "Table:has(Row:focused) Cell".
        // A class change on a cell can change its row (via :has) and, through its table, the
        // table's cells: not the other 39 tables.
        var root = new TestNode("App");
        var cells = new List<TestNode>();
        for (var t = 0; t < 40; t++)
        {
            var table = new TestNode("Table");
            for (var r = 0; r < 25; r++)
            {
                var row = new TestNode("Row");
                for (var c = 0; c < 4; c++)
                {
                    var cell = new TestNode("Cell");
                    row.Add(cell);
                    cells.Add(cell);
                }

                table.Add(row);
            }

            root.Add(table);
        }

        var counter = new Counter();
        var sheet = Counted(Sheet("Cell { width: c } Row:has(.error) { color: red } Table:has(Row:focused) Cell { width: hot } .error { width: e }"), counter);
        var engine = new Cascade(Registry());
        var prior = engine.Compute(root, sheet);
        var computeCalls = counter.Calls;

        var target = cells[(20 * 100) + 50];
        counter.Calls = 0;
        var updated = engine.Update(prior, [target.SetClass("error", true)]);
        var updateCalls = counter.Calls;

        var nodes = Attached(root).ToList();
        AssertSame(engine.Compute(root, sheet), updated, nodes, "class change under :has");
        updated.GetComputed<StringValue>(target.Parent!, "color").Text.Should().Be("red");
        _output.WriteLine($"Compute {computeCalls}; Update after a class change under :has() {updateCalls} Matches calls");

        // The cell, its row, its table and the table's 100 cells; before, all 5,041 nodes.
        (updateCalls * 20).Should().BeLessThan(computeCalls);
    }

    [Fact]
    public void Update_with_has_restyles_an_ancestor_when_a_descendant_changes()
    {
        var root = new TestNode("a");
        var child = new TestNode("b");
        var grandchild = new TestNode("c");
        root.Add(child);
        child.Add(grandchild);
        var sheet = Sheet("a:has(.p) { color: red }");
        var engine = new Cascade(Registry());
        var prior = engine.Compute(root, sheet);
        prior.GetComputed<StringValue>(root, "color").Text.Should().Be("black");

        var updated = engine.Update(prior, [grandchild.SetClass("p", true)]);

        updated.GetComputed<StringValue>(root, "color").Text.Should().Be("red");
        updated.GetComputed<StringValue>(grandchild, "color").Text.Should().Be("red", "inherited from the restyled root");
    }

    [Theory]
    [InlineData("a:focused b")]
    [InlineData("b:is(.hot *)")]
    [InlineData("a:has(b):focused b")] // unbounded: Update recomputes the tree
    public void A_cascade_inside_a_callers_query_scope_sees_the_changes(string selector)
    {
        // Before: Compute and Update joined the caller's scope, where the selector's memo still
        // said that the ancestor matched after its class and state were gone. (The ancestor
        // filter hides it for a plain '.hot b': no ancestor has the class.)
        var root = new TestNode("root");
        var hot = new TestNode("a", classes: ["hot"], pseudoStates: ["focused"]);
        var child = new TestNode("b");
        root.Add(hot);
        hot.Add(child);
        var sheet = Sheet(selector + " { color: red }");
        var engine = new Cascade(Registry());

        using (TreeQueryScope.Begin())
        {
            sheet.Rules[0].Selector.Matches(child, out _).Should().BeTrue("and the caller's scope remembers why");
            var prior = engine.Compute(root, sheet);
            prior.GetComputed<StringValue>(child, "color").Text.Should().Be("red");

            var changes = new[] { hot.SetClass("hot", false), hot.SetPseudoState("focused", false) };

            engine.Update(prior, changes).GetComputed<StringValue>(child, "color").Text.Should().Be("black");
            engine.Compute(root, sheet).GetComputed<StringValue>(child, "color").Text.Should().Be("black");
        }
    }

    [Fact]
    public void An_isolated_query_scope_starts_empty_and_gives_the_outer_one_back()
    {
        var node = new TestNode("a");
        var key = new object();
        using (var outer = TreeQueryScope.Begin())
        {
            outer.GetOrAdd(key, node, () => "outer");
            using (var inner = TreeQueryScope.BeginIsolated())
            {
                TreeQueryScope.Current.Should().BeSameAs(inner).And.NotBeSameAs(outer);
                inner.GetOrAdd(key, node, () => "inner").Should().Be("inner");
                using (TreeQueryScope.Begin())
                {
                    TreeQueryScope.Current.Should().BeSameAs(inner);
                }

                TreeQueryScope.Current.Should().BeSameAs(inner);
            }

            TreeQueryScope.Current.Should().BeSameAs(outer);
            outer.GetOrAdd(key, node, () => "again").Should().Be("outer");
        }

        TreeQueryScope.Current.Should().BeNull();
    }

    [Fact]
    public void A_re_registered_pseudo_class_makes_updates_conservative()
    {
        var pseudos = PseudoClassRegistry.CreateDefault();
        var css = new CssSelectorLanguage(pseudos);
        var root = new TestNode("a");
        var child = new TestNode("b");
        root.Add(child);
        var rule = new Rule(css.Parse("a:focused"), [new Declaration("color", new StringValue("red"), false)], 0);
        var sheet = new Stylesheet([rule], version: 1);
        var engine = new Cascade(Registry());
        var prior = engine.Compute(root, sheet);

        // ':focused' now means "a child is focused": a change on the child restyles the root.
        pseudos.Register("focused", n => n.Children.Any(c => c.PseudoStates.Contains("focused")));
        ((ISummarizedSelector)rule.Selector).Summary.Reach.Should().HaveFlag(SelectorReach.Unbounded);

        var updated = engine.Update(prior, [child.SetPseudoState("focused", true)]);
        updated.GetComputed<StringValue>(root, "color").Text.Should().Be("red");
    }

    [Theory]
    [InlineData("a", "a", null, "", SelectorReach.None)]
    [InlineData("*#x.p.q", null, "x", "p q", SelectorReach.None)]
    [InlineData("b .p > c", "c", null, "", SelectorReach.Ancestors)]
    [InlineData(".q ~ .p:first-child", null, null, "p", SelectorReach.PrecedingSiblings | SelectorReach.SiblingPosition)]
    [InlineData("a:is(.p + b):empty", "a", null, "", SelectorReach.PrecedingSiblings | SelectorReach.ChildPresence)]
    [InlineData("a:nth-child(2)", "a", null, "", SelectorReach.SiblingPosition)]
    [InlineData("a:has(.p)", "a", null, "", SelectorReach.Descendants)]
    [InlineData(":not(:has(b))", null, null, "", SelectorReach.Descendants)]
    [InlineData("a:has(+ .p) b", "b", null, "", SelectorReach.Ancestors | SelectorReach.FollowingSiblings)]
    [InlineData("a:has(> b:first-child, ~ c .p:not(.q))", "a", null, "", SelectorReach.Descendants | SelectorReach.FollowingSiblings)]
    [InlineData("a:has(.p:has(~ b))", "a", null, "", SelectorReach.Descendants)]
    [InlineData("a:has(:is(.p b))", "a", null, "", SelectorReach.Unbounded)]
    public void Css_selectors_summarise_their_subject_and_reach(string source, string? kind, string? id, string classes, SelectorReach reach)
    {
        var summary = ((ISummarizedSelector)Css.Parse(source)).Summary;
        summary.Kind.Should().Be(kind);
        summary.Id.Should().Be(id);
        string.Join(' ', summary.Classes).Should().Be(classes);
        summary.Reach.Should().Be(reach);
    }

    // ---- references -------------------------------------------------------------------------

    private static void AssertSame(ICascadeResult expected, ICascadeResult actual, IEnumerable<TestNode> nodes, string context)
    {
        foreach (var node in nodes)
        {
            var e = expected.GetMatchedRules(node).Select(r => r.Rule.SourceOrder).ToArray();
            var a = actual.GetMatchedRules(node).Select(r => r.Rule.SourceOrder).ToArray();
            a.Should().Equal(e, $"{context}: matched rules of {Path(node)}");
            foreach (var prop in Props)
            {
                actual.GetComputed<StringValue>(node, prop).Text
                    .Should().Be(expected.GetComputed<StringValue>(node, prop).Text, $"{context}: {prop} of {Path(node)}");
                var eo = expected.GetOrigin(node, prop);
                var ao = actual.GetOrigin(node, prop);
                ao.Kind.Should().Be(eo.Kind, $"{context}: origin of {prop} on {Path(node)}");
                (ao.Rule?.SourceOrder).Should().Be(eo.Rule?.SourceOrder);
                ao.InheritedFrom.Should().BeSameAs(eo.InheritedFrom);
            }
        }
    }

    // Independent of the engine: the matched rules are exactly those whose selector matches,
    // ordered by specificity then source order (both descending). No TreeQueryScope is open, so
    // the matcher runs without its memos and walks ancestors and subtrees itself.
    private static void AssertMatchesAreExactlyTheMatchingRules(IStylesheet sheet, ICascadeResult result, IEnumerable<TestNode> nodes, string context)
    {
        TreeQueryScope.Current.Should().BeNull();
        foreach (var node in nodes)
        {
            var expected = sheet.Rules
                .Where(r => r.Selector.Matches(node, out _))
                .OrderByDescending(r => r.Selector.Specificity)
                .ThenByDescending(r => r.SourceOrder)
                .Select(r => r.SourceOrder);
            result.GetMatchedRules(node).Select(r => r.Rule.SourceOrder)
                .Should().Equal(expected, $"{context}: {Path(node)}");
        }
    }

    // Independent of the engine's memo: an inherited value is the nearest ancestor's declared one,
    // found by walking up and asking each ancestor whether it declares the property itself.
    private static void AssertInheritance(ICascadeResult result, IEnumerable<TestNode> nodes, string context)
    {
        foreach (var node in nodes)
        {
            if (result.GetOrigin(node, "color").Kind == OriginKind.Declared)
            {
                continue;
            }

            ITreeNode? from = null;
            for (var cursor = node.Parent; cursor is not null; cursor = cursor.Parent)
            {
                if (result.GetOrigin(cursor, "color").Kind == OriginKind.Declared)
                {
                    from = cursor;
                    break;
                }
            }

            var origin = result.GetOrigin(node, "color");
            origin.InheritedFrom.Should().BeSameAs(from, $"{context}: color of {Path(node)} comes from the nearest declaring ancestor");
            result.GetComputed<StringValue>(node, "color").Text.Should().Be(
                from is null ? "black" : result.GetComputed<StringValue>(from, "color").Text,
                $"{context}: inherited color of {Path(node)}");
        }
    }

    // ---- generators -------------------------------------------------------------------------

    // Wide: most nodes are children of the root or of one of its first few children.
    private static TestNode GenWideTree(Random rnd, int size)
    {
        var root = NewNode(rnd);
        var all = new List<TestNode> { root };
        for (var i = 1; i < size; i++)
        {
            var parent = rnd.Next(4) == 0 ? all[rnd.Next(all.Count)] : all[rnd.Next(Math.Min(all.Count, 3))];
            var node = NewNode(rnd);
            parent.Insert(rnd.Next(parent.ChildNodes.Count + 1), node);
            all.Add(node);
        }

        return root;
    }

    // A spine of the given depth with a few short side branches.
    private static TestNode GenDeepTree(Random rnd, int depth)
    {
        var root = NewNode(rnd);
        var cursor = root;
        for (var d = 0; d < depth; d++)
        {
            var next = NewNode(rnd);
            cursor.Add(next);
            if (rnd.Next(5) == 0)
            {
                cursor.Insert(rnd.Next(cursor.ChildNodes.Count + 1), GenTree(rnd, rnd.Next(1, 4)));
            }

            cursor = next;
        }

        return root;
    }

    private static PropertyRegistry Registry()
    {
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", initial: "black", inherits: true));
        props.Register(new StringPropertyDescriptor("width", initial: "auto", inherits: false));
        return props;
    }

    private static TestNode NewNode(Random rnd)
    {
        var kind = Kinds[rnd.Next(Kinds.Length)];
        string[]? hierarchy = rnd.Next(4) switch
        {
            0 => [kind, "base"],
            1 => [kind, kind, "base"], // a repeated entry must not test a rule twice
            _ => null,
        };
        var classes = Classes.Where(_ => rnd.Next(3) == 0).ToArray();
        var pseudo = rnd.Next(5) == 0 ? new[] { "focused" } : null;
        var attrs = rnd.Next(3) == 0 ? new Dictionary<string, object?> { ["n"] = rnd.Next(5) } : null;
        var id = rnd.Next(6) == 0 ? Ids[rnd.Next(Ids.Length)] : null;
        return new TestNode(kind, id, classes, pseudo, attrs, hierarchy);
    }

    private static TestNode GenTree(Random rnd, int size)
    {
        var root = NewNode(rnd);
        var all = new List<TestNode> { root };
        for (var i = 1; i < size; i++)
        {
            var parent = all[rnd.Next(all.Count)];
            var node = NewNode(rnd);
            parent.Insert(rnd.Next(parent.ChildNodes.Count + 1), node);
            all.Add(node);
        }

        return root;
    }

    private static string GenCompound(Random rnd, bool allowHas)
    {
        var sb = new StringBuilder();
        switch (rnd.Next(5))
        {
            case 0: sb.Append(Kinds[rnd.Next(Kinds.Length)]); break;
            case 1: sb.Append('*'); break;
            case 2: sb.Append("base"); break;
        }

        if (rnd.Next(5) == 0)
        {
            sb.Append('#').Append(Ids[rnd.Next(Ids.Length)]);
        }

        for (var n = rnd.Next(3) == 0 ? rnd.Next(1, 3) : 0; n > 0; n--)
        {
            sb.Append('.').Append(Classes[rnd.Next(Classes.Length)]);
        }

        // No numeric comparison ([n>2]): with CssPredicates enabled (global, another test class
        // enables it) a missing attribute falls back to reflection on the TestNode, which throws.
        if (rnd.Next(6) == 0)
        {
            sb.Append(rnd.Next(3) switch { 0 => "[n]", 1 => "[n=3]", _ => "[n=1]" });
        }

        if (rnd.Next(3) == 0)
        {
            sb.Append(Pseudos[rnd.Next(Pseudos.Length)]);
        }

        if (allowHas && rnd.Next(6) == 0)
        {
            sb.Append(HasPseudos[rnd.Next(HasPseudos.Length)]);
        }

        return sb.Length == 0 ? "*" : sb.ToString();
    }

    private static string GenSelector(Random rnd, SheetShape shape)
    {
        var allowHas = shape is SheetShape.WithHas or SheetShape.WithHasStateChanges;
        var sb = new StringBuilder(GenCompound(rnd, allowHas));
        if (shape == SheetShape.NoCombinators)
        {
            return sb.ToString();
        }

        var siblings = shape == SheetShape.Siblings;
        for (var n = siblings ? rnd.Next(1, 4) : rnd.Next(3); n > 0; n--)
        {
            sb.Append(siblings
                ? rnd.Next(6) switch { 0 => " ", 1 => " > ", 2 or 3 => " + ", _ => " ~ " }
                : rnd.Next(4) switch { 0 => " ", 1 => " > ", 2 => " + ", _ => " ~ " });
            sb.Append(GenCompound(rnd, allowHas));
        }

        return sb.ToString();
    }

    private static IStylesheet GenSheet(Random rnd, SheetShape shape, int count)
    {
        var rules = new List<IRule>();
        for (var i = 0; i < count; i++)
        {
            var text = shape == SheetShape.NoCombinators
                ? GenSelector(rnd, shape).Replace(":not(a ~ .p)", ":focused", StringComparison.Ordinal)
                    .Replace(":is(.p + *)", ":hovered", StringComparison.Ordinal)
                    .Replace(":where(.r > *)", ":empty", StringComparison.Ordinal)
                : GenSelector(rnd, shape);
            ISelector selector = Css.Parse(text);
            if (shape == SheetShape.WithOpaque && rnd.Next(5) == 0)
            {
                selector = new OpaqueSelector(selector);
            }

            var decls = new List<Declaration>();
            for (var d = rnd.Next(1, 3); d > 0; d--)
            {
                decls.Add(new Declaration(Props[rnd.Next(Props.Length)], new StringValue($"r{i}d{d}"), rnd.Next(8) == 0));
            }

            rules.Add(new Rule(selector, decls, i));
        }

        return new Stylesheet(rules, version: 1);
    }

    private static List<TreeChange> Mutate(Random rnd, TestNode root, int count, List<TestNode> detached, bool stateOnly = false)
    {
        var changes = new List<TreeChange>();
        for (var i = 0; i < count; i++)
        {
            var nodes = Attached(root).ToList();
            var node = nodes[rnd.Next(nodes.Count)];
            switch (stateOnly ? rnd.Next(3) : rnd.Next(6))
            {
                case 0:
                    var cls = Classes[rnd.Next(Classes.Length)];
                    changes.Add(node.SetClass(cls, !node.Classes.Contains(cls)));
                    break;
                case 1:
                    var state = rnd.Next(2) == 0 ? "focused" : "hovered";
                    changes.Add(node.SetPseudoState(state, !node.PseudoStates.Contains(state)));
                    break;
                case 2:
                    changes.Add(node.SetAttribute("n", rnd.Next(4) == 0 ? null : rnd.Next(5)));
                    break;
                case 3:
                    var subtree = GenTree(rnd, rnd.Next(1, 4));
                    changes.Add(node.Insert(rnd.Next(node.ChildNodes.Count + 1), subtree));
                    break;
                case 4 when node.Parent is TestNode parent:
                    var removed = parent.RemoveAt(IndexOf(parent, node));
                    detached.Add(node);
                    changes.Add(removed);
                    break;
                case 5 when node.Parent is TestNode source:
                    // A move: removed, then inserted somewhere still attached.
                    changes.Add(source.RemoveAt(IndexOf(source, node)));
                    var targets = Attached(root).ToList();
                    var to = targets[rnd.Next(targets.Count)];
                    changes.Add(to.Insert(rnd.Next(to.ChildNodes.Count + 1), node));
                    break;
                default:
                    changes.Add(node.SetClass("p", !node.Classes.Contains("p")));
                    break;
            }
        }

        return changes;
    }

    private static int IndexOf(TestNode parent, TestNode child)
    {
        for (var i = 0; i < parent.ChildNodes.Count; i++)
        {
            if (ReferenceEquals(parent.ChildNodes[i], child))
            {
                return i;
            }
        }

        throw new InvalidOperationException("not a child");
    }

    private static IEnumerable<TestNode> Attached(TestNode root)
    {
        var pending = new Stack<TestNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            yield return node;
            for (var i = node.ChildNodes.Count - 1; i >= 0; i--)
            {
                pending.Push(node.ChildNodes[i]);
            }
        }
    }

    private static bool IsAttached(ITreeNode node, ITreeNode root)
    {
        for (var n = node; n is not null; n = n.Parent)
        {
            if (ReferenceEquals(n, root))
            {
                return true;
            }
        }

        return false;
    }

    private static string Path(ITreeNode node)
    {
        var parts = new List<string>();
        for (var n = node; n is not null; n = n.Parent)
        {
            parts.Add(n.Kind + (n.Id is null ? string.Empty : "#" + n.Id) + string.Concat(n.Classes.Order().Select(c => "." + c)));
        }

        parts.Reverse();
        return string.Join(" > ", parts);
    }

    private static string Describe(List<TreeChange> batch)
        => string.Join("; ", batch.Select(c => c.GetType().Name + " " + Path(c.Node)));

    // 1000 nodes: c0..c9 kinds, up to 3 of 20 classes, every 10th with an id, fan-out about 4.
    private static (TestNode Root, List<TestNode> Nodes) WideTree(Random rnd, int size)
    {
        var root = new TestNode("root");
        var nodes = new List<TestNode> { root };
        for (var i = 1; i < size; i++)
        {
            var parent = nodes[(i - 1) / 4];
            var classes = Enumerable.Range(0, rnd.Next(4)).Select(_ => "c" + rnd.Next(20)).Distinct();
            var node = new TestNode("k" + rnd.Next(10), i % 10 == 0 ? "n" + i : null, classes);
            parent.Add(node);
            nodes.Add(node);
        }

        return (root, nodes);
    }

    // 200 rules of the usual shapes: ids, classes (some under a descendant or sibling
    // combinator), types, and a few universal ones.
    private static IStylesheet RepresentativeSheet()
    {
        var sources = new List<string>();
        for (var i = 0; i < 40; i++)
        {
            sources.Add($"#n{i * 25}");
        }

        for (var i = 0; i < 80; i++)
        {
            sources.Add((i % 4) switch
            {
                0 => $".c{i % 20}",
                1 => $"k{i % 10} .c{i % 20}",
                2 => $".c{(i + 1) % 20} ~ .c{i % 20}",
                _ => $"k{i % 10}.c{i % 20}:focused",
            });
        }

        for (var i = 0; i < 70; i++)
        {
            sources.Add((i % 2) == 0 ? $"k{i % 10}" : $"root > k{i % 10}");
        }

        for (var i = 0; i < 10; i++)
        {
            sources.Add(i % 2 == 0 ? "*:focused" : "[missing]");
        }

        var rules = sources.Select((s, i) => (IRule)new Rule(Css.Parse(s), [new Declaration(Props[i % 2], new StringValue("v" + i), false)], i)).ToList();
        return new Stylesheet(rules, version: 1);
    }

    private static IStylesheet Sheet(string css)
        => new CssStylesheetParser(Css, Registry()).Parse(css).ThrowIfErrors();

    private static IStylesheet Opaque(IStylesheet sheet)
        => new Stylesheet(sheet.Rules.Select(r => (IRule)new Rule(new OpaqueSelector(r.Selector), r.Declarations, r.SourceOrder)).ToList(), sheet.Version);

    private static IStylesheet Counted(IStylesheet sheet, Counter counter)
        => new Stylesheet(sheet.Rules.Select(r => (IRule)new Rule(new CountingSelector(r.Selector, counter), r.Declarations, r.SourceOrder)).ToList(), sheet.Version);

    private sealed class Counter
    {
        public long Calls;
    }

    /// <summary>A selector with no summary, as a language without one would be: the index
    /// cannot bucket it, so a sheet of these is a scan of every rule.</summary>
    private sealed class OpaqueSelector(ISelector inner) : ISelector
    {
        public Specificity Specificity => inner.Specificity;

        public bool Matches(ITreeNode node, out MatchContext context) => inner.Matches(node, out context);

        public IEnumerable<Match> Find(ITreeNode root) => inner.Find(root);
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
