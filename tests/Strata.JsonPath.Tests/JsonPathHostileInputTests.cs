using System.Text.Json.Nodes;
using Strata.Adapters.JsonNode;
using Strata.Core.Tests.TestFixtures;
using Xunit.Abstractions;

namespace Strata.JsonPath.Tests;

/// <summary>
/// A JSONPath may come from a config file and the document from anywhere: parsing throws only
/// <see cref="FormatException"/>, evaluation never throws, and the limits keep both bounded
/// (JsonPath.Net recurses per bracket, operator, segment and document level, re-parses nested
/// filters per alternative, and ran match()/search() on a backtracking regex with no timeout).
/// </summary>
public class JsonPathHostileInputTests
{
    private static readonly JsonPathSelectorLanguage Lang = new();

    private readonly ITestOutputHelper _output;

    public JsonPathHostileInputTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static readonly JsonNode Document = JsonNode.Parse(
        """{"store":{"book":[{"title":"a","price":8.95,"tags":["x","y"]},{"title":"bb","price":12,"isbn":"0-553"}],"bicycle":{"color":"red","price":19.95}},"s":"aaaa","n":null,"e":[],"o":{}}""")!;

    private static IReadOnlyList<string> SuiteSelectors()
    {
        using var stream = typeof(JsonPathHostileInputTests).Assembly.GetManifestResourceStream("ComplianceSuite.cts.json")!;
        return JsonNode.Parse(stream)!["tests"]!.AsArray().Select(t => t!["selector"]!.GetValue<string>()).ToList();
    }

    [Theory]
    [InlineData(41)]
    [InlineData(42)]
    [InlineData(43)]
    public void Mutated_compliance_suite_selectors_parse_or_throw_FormatException_and_evaluate(int seed)
    {
        var tree = new JsonTreeAdapter().Wrap(Document.DeepClone());
        var nodes = All(tree);
        var parsed = 0;
        foreach (var input in Fuzz.Mutants(seed, SuiteSelectors(), 3_000))
        {
            ISelector selector;
            try
            {
                selector = Lang.Parse(input);
            }
            catch (FormatException)
            {
                continue;
            }
            catch (Exception ex)
            {
                throw new Xunit.Sdk.XunitException($"Parse({Fuzz.Show(input)}) threw {ex}");
            }

            parsed++;
            try
            {
                _ = selector.Find(tree).ToList();
                foreach (var node in nodes)
                {
                    selector.Matches(node, out _);
                }
            }
            catch (Exception ex)
            {
                throw new Xunit.Sdk.XunitException($"Evaluating {Fuzz.Show(input)} threw {ex}");
            }
        }

        _output.WriteLine($"seed {seed}: {parsed} of 3000 mutants parsed");
    }

    [Theory]
    [InlineData("", "[?@", "]", "", 12)]
    [InlineData("[?", "(", ")", "]", 11)]
    [InlineData("[?", "!(", ")", "]", 11)]
    [InlineData("[?", "@[?(", ")]", "]", 5)]
    public void Nesting_is_bounded_at_12_brackets_and_parentheses(string prefix, string open, string close, string suffix, int allowed)
    {
        string Path(int repeats) => "$" + prefix + Fuzz.Nest(open, open.EndsWith('@') ? ".a" : "@.a", close, repeats) + suffix;

        Fuzz.OnSmallStack(() =>
        {
            var tree = new JsonTreeAdapter().Wrap(Document.DeepClone());
            _ = Lang.Parse(Path(allowed)).Find(tree).ToList();
            foreach (var repeats in new[] { allowed + 1, 1_000, 100_000 })
            {
                FluentActions.Invoking(() => Lang.Parse(Path(repeats)))
                    .Should().Throw<FormatException>().WithMessage("*nests*more than 12 deep*");
            }
        });
    }

    [Fact]
    public void Unclosed_nesting_fails_fast()
    {
        // JsonPath.Net tries several parsers at each '(' and re-parses the rest in each.
        foreach (var open in new[] { "(", "[", "[?(", "[?!(", "[?@[" })
        {
            for (var depth = 1; depth <= 12; depth++)
            {
                var input = "$" + string.Concat(Enumerable.Repeat(open, depth / open.Length + 1))[..depth];
                try
                {
                    Lang.Parse(input);
                }
                catch (FormatException)
                {
                }
            }
        }
    }

