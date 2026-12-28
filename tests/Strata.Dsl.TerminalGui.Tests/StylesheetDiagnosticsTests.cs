using FluentAssertions;
using Strata.Core;
using Strata.Dsl;
using Strata.Dsl.TerminalGui;
using Strata.Render.TerminalGui;
using Xunit;

namespace Strata.Dsl.TerminalGui.Tests;

/// <summary>
/// The interactive host reports the stylesheet's problems as the console and live hosts do,
/// instead of dropping them: after the headless summary, and in the window when interactive.
/// </summary>
public sealed class StylesheetDiagnosticsTests
{
    [Fact]
    public void Headless_run_lists_each_stylesheet_problem_after_the_summary()
    {
        var cssPath = Path.Combine(Path.GetTempPath(), "strata-interactive-" + Guid.NewGuid().ToString("N") + ".css");
        File.WriteAllText(cssPath, "Text { color: nope; }\nStack { bogus: 1; }\n");
        try
        {
            var root = new StrataElement("Stack");
            root.Add(new StrataElement("Text", attributes: new Dictionary<string, object?> { ["text"] = "hi" }));
            var (registry, parsed) = StrataInteractiveHost.LoadStylesheet(cssPath);
            using var projection = new TerminalGuiProjection { TextSelector = StrataText.ForNode };

            var summary = StrataInteractiveHost.RunHeadless(root, parsed, new Cascade(registry), projection, () => { });

            var lines = summary.Split(Environment.NewLine);
            lines.Should().HaveCount(3);
            lines[0].Should().StartWith("Strata interactive (headless)");
            lines[1].Should().StartWith($"{cssPath}:1:").And.Contain("color");
            lines[2].Should().StartWith($"{cssPath}:2:").And.Contain("bogus");
        }
        finally
        {
            File.Delete(cssPath);
        }
    }

    [Fact]
    public void A_clean_stylesheet_adds_nothing_to_the_summary()
    {
        var cssPath = Path.Combine(Path.GetTempPath(), "strata-interactive-" + Guid.NewGuid().ToString("N") + ".css");
        File.WriteAllText(cssPath, "Text { color: red; }\n");
        try
        {
            var root = new StrataElement("Stack");
            var (registry, parsed) = StrataInteractiveHost.LoadStylesheet(cssPath);
            using var projection = new TerminalGuiProjection { TextSelector = StrataText.ForNode };

            StrataInteractiveHost.RunHeadless(root, parsed, new Cascade(registry), projection, () => { })
                .Should().NotContain(Environment.NewLine);
        }
        finally
        {
            File.Delete(cssPath);
        }
    }
}
