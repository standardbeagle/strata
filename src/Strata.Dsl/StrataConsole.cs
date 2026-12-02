using Spectre.Console;
using Strata.Core;
using Strata.Css;
using Strata.Render.Spectre;

namespace Strata.Dsl;

/// <summary>
/// Renders a DSL-built <see cref="StrataElement"/> tree to the console via the Spectre
/// projection: read the stylesheet, run the cascade, project, write. Stateless, render-once —
/// the same pipeline the <c>Strata.Demo.Spectre</c> sample proves.
/// </summary>
public static class StrataConsole
{
    /// <summary>Render to the shared <see cref="AnsiConsole.Console"/>.</summary>
    public static void Render(StrataElement root, string cssPath)
        => Render(root, cssPath, AnsiConsole.Console);

    /// <summary>Render to a caller-supplied console (used by tests to capture output).</summary>
    public static void Render(StrataElement root, string cssPath, IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(console);

        var registry = DslStylesheet.CreateRegistry();
        var stylesheet = DslStylesheet.Load(cssPath, registry).Stylesheet;
        var cascade = new Cascade(registry).Compute(root, stylesheet);

        var projection = new SpectreProjection { TextSelector = StrataText.ForNode };

        console.Write(projection.Project(root, cascade));
    }

    /// <summary>
    /// The problems in a stylesheet file, each with its 1-based line and column and
    /// <paramref name="cssPath"/> as its source. Rendering recovers from them as CSS does (the bad
    /// declaration or rule is dropped); call this to show them. The <c>Strata.PowerShell</c>
    /// functions write each as a warning, its <c>ToString()</c>: <c>path:line:column: message</c>.
    /// </summary>
    public static IReadOnlyList<CssDiagnostic> CheckStylesheet(string cssPath)
    {
        return DslStylesheet.Load(cssPath, DslStylesheet.CreateRegistry()).Diagnostics;
    }
}
