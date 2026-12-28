namespace Strata.Core.Tests;

using System.Collections.Immutable;
using Strata.Core.Properties;

public sealed class PropertyDescriptorTests
{
    [Fact]
    public void String_descriptor_parses_quoted_and_bare()
    {
        var d = new StringPropertyDescriptor("color", "black", inherits: true);
        ((StringValue)d.Parse("red".AsSpan())).Text.Should().Be("red");
        ((StringValue)d.Parse("\"red\"".AsSpan())).Text.Should().Be("red");
        ((StringValue)d.Parse("  red  ".AsSpan())).Text.Should().Be("red");
    }

    [Fact]
    public void Number_descriptor_parses_invariant_culture()
    {
        var d = new NumberPropertyDescriptor("opacity", 1.0, inherits: false);
        ((NumberValue)d.Parse("0.5".AsSpan())).Value.Should().Be(0.5);
        ((NumberValue)d.Parse("10".AsSpan())).Value.Should().Be(10);
    }

    [Fact]
    public void Number_descriptor_rejects_invalid()
    {
        var d = new NumberPropertyDescriptor("opacity", 1.0, inherits: false);
        Action act = () => d.Parse("not-a-number".AsSpan());
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Length_descriptor_handles_auto_cells_percent_fr()
    {
        var d = new LengthPropertyDescriptor("width", LengthValue.Auto, inherits: false);
        d.Parse("auto".AsSpan()).Should().Be(LengthValue.Auto);
        ((LengthValue)d.Parse("10".AsSpan())).Should().Be(new LengthValue(10, LengthUnit.Cells));
        ((LengthValue)d.Parse("25%".AsSpan())).Should().Be(new LengthValue(25, LengthUnit.Percent));
        ((LengthValue)d.Parse("1fr".AsSpan())).Should().Be(new LengthValue(1, LengthUnit.Fr));
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("1e400")]
    public void Length_and_number_descriptors_reject_non_finite_values(string source)
    {
        // double.TryParse accepts these; they used to reach Yoga as NaN/infinite sizes.
        var length = new LengthPropertyDescriptor("width", LengthValue.Auto, inherits: false);
        var number = new NumberPropertyDescriptor("flex-grow", 0, inherits: false);
        ((Action)(() => length.Parse(source.AsSpan()))).Should().Throw<FormatException>();
        ((Action)(() => length.Parse((source + "%").AsSpan()))).Should().Throw<FormatException>();
        ((Action)(() => number.Parse(source.AsSpan()))).Should().Throw<FormatException>();
    }

    [Fact]
    public void Length_auto_is_case_insensitive()
    {
        var d = new LengthPropertyDescriptor("width", LengthValue.Auto, inherits: false);
        d.Parse("AUTO".AsSpan()).Should().Be(LengthValue.Auto);
    }

    [Fact]
    public void Length_syntax_limits_negative_fr_and_none()
    {
        var size = new LengthPropertyDescriptor("width", LengthValue.Auto, inherits: false, LengthSyntax.None);
        ((Action)(() => size.Parse("-1".AsSpan()))).Should().Throw<FormatException>().WithMessage("*cannot be negative*");
        ((Action)(() => size.Parse("-1%".AsSpan()))).Should().Throw<FormatException>();
        ((Action)(() => size.Parse("1fr".AsSpan()))).Should().Throw<FormatException>().WithMessage("*only valid in a grid track list*");
        ((Action)(() => size.Parse("none".AsSpan()))).Should().Throw<FormatException>();

        var inset = new LengthPropertyDescriptor("left", LengthValue.Auto, inherits: false, LengthSyntax.Negative);
        inset.Parse("-2".AsSpan()).Should().Be(new LengthValue(-2, LengthUnit.Cells));

        var max = new LengthPropertyDescriptor("max-width", LengthValue.Auto, inherits: false, LengthSyntax.NoneKeyword);
        max.Parse("none".AsSpan()).Should().Be(LengthValue.Auto);
    }

    [Fact]
    public void Track_list_rejects_negative_tracks()
    {
        var d = new TrackListPropertyDescriptor("grid-template-columns");
        ((Action)(() => d.Parse("10 -5".AsSpan()))).Should().Throw<FormatException>();
        ((TrackListValue)d.Parse("10 1fr 25%".AsSpan())).Tracks.Should().HaveCount(3);
    }

    [Fact]
    public void Enum_descriptor_accepts_only_allowed_values()
    {
        var d = new EnumPropertyDescriptor(
            "display",
            initial: "block",
            inherits: false,
            allowedValues: new[] { "block", "flex", "grid", "none" });

        ((EnumValue)d.Parse("flex".AsSpan())).Value.Should().Be("flex");
        Action bad = () => d.Parse("inline".AsSpan());
        bad.Should().Throw<FormatException>().WithMessage("*not a valid value*");
    }

    [Fact]
    public void IdentList_descriptor_splits_on_commas_and_trims()
    {
        var d = new IdentListPropertyDescriptor("behavior");
        var v = (IdentListValue)d.Parse("kill, meter , highlight".AsSpan());
        v.Idents.Should().BeEquivalentTo(new[] { "kill", "meter", "highlight" });
    }

    [Fact]
    public void IdentList_descriptor_empty_returns_empty_value()
    {
        var d = new IdentListPropertyDescriptor("behavior");
        var v = (IdentListValue)d.Parse("".AsSpan());
        v.Should().Be(IdentListValue.Empty);
        v.Idents.Should().BeEmpty();
    }

    [Fact]
    public void IdentList_descriptor_rejects_empty_element()
    {
        var d = new IdentListPropertyDescriptor("behavior");
        Action act = () => d.Parse("kill,,meter".AsSpan());
        act.Should().Throw<FormatException>();
    }

    [Theory]
    [InlineData("none")]
    [InlineData("NONE")]
    [InlineData("None")]
    [InlineData("  nOnE ")]
    public void Track_list_none_is_ascii_case_insensitive(string text)
    {
        var d = new TrackListPropertyDescriptor("grid-template-columns");
        d.Parse(text.AsSpan()).Should().Be(TrackListValue.Empty);
    }

    [Fact]
    public void Number_descriptor_with_a_minimum_rejects_smaller_values()
    {
        var d = new NumberPropertyDescriptor("flex-grow", 0, inherits: false, minimum: 0);
        ((NumberValue)d.Parse("0".AsSpan())).Value.Should().Be(0);
        ((NumberValue)d.Parse("2.5".AsSpan())).Value.Should().Be(2.5);
        d.Minimum.Should().Be(0);
        var negative = () => d.Parse("-1".AsSpan());
        negative.Should().Throw<FormatException>().WithMessage("*flex-grow*less than 0*");
        new NumberPropertyDescriptor("z-index", 0, inherits: false).Parse("-5".AsSpan())
            .Should().Be(new NumberValue(-5), "no minimum by default");
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("AUTO")]
    public void Length_descriptor_with_no_auto_rejects_auto(string text)
    {
        var d = new LengthPropertyDescriptor("padding-top", new LengthValue(0, LengthUnit.Cells), inherits: false, LengthSyntax.NoAuto);
        var act = () => d.Parse(text.AsSpan());
        act.Should().Throw<FormatException>().WithMessage("*padding-top*auto*");
        ((LengthValue)d.Parse("2".AsSpan())).Should().Be(new LengthValue(2, LengthUnit.Cells));
    }
}
