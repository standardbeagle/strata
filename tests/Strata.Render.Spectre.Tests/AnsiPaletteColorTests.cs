namespace Strata.Render.Spectre.Tests;

using System.Text.RegularExpressions;
using global::Spectre.Console;
using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;
using static Strata.Render.Spectre.Tests.RenderSafetyTests;

/// <summary>
/// The 16 ANSI color names keep their palette entry through to the output, so the terminal's theme
/// picks the shade; every other color stays RGB.
/// </summary>
public sealed class AnsiPaletteColorTests
{
    [Theory]
    [InlineData("black", 0)]
    [InlineData("red", 1)]
    [InlineData("Yellow", 3)]
    [InlineData("white", 7)]
    [InlineData("gray", 8)]
    [InlineData("grey", 8)]
    [InlineData("brightblack", 8)]
    [InlineData("bright-red", 9)]
    [InlineData("brightwhite", 15)]
    public void Ansi_names_carry_their_palette_entry(string name, int entry)
        => ColorValue.Parse(name.AsSpan()).AnsiIndex.Should().Be(entry);

    [Theory]
    [InlineData("#aa0000")]
    [InlineData("rgb(170, 0, 0)")]
    [InlineData("orange")]
    [InlineData("maroon")]
    [InlineData("transparent")]
    public void Other_colors_name_no_palette_entry(string color)
        => ColorValue.Parse(color.AsSpan()).AnsiIndex.Should().BeNull();

    [Fact]
    public void A_name_and_its_rgb_value_are_different_colors()
    {
        var red = ColorValue.Parse("red".AsSpan());
        var hex = ColorValue.Parse("#aa0000".AsSpan());

        (red.R, red.G, red.B, red.A).Should().Be((hex.R, hex.G, hex.B, hex.A));
        red.Should().NotBe(hex);
        default(ColorValue).AnsiIndex.Should().BeNull();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(16)]
    public void Ansi_rejects_an_entry_outside_the_16_color_palette(int entry)
    {
        var act = () => ColorValue.Ansi(entry);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    // A 24-bit console with no target color system: before, `red` was written as its VGA RGB
    // (38;2;170;0;0), which ignores the terminal's theme. Spectre writes a palette color on a
    // 256-color or 24-bit console in its 8-bit form; entries 0-15 of it come from the theme.
    [Theory]
    [InlineData("color: red", "\u001b[38;5;1m")]
    [InlineData("color: brightcyan", "\u001b[38;5;14m")]
    [InlineData("color: gray", "\u001b[38;5;8m")]
    [InlineData("background: blue", "\u001b[48;5;4m")]
    [InlineData("color: #aa0000", "\u001b[38;2;170;0;0m")]
    [InlineData("color: rgb(255 85 85)", "\u001b[38;2;255;85;85m")]
    [InlineData("color: orange", "\u001b[38;2;255;165;0m")]
    public void On_a_24_bit_console_names_are_palette_entries_and_other_colors_stay_rgb(string declaration, string sgr)
    {
        var output = Render(new TitledNode("C", "x"), $"C {{ {declaration}; }}", colorSystem: null);

        Sgr(output).Should().Equal(sgr, "\u001b[0m");
        output.Should().Contain($"{sgr}x\u001b[0m");
    }

    // A 16-color console with no target color system: the name is the 4-bit code itself.
    [Theory]
    [InlineData("color: red", "\u001b[31m")]
    [InlineData("color: white", "\u001b[37m")]
    [InlineData("color: gray", "\u001b[90m")]
    [InlineData("color: brightwhite", "\u001b[97m")]
    [InlineData("background: blue", "\u001b[44m")]
    [InlineData("background: brightyellow", "\u001b[103m")]
    public void On_a_16_color_console_names_are_4_bit_codes(string declaration, string sgr)
    {
        var output = Render(
            new SpectreProjection().Project(Node(out var cascade, declaration), cascade), ColorSystem.Standard);

        Sgr(output).Should().Equal(sgr, "\u001b[0m");
        output.Should().Contain($"{sgr}x\u001b[0m");
    }

    private static TitledNode Node(out ICascadeResult cascade, string declaration)
    {
        var root = new TitledNode("C", "x");
        var registry = StylingProperties.CreateRegistry();
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry)
            .Parse($"C {{ {declaration}; }}").Stylesheet;
        cascade = new Cascade(registry).Compute(root, sheet);
        return root;
    }

    private static string[] Sgr(string ansi)
        => Regex.Matches(ansi, "\u001b\\[[0-9;]*m").Select(m => m.Value).ToArray();
}
