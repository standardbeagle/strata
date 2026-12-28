namespace Strata.Css.Tests;

using Strata.Core;
using Strata.Core.Tests.TestFixtures;

/// <summary>
/// CSS Syntax 3 error recovery: a bad declaration, selector or at-rule drops only itself, never
/// the whole sheet. Each case was a whole-sheet <see cref="FormatException"/> before.
/// </summary>
public sealed class StylesheetErrorRecoveryTests
{
    private static (CssStylesheetParser Parser, PropertyRegistry Props) NewParser()
    {
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", "black", inherits: true));
        props.Register(new StringPropertyDescriptor("content", "", inherits: false));
        return (new CssStylesheetParser(new CssSelectorLanguage(), props), props);
    }

    private static string ColorOf(string css, TestNode node, TestNode? root = null)
    {
        var (parser, props) = NewParser();
        var sheet = parser.Parse(css).Stylesheet;
        return new Cascade(props).Compute(root ?? node, sheet).GetComputed<StringValue>(node, "color").Text;
    }

    [Fact]
    public void Comment_inside_a_value_is_stripped()
        => ColorOf("A { color: red /* note */; }", new TestNode("A")).Should().Be("red");

    [Fact]
    public void Comment_between_value_tokens_is_stripped()
        => ColorOf("A { color: /* before */ red; }", new TestNode("A")).Should().Be("red");

    [Theory]
    [InlineData("A/**/.hot { color: red; }")]
    [InlineData("A/* a *//* b */.hot { color: red; }")]
    [InlineData("A/**/:is(/**/.hot/**/) { color: red; }")]
    [InlineData("A./**/hot { color: red; }")]
    [InlineData("A/**/[n/**/=/**/1] { color: red; }")]
    [InlineData("A:not(.\\\"x)/**/.hot { color: red; }")]
    [InlineData("A:nth-child(2n/**/-1)/**/.hot { color: red; }")]
    public void A_comment_inside_a_compound_selector_is_not_a_descendant_combinator(string css)
    {
        // Before: the comment became a space, so 'A/**/.hot' missed the A.hot and matched the
        // '.hot' below it.
        var (parser, props) = NewParser();
        var sheet = parser.Parse(css).ThrowIfErrors();
        var root = new TestNode("A", classes: ["hot"], attributes: new Dictionary<string, object?> { ["n"] = 1 });
        var child = new TestNode("B", classes: ["hot"]);
        root.Add(child);
        var result = new Cascade(props).Compute(root, sheet);
        result.GetMatchedRules(root).Should().ContainSingle();
        result.GetMatchedRules(child).Should().BeEmpty();
    }

    [Theory]
    [InlineData("A /**/B")]
    [InlineData("A/**/ B")]
    [InlineData("A/**/>/**/B")]
    public void A_comment_beside_a_combinator_changes_nothing(string selector)
    {
        var root = new TestNode("A");
        var child = new TestNode("B");
        root.Add(child);
        ColorOf(selector + " { color: red; }", child, root).Should().Be("red");
    }

    [Theory]
    [InlineData("A/**/B")]
    [InlineData(".a/* c */b")]
    [InlineData("A:not/**/(.x)")]
    [InlineData("A/**//**/B")]
    public void A_comment_between_two_names_drops_the_rule(string selector)
    {
        // Two adjacent names are no selector in CSS; one long name or a descendant would be a guess.
        var (parser, _) = NewParser();
        var result = parser.Parse(selector + " { color: red; } C { color: blue; }");
        result.Diagnostics.Should().ContainSingle().Which.Message.Should().Contain("comment");
        result.Stylesheet.Rules.Should().ContainSingle();
    }

    [Fact]
    public void A_problem_after_a_comment_in_a_selector_is_reported_where_it_is()
    {
        var (parser, _) = NewParser();
        var diagnostic = parser.Parse("A/* c */:bogus { color: red; }").Diagnostics.Should().ContainSingle().Subject;
        diagnostic.Offset.Should().Be(8);
        diagnostic.Length.Should().Be(6);
    }

    [Fact]
    public void Semicolon_inside_a_quoted_value_does_not_end_the_declaration()
    {
        var (parser, props) = NewParser();
        var sheet = parser.Parse("""A { content: "a;b"; color: red; }""").Stylesheet;
        // Values reach the descriptor verbatim, quotes included.
        var node = new TestNode("A");
        var result = new Cascade(props).Compute(node, sheet);
        result.GetComputed<StringValue>(node, "content").Text.Should().Be("\"a;b\"");
        result.GetComputed<StringValue>(node, "color").Text.Should().Be("red");
    }

    [Fact]
    public void Unknown_property_is_ignored_and_the_rest_of_the_sheet_applies()
        => ColorOf("A { colour: green; color: red; } B { color: blue; }", new TestNode("A")).Should().Be("red");

    [Fact]
    public void Property_names_are_ascii_case_insensitive()
        => ColorOf("A { COLOR: red; }", new TestNode("A")).Should().Be("red");

    [Fact]
    public void Unknown_at_rule_with_a_block_is_skipped()
        => ColorOf("@media (min-width: 10) { A { color: green; } } A { color: red; }", new TestNode("A")).Should().Be("red");

