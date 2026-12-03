using FluentAssertions;
using Spectre.Console;
using Strata.Dsl;
using Xunit;

namespace Strata.Dsl.Tests;

/// <summary>
/// A mistake in the author's CSS file is reported with its line and column — as a PowerShell
/// warning, and in every frame of a live dashboard — instead of being dropped silently.
/// </summary>
public sealed class StylesheetDiagnosticsTests
{
    private const string BadCss = "Text { color: white; }\nCard { colr: red; }\n";

    private static string WriteTempCss(string css)
    {
        var path = Path.Combine(Path.GetTempPath(), "strata-diag-" + Guid.NewGuid().ToString("N") + ".css");
        File.WriteAllText(path, css);
        return path;
    }

    [Fact]
    public void CheckStylesheet_locates_each_problem()
    {
        var path = WriteTempCss(BadCss);
        try
        {
            var diagnostics = StrataConsole.CheckStylesheet(path);

            diagnostics.Should().ContainSingle();
            diagnostics[0].Line.Should().Be(2);
            diagnostics[0].Column.Should().Be(8);
            diagnostics[0].Message.Should().Be("Unknown property 'colr'");
            diagnostics[0].Source.Should().Be(path);
            diagnostics[0].ToString().Should().Be($"{path}:2:8: Unknown property 'colr'");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_command_declaration_is_not_a_problem()
    {
        // The console, live and interactive hosts read one stylesheet dialect.
        var path = WriteTempCss("Button { command: \"run\" when \"key.enter\"; }");
        try
        {
            StrataConsole.CheckStylesheet(path).Should().BeEmpty();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Show_Styled_writes_each_problem_as_a_warning_with_path_line_and_column()
    {
        var path = WriteTempCss(BadCss);
        try
        {
            var escaped = path.Replace("'", "''");
            ModuleRunner.Run($"Stack {{ Card {{ Text 'x' }} }} | Show-StrataView -Stylesheet '{escaped}'", out var warnings);

            warnings.Should().ContainSingle().Which.Should().StartWith($"{path}:2:8: ").And.Contain("colr");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_clean_stylesheet_writes_no_warning()
    {
        var path = WriteTempCss("Text { color: white; }");
        try
        {
            var escaped = path.Replace("'", "''");
            ModuleRunner.Run($"Stack {{ Text 'x' }} | Show-StrataView -Stylesheet '{escaped}'", out var warnings);

            warnings.Should().BeEmpty();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Live_host_lists_the_problems_under_every_frame()
    {
        var path = WriteTempCss(BadCss);
        try
        {
            var writer = new StringWriter();
            var console = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Ansi = AnsiSupport.No,
                ColorSystem = ColorSystemSupport.NoColors,
                Out = new AnsiConsoleOutput(writer),
            });
            var store = StrataStore.FromJson("""{ "v": 1 }""");
            var root = new StrataElement("Text", attributes: new Dictionary<string, object?> { ["bind-text"] = "$.v" });

            using var host = StrataLiveHost.Attach(root, path, store, console);
            store.Set("$.v", 2);

            host.Diagnostics.Should().ContainSingle().Which.Line.Should().Be(2);
            var marker = $"{Path.GetFileName(path)}:2:8: ";
            CountOf(writer.ToString(), marker).Should().Be(2, "the first frame and the frame after the change both list it");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
