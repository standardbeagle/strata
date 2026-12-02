using System.Text.Json.Nodes;

namespace Strata.JsonPath.Tests;

/// <summary>
/// <see cref="JsonPathSelector.Find"/> mapped each result back to its tree node with a recursive
/// search from the root (O(nodes) per result, and a stack overflow on a deep tree), and
/// <see cref="JsonPathSelector.Matches"/> evaluated the whole path once per node asked. These
/// tests count work, never time.
/// </summary>
public class JsonPathScalingTests
{
    private static readonly JsonPathSelectorLanguage Lang = new();

    [Fact]
    public void Find_walks_the_tree_once_however_many_results_there_are()
    {
        var array = new JsonArray();
        for (var i = 0; i < 2000; i++)
        {
            array.Add(i);
        }

        var root = new CountingJsonNode(array, null);
        CountingJsonNode.ChildYields = 0;
        var found = Lang.Parse("$[*]").Find(root).ToList();

        found.Should().HaveCount(2000);
        found.Select(m => ((JsonNode)m.Node.Underlying!).GetValue<int>()).Should().Equal(Enumerable.Range(0, 2000));

        // One walk: each node is yielded by its parent once. Before: ~2,000,000 (a search from
        // the root for each of the 2000 results).
        CountingJsonNode.ChildYields.Should().BeLessThanOrEqualTo(2000);
    }

    [Theory]
    [InlineData("$..[?@.v > 2]")]
    [InlineData("$.a[*]")]
    [InlineData("$..v")]
    [InlineData("$")]
    public void Matches_inside_a_query_scope_agrees_with_find(string path)
    {
        var json = JsonNode.Parse("""{"a":[{"v":1},{"v":3,"w":{"v":5}},[{"v":4}]],"v":9}""")!;
        var root = new CountingJsonNode(json, null);
        var selector = Lang.Parse(path);
        var found = selector.Find(root).Select(m => m.Node).ToHashSet();

        var all = new List<ITreeNode>();
        var pending = new Stack<ITreeNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var n = pending.Pop();
            all.Add(n);
            foreach (var c in n.Children)
            {
                pending.Push(c);
            }
        }

        var plain = all.Where(n => selector.Matches(n, out _)).ToHashSet();
        HashSet<ITreeNode> scoped;
        using (TreeQueryScope.Begin())
        {
            scoped = all.Where(n => selector.Matches(n, out _)).ToHashSet();
        }

        found.Should().NotBeEmpty();
        plain.SetEquals(found).Should().BeTrue($"Matches found {plain.Count} nodes, Find {found.Count}");
        scoped.SetEquals(found).Should().BeTrue($"scoped Matches found {scoped.Count} nodes, Find {found.Count}");
    }

    [Fact]
    public void Matches_inside_a_scope_reports_the_same_location_capture()
    {
        var json = JsonNode.Parse("""{"users":[{"n":"a"},{"n":"b"}]}""")!;
        var root = new CountingJsonNode(json, null);
        var second = root.Children.Single().Children.ElementAt(1);
        var selector = Lang.Parse("$.users[*]");

        selector.Matches(second, out var plain).Should().BeTrue();
        MatchContext scoped;
        using (TreeQueryScope.Begin())
        {
            selector.Matches(second, out scoped).Should().BeTrue();
        }

        scoped.Captures["location"].Should().Be(plain.Captures["location"]).And.Be("$['users'][1]");
    }

    /// <summary>A JsonNode tree that counts how many children it hands out.</summary>
    private sealed class CountingJsonNode : ITreeNode
    {
        public static int ChildYields;
        private readonly JsonNode _node;
        private List<CountingJsonNode>? _children;

        public CountingJsonNode(JsonNode node, CountingJsonNode? parent)
        {
            _node = node;
            Parent = parent;
        }

        public string Kind => "json";

        public string? Id => null;

        public IReadOnlySet<string> Classes { get; } = new HashSet<string>();

        public IReadOnlySet<string> PseudoStates { get; } = new HashSet<string>();

        public ITreeNode? Parent { get; }

        public IEnumerable<ITreeNode> Children
        {
            get
            {
                _children ??= (_node switch
                {
                    JsonObject o => o.Select(p => p.Value),
                    JsonArray a => a.AsEnumerable(),
                    _ => Enumerable.Empty<JsonNode?>(),
                }).Where(v => v is not null).Select(v => new CountingJsonNode(v!, this)).ToList();

                foreach (var c in _children)
                {
                    ChildYields++;
                    yield return c;
                }
            }
        }

        public object? Underlying => _node;

        public bool TryGetAttribute(string name, out object? value)
        {
            value = null;
            return false;
        }
    }
}
