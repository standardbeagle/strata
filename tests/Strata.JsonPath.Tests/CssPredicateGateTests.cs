using Strata.Css;

namespace Strata.JsonPath.Tests;

/// <summary>
/// <see cref="CssSelectorLanguage.Parse"/> promises that nothing that parses fails later at match
/// time. An <c>[expr]</c> predicate parsed while <see cref="CssPredicates"/> is off used to parse
/// and then throw on the first <c>Matches</c>; typos such as <c>[u==o]</c> or <c>[t&gt;=en]</c>
/// read as <c>[expr]</c>, so they hit it too (found by mutation fuzzing).
/// </summary>
/// <remarks>
/// <see cref="CssPredicates.Enable"/> is process-wide and cannot be undone, and the CSS test
/// assembly enables it, so this lives in an assembly that never does.
/// </remarks>
public class CssPredicateGateTests
{
    [Theory]
    [InlineData("b[u==o]", 1)]
    [InlineData("a > b[t>=en]", 5)]
    [InlineData("a:not([x and y])", 6)]
    public void Expr_predicate_without_enable_is_rejected_at_parse_time(string selector, int position)
    {
        CssPredicates.IsEnabled.Should().BeFalse("this assembly must never enable [expr] predicates");
        var act = () => new CssSelectorLanguage().Parse(selector);
        act.Should().Throw<CssParseException>()
            .Where(e => e.Position == position && e.Reason.Contains("CssPredicates.Enable()"));
    }

    [Fact]
    public void Native_numeric_comparison_still_parses_without_enable()
    {
        CssPredicates.IsEnabled.Should().BeFalse();
        new CssSelectorLanguage().Parse("Row[CPU > 50]").Should().NotBeNull();
    }
}
