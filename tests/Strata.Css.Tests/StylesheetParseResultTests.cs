namespace Strata.Css.Tests;

using Strata.Core;
using Strata.Core.Tests.TestFixtures;
using NumberPropertyDescriptor = Strata.Core.Properties.NumberPropertyDescriptor;

/// <summary>
/// The shape of <see cref="CssStylesheetParser.Parse(string, string?)"/>'s result: the stylesheet,
/// its diagnostics (source, location, extent, message and recovery kept apart), several sources
/// parsed into one sheet in cascade order, strict mode, and ignored properties.
/// </summary>
public sealed class StylesheetParseResultTests
{
    private static PropertyRegistry NewProps()
    {
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", "black", inherits: true));
        props.Register(new NumberPropertyDescriptor("weight", 0, inherits: false));
        return props;
    }

    private static CssStylesheetParser NewParser(CssParseOptions? options = null)
        => new(new CssSelectorLanguage(), NewProps(), options);

    private static string ColorOf(IStylesheet sheet, TestNode node)
        => new Cascade(NewProps()).Compute(node, sheet).GetComputed<StringValue>(node, "color").Text;

    [Fact]
    public void A_clean_sheet_gives_its_stylesheet_and_no_diagnostics()
    {
        var result = NewParser().Parse("A { color: red; } B, C { color: blue; }", "clean.css");

        result.Stylesheet.Rules.Should().HaveCount(3);
        result.Stylesheet.Rules.Select(r => r.SourceOrder).Should().Equal(0, 1, 2);
        result.Diagnostics.Should().BeEmpty();
        result.HasErrors.Should().BeFalse();
        result.ThrowIfErrors().Should().BeSameAs(result.Stylesheet);
    }

    [Fact]
    public void A_bad_sheet_gives_what_parsed_and_each_problem()
    {
        var result = NewParser().Parse("A { colr: red; color: red; } B:bogus { color: blue; }");

        result.Stylesheet.Rules.Should().ContainSingle();
        ColorOf(result.Stylesheet, new TestNode("A")).Should().Be("red");
        result.Diagnostics.Should().HaveCount(2);
        result.HasErrors.Should().BeTrue();
        result.Diagnostics.Should().OnlyContain(d => d.Severity == CssDiagnosticSeverity.Error && d.Source == null);
    }

    [Fact]
    public void ThrowIfErrors_throws_for_the_first_error()
    {
        var result = NewParser().Parse("A { colr: red; }\nB:bogus { color: blue; }", "x.css");

        Action act = () => result.ThrowIfErrors();

        act.Should().Throw<CssParseException>()
            .Where(e => e.Diagnostic == result.Diagnostics[0])
            .WithMessage("x.css:1:5: Unknown property 'colr'");
    }

    [Fact]
    public void Message_states_the_problem_and_Recovery_what_the_parser_did()
    {
        var css = "} A { colr: red; color: ; 1x: y; weight: heavy; } B:bogus { } C, { } @media x { } D { color: red";
        var diagnostics = NewParser().Parse(css).Diagnostics;

        diagnostics.Select(d => (d.Message, d.Recovery)).Should().Equal(
            ("Unexpected '}'", "it was ignored"),
            ("Unknown property 'colr'", "the declaration was ignored"),
            ("Property 'color' has no value", "the declaration was ignored"),
            ("Expected a property name, found '1'", "the declaration was ignored"),
            ("Invalid value for 'weight': 'heavy' is not a valid number for property 'weight'", "the declaration was ignored"),
            ("Unknown pseudo-class ':bogus' in selector 'B:bogus'", "the rule was dropped"),
            ("Empty selector in a selector list", "the rule was dropped"),
            ("At-rule '@media' is not supported", "it was ignored"),
            ("Rule is not closed: a '}' is missing", "the rule was closed at the end of the text"));
    }

    [Fact]
    public void Offset_and_Length_cover_the_offending_text()
    {
        const string css = "A { colr: red; weight:  heavy ; } B:bogus { } @import x;";
        var diagnostics = NewParser().Parse(css).Diagnostics;

        string Text(CssDiagnostic d) => css.Substring(d.Offset, d.Length);
        diagnostics.Select(Text).Should().Equal("colr", "heavy", ":bogus", "@import x;");
        diagnostics[0].Should().Match<CssDiagnostic>(d => d.Offset == 4 && d.Line == 1 && d.Column == 5);
    }

