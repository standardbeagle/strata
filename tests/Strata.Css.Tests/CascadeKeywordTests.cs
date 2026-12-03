namespace Strata.Css.Tests;

using Strata.Core;
using Strata.Core.Tests.TestFixtures;
using StringPropertyDescriptor = Strata.Core.Tests.TestFixtures.StringPropertyDescriptor;
using StringValue = Strata.Core.Tests.TestFixtures.StringValue;

/// <summary>
/// The CSS-wide keywords <c>initial</c>, <c>inherit</c>, <c>unset</c> and <c>revert</c> (CSS Cascade 4
/// §7.3), parsed for every property and resolved by the cascade on read. <c>color</c> inherits
/// (initial <c>black</c>); <c>width</c> does not (initial <c>auto</c>).
/// </summary>
public sealed class CascadeKeywordTests
{
    private static PropertyRegistry Registry()
    {
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", "black", inherits: true));
        props.Register(new StringPropertyDescriptor("width", "auto", inherits: false));
        return props;
    }

    private static CssParseResult Parse(string css) => new CssStylesheetParser(new CssSelectorLanguage(), Registry()).Parse(css);

    /// <summary>a &gt; b &gt; c, styled by <paramref name="css"/>.</summary>
    private static (ICascadeResult Result, TestNode A, TestNode B, TestNode C) Styled(string css)
    {
        var a = new TestNode("a");
        var b = new TestNode("b");
        var c = new TestNode("c");
        a.Add(b);
        b.Add(c);
        var parsed = Parse(css);
        parsed.Diagnostics.Should().BeEmpty();
        return (new Cascade(Registry()).Compute(a, parsed.Stylesheet), a, b, c);
    }

    private static string Get(ICascadeResult result, ITreeNode node, string property)
        => result.GetComputed<StringValue>(node, property).Text;

    [Theory]
    [InlineData("initial", CascadeKeyword.Initial)]
    [InlineData("inherit", CascadeKeyword.Inherit)]
    [InlineData("unset", CascadeKeyword.Unset)]
    [InlineData("revert", CascadeKeyword.Revert)]
    [InlineData("  INHERIT ", CascadeKeyword.Inherit)]
    [InlineData("Unset", CascadeKeyword.Unset)]
    public void A_keyword_parses_for_any_property_without_reaching_its_descriptor(string text, CascadeKeyword keyword)
    {
        var parsed = Parse($"a {{ width: {text}; }}");

        parsed.Diagnostics.Should().BeEmpty();
        var value = parsed.Stylesheet.Rules[0].Declarations[0].Value;
        value.Should().BeOfType<CascadeKeywordValue>().Which.Keyword.Should().Be(keyword);
    }

    [Fact]
    public void Initial_on_an_inherited_property_stops_inheritance_and_its_descendants_inherit_the_initial_value()
    {
        var (r, a, b, c) = Styled("a { color: red; } b { color: initial; }");

        Get(r, a, "color").Should().Be("red");
        Get(r, b, "color").Should().Be("black");
        Get(r, c, "color").Should().Be("black", "c inherits b's computed value, which is the initial value");
    }

    [Fact]
    public void Inherit_on_a_non_inherited_property_takes_only_the_parents_value()
    {
        var (r, a, b, c) = Styled("a { width: 5; } b { width: inherit; }");

        Get(r, a, "width").Should().Be("5");
        Get(r, b, "width").Should().Be("5");
        Get(r, c, "width").Should().Be("auto", "width does not inherit on its own");
    }

    [Fact]
    public void Inherit_chains_through_ancestors_that_also_inherit()
    {
        var (r, _, b, c) = Styled("a { width: 5; } b, c { width: inherit; }");

        Get(r, b, "width").Should().Be("5");
        Get(r, c, "width").Should().Be("5");
    }

    [Fact]
    public void Inherit_takes_the_parents_computed_value_even_when_that_is_the_initial_value()
    {
        var (r, _, b, c) = Styled("a { width: 5; } b { width: 7; width: initial; } c { width: inherit; }");

        Get(r, b, "width").Should().Be("auto");
        Get(r, c, "width").Should().Be("auto");
    }

    [Theory]
    [InlineData("unset")]
    [InlineData("revert")]
    public void Unset_and_revert_inherit_an_inherited_property_and_reset_any_other(string keyword)
    {
        var (r, _, b, c) = Styled($"a {{ color: red; width: 5; }} b {{ color: blue; width: 9; }} b {{ color: {keyword}; width: {keyword}; }}");

        Get(r, b, "color").Should().Be("red");
        Get(r, b, "width").Should().Be("auto");
        Get(r, c, "color").Should().Be("red");
    }

    [Theory]
    [InlineData("inherit")]
    [InlineData("unset")]
    [InlineData("initial")]
    public void A_keyword_at_the_root_gives_the_initial_value(string keyword)
    {
        var (r, a, _, _) = Styled($"a {{ color: {keyword}; width: {keyword}; }}");

        Get(r, a, "color").Should().Be("black");
        Get(r, a, "width").Should().Be("auto");
    }

    [Fact]
    public void A_keyword_takes_part_in_the_cascade_like_any_value()
    {
        // The more specific rule wins over the keyword; !important wins over specificity.
        var (r, _, b, c) = Styled("a { color: red; } b { color: blue; } a > b { color: inherit; } c { color: green !important; } a c { color: unset; }");

        Get(r, b, "color").Should().Be("red", "a > b (0,0,2) beats b (0,0,1)");
        Get(r, c, "color").Should().Be("green", "!important beats the more specific unset");
    }

    [Fact]
    public void Origin_of_a_keyword_is_the_rule_that_declared_it()
    {
        var (r, _, b, _) = Styled("a { color: red; } b { color: inherit; }");

        var origin = r.GetOrigin(b, "color");
        origin.Kind.Should().Be(OriginKind.Declared);
        origin.Rule!.Declarations[0].Value.Should().BeSameAs(CascadeKeywordValue.Inherit);
    }

    [Fact]
    public void An_incremental_update_resolves_keywords_against_the_updated_ancestors()
    {
        var a = new TestNode("a");
        var b = new TestNode("b");
        a.Add(b);
        var sheet = Parse("b { width: inherit; } a.p { width: 7; }").Stylesheet;
        var engine = new Cascade(Registry());
        var prior = engine.Compute(a, sheet);
        Get(prior, b, "width").Should().Be("auto");

        var updated = engine.Update(prior, [a.SetClass("p", true)]);

        Get(updated, b, "width").Should().Be("7");
    }

    [Fact]
    public void A_keyword_for_an_unknown_property_is_still_an_unknown_property()
    {
        var parsed = Parse("a { colour: inherit; }");

        parsed.Diagnostics.Should().ContainSingle().Which.Message.Should().Be("Unknown property 'colour'");
    }

    [Fact]
    public void Revert_layer_is_not_a_keyword()
    {
        var value = Parse("a { width: revert-layer; }").Stylesheet.Rules[0].Declarations[0].Value;

        value.Should().Be(new StringValue("revert-layer"), "the descriptor parses it like any other text");
    }
}
