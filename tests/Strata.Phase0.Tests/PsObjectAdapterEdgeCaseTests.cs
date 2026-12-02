namespace Strata.Phase0.Tests;

using System.Collections;
using System.Collections.Specialized;
using System.Management.Automation;
using Strata.Adapters.PSObject;
using Strata.Css;

/// <summary>
/// PSObject shapes PowerShell users actually pipe: hashtables, ordered dictionaries, CIM
/// instances, property getters that throw, and object graphs with cycles.
/// </summary>
public sealed class PsObjectAdapterEdgeCaseTests
{
    private static readonly CssSelectorLanguage Css = new();

    private static bool Matches(string selector, ITreeNode node) => Css.Parse(selector).Matches(node, out _);

    [Fact]
    public void Hashtable_keys_are_attributes_and_supply_the_id()
    {
        // @{ Name = 'chrome'; Cpu = 71 } — PSObject.Properties does not list a dictionary's keys.
        var table = new Hashtable(StringComparer.OrdinalIgnoreCase) { ["Name"] = "chrome", ["Cpu"] = 71 };
        var node = new PsObjectTreeAdapter().Wrap(PSObject.AsPSObject(table));

        node.TryGetAttribute("Cpu", out var cpu).Should().BeTrue();
        cpu.Should().Be(71);
        node.TryGetAttribute("cpu", out _).Should().BeTrue("a PowerShell hashtable's keys are case-insensitive");
        node.Id.Should().Be("chrome");
        Matches("[Cpu > 50]", node).Should().BeTrue();
        Matches("#chrome", node).Should().BeTrue();
    }

    [Fact]
    public void Ordered_dictionary_keys_are_attributes()
    {
        // [ordered]@{ Name = 'vim'; Status = 'running' }
        var ordered = new OrderedDictionary(StringComparer.OrdinalIgnoreCase) { ["Name"] = "vim", ["Status"] = "running" };
        var node = new PsObjectTreeAdapter().Wrap(PSObject.AsPSObject(ordered));

        Matches("[Status=running]", node).Should().BeTrue();
        node.Id.Should().Be("vim");
    }

    [Fact]
    public void A_dictionary_key_wins_over_the_dictionary_type_s_own_property()
    {
        // In PowerShell, $h.Count on @{ Count = 'x' } is 'x': the key shadows the property.
        var table = new Hashtable { ["Count"] = "x" };
        var node = new PsObjectTreeAdapter().Wrap(PSObject.AsPSObject(table));

        node.TryGetAttribute("Count", out var value).Should().BeTrue();
        value.Should().Be("x");
    }

    [Fact]
    public void A_dictionary_s_own_properties_are_still_attributes()
    {
        var table = new Hashtable { ["a"] = 1, ["b"] = 2 };
        var node = new PsObjectTreeAdapter().Wrap(PSObject.AsPSObject(table));

        node.TryGetAttribute("Count", out var count).Should().BeTrue();
        count.Should().Be(2);
    }

    [Fact]
    public void Attribute_whose_getter_throws_is_absent_instead_of_failing_the_match()
    {
        var ps = new PSObject();
        ps.Properties.Add(new PSScriptProperty("Bad", ScriptBlock.Create("throw 'boom'")));
        ps.Properties.Add(new PSNoteProperty("Good", 1));
        var node = new PsObjectTreeAdapter().Wrap(ps);

        node.TryGetAttribute("Bad", out var value).Should().BeFalse();
        value.Should().BeNull();
        Matches("[Bad]", node).Should().BeFalse();
        Matches("[Good=1]", node).Should().BeTrue();
    }

    [Fact]
    public void Wrapping_reads_no_property_but_Id_and_Name()
    {
        // Properties are read when a selector asks for them, not when the node is made.
        var ps = new PSObject();
        ps.Properties.Add(new PSScriptProperty("Expensive", ScriptBlock.Create("throw 'read eagerly'")));
        ps.Properties.Add(new PSNoteProperty("Name", "n"));

        var act = () => new PsObjectTreeAdapter().Wrap(ps);

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("Microsoft.Management.Infrastructure.CimInstance#root/cimv2/Win32_Process", "Win32_Process")]
    [InlineData("Microsoft.Management.Infrastructure.CimInstance#ROOT/StandardCimv2/MSFT_NetAdapter", "MSFT_NetAdapter")]
    [InlineData("Microsoft.Management.Infrastructure.CimInstance", "CimInstance")]
    [InlineData("Deserialized.System.Diagnostics.Process", "Process")]
    [InlineData("Selected.System.Diagnostics.Process", "Process")]
    [InlineData("System.Collections.Generic.Dictionary`2[[System.String, System.Private.CoreLib],[System.Object, System.Private.CoreLib]]", "Dictionary")]
    public void Bare_type_name_is_a_css_element_name(string typeName, string expected)
    {
        PsObjectTreeAdapter.BareTypeName(typeName).Should().Be(expected);
    }

