using System.Text.Json.Nodes;
using Strata.Adapters.JsonNode;

namespace Strata.JsonPath.Tests;

/// <summary>
/// <see cref="JsonPathLimits"/>: the guard's bounds are the defaults and a caller can raise (or
/// lower) them per language instance.
/// </summary>
public class JsonPathLimitsTests
{
    [Fact]
    public void Defaults_are_the_documented_limits()
    {
        var limits = JsonPathLimits.Default;
        limits.MaxNesting.Should().Be(12);
        limits.MaxDescendantSegments.Should().Be(2);
        limits.MaxLogicalOperators.Should().Be(64);
        limits.MaxSegments.Should().Be(128);
        limits.MaxFanOut.Should().Be(16);
        new JsonPathSelectorLanguage().Limits.Should().BeSameAs(JsonPathLimits.Default);
    }

    [Fact]
    public void A_raised_descendant_limit_accepts_and_evaluates_a_deeper_search()
    {
        const string path = "$..a..b..c";
        var strict = () => new JsonPathSelectorLanguage().Parse(path);
        strict.Should().Throw<FormatException>().WithMessage("*more than 2 descendant segments*");

        var language = new JsonPathSelectorLanguage(new JsonPathLimits { MaxDescendantSegments = 3 });
        var selector = language.Parse(path);

        var root = new JsonTreeAdapter().Wrap(JsonNode.Parse("""{"x":{"a":{"y":{"b":{"c":{"hit":1}}}}}}""")!);
        selector.Find(root).Should().ContainSingle()
            .Which.Context.Captures["location"].Should().Be("$['x']['a']['y']['b']['c']");
    }

    [Theory]
    [InlineData("$[1,2,3][1,2,3]", "MaxFanOut", 9)]
    [InlineData("$.a.b.c.d", "MaxSegments", 4)]
    [InlineData("$[?@.a && @.b && @.c]", "MaxLogicalOperators", 2)]
    [InlineData("$[?@[?@[?@]]]", "MaxNesting", 3)]
    public void Each_limit_is_applied_as_configured(string path, string limit, int needed)
    {
        JsonPathLimits With(int value) => limit switch
        {
            "MaxFanOut" => new JsonPathLimits { MaxFanOut = value },
            "MaxSegments" => new JsonPathLimits { MaxSegments = value },
            "MaxLogicalOperators" => new JsonPathLimits { MaxLogicalOperators = value },
            _ => new JsonPathLimits { MaxNesting = value },
        };

        new JsonPathSelectorLanguage(With(needed)).Parse(path).Should().NotBeNull();
        var tooTight = () => new JsonPathSelectorLanguage(With(needed - 1)).Parse(path);
        tooTight.Should().Throw<FormatException>();
    }

    [Fact]
    public void Out_of_range_limits_are_rejected()
    {
        ((Action)(() => _ = new JsonPathLimits { MaxNesting = 0 })).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => _ = new JsonPathLimits { MaxNesting = JsonPathLimits.NestingCeiling + 1 })).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => _ = new JsonPathLimits { MaxDescendantSegments = -1 })).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => _ = new JsonPathLimits { MaxFanOut = 0 })).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => _ = new JsonPathSelectorLanguage(null!))).Should().Throw<ArgumentNullException>();
    }
}
