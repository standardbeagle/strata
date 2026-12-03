using System.Collections;
using System.Text.Json.Nodes;
using FluentAssertions;
using Strata.Core.Tests.TestFixtures;
using Strata.Dsl;
using Xunit;

namespace Strata.Dsl.Tests;

/// <summary>Store values and bindings that would recurse without end or overflow the stack.</summary>
public sealed class HostileInputTests
{
    [Fact]
    public void A_value_that_contains_itself_is_an_ArgumentException_not_a_stack_overflow()
    {
        // Before: ToNode recursed into the hashtable forever and took the process down.
        var store = StrataStore.FromJson("""{"a":1}""");
        var table = new Hashtable { ["x"] = 1 };
        table["self"] = table;
        var list = new ArrayList { 1 };
        list.Add(new Hashtable { ["back"] = list });

        Fuzz.OnSmallStack(() =>
        {
            FluentActions.Invoking(() => store.Set("$.t", table)).Should().Throw<ArgumentException>().WithMessage("*contains itself*");
            FluentActions.Invoking(() => store.Append("$.h", list)).Should().Throw<ArgumentException>().WithMessage("*contains itself*");
        });

        store.State.ToJsonString().Should().Be("""{"a":1}""", "a rejected value changes nothing");
    }

    [Fact]
    public void A_value_may_share_an_object_that_is_not_a_cycle()
    {
        var shared = new Hashtable { ["v"] = 1 };
        var store = StrataStore.FromJson("{}");

        store.Set("$.pair", new object[] { shared, shared });

        store.State["pair"]!.ToJsonString().Should().Be("""[{"v":1},{"v":1}]""");
    }

    [Fact]
    public void A_value_nested_past_MaxValueDepth_is_an_ArgumentException()
    {
        object Nest(int depth)
        {
            object value = 1;
            for (var i = 0; i < depth; i++)
            {
                value = new object[] { value };
            }

            return value;
        }

        var store = StrataStore.FromJson("{}");
        store.Set("$.ok", Nest(StrataStore.MaxValueDepth));
        Fuzz.OnSmallStack(() => FluentActions.Invoking(() => store.Set("$.deep", Nest(100_000)))
            .Should().Throw<ArgumentException>().WithMessage("*more than 64 deep*"));
    }

    [Fact]
    public void A_store_path_with_too_many_segments_is_an_ArgumentException_not_a_stack_overflow()
    {
        // Before: Set built one object per segment top-down, and System.Text.Json's
        // recursive parent walk overflowed the stack on a long enough path.
        var store = StrataStore.FromJson("{}");
        var longPath = "$." + string.Join('.', Enumerable.Repeat("a", 100_000));

        Fuzz.OnSmallStack(() =>
        {
            FluentActions.Invoking(() => store.Set(longPath, 1))
                .Should().Throw<ArgumentException>().WithMessage("*more than 64 segments*");
            FluentActions.Invoking(() => store.Append(longPath, 1))
                .Should().Throw<ArgumentException>();
        });
        store.State.Should().BeEmpty();

        // The deepest store the limits allow (path plus value) still binds as text.
        var deepest = "$." + string.Join('.', Enumerable.Repeat("a", StrataStore.MaxValueDepth));
        object value = 1;
        for (var i = 0; i < StrataStore.MaxValueDepth; i++)
        {
            value = new object[] { value };
        }

        store.Set(deepest, value);
        var text = new StrataElement("Text", attributes: new Dictionary<string, object?> { ["bind-text"] = "$.a" });
        FluentActions.Invoking(() => StrataBinder.Apply(text, store.State)).Should().NotThrow();
        text.TryGetAttribute("text", out var bound).Should().BeTrue();
        bound.Should().BeOfType<string>().Which.Should().StartWith("{\"a\":");
    }

    [Fact]
    public void Binding_a_very_deep_element_tree_does_not_overflow()
    {
        // Before: StrataBinder recursed once per element level.
        var root = new StrataElement("Stack");
        var cursor = root;
        for (var i = 0; i < 100_000; i++)
        {
            var next = new StrataElement("Stack");
            cursor.Add(next);
            cursor = next;
        }

        var leaf = new StrataElement("Text", attributes: new Dictionary<string, object?> { ["bind-text"] = "$.host" });
        cursor.Add(leaf);

        Fuzz.OnSmallStack(() => StrataBinder.Apply(root, (JsonObject)JsonNode.Parse("""{"host":"h"}""")!));
        leaf.TryGetAttribute("text", out var text).Should().BeTrue();
        text.Should().Be("h");
    }

    [Theory]
    [InlineData("$..a..b..c")]
    [InlineData("$[?((((((((((((((@.a))))))))))))))]")]
    [InlineData("$[?(")]
    public void A_binding_path_past_the_limits_is_a_FormatException(string path)
    {
        var text = new StrataElement("Text", attributes: new Dictionary<string, object?> { ["bind-text"] = path });

        FluentActions.Invoking(() => StrataBinder.Apply(text, new JsonObject()))
            .Should().Throw<FormatException>();
    }

    [Fact]
    public void A_binding_with_an_invalid_pattern_binds_nothing_instead_of_throwing()
    {
        var text = new StrataElement("Text", attributes: new Dictionary<string, object?> { ["bind-text"] = "$.list[?match(@, '(')]" });

        StrataBinder.Apply(text, (JsonObject)JsonNode.Parse("""{"list":["a"]}""")!);

        text.TryGetAttribute("text", out _).Should().BeFalse();
    }
}
