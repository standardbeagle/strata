namespace Strata.Phase0.Tests;

using System.Management.Automation;
using System.Text.Json.Nodes;
using Strata.Adapters.JsonNode;
using Strata.Adapters.PSObject;
using Strata.Core;
using Strata.Core.Properties;
using Strata.Core.Tests.TestFixtures;
using Strata.Css;

/// <summary>
/// Adapters over data from anywhere: cyclic and very deep object graphs, and very deep JSON,
/// wrapped, cascaded and queried on a thread with a 1 MiB stack.
/// </summary>
public sealed class AdapterHostileInputTests
{
    private static readonly CssSelectorLanguage Css = new();

    private static int Count(ITreeNode root)
    {
        var count = 0;
        var pending = new Stack<ITreeNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            count++;
            foreach (var child in node.Children)
            {
                pending.Push(child);
            }
        }

        return count;
    }

    private static PsObjectTreeAdapter FollowingNext()
        => new(childAccessor: p => p.Properties["Next"]?.Value is PSObject next ? new[] { next } : Array.Empty<PSObject>());

    private static PSObject LinkedList(int length, bool ring)
    {
        var head = new PSObject();
        var cursor = head;
        for (var i = 1; i < length; i++)
        {
            var next = new PSObject();
            cursor.Properties.Add(new PSNoteProperty("Next", next));
            cursor = next;
        }

        if (ring)
        {
            cursor.Properties.Add(new PSNoteProperty("Next", head));
        }

        return head;
    }

    private static (IPropertyRegistry Props, IStylesheet Sheet) Sheet(string css)
    {
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", "black", inherits: true));
        var parsed = new CssStylesheetParser(Css, props).Parse(css);
        parsed.Diagnostics.Should().BeEmpty();
        return (props, parsed.Stylesheet);
    }

    [Theory]
    [InlineData(5_000, false, 1_001)]
    [InlineData(5_000, true, 1_001)]
    [InlineData(300, true, 300)]
    public void A_long_or_cyclic_object_chain_wraps_as_a_bounded_tree(int length, bool ring, int expected)
    {
        // Before: a chain went as deep as the graph, and the cycle check walked to the root for
        // every child (O(depth²)). A ring ends where it closes; any chain ends at MaxDepth.
        var adapter = FollowingNext();
        var root = adapter.Wrap(LinkedList(length, ring));

        Count(root).Should().Be(expected);
        PsObjectTreeAdapter.MaxDepth.Should().Be(1_000);

        Fuzz.OnSmallStack(() =>
        {
            var (props, sheet) = Sheet("* * { color: red } *:has(> :empty) { color: blue }");
            var result = new Cascade(props).Compute(root, sheet);
            result.GetComputed<StringValue>(root, "color").Text.Should().NotBeNull();
            Css.Parse(":empty").Find(root).Should().ContainSingle();
        });
    }

    [Fact]
    public void A_hashtable_that_contains_itself_wraps_as_a_finite_tree()
    {
        var table = new System.Collections.Hashtable();
        table["self"] = table;
        table["list"] = new object[] { table, 1, "x" };
        var adapter = new PsObjectTreeAdapter(childAccessor: p => p.BaseObject switch
        {
            System.Collections.IDictionary d => d.Values.Cast<object>().Select(PSObject.AsPSObject).ToArray(),
            object[] a => a.Select(PSObject.AsPSObject).ToArray(),
            _ => Array.Empty<PSObject>(),
        });

        // root → self (cut: the table is on the path) and list → table (cut), 1, "x".
        Count(adapter.Wrap(PSObject.AsPSObject(table))).Should().Be(4);
    }

    [Fact]
    public void Very_deep_json_cascades_and_queries_without_overflowing()
    {
        const int depth = 50_000;
        // Built bottom-up: JsonNode.Options walks the parent chain recursively, so
        // attaching under an already-deep node would overflow in setup.
        var root = new JsonObject { ["leaf"] = 1 };
        for (var i = 0; i < depth; i++)
        {
            root = new JsonObject { ["c"] = root };
        }

        var tree = new JsonTreeAdapter().Wrap(root);

        Fuzz.OnSmallStack(() =>
        {
            var (props, sheet) = Sheet("object object { color: red } object > value { color: blue } object:has(value) { color: green }");
            var result = new Cascade(props).Compute(tree, sheet);
            result.GetComputed<StringValue>(tree, "color").Text.Should().Be("green");
            Css.Parse("object > value").Find(tree).Should().ContainSingle();
            Css.Parse("object:has(> value)").Matches(tree, out _).Should().BeFalse();
        });
    }
}