    [Fact]
    public void ToString_is_source_line_column_message()
    {
        var parser = NewParser();

        parser.Parse("A {\n  colr: red;\n}", "theme.css").Diagnostics.Single().ToString()
            .Should().Be("theme.css:2:3: Unknown property 'colr'");
        parser.Parse("A {\n  colr: red;\n}").Diagnostics.Single().ToString()
            .Should().Be("2:3: Unknown property 'colr'");
    }

    [Fact]
    public void Several_sources_are_one_sheet_in_source_order_then_position()
    {
        var parser = NewParser();
        var first = new CssSource("A { color: red; } A { color: green; }", "base.css");
        var second = new CssSource("A { color: blue; }", "user.css");

        var result = parser.Parse(new[] { first, second });
        result.Stylesheet.Rules.Select(r => r.SourceOrder).Should().Equal(0, 1, 2);
        ColorOf(result.Stylesheet, new TestNode("A")).Should().Be("blue", "a later source wins at equal specificity");

        ColorOf(parser.Parse(new[] { second, first }).Stylesheet, new TestNode("A"))
            .Should().Be("green", "the last rule of the last source wins");
    }

    [Fact]
    public void Specificity_still_beats_a_later_source()
    {
        var result = NewParser().Parse(new[]
        {
            new CssSource("A.x { color: red; }", "base.css"),
            new CssSource("A { color: blue; }", "user.css"),
        });

        ColorOf(result.Stylesheet, new TestNode("A", classes: new[] { "x" })).Should().Be("red");
    }

    [Fact]
    public void A_rule_left_open_in_one_source_does_not_swallow_the_next()
    {
        var result = NewParser().Parse(new[]
        {
            new CssSource("A { color: red", "a.css"),
            new CssSource("B { color: blue; }", "b.css"),
        });

        ColorOf(result.Stylesheet, new TestNode("B")).Should().Be("blue");
        result.Diagnostics.Should().ContainSingle().Which.Source.Should().Be("a.css");
    }

    [Fact]
    public void Each_diagnostic_names_its_source_with_a_location_counted_in_it()
    {
        var result = NewParser().Parse(new[]
        {
            new CssSource("A { colr: red; }", "a.css"),
            new CssSource("\n\nB { colour: red; }", "b.css"),
            new CssSource("C { weight: x; }"),
        });

        result.Diagnostics.Select(d => d.ToString()).Should().Equal(
            "a.css:1:5: Unknown property 'colr'",
            "b.css:3:5: Unknown property 'colour'",
            "1:13: Invalid value for 'weight': 'x' is not a valid number for property 'weight'");
        result.Diagnostics[1].Offset.Should().Be(6, "the offset is into its own source");
    }