    [Fact]
    public void Cim_instance_kind_and_hierarchy_follow_the_cim_class_chain()
    {
        // Get-CimInstance Win32_Process: TypeNames carry the CIM class chain after '#'.
        var ps = new PSObject();
        ps.TypeNames.Clear();
        ps.TypeNames.Add("Microsoft.Management.Infrastructure.CimInstance#root/cimv2/Win32_Process");
        ps.TypeNames.Add("Microsoft.Management.Infrastructure.CimInstance#root/cimv2/CIM_Process");
        ps.TypeNames.Add("Microsoft.Management.Infrastructure.CimInstance#ROOT/cimv2/CIM_LogicalElement");
        ps.TypeNames.Add("Microsoft.Management.Infrastructure.CimInstance");
        ps.TypeNames.Add("System.Object");

        var node = new PsObjectTreeAdapter().Wrap(ps);

        node.Kind.Should().Be("Win32_Process");
        ((IKindHierarchy)node).KindHierarchy.Should().Equal("Win32_Process", "CIM_Process", "CIM_LogicalElement", "CimInstance", "Object");
        Matches("CIM_Process", node).Should().BeTrue();
    }

    [Fact]
    public void A_cycle_in_the_object_graph_ends_at_the_repeated_object()
    {
        // $a.Child = $b; $b.Child = $a — a child accessor that follows a property loops forever
        // unless the adapter stops at an object already on the path from the root.
        var a = new PSObject();
        var b = new PSObject();
        a.Properties.Add(new PSNoteProperty("Child", b));
        b.Properties.Add(new PSNoteProperty("Child", a));
        var adapter = new PsObjectTreeAdapter(childAccessor: p => p.Properties["Child"]?.Value is PSObject c ? new[] { c } : Array.Empty<PSObject>());

        var root = adapter.Wrap(a);

        CountNodes(root, limit: 100).Should().Be(2, "a → b, and b's child a is already on the path");
    }

    [Fact]
    public void An_object_that_lists_itself_as_a_child_has_no_such_child()
    {
        var self = new PSObject();
        var adapter = new PsObjectTreeAdapter(childAccessor: p => new[] { p });

        adapter.Wrap(self).Children.Should().BeEmpty();
    }

    [Fact]
    public void A_shared_object_that_is_not_an_ancestor_is_still_a_child()
    {
        // A DAG is not a cycle: the same object under two siblings appears under both.
        var shared = new PSObject();
        var left = new PSObject();
        var right = new PSObject();
        var root = new PSObject();
        var kids = new Dictionary<PSObject, PSObject[]>(ReferenceEqualityComparer.Instance)
        {
            [root] = new[] { left, right },
            [left] = new[] { shared },
            [right] = new[] { shared },
        };
        var adapter = new PsObjectTreeAdapter(childAccessor: p => kids.TryGetValue(p, out var k) ? k : Array.Empty<PSObject>());

        CountNodes(adapter.Wrap(root), limit: 100).Should().Be(5);
    }

    [Fact]
    public void Children_are_enumerated_lazily()
    {
        // A huge (here: endless) collection is read only as far as the consumer asks.
        static IEnumerable<PSObject> Endless()
        {
            while (true)
            {
                yield return new PSObject();
            }
        }

        var adapter = new PsObjectTreeAdapter(childAccessor: _ => Endless());

        adapter.Wrap(new PSObject()).Children.Take(3).Should().HaveCount(3);
    }

    private static int CountNodes(ITreeNode root, int limit)
    {
        var count = 0;
        var stack = new Stack<ITreeNode>();
        stack.Push(root);
        while (stack.Count > 0 && count < limit)
        {
            var node = stack.Pop();
            count++;
            foreach (var child in node.Children)
            {
                stack.Push(child);
            }
        }

        return count;
    }
}
