namespace Strata.Css.Tests;

using System.Globalization;
using System.Text;
using AngleSharp.Css.Parser;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Xunit.Abstractions;
using Strata.Core.Tests.TestFixtures;
using AngleSelector = AngleSharp.Css.Dom.ISelector;

/// <summary>
/// Differential test of Strata's selector matching and specificity against AngleSharp, a .NET
/// engine with Selectors 4 matching. Seeded random trees and random selectors from the subset
/// Strata supports; every selector must match the same nodes in both engines (Strata both outside
/// and inside a <see cref="TreeQueryScope"/>) and have the same specificity.
/// </summary>
/// <remarks>
/// <para>
/// AngleSharp is itself wrong in a few places (checked against Chromium and the spec text, not
/// against either engine). Each of those is a <see cref="KnownDivergences"/> entry with a minimal
/// case, and the random run works around it as the entry says. A divergence that stops diverging
/// (AngleSharp fixed it) fails <see cref="Each_known_AngleSharp_divergence_still_diverges"/>:
/// remove the entry and its workaround.
/// </para>
/// <para>
/// The generator is the one used for the 2026-12 Chromium differential, less what Strata does
/// not support (<c>:root</c>, <c>:empty</c>, attribute flags), plus the word and dash-prefix
/// attribute operators (<c>~=</c>, <c>|=</c>) and the of-type and nth-last pseudo-classes. "Type" is
/// the element name in both engines, so the of-type forms count siblings of the node's own kind.
/// Nothing here measures time. The size is what it takes to be sensitive: at 10,000
/// selectors, taking backtracking out of the descendant combinator (after a failed <c>&gt;</c>/<c>+</c>
/// step, or after a failed <c>~</c> step) fails this test; at 3,200 the second went unnoticed.
/// </para>
/// </remarks>
public sealed class AngleSharpDifferentialTests
{
    private const int Seed = 20261202;
    private const int Trees = 100;
    private const int SelectorsPerTree = 100;

    private static readonly CssSelectorLanguage Css = new();

    private readonly ITestOutputHelper _output;

    public AngleSharpDifferentialTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// AngleSharp folds the case of type selectors on every element (Divergence
    /// <c>type-selector-case</c>); its copy of the tree and selectors gets this kind for "B".
    /// </summary>
    private const string AngleKindForUpperB = "q";

    public static TheoryData<string> DivergenceIds() => new(KnownDivergences.Select(d => d.Id));

