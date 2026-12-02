namespace Strata.Render.Spectre.Tests;

using System.Text.RegularExpressions;
using global::Spectre.Console;
using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;
using static Strata.Render.Spectre.Tests.RenderSafetyTests;

/// <summary>
/// The 16/8-color downgrade (<see cref="SpectreProjection.ColorSystem"/>) must keep hue, checked over
/// a grid of colors against each palette entry's own hue.
/// </summary>
public sealed class ColorDowngradeTests
{
    public static IEnumerable<object[]> ColorGrid()
    {
        int[] levels = [0, 32, 64, 96, 128, 160, 192, 224, 255];
        foreach (var system in new[] { ColorSystem.Standard, ColorSystem.Legacy })
        {
            var colors = new List<string>();
            foreach (var r in levels)
            {
                foreach (var g in levels)
                {
                    foreach (var b in levels)
                    {
                        if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) >= 48)
                        {
                            colors.Add($"{r:x2}{g:x2}{b:x2}");
                        }
                    }
                }
            }

            yield return [system, colors.ToArray()];
        }
    }

    [Theory]
    [MemberData(nameof(ColorGrid))]
    public void Downgrade_keeps_every_chromatic_color_within_half_a_hue_sector(ColorSystem system, string[] colors)
    {
        // Before: nearest-RGB among the chromatic entries sent 111 of these 672 colors (153 on an
        // 8-color terminal) a whole 60-degree sector away: #ffc0c0 pink became yellow.
        var registry = StylingProperties.CreateRegistry();
        var root = new TitledNode("Root", null);
        foreach (var hex in colors)
        {
            root.Add(new TitledNode("C", null, id: "c" + hex));
        }

        var css = string.Concat(colors.Select(hex => $"#c{hex} {{ color: #{hex}; }}\n"));
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css).Stylesheet;
        var cascade = new Cascade(registry).Compute(root, sheet);
        var projection = new SpectreProjection { ColorSystem = system };

        var failures = new List<string>();
        foreach (var node in root.Kids)
        {
            var hex = node.Id![1..];
            var entry = PaletteEntry(RenderSafetyTests.Render(projection.Project(node, cascade), system));
            entry.Should().NotBeNull();
            entry!.Value.Should().BeLessThan(system == ColorSystem.Legacy ? 8 : 16);
            if (entry is 0 or 7 or 8 or 15)
            {
                failures.Add($"#{hex} -> grey {entry}");
                continue;
            }

            var input = Convert.FromHexString(hex);
            var output = Color.FromInt32(entry.Value);
            var error = HueDistance(Hue(input[0], input[1], input[2]), Hue(output.R, output.G, output.B));
            if (error > 30.0001)
            {
                failures.Add($"#{hex} -> {entry} ({error:0} degrees off)");
            }
        }

        failures.Should().BeEmpty();
    }

    [Theory]
    [InlineData("black", 30)]
    [InlineData("red", 31)]
    [InlineData("green", 32)]
    [InlineData("yellow", 33)]
    [InlineData("blue", 34)]
    [InlineData("magenta", 35)]
    [InlineData("cyan", 36)]
    [InlineData("white", 37)]
    [InlineData("gray", 90)]
    [InlineData("brightred", 91)]
    [InlineData("brightgreen", 92)]
    [InlineData("brightyellow", 93)]
    [InlineData("brightblue", 94)]
    [InlineData("brightmagenta", 95)]
    [InlineData("brightcyan", 96)]
    [InlineData("brightwhite", 97)]
    public void Ansi_color_names_map_to_their_own_palette_entry(string name, int sgr)
    {
        var output = Render(
            new TitledNode("C", "x"), $"C {{ color: {name}; }}", colorSystem: ColorSystem.Standard);

        output.Should().Contain($"\u001b[{sgr}m");
    }

    [Theory]
    [InlineData("brightred", 31)]
    [InlineData("brightcyan", 36)]
    [InlineData("gray", 30)]
    [InlineData("brightwhite", 37)]
    public void On_an_eight_color_terminal_bright_names_fall_back_to_their_dark_entry(string name, int sgr)
    {
        var output = Render(
            new TitledNode("C", "x"), $"C {{ color: {name}; }}", colorSystem: ColorSystem.Legacy);

        output.Should().Contain($"\u001b[{sgr}m");
    }

    private static int? PaletteEntry(string ansi)
    {
        var match = Regex.Match(ansi, "\u001b\\[([0-9;]+)m");
        if (!match.Success)
        {
            return null;
        }

        foreach (var part in match.Groups[1].Value.Split(';').Select(int.Parse))
        {
            if (part is >= 30 and <= 37)
            {
                return part - 30;
            }

            if (part is >= 90 and <= 97)
            {
                return part - 90 + 8;
            }
        }

        return null;
    }

    private static double Hue(byte r, byte g, byte b)
    {
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        var chroma = max - min;
        double sixths = max == r ? ((g - b) / chroma + 6) % 6 : max == g ? (b - r) / chroma + 2 : (r - g) / chroma + 4;
        return sixths * 60;
    }

    private static double HueDistance(double a, double b)
    {
        var d = Math.Abs(a - b) % 360;
        return Math.Min(d, 360 - d);
    }
}
