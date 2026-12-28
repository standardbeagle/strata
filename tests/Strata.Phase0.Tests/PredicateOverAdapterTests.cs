namespace Strata.Phase0.Tests;

using System.Management.Automation;
using System.Text.Json.Nodes;
using Strata.Adapters.JsonNode;
using Strata.Adapters.PSObject;
using Strata.Core;
using Strata.Css;

/// <summary>
/// <c>[expr]</c> predicates with <c>and</c>/<c>or</c> over the JSON and PowerShell adapters: names
/// are the node's attributes (JSON properties, PowerShell note/adapted properties and hashtable
/// keys), members of nested values read the same way, and numbers compare across int, long and
/// double.
/// </summary>
public sealed class PredicateOverAdapterTests
{
    static PredicateOverAdapterTests()
    {
        CssPredicates.Enable();
    }

    private static readonly CssSelectorLanguage Css = new();

    private static bool Matches(string selector, ITreeNode node) => Css.Parse(selector).Matches(node, out _);

    private static ITreeNode Json(string json) => new JsonTreeAdapter().Wrap(JsonNode.Parse(json)!);

    [Fact]
    public void Json_properties_are_visible_to_a_compound_predicate()
    {
        var node = Json("""{"$type":"Proc","cpu":71,"name":"chrome","big":5000000000,"ratio":0.5,"ok":true}""");

        Matches("Proc[cpu > 50 and name == \"chrome\"]", node).Should().BeTrue();
        Matches("Proc[cpu > 90 or name.StartsWith(\"chr\")]", node).Should().BeTrue();
        Matches("Proc[cpu > 90 or name == \"vim\"]", node).Should().BeFalse();
        Matches("[big > 4000000000 and big == 5000000000]", node).Should().BeTrue("a long compares with a long literal");
        Matches("[cpu == 71.0 and ratio < 1 and ratio == 0.5]", node).Should().BeTrue("int and double compare by value");
        Matches("[ok and not (cpu < 10)]", node).Should().BeTrue();
    }

    [Fact]
    public void A_compound_predicate_does_not_throw_out_of_the_cascade_on_json()
    {
        var root = new JsonTreeAdapter().Wrap(JsonNode.Parse("""{"items":[{"cpu":1},{"cpu":80,"name":"x"}]}""")!);
        var registry = new PropertyRegistry();
        registry.Register(new Strata.Core.Properties.StringPropertyDescriptor("tag", "none", inherits: false));
        var sheet = new CssStylesheetParser(Css, registry).Parse("object[cpu > 50 and name == \"x\"] { tag: hot; }");
        sheet.Diagnostics.Should().BeEmpty();

        var result = new Cascade(registry).Compute(root, sheet.Stylesheet);

        var items = root.Children.Single().Children.ToList();
        result.GetComputed<Strata.Core.Properties.StringValue>(items[0], "tag").Text.Should().Be("none");
        result.GetComputed<Strata.Core.Properties.StringValue>(items[1], "tag").Text.Should().Be("hot");
    }

    [Fact]
    public void Members_of_a_nested_json_object_are_read()
    {
        var node = Json("""{"owner":{"name":"ada","age":36,"tags":["a","b"]}}""");

        Matches("[owner.name == \"ada\" and owner.age >= 36]", node).Should().BeTrue();
        Matches("[owner.name == \"bob\" or owner.missing == 1]", node).Should().BeFalse();
    }

    [Fact]
    public void Psobject_note_properties_are_visible_to_a_compound_predicate()
    {
        var ps = new PSObject();
        ps.Properties.Add(new PSNoteProperty("Cpu", 71));
        ps.Properties.Add(new PSNoteProperty("Name", "chrome"));
        ps.Properties.Add(new PSNoteProperty("Big", 5000000000L));
        var node = new PsObjectTreeAdapter().Wrap(ps);

        Matches("[Cpu > 50 and Name == \"chrome\"]", node).Should().BeTrue();
        Matches("[Cpu > 90 or Name.StartsWith(\"chr\")]", node).Should().BeTrue();
        Matches("[Cpu > 90 or Name == \"vim\"]", node).Should().BeFalse();
        Matches("[Big > 4000000000 and Cpu == 71.0]", node).Should().BeTrue();
    }

    [Fact]
    public void Psobject_adapted_and_note_properties_of_a_dotnet_object_are_visible()
    {
        var ps = PSObject.AsPSObject(new Row("chrome", 75.5));
        ps.Properties.Add(new PSNoteProperty("Tier", "gold"));
        var node = new PsObjectTreeAdapter().Wrap(ps);

        Matches("[Cpu > 50 and Tier == \"gold\"]", node).Should().BeTrue();
        Matches("[Name == \"vim\" or Tier == \"lead\"]", node).Should().BeFalse();
    }

    [Fact]
    public void A_hashtable_and_a_nested_pscustomobject_are_read_by_key_and_property()
    {
        var owner = new PSObject();
        owner.Properties.Add(new PSNoteProperty("Name", "ada"));
        var table = new System.Collections.Hashtable(StringComparer.OrdinalIgnoreCase) { ["cpu"] = 71, ["owner"] = owner };
        var node = new PsObjectTreeAdapter().Wrap(PSObject.AsPSObject(table));

        Matches("[Cpu > 50 and Owner.Name == \"ada\"]", node).Should().BeTrue();
        Matches("[Cpu > 90 or Owner.Name == \"bob\"]", node).Should().BeFalse();
    }

    [Fact]
    public void A_wrapped_value_compares_as_the_value_it_wraps()
    {
        var ps = new PSObject();
        ps.Properties.Add(new PSNoteProperty("Cpu", PSObject.AsPSObject(71L)));
        ps.Properties.Add(new PSNoteProperty("Name", PSObject.AsPSObject("chrome")));
        var node = new PsObjectTreeAdapter().Wrap(ps);

        Matches("[Cpu == 71 and Name.StartsWith(\"chr\")]", node).Should().BeTrue();
    }

    private sealed record Row(string Name, double Cpu);
}