    [Fact]
    public void Random_selectors_match_the_same_nodes_with_the_same_specificity_as_AngleSharp()
    {
        var rnd = new Random(Seed);
        var parser = new CssSelectorParser();
        var failures = new List<string>();
        int compared = 0, rootDependent = 0, specificityCompared = 0;

        for (var t = 0; t < Trees; t++)
        {
            var tree = GenTree(rnd);
            var strataNodes = new List<TestNode>();
            BuildStrata(tree, null, strataNodes);

            // The root as the document element, and the root as the only child of a bare element:
            // AngleSharp never matches child-indexed pseudo-classes on the document element.
            var atTop = new AngleTree(tree, wrapped: false);
            var wrapped = new AngleTree(tree, wrapped: true);

            for (var s = 0; s < SelectorsPerTree; s++)
            {
                var sel = GenComplex(rnd, 0, new Context());
                var strataText = sel.Render(angle: false);
                var angleText = sel.Render(angle: true);

                ISelector strata;
                try
                {
                    strata = Css.Parse(strataText);
                }
                catch (FormatException ex)
                {
                    failures.Add($"tree {t}: Strata rejects `{strataText}`: {ex.Message}");
                    continue;
                }

                var angle = parser.ParseSelector(angleText);
                if (angle is null)
                {
                    failures.Add($"tree {t}: AngleSharp rejects `{angleText}`");
                    continue;
                }

                var angleTop = atTop.Matching(angle);
                if (!angleTop.SequenceEqual(wrapped.Matching(angle)))
                {
                    // The answer depends on whether the root has a parent, where AngleSharp and
                    // Selectors 4 differ (Divergence root-child-indexed): no oracle for this one.
                    rootDependent++;
                    continue;
                }

                compared++;
                var plain = Indexes(strataNodes, n => strata.Matches(n, out _));
                List<int> scoped;
                using (TreeQueryScope.Begin())
                {
                    scoped = Indexes(strataNodes, n => strata.Matches(n, out _));
                }

                if (!plain.SequenceEqual(angleTop) || !scoped.SequenceEqual(angleTop))
                {
                    failures.Add(
                        $"tree {t}: `{strataText}` Strata [{string.Join(",", plain)}]"
                        + (scoped.SequenceEqual(plain) ? string.Empty : $" scoped [{string.Join(",", scoped)}]")
                        + $", AngleSharp [{string.Join(",", angleTop)}]"
                        + (failures.Count < 5 ? $"; tree {Dump(tree)}" : string.Empty));
                }

                // AngleSharp counts :has() itself as a class (Divergence has-specificity).
                if (!sel.ContainsHas)
                {
                    specificityCompared++;
                    var a = angle.Specificity;
                    var expected = new Specificity(a.Ids, a.Classes, a.Tags);
                    if (strata.Specificity != expected)
                    {
                        failures.Add($"`{strataText}` specificity: Strata {strata.Specificity}, AngleSharp {expected}");
                    }
                }
            }
        }

        _output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Trees * SelectorsPerTree} selectors: {compared} compared, {rootDependent} depend on the root's parent, "
            + $"{specificityCompared} specificities compared, {failures.Count} failures"));

        // The run must have compared most of what it generated, or it proves little.
        compared.Should().BeGreaterThan(Trees * SelectorsPerTree * 9 / 10, $"{rootDependent} selectors depended on the root's parent");
        specificityCompared.Should().BeGreaterThan(Trees * SelectorsPerTree / 2);
        failures.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(DivergenceIds))]
    public void Each_known_AngleSharp_divergence_still_diverges(string id)
    {
        var d = KnownDivergences.Single(k => k.Id == id);
        var strata = d.Strata();
        var angle = d.AngleSharp();

        strata.Should().Be(d.SpecAnswer, $"Strata must give the Selectors 4 answer ({d.Spec})");
        angle.Should().NotBe(
            d.SpecAnswer,
            $"AngleSharp now gives the spec answer for {d.Id}: remove the divergence and its workaround in the random run");
    }

    // ---------------------------------------------------------------- known divergences

    private sealed record Divergence(string Id, string Spec, string Reason, string SpecAnswer, Func<string> Strata, Func<string> AngleSharp);

    private static readonly Divergence[] KnownDivergences =
    [
        new(
            "type-selector-case",
            "Selectors 4 §3.7 (names are case-sensitive unless the host language says otherwise); "
            + "HTML §4.16.2 makes only HTML elements in HTML documents case-insensitive",
            "AngleSharp's TypeSelector compares ASCII case-insensitively on every element, also outside the HTML "
            + "namespace. Workaround: the random run gives AngleSharp kind \"q\" for \"B\".",
            "[1]",
            () => StrataMatches("b", Tree(("a", 0), ("b", 1), ("B", 1))),
            () => AngleMatches("b", Tree(("a", 0), ("b", 1), ("B", 1)))),
        new(
            "root-child-indexed",
            "Selectors 4 §13.3 (child-indexed pseudo-classes count an element's inclusive siblings; "
            + "an element without a parent element is first, last and only)",
            "AngleSharp's child-indexed selectors return false for an element without a parent element. "
            + "Workaround: the random run skips selectors whose AngleSharp answer changes when the root gets a parent.",
            "[0]",
            () => StrataMatches(":first-child", Tree(("a", 0))),
            () => AngleMatches(":first-child", Tree(("a", 0)))),
        new(
            "not-in-not",
            "Selectors 4 §4.3 (:not() takes a <complex-real-selector-list>; §4: logical combinations are "
            + "allowed anywhere other pseudo-classes are)",
            "AngleSharp rejects a :not() inside a :not() argument. Workaround: the generator never nests :not().",
            "[0]",
            () => StrataMatches("a:not(:not(a))", Tree(("a", 0))),
            () => AngleMatches("a:not(:not(a))", Tree(("a", 0)))),
        new(
            "has-anchor",
            "Selectors 4 §4.5 (:has() takes a <relative-selector-list>, anchored at the element) and §3.4 "
            + "(no leading combinator means the descendant combinator)",
            "AngleSharp matches a :has() argument of more than one compound with no leading combinator against "
            + "the whole document, so in b:has(a c) the a may be an ancestor of b. Workaround: the "
            + "random run gives AngleSharp :has(A B) as the equivalent :is(:has(> A B), :has(> * A B)).",
            "[]",
            () => StrataMatches("b:has(a c)", Tree(("a", 0), ("b", 1), ("c", 2))),
            () => AngleMatches("b:has(a c)", Tree(("a", 0), ("b", 1), ("c", 2)))),
        new(
            "has-list",
            "Selectors 4 §4.5 (each relative selector in the :has() list is anchored at the element)",
            "When the first relative selector in a :has() list starts with a combinator, AngleSharp matches the "
            + "others against the parent's whole subtree: a:has(> b, c) matches an a whose sibling is a c. "
            + "Workaround: the random run gives AngleSharp :has(x, y) as :is(:has(x), :has(y)).",
            "[]",
            () => StrataMatches("a:has(> b, c)", Tree(("r", 0), ("a", 1), ("c", 1))),
            () => AngleMatches("a:has(> b, c)", Tree(("r", 0), ("a", 1), ("c", 1)))),
        new(
            "has-specificity",
            "Selectors 4 §15 (the specificity of :is(), :not() and :has() is that of the most specific "
            + "complex selector in the argument)",
            "AngleSharp inserts a :scope for a relative selector that starts with a combinator (or with *) and "
            + "counts it as a class: :has(> a) is (0, 1, 1). Workaround: the random run does not compare the "
            + "specificity of selectors containing :has().",
            "(0, 0, 1)",
            () => Css.Parse(":has(> a)").Specificity is var s ? $"({s.A}, {s.B}, {s.C})" : string.Empty,
            () => new CssSelectorParser().ParseSelector(":has(> a)")!.Specificity is var p ? $"({p.Ids}, {p.Classes}, {p.Tags})" : string.Empty),
        new(
            "dash-match-empty",
            "Selectors 4 §6.1 ([att|=val] matches a value that is exactly val or begins with val immediately "
            + "followed by '-'; unlike ^=, $= and *=, an empty val is not excluded). Blink's attribute matcher agrees",
            "AngleSharp's [att|=\"\"] matches nothing. Workaround: the generator never writes |= with an empty value.",
            "[2,3]",
            () => StrataMatches("[t|=\"\"]", WithT(null, string.Empty, "-x", "x")),
            () => AngleMatches("[t|=\"\"]", WithT(null, string.Empty, "-x", "x"))),
    ];

    /// <summary>A root "r" whose children are "a" elements with the given <c>t</c> values (null: none).</summary>
    private static GenNode WithT(params string?[] values)
    {
        var root = new GenNode(0, "r");
        for (var i = 0; i < values.Length; i++)
        {
            var child = new GenNode(i + 1, "a");
            if (values[i] is { } v)
            {
                child.Attributes["t"] = v;
            }

            root.Children.Add(child);
        }

        return root;
    }

    /// <summary>A tree from (kind, depth) rows in pre-order: depth 0 is the root.</summary>
    private static GenNode Tree(params (string Kind, int Depth)[] rows)
    {
        var stack = new List<GenNode>();
        GenNode? root = null;
        for (var i = 0; i < rows.Length; i++)
        {
            var node = new GenNode(i, rows[i].Kind);
            if (rows[i].Depth == 0)
            {
                root = node;
            }
            else
            {
                stack[rows[i].Depth - 1].Children.Add(node);
            }

            if (stack.Count > rows[i].Depth)
            {
                stack.RemoveRange(rows[i].Depth, stack.Count - rows[i].Depth);
            }

            stack.Add(node);
        }

        return root!;
    }

    private static string StrataMatches(string selector, GenNode tree)
    {
        var nodes = new List<TestNode>();
        BuildStrata(tree, null, nodes);
        var sel = Css.Parse(selector);
        return "[" + string.Join(",", Indexes(nodes, n => sel.Matches(n, out _))) + "]";
    }

    private static string AngleMatches(string selector, GenNode tree)
    {
        var sel = new CssSelectorParser().ParseSelector(selector);
        return sel is null ? "rejected" : "[" + string.Join(",", new AngleTree(tree, wrapped: false, mapKinds: false).Matching(sel)) + "]";
    }

    // ---------------------------------------------------------------- trees

    private static readonly string[] Kinds = ["a", "b", "c", "B"];
    private static readonly string[] ClassNames = ["x", "y", "z", "X", "x-y"];
    private static readonly string[] Values = ["foo", "foo-bar", "bar foo", "Foo", "", "fo", "en-US", "en", "x y z", "o"];
    private static readonly string[] AttrNames = ["t", "u", "T"];

    private sealed class GenNode(int index, string kind)
    {
        public int Index { get; } = index;

        public string Kind { get; } = kind;

        public string? Id { get; set; }

        public List<string> Classes { get; } = [];

        public Dictionary<string, string> Attributes { get; } = new(StringComparer.Ordinal);

        public List<GenNode> Children { get; } = [];
    }

    private static GenNode GenTree(Random rnd)
    {
        var count = 0;

        GenNode Node(int depth)
        {
            var n = new GenNode(count, Pick(rnd, Kinds));
            count++;
            if (rnd.NextDouble() < 0.3)
            {
                n.Id = "i" + n.Index.ToString(CultureInfo.InvariantCulture);
            }

            n.Classes.AddRange(ClassNames.OrderBy(_ => rnd.Next()).Take(Pick(rnd, [0, 0, 1, 1, 2])));
            foreach (var a in AttrNames)
            {
                if (rnd.NextDouble() < 0.35)
                {
                    n.Attributes[a] = Pick(rnd, Values);
                }
            }

            if (depth < 5)
            {
                // Zero to four children: wide enough for sibling combinators and :nth-child.
                var children = Pick(rnd, [0, 0, 1, 2, 3, 4]);
                for (var i = 0; i < children && count < 45; i++)
                {
                    n.Children.Add(Node(depth + 1));
                }
            }

            return n;
        }

        return Node(0);
    }

    /// <summary>The tree in one line, for failure messages: index:kind#id.class[attr="value"](children).</summary>
    private static string Dump(GenNode g)
    {
        var sb = new StringBuilder();
        sb.Append(g.Index).Append(':').Append(g.Kind);
        if (g.Id is not null)
        {
            sb.Append('#').Append(g.Id);
        }

        g.Classes.ForEach(c => sb.Append('.').Append(c));
        foreach (var (name, value) in g.Attributes)
        {
            sb.Append('[').Append(name).Append("=\"").Append(value).Append("\"]");
        }

        if (g.Children.Count > 0)
        {
            sb.Append('(').AppendJoin(' ', g.Children.Select(Dump)).Append(')');
        }

        return sb.ToString();
    }

    private static TestNode BuildStrata(GenNode g, TestNode? parent, List<TestNode> all)
    {
        var node = new TestNode(g.Kind, g.Id, g.Classes, attributes: g.Attributes.ToDictionary(kv => kv.Key, kv => (object?)kv.Value));
        all.Add(node);
        parent?.Add(node);
        foreach (var c in g.Children)
        {
            BuildStrata(c, node, all);
        }

        return node;
    }

    private static List<int> Indexes(List<TestNode> nodes, Func<TestNode, bool> matches)
        => Enumerable.Range(0, nodes.Count).Where(i => matches(nodes[i])).ToList();

    /// <summary>The tree as elements outside the HTML namespace, so names keep their case.</summary>
    private sealed class AngleTree
    {
        private readonly List<IElement> _elements = [];

        public AngleTree(GenNode root, bool wrapped, bool mapKinds = true)
        {
            var document = new HtmlParser().ParseDocument(string.Empty);
            document.RemoveChild(document.DocumentElement);
            var top = Build(document, root, mapKinds);
            if (wrapped)
            {
                var wrapper = document.CreateElement(null, "wrapper");
                wrapper.AppendChild(top);
                top = wrapper;
            }

            document.AppendChild(top);
        }

        public List<int> Matching(AngleSelector selector)
            => Enumerable.Range(0, _elements.Count).Where(i => selector.Match(_elements[i], null)).ToList();

        private IElement Build(IDocument document, GenNode g, bool mapKinds)
        {
            var kind = mapKinds && g.Kind == "B" ? AngleKindForUpperB : g.Kind;
            var element = document.CreateElement(null, kind);
            _elements.Add(element);
            if (g.Id is not null)
            {
                element.SetAttribute("id", g.Id);
            }

            if (g.Classes.Count > 0)
            {
                element.SetAttribute("class", string.Join(" ", g.Classes));
            }

            foreach (var (name, value) in g.Attributes)
            {
                element.SetAttribute(name, value);
            }

            foreach (var c in g.Children)
            {
                element.AppendChild(Build(document, c, mapKinds));
            }

            return element;
        }
    }

    // ---------------------------------------------------------------- selectors

    /// <summary>Where a selector is being generated: :not() and :has() do not nest.</summary>
    private sealed record Context(bool InNot = false, bool InHas = false);

    private abstract class Sel
    {
        public abstract bool ContainsHas { get; }

        public string Render(bool angle)
        {
            var sb = new StringBuilder();
            Write(sb, angle);
            return sb.ToString();
        }

        public abstract void Write(StringBuilder sb, bool angle);
    }

    private sealed class Text(string text) : Sel
    {
        public override bool ContainsHas => false;

        public override void Write(StringBuilder sb, bool angle) => sb.Append(text);
    }

    private sealed class TypeSel(string kind) : Sel
    {
        public override bool ContainsHas => false;

        public override void Write(StringBuilder sb, bool angle) => sb.Append(angle && kind == "B" ? AngleKindForUpperB : kind);
    }

    private sealed class Compound(List<Sel> parts) : Sel
    {
        public override bool ContainsHas => parts.Any(p => p.ContainsHas);

        public override void Write(StringBuilder sb, bool angle) => parts.ForEach(p => p.Write(sb, angle));
    }

    private sealed class Complex(List<Compound> compounds, List<string> combinators) : Sel
    {
        public int Length => compounds.Count;

        public override bool ContainsHas => compounds.Any(c => c.ContainsHas);

        public override void Write(StringBuilder sb, bool angle)
        {
            compounds[0].Write(sb, angle);
            for (var i = 1; i < compounds.Count; i++)
            {
                sb.Append(combinators[i - 1]);
                compounds[i].Write(sb, angle);
            }
        }
    }

    /// <summary>:not(), :is() or :where() over a selector list.</summary>
    private sealed class Logical(string name, List<Complex> args) : Sel
    {
        public override bool ContainsHas => args.Any(a => a.ContainsHas);

        public override void Write(StringBuilder sb, bool angle)
        {
            sb.Append(':').Append(name).Append('(');
            for (var i = 0; i < args.Count; i++)
            {
                sb.Append(i == 0 ? string.Empty : ", ");
                args[i].Write(sb, angle);
            }

            sb.Append(')');
        }
    }

    /// <summary>:has() over relative selectors (a leading combinator, or none for descendant).</summary>
    private sealed class Has(List<(string Combinator, Complex Selector)> args) : Sel
    {
        public override bool ContainsHas => true;

        public override void Write(StringBuilder sb, bool angle)
        {
            if (!angle)
            {
                sb.Append(":has(");
                for (var i = 0; i < args.Count; i++)
                {
                    sb.Append(i == 0 ? string.Empty : ", ");
                    Relative(sb, args[i].Combinator, args[i].Selector, angle);
                }

                sb.Append(')');
                return;
            }

            // Divergence has-list: one relative selector per :has(), as :is(:has(x), :has(y)).
            // Divergence has-anchor: :has(A B) as the equivalent :has(> A B), :has(> * A B).
            var single = new List<(string Combinator, Complex Selector)>();
            foreach (var (combinator, selector) in args)
            {
                if (combinator.Length == 0 && selector.Length > 1)
                {
                    single.Add((">", selector));
                    single.Add(("> *", selector));
                }
                else
                {
                    single.Add((combinator, selector));
                }
            }

            sb.Append(":is(");
            for (var i = 0; i < single.Count; i++)
            {
                sb.Append(i == 0 ? ":has(" : ", :has(");
                Relative(sb, single[i].Combinator, single[i].Selector, angle);
                sb.Append(')');
            }

            sb.Append(')');
        }

        private static void Relative(StringBuilder sb, string combinator, Complex selector, bool angle)
        {
            sb.Append(combinator.Length == 0 ? string.Empty : combinator + " ");
            selector.Write(sb, angle);
        }
    }

    private static readonly string[] Combinators = [" ", " > ", " + ", " ~ ", ">", "  "];

    private static readonly string[] NthArgs =
        ["1", "2", "3", "odd", "even", "n", "2n", "2n+1", "-n+2", "3n-1", "n+3", "0n+1", "-2n+3", "+n", "2N+1", " 2n + 1 "];

    private static readonly string[] SimpleStructural =
        [":first-child", ":last-child", ":only-child", ":first-of-type", ":last-of-type", ":only-of-type"];

    private static readonly string[] NthNames = ["nth-child", "nth-child", "nth-last-child", "nth-of-type", "nth-last-of-type"];

    private static Complex GenComplex(Random rnd, int depth, Context ctx)
    {
        var count = depth == 0 ? Pick(rnd, [1, 1, 2, 2, 3, 4]) : Pick(rnd, [1, 1, 2]);
        var compounds = new List<Compound> { GenCompound(rnd, depth, ctx) };
        var combinators = new List<string>();
        for (var i = 1; i < count; i++)
        {
            combinators.Add(Pick(rnd, Combinators));
            compounds.Add(GenCompound(rnd, depth, ctx));
        }

        return new Complex(compounds, combinators);
    }

    private static List<Complex> GenList(Random rnd, int depth, Context ctx)
        => Enumerable.Range(0, Pick(rnd, [1, 1, 2])).Select(_ => GenComplex(rnd, depth, ctx)).ToList();

    private static Compound GenCompound(Random rnd, int depth, Context ctx)
    {
        var parts = new List<Sel>();
        var r = rnd.NextDouble();
        if (r < 0.45)
        {
            parts.Add(new TypeSel(Pick(rnd, Kinds)));
        }
        else if (r < 0.55)
        {
            parts.Add(new Text("*"));
        }

        var hasId = false;
        for (var i = Pick(rnd, [0, 1, 1, 2]); i > 0; i--)
        {
            var t = rnd.NextDouble();
            if (t < 0.15)
            {
                // At most one #id per compound, as in the Chromium run.
                if (!hasId)
                {
                    parts.Add(new Text("#i" + rnd.Next(45).ToString(CultureInfo.InvariantCulture)));
                    hasId = true;
                }
            }
            else if (t < 0.4)
            {
                parts.Add(new Text("." + Pick(rnd, ClassNames)));
            }
            else if (t < 0.65)
            {
                parts.Add(new Text(GenAttribute(rnd)));
            }
            else
            {
                parts.Add(GenPseudo(rnd, depth, ctx));
            }
        }

        if (parts.Count == 0)
        {
            parts.Add(new TypeSel(Pick(rnd, Kinds)));
        }

        return new Compound(parts);
    }

    private static string GenAttribute(Random rnd)
    {
        var name = Pick(rnd, AttrNames);
        var op = Pick(rnd, [string.Empty, "=", "^=", "$=", "*=", "~=", "|="]);
        if (op.Length == 0)
        {
            return $"[{name}]";
        }

        var value = Pick(rnd, [.. Values, "f", "bar", "US", "x", "y", "foo bar", "-", "en-"]);
        if (op == "|=" && value.Length == 0)
        {
            value = "-"; // Divergence dash-match-empty
        }

        var ident = value.Length > 0 && value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
            && !char.IsAsciiDigit(value[0]) && value[0] != '-';
        return ident && rnd.NextDouble() < 0.5 ? $"[{name}{op}{value}]" : $"[{name}{op}\"{value}\"]";
    }

    private static Sel GenPseudo(Random rnd, int depth, Context ctx)
    {
        if (depth >= 2 || rnd.NextDouble() < 0.5)
        {
            return rnd.NextDouble() < 0.6
                ? new Text(Pick(rnd, SimpleStructural))
                : new Text($":{Pick(rnd, NthNames)}({Pick(rnd, NthArgs)})");
        }

        switch (Pick(rnd, ["nth", "not", "is", "where", "has"]))
        {
            case "nth":
                return new Text($":{Pick(rnd, NthNames)}({Pick(rnd, NthArgs)})");
            case "not" when !ctx.InNot:
                return new Logical("not", GenList(rnd, depth + 1, ctx with { InNot = true }));
            case "has" when !ctx.InHas:
                var inner = ctx with { InHas = true };
                return new Has(Enumerable.Range(0, Pick(rnd, [1, 1, 2]))
                    .Select(_ => (Pick(rnd, [string.Empty, string.Empty, ">", "+", "~"]), GenComplex(rnd, depth + 1, inner)))
                    .ToList());
            case "is":
                return new Logical("is", GenList(rnd, depth + 1, ctx));
            default:
                return new Logical("where", GenList(rnd, depth + 1, ctx));
        }
    }

    private static T Pick<T>(Random rnd, T[] items) => items[rnd.Next(items.Length)];
}