    [Theory]
    [InlineData("$..a..b", true)]
    [InlineData("$..a..b..c", false)]
    [InlineData("$..[?@..x]", true)]
    [InlineData("$..[?@..x..y]", false)]
    [InlineData("$[0,1,2,3][0,1,2,3]", true)]
    [InlineData("$[0,1][0,1][0,1][0,1][0,1]", false)]
    [InlineData("$[?@[0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16]]", false)]
    [InlineData("$[?match(@.a, 'x') && search(@.b, 'y')]", true)]
    [InlineData("$['a,b,c']['d,e']", true)]
    public void Descendant_segments_and_selector_fan_out_are_bounded(string path, bool accepted)
    {
        Action act = () => Lang.Parse(path);
        if (accepted)
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<FormatException>();
        }
    }

    [Fact]
    public void Logical_operators_and_segments_are_bounded()
    {
        string Chain(string op, int n) => "$[?@.a" + string.Concat(Enumerable.Repeat(op + "@.a", n)) + "]";

        Lang.Parse(Chain(" && ", 64));
        Lang.Parse(Chain(" || ", 64));
        FluentActions.Invoking(() => Lang.Parse(Chain(" && ", 65))).Should().Throw<FormatException>().WithMessage("*logical operators*");
        FluentActions.Invoking(() => Lang.Parse("$[?" + new string('!', 100_000) + "@.a]")).Should().Throw<FormatException>();

        Lang.Parse("$" + string.Concat(Enumerable.Repeat(".a", 100)));
        FluentActions.Invoking(() => Lang.Parse("$" + string.Concat(Enumerable.Repeat(".a", 200_000)))).Should().Throw<FormatException>().WithMessage("*segments*");
    }

    [Theory]
    [InlineData("$[?match(@.s, '(a+)+')]")]
    [InlineData("$[?search(@.s, '(a|a)*b')]")]
    [InlineData("$[?match(@.s, @.p)]")]
    [InlineData("$[?search(@.s, '(a*)*(a*)*(a*)*c')]")]
    public void Match_and_search_run_in_linear_time(string path)
    {
        // Before: Regex.IsMatch with backtracking and no timeout. 5000 a's then '!' against
        // ^(a+)+$ is 2^5000 steps; the linear engine answers at once (and no time is measured:
        // a regression hangs this test rather than slowing it).
        var doc = new JsonObject { ["x"] = new JsonObject { ["s"] = new string('a', 5_000) + "!", ["p"] = "(a+)+" } };
        var tree = new JsonTreeAdapter().Wrap(doc);

        Lang.Parse(path).Find(tree).Should().BeEmpty();
    }

    [Theory]
    [InlineData("$[?match(@.s, '(')]")]
    [InlineData("$[?search(@.s, '[z-a]')]")]
    [InlineData("$[?match(@.s, '(a)\\\\1')]")]
    [InlineData("$[?search(@.s, @.p)]")]
    public void An_invalid_pattern_is_false_not_an_exception(string path)
    {
        // Before: RegexParseException, wrapped in TargetInvocationException, out of Find and
        // Matches (and so out of a cascade); the pattern can come from the document.
        var doc = new JsonObject { ["x"] = new JsonObject { ["s"] = "aa", ["p"] = "a{2,1}" } };
        var tree = new JsonTreeAdapter().Wrap(doc);
        var selector = Lang.Parse(path);

        selector.Find(tree).Should().BeEmpty();
        All(tree).Where(n => selector.Matches(n, out _)).Should().BeEmpty();
    }

    [Fact]
    public void Match_and_search_keep_their_rfc_meaning()
    {
        var doc = JsonNode.Parse("""[{"s":"ab"},{"s":"cd"},{"s":"ab\n"},{"s":"xaby"},{"s":"😀"}]""")!;
        var tree = new JsonTreeAdapter().Wrap(doc);
        int[] Hits(string path) => Lang.Parse(path).Find(tree).Select(m => doc.AsArray().IndexOf((JsonNode)m.Node.Underlying!)).ToArray();

        Hits("$[?match(@.s, 'ab|cd')]").Should().Equal(0, 1);
        Hits("$[?search(@.s, 'ab')]").Should().Equal(0, 2, 3);
        Hits("$[?match(@.s, '.')]").Should().Equal(4);
        Hits("$[?match(@.s, '\\\\p{Lu}')]").Should().BeEmpty();
    }

    [Fact]
    public void A_document_deeper_than_256_levels_matches_nothing_without_overflowing()
    {
        // Built bottom-up: System.Text.Json's JsonNode.Options walks the parent chain
        // recursively, so attaching to an already-deep node would overflow in the
        // test's own setup, not in Strata.
        static (JsonObject Root, JsonObject Leaf) Chain(int depth)
        {
            var leaf = new JsonObject { ["x"] = 1 };
            var root = leaf;
            for (var i = 1; i < depth; i++)
            {
                root = new JsonObject { ["c"] = root };
            }

            return (root, leaf);
        }

        Fuzz.OnSmallStack(() =>
        {
            var selector = Lang.Parse("$..x");

            var (shallow, _) = Chain(200);
            selector.Find(new JsonTreeAdapter().Wrap(shallow)).Should().ContainSingle();

            foreach (var depth in new[] { 300, 100_000 })
            {
                var (deep, _) = Chain(depth);
                var tree = new JsonTreeAdapter().Wrap(deep);
                selector.Find(tree).Should().BeEmpty();
                selector.Matches(tree, out _).Should().BeFalse();
                using (TreeQueryScope.Begin())
                {
                    selector.Matches(tree, out _).Should().BeFalse();
                }
            }
        });
    }

    private static List<ITreeNode> All(ITreeNode root)
    {
        var all = new List<ITreeNode>();
        var pending = new Stack<ITreeNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            all.Add(node);
            foreach (var child in node.Children)
            {
                pending.Push(child);
            }
        }

        return all;
    }
}
