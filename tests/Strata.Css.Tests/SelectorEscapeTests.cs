namespace Strata.Css.Tests;

using Strata.Core.Tests.TestFixtures;

/// <summary>
/// CSS escapes in identifiers (CSS Syntax 3 §4.3.7): the way a selector names an attribute,
/// class, kind or id that is not a plain identifier — a JSON key with a space or a dot, a class
/// with a colon, a numeric id.
/// </summary>
public sealed class SelectorEscapeTests
{
    private static readonly CssSelectorLanguage Css = new();

    private static bool Match(string selector, ITreeNode node) => Css.Parse(selector).Matches(node, out _);

    private static TestNode WithAttr(string name, object? value)
        => new("Row", attributes: new Dictionary<string, object?> { [name] = value });

    [Theory]
    [InlineData("""[first\ name="Ada"]""", "first name")]
    [InlineData("""[a\.b]""", "a.b")]
    [InlineData("""[a\.b="Ada"]""", "a.b")]
    [InlineData("""[\32 fa]""", "2fa")]
    [InlineData("""[\31 23]""", "123")]
    [InlineData("""[a\]b]""", "a]b")]
    [InlineData("""[\66 oo="Ada"]""", "foo")]
    public void Escaped_attribute_names_are_decoded(string selector, string attribute)
    {
        Match(selector, WithAttr(attribute, "Ada")).Should().BeTrue();
    }

    [Fact]
    public void Escaped_unquoted_attribute_value_is_decoded()
    {
        Match("""[Name=a\ b]""", WithAttr("Name", "a b")).Should().BeTrue();
    }

    [Fact]
    public void Escaped_class_and_kind_are_decoded()
    {
        var node = new TestNode("My.Kind", classes: new[] { "md:wide" });

        Match("""My\.Kind""", node).Should().BeTrue();
        Match(""".md\:wide""", node).Should().BeTrue();
    }

    [Theory]
    [InlineData("#1234")]
    [InlineData("""#\31 234""")]
    public void A_numeric_id_such_as_a_process_id_is_selectable(string selector)
    {
        Match(selector, new TestNode("Process", id: "1234")).Should().BeTrue();
    }

    [Fact]
    public void Escaped_attribute_selector_works_in_a_stylesheet()
    {
        var registry = new Strata.Core.PropertyRegistry();
        registry.Register(new Strata.Core.Properties.StringPropertyDescriptor("label", string.Empty, inherits: false));
        var result = new CssStylesheetParser(Css, registry).Parse("""[first\ name="Ada"] { label: hit; }""");
        var sheet = result.Stylesheet;

        result.Diagnostics.Should().BeEmpty();
        sheet.Rules.Should().ContainSingle();
        sheet.Rules[0].Selector.Matches(WithAttr("first name", "Ada"), out _).Should().BeTrue();
    }
}
