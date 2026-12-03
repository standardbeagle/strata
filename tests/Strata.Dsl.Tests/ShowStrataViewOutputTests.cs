using FluentAssertions;
using Xunit;

namespace Strata.Dsl.Tests;

/// <summary>
/// <c>Show-StrataView</c> leaves color out where it does not belong (a pipeline, a redirected
/// output, <c>NO_COLOR</c>) unless <c>-ForceColor</c> asks for it, and draws the layout properties
/// the module now registers. Before, it wrote escape sequences into a pipe and every layout
/// declaration drew "Unknown property".
/// </summary>
public sealed class ShowStrataViewOutputTests
{
    private const string Esc = "\u001b[";

    private static T WithCss<T>(string css, Func<string, T> body)
    {
        var path = Path.Combine(Path.GetTempPath(), "strata-show-" + Guid.NewGuid().ToString("N") + ".css");
        File.WriteAllText(path, css);
        try
        {
            return body(path.Replace("'", "''", StringComparison.Ordinal));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string[] Piped(string css, string layout, string switches = "")
        => WithCss(css, path => ModuleRunner.Run($"{layout} | Show-StrataView -Stylesheet '{path}' {switches} | ForEach-Object {{ $_ }}")
            .Select(o => o.BaseObject.ToString()!).ToArray());

    [Fact]
    public void Piped_output_is_plain_text_lines()
    {
        var lines = Piped("Text { color: red; font-weight: bold; }", "Stack { Text 'hello'; Text 'world' }");

        lines.Should().Equal("hello", "world");
    }

    [Fact]
    public void ForceColor_keeps_the_escape_sequences_in_piped_output()
    {
        var lines = Piped("Text { color: red; }", "Stack { Text 'hello' }", "-ForceColor");

        string.Concat(lines).Should().Contain(Esc).And.Contain("hello");
    }

    [Theory]
    [InlineData(false, false, "", false, null)]
    [InlineData(false, false, "1", false, false)] // NO_COLOR
    [InlineData(false, true, "", false, false)] // piped
    [InlineData(false, false, "", true, false)] // redirected
    [InlineData(true, true, "1", true, true)] // -ForceColor wins
    public void The_color_choice(bool force, bool piped, string noColor, bool redirected, bool? expected)
    {
        var result = ModuleRunner.Run(
            $"& (Get-Module Strata.PowerShell) {{ Resolve-StrataColor -Force ${force} -Piped ${piped} -NoColor '{noColor}' -Redirected ${redirected} }}");

        var value = result.Count == 0 || result[0] is null ? null : (bool?)result[0].BaseObject;
        value.Should().Be(expected);
    }

    [Fact]
    public void Layout_properties_are_registered_and_drawn()
    {
        var (lines, warnings) = WithCss(
            "Stack { display: flex; flex-direction: row; gap: 2; } Text { width: 6; }",
            path =>
            {
                var output = ModuleRunner.Run(
                    $"Stack {{ Text 'one'; Text 'two' }} | Show-StrataView -Stylesheet '{path}' | ForEach-Object {{ $_ }}",
                    out var w);
                return (output.Select(o => o.BaseObject.ToString()!).ToArray(), w);
            });

        warnings.Should().BeEmpty();
        lines.Should().Equal("one     two");
    }
}
