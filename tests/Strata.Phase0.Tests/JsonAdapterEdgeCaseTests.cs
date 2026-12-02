namespace Strata.Phase0.Tests;

using System.Text.Json.Nodes;
using Strata.Adapters.JsonNode;
using Strata.Css;

/// <summary>
/// JsonNode shapes: arrays vs objects, nulls, numbers vs strings in attribute comparisons,
/// keys that are not CSS identifiers, and wrapper identity.
/// </summary>
public sealed class JsonAdapterEdgeCaseTests
{
    private static readonly CssSelectorLanguage Css = new();

    private static bool Matches(string selector, ITreeNode node) => Css.Parse(selector).Matches(node, out _);

    private static ITreeNode Object(string json) => new JsonTreeAdapter().Wrap(JsonNode.Parse(json)!);

    [Fact]
    public void Arrays_objects_and_values_have_distinct_kinds()
    {
        var root = new JsonTreeAdapter().Wrap(JsonNode.Parse("""[{"a":1},[2],"s",3,true]""")!);
        var kids = root.Children.ToList();

        root.Kind.Should().Be("array");
        kids.Select(k => k.Kind).Should().Equal("object", "array", "value", "value", "value");
        Matches("array > array", kids[1]).Should().BeTrue();
        Matches("array > object", kids[0]).Should().BeTrue();
    }

    [Fact]
    public void A_null_member_is_an_attribute_without_a_value_and_not_a_child()
    {
        var node = Object("""{"x":null,"y":1}""");

        node.TryGetAttribute("x", out var x).Should().BeTrue();
        x.Should().BeNull();
        Matches("[x]", node).Should().BeTrue();
        Matches("[x=null]", node).Should().BeFalse("a JSON null has no text to compare");
        node.Children.Should().ContainSingle();
    }

    [Fact]
    public void A_null_array_element_is_skipped()
    {
        new JsonTreeAdapter().Wrap(JsonNode.Parse("[null,1,null]")!).Children.Should().ContainSingle();
    }

    [Theory]
    [InlineData("""{"cpu":71}""", "[cpu=71]", true)]
    [InlineData("""{"cpu":71}""", "[cpu=\"71\"]", true)]
    [InlineData("""{"cpu":71}""", "[cpu=71.0]", true)]
    [InlineData("""{"cpu":71.0}""", "[cpu=71]", true)]
    [InlineData("""{"cpu":"71"}""", "[cpu=71]", true)]
    [InlineData("""{"cpu":"71"}""", "[cpu > 50]", true)]
    [InlineData("""{"cpu":71}""", "[cpu > 50]", true)]
    [InlineData("""{"cpu":1.5}""", "[cpu=1.5]", true)]
    [InlineData("""{"cpu":1e3}""", "[cpu >= 1000]", true)]
    [InlineData("""{"cpu":12345678901234567890}""", "[cpu > 1]", true)]
    [InlineData("""{"cpu":"n/a"}""", "[cpu > 1]", false)]
    [InlineData("""{"cpu":71}""", "[cpu^=\"7\"]", true)]
    [InlineData("""{"ok":true}""", "[ok=true]", true)]
    [InlineData("""{"ok":false}""", "[ok=false]", true)]
    [InlineData("""{"ok":true}""", "[ok=True]", true)]
    [InlineData("""{"ok":true}""", "[ok=false]", false)]
    public void Numbers_and_strings_compare_as_written(string json, string selector, bool expected)
    {
        Matches(selector, Object(json)).Should().Be(expected);
    }

    [Theory]
    [InlineData("""{"first name":"Ada"}""", """[first\ name="Ada"]""")]
    [InlineData("""{"a.b":1}""", """[a\.b="1"]""")]
    [InlineData("""{"a.b":1}""", """[a\.b]""")]
    [InlineData("""{"2fa":true}""", """[\32 fa]""")]
    [InlineData("""{"x-y":"z"}""", """[x-y=z]""")]
    public void Keys_that_are_not_identifiers_are_reachable_through_css_escapes(string json, string selector)
    {
        Matches(selector, Object(json)).Should().BeTrue();
    }

    [Fact]
    public void Type_and_id_come_from_the_reserved_members()
    {
        var node = Object("""{"$type":"Process","$id":"p1","Name":"x"}""");

        node.Kind.Should().Be("Process");
        node.Id.Should().Be("p1");
        node.Children.Should().ContainSingle("$type and $id are metadata, Name is a child");
    }

    [Fact]
    public void A_node_wrapped_on_its_own_first_still_gets_its_parent_when_reached_from_the_root()
    {
        // Wrapping order must not decide the tree's shape: Wrap(child) first used to cache a
        // parentless wrapper that the root's enumeration then handed out.
        var doc = JsonNode.Parse("""{"a":{"b":1}}""")!;
        var adapter = new JsonTreeAdapter();

        var alone = adapter.Wrap(doc["a"]!);
        var root = adapter.Wrap(doc);
        var child = root.Children.Single();

        alone.Parent.Should().BeNull("a wrapped node is the root of its own tree");
        child.Parent.Should().BeSameAs(root);
        ((JsonTreeNode)child).NameInParent.Should().Be("a");
        Matches("object > object", child).Should().BeTrue();
    }

    [Fact]
    public void Child_wrappers_are_stable_across_enumerations()
    {
        var root = new JsonTreeAdapter().Wrap(JsonNode.Parse("""[{"a":1},{"b":2}]""")!);

        root.Children.ToList().Should().Equal(root.Children.ToList(), (x, y) => ReferenceEquals(x, y));
    }

    [Fact]
    public void A_node_moved_to_another_parent_reports_its_new_parent()
    {
        var doc = JsonNode.Parse("""{"from":{"x":{"v":1}},"to":{}}""")!.AsObject();
        var adapter = new JsonTreeAdapter();
        var root = adapter.Wrap(doc);
        _ = Descendants(root).ToList();

        var x = doc["from"]!.AsObject()["x"]!;
        doc["from"]!.AsObject().Remove("x");
        doc["to"]!.AsObject()["x"] = x;

        var to = root.Children.Single(c => ((JsonTreeNode)c).NameInParent == "to");
        var moved = to.Children.Single();
        moved.Parent.Should().BeSameAs(to);
    }

    private static IEnumerable<ITreeNode> Descendants(ITreeNode node)
    {
        foreach (var child in node.Children)
        {
            yield return child;
            foreach (var d in Descendants(child))
            {
                yield return d;
            }
        }
    }
}