    [Fact]
    public void No_sources_is_an_empty_sheet()
    {
        var result = NewParser().Parse(Array.Empty<CssSource>());
        result.Stylesheet.Rules.Should().BeEmpty();
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public void A_long_selector_is_quoted_as_an_excerpt()
    {
        var selector = "A" + string.Concat(Enumerable.Repeat(" .x", 2_000)) + ":bogus";
        var diagnostic = NewParser().Parse(selector + " { color: red; }").Diagnostics.Single();

        diagnostic.Message.Should().StartWith("Unknown pseudo-class ':bogus' in selector 'A .x .x");
        diagnostic.Message.Should().EndWith("…'");
        diagnostic.Message.Length.Should().BeLessThan(140);
        diagnostic.Length.Should().Be(":bogus".Length, "the extent is still exact");
    }

    [Fact]
    public void A_selector_excerpt_is_on_one_line()
    {
        var diagnostic = NewParser().Parse("A,\nB\n  C:bogus { color: red; }").Diagnostics.Single();
        diagnostic.Message.Should().Be("Unknown pseudo-class ':bogus' in selector 'B C:bogus'");
    }

    [Fact]
    public void A_long_value_is_quoted_as_an_excerpt()
    {
        var value = new string('9', 500) + "z";
        var diagnostic = NewParser().Parse($"A {{ weight: {value}; }}").Diagnostics.Single();

        diagnostic.Message.Should().StartWith("Invalid value for 'weight': '9999");
        diagnostic.Message.Should().Contain("…' is not a valid number");
        diagnostic.Message.Length.Should().BeLessThan(170);
        diagnostic.Length.Should().Be(value.Length);
    }

    [Fact]
    public void A_short_quoted_value_is_kept_whole()
    {
        var value = new string('9', 79) + "z";
        NewParser().Parse($"A {{ weight: {value}; }}").Diagnostics.Single().Message
            .Should().Contain($"'{value}'");
    }

    [Fact]
    public void Strict_mode_exception_carries_the_diagnostic_without_a_recovery()
    {
        var parser = NewParser(new CssParseOptions { Strict = true });

        Action act = () => parser.Parse("A { color: red; }\nB { colour: red; }", "s.css");

        var ex = act.Should().Throw<CssParseException>().Which;
        ex.Diagnostic.Should().Be(new CssDiagnostic(
            "s.css", 2, 5, 22, 6, CssDiagnosticSeverity.Error, "Unknown property 'colour'", Recovery: null));
        ex.Message.Should().Be("s.css:2:5: Unknown property 'colour'");
        ex.Message.Should().NotContain("ignored");
        (ex.Line, ex.Column, ex.Position, ex.Reason).Should().Be((2, 5, 22, "Unknown property 'colour'"));
    }

    [Fact]
    public void Strict_mode_names_the_source_the_problem_is_in()
    {
        var parser = NewParser(new CssParseOptions { Strict = true });

        Action act = () => parser.Parse(new[] { new CssSource("A { color: red; }", "a.css"), new CssSource("B:bogus { }", "b.css") });

        act.Should().Throw<CssParseException>()
            .Where(e => e.Diagnostic.Source == "b.css" && e.Line == 1 && e.Column == 2)
            .WithMessage("b.css:1:2: Unknown pseudo-class ':bogus' in selector 'B:bogus'");
    }

    [Fact]
    public void Ignored_properties_are_dropped_without_a_diagnostic()
    {
        // The set's own comparer is ordinal; the parser still matches ASCII case-insensitively.
        var ignored = new HashSet<string>(StringComparer.Ordinal) { "command" };
        var parser = NewParser(new CssParseOptions { IgnoredProperties = ignored });

        var result = parser.Parse("""A { Command: "run" when "key.r"; command: ; COMMAND: { x }; colr: x; color: red; }""");

        result.Diagnostics.Should().ContainSingle().Which.Message.Should().Be("Unknown property 'colr'");
        result.Stylesheet.Rules.Single().Declarations.Should().ContainSingle().Which.Property.Should().Be("color");
    }

    [Fact]
    public void An_ignored_property_is_dropped_even_when_registered()
    {
        var parser = NewParser(new CssParseOptions { IgnoredProperties = new HashSet<string> { "color" } });

        var result = parser.Parse("A { color: red; weight: 2; }");

        result.Diagnostics.Should().BeEmpty();
        result.Stylesheet.Rules.Single().Declarations.Should().ContainSingle().Which.Property.Should().Be("weight");
    }

    [Fact]
    public void Strict_mode_does_not_stop_at_an_ignored_property()
    {
        var parser = NewParser(new CssParseOptions { Strict = true, IgnoredProperties = new HashSet<string> { "command" } });

        var result = parser.Parse("A { command: \"x\" when \"key.x\"; color: red; }");

        result.Diagnostics.Should().BeEmpty();
        ColorOf(result.Stylesheet, new TestNode("A")).Should().Be("red");
    }

    [Fact]
    public void A_bad_selector_parsed_on_its_own_carries_a_diagnostic_and_an_excerpt()
    {
        var selector = "A" + string.Concat(Enumerable.Repeat(".x", 50_000)) + ":bogus";

        Action act = () => new CssSelectorLanguage().Parse(selector);

        var ex = act.Should().Throw<CssParseException>().Which;
        ex.Diagnostic.Source.Should().BeNull();
        ex.Diagnostic.Recovery.Should().BeNull();
        ex.Reason.Should().Be("Unknown pseudo-class ':bogus'");
        ex.Position.Should().Be(selector.Length - ":bogus".Length);
        ex.Message.Length.Should().BeLessThan(200);
    }
}