    [Fact]
    public void Unknown_at_rule_without_a_block_is_skipped()
        => ColorOf("@import \"x.css\"; A { color: red; }", new TestNode("A")).Should().Be("red");

    [Fact]
    public void Rule_left_open_at_end_of_file_is_closed()
        => ColorOf("A { color: red", new TestNode("A")).Should().Be("red");

    [Fact]
    public void Rule_with_an_unknown_pseudo_class_is_dropped_and_later_rules_apply()
        => ColorOf("A:bogus { color: green; } A { color: red; }", new TestNode("A")).Should().Be("red");

    [Fact]
    public void Selector_list_with_one_invalid_selector_drops_the_whole_rule()
        => ColorOf("A, B:bogus { color: green; }", new TestNode("A")).Should().Be("black");

    [Fact]
    public void Hover_and_focus_are_css_spellings_of_hovered_and_focused()
    {
        ColorOf("A:hover { color: red; }", new TestNode("A", pseudoStates: new[] { "hovered" })).Should().Be("red");
        ColorOf("A:focus { color: red; }", new TestNode("A", pseudoStates: new[] { "focused" })).Should().Be("red");
    }

    [Fact]
    public void Each_recovered_problem_is_reported_with_line_and_column()
    {
        var (parser, _) = NewParser();
        var diagnostics = parser.Parse("A {\n  colour: red;\n  color: blue;\n}\nB:bogus { color: red; }\n@media x { }").Diagnostics;

        diagnostics.Should().HaveCount(3);
        diagnostics[0].Should().Be(new CssDiagnostic(
            Source: null, Line: 2, Column: 3, Offset: 6, Length: 6,
            CssDiagnosticSeverity.Error, "Unknown property 'colour'", "the declaration was ignored"));
        diagnostics[1].Line.Should().Be(5);
        diagnostics[1].Column.Should().Be(2);
        diagnostics[1].Message.Should().Contain(":bogus");
        diagnostics[2].Line.Should().Be(6);
        diagnostics[2].Column.Should().Be(1);
        diagnostics[0].ToString().Should().StartWith("2:3: ");
    }

    [Theory]
    [InlineData("A { content: [}]; color: blue; } B { color: green; }")]
    [InlineData("A { content: url(a}b); color: blue; } B { color: green; }")]
    [InlineData("A { content: (a}b); color: blue; } B { color: green; }")]
    public void Close_brace_inside_a_bracket_or_paren_block_does_not_end_the_rule(string css)
    {
        // CSS Syntax 3 "consume a simple block": a '[' or '(' block runs to its own closer.
        // Chromium keeps blue; before, the '}' ended the rule there, so the later 'color' fell
        // outside it and the tail was misread as a new rule.
        var (parser, _) = NewParser();
        parser.Parse(css).Diagnostics.Should().BeEmpty();
        ColorOf(css, new TestNode("A")).Should().Be("blue");
        ColorOf(css, new TestNode("B")).Should().Be("green");
    }

    [Theory]
    [InlineData("A { content: (x]; color: red; ); }")]
    [InlineData("A { content: [x); color: red; ]; }")]
    [InlineData("A { content: ([x); color: red; ]); }")]
    [InlineData("A { content: ({)}; color: red; ); }")]
    public void A_mismatched_closer_does_not_end_a_block_inside_a_value(string css)
    {
        // Before: any ')' or ']' closed the innermost block of either kind, so the 'color' inside
        // it became a declaration of its own.
        var (parser, _) = NewParser();
        parser.Parse(css).Diagnostics.Should().BeEmpty();
        ColorOf(css, new TestNode("A")).Should().Be("black");
        ColorOf(css[..^1] + "color: blue; }", new TestNode("A")).Should().Be("blue");
    }

    [Fact]
    public void Clean_sheet_has_no_diagnostics()
    {
        var (parser, _) = NewParser();
        var result = parser.Parse("A { color: red; /* c */ } B, C { color: blue !important; }");
        result.Diagnostics.Should().BeEmpty();
        result.HasErrors.Should().BeFalse();
        result.ThrowIfErrors().Should().BeSameAs(result.Stylesheet);
    }

    [Fact]
    public void Strict_mode_throws_at_the_first_problem_with_its_location()
    {
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", "black", inherits: true));
        var parser = new CssStylesheetParser(new CssSelectorLanguage(), props, new CssParseOptions { Strict = true });

        Action act = () => parser.Parse("A { color: red; }\nB { colour: red; }");
        act.Should().Throw<CssParseException>()
            .Where(e => e.Line == 2 && e.Column == 5 && e.Reason == "Unknown property 'colour'")
            .WithMessage("2:5: Unknown property 'colour'");
    }

    [Fact]
    public void Strict_mode_rejects_an_unclosed_rule()
    {
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", "black", inherits: true));
        var parser = new CssStylesheetParser(new CssSelectorLanguage(), props, new CssParseOptions { Strict = true });

        Action act = () => parser.Parse("X { color: red");
        act.Should().Throw<CssParseException>().Where(e => e.Line == 1 && e.Column == 3);
    }
}
