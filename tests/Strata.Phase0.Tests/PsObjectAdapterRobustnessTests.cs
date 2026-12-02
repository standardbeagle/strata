namespace Strata.Phase0.Tests;

using System.Management.Automation;
using Strata.Adapters.PSObject;

/// <summary>PSObject adapter behaviour found wrong by the 2026-11 evaluation.</summary>
public sealed class PsObjectAdapterRobustnessTests
{
    private static PSObject Obj(object o) => PSObject.AsPSObject(o);

    [Fact]
    public void Class_property_holding_a_powershell_array_supplies_each_element()
    {
        // @('busy','x') reaches the adapter as object[], not IEnumerable<string>.
        var adapter = new PsObjectTreeAdapter(classes: PsObjectTreeAdapter.ClassesFromProperty("class"));
        var ps = new PSObject();
        ps.Properties.Add(new PSNoteProperty("class", new object[] { "busy", Obj("x") }));

        adapter.Wrap(ps).Classes.Should().BeEquivalentTo(new[] { "busy", "x" });
    }

    [Fact]
    public void Class_property_string_splits_on_any_whitespace()
    {
        var adapter = new PsObjectTreeAdapter(classes: PsObjectTreeAdapter.ClassesFromProperty("class"));
        var ps = new PSObject();
        ps.Properties.Add(new PSNoteProperty("class", "a\tb\n c"));

        adapter.Wrap(ps).Classes.Should().BeEquivalentTo(new[] { "a", "b", "c" });
    }

    [Fact]
    public void Generic_type_kind_is_the_bare_type_name()
    {
        var node = (IKindHierarchy)new PsObjectTreeAdapter().Wrap(Obj(new List<string> { "a" }));

        ((ITreeNode)node).Kind.Should().Be("List");
        node.KindHierarchy.Should().Contain("List").And.NotContain(k => k.Contains(']') || k.Contains(','));
    }

    [Fact]
    public void Id_getter_that_throws_gives_a_node_with_no_id()
    {
        var ps = new PSObject();
        ps.Properties.Add(new PSScriptProperty("Id", ScriptBlock.Create("throw 'boom'")));
        ps.Properties.Add(new PSNoteProperty("Other", 1));

        new PsObjectTreeAdapter().Wrap(ps).Id.Should().BeNull();
    }

    [Fact]
    public void Same_object_twice_under_one_parent_gives_two_nodes_with_the_right_positions()
    {
        var shared = Obj(new { Name = "dup" });
        var other = Obj(new { Name = "other" });
        var root = new PSObject();
        var kids = new[] { shared, other, shared };

        var adapter = new PsObjectTreeAdapter(childAccessor: p => ReferenceEquals(p, root) ? kids : Array.Empty<PSObject>());
        var rootNode = adapter.Wrap(root);
        var children = rootNode.Children.ToList();

        children.Should().HaveCount(3);
        children[0].Should().NotBeSameAs(children[2]);
        children.Should().AllSatisfy(c => c.Parent.Should().BeSameAs(rootNode));

        var css = new Strata.Css.CssSelectorLanguage();
        css.Parse(":last-child").Matches(children[2], out _).Should().BeTrue();
        css.Parse(":last-child").Matches(children[0], out _).Should().BeFalse();
        css.Parse(":first-child").Matches(children[0], out _).Should().BeTrue();

        // Identity is stable across enumerations.
        rootNode.Children.ToList()[2].Should().BeSameAs(children[2]);
    }
}
