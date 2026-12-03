using Spectre.Console;
using Strata.Core;
using Strata.Css;
using Strata.Render.Spectre;

namespace Strata.Dsl;

/// <summary>
/// Renders a DSL-built <see cref="StrataElement"/> tree to the console via the Spectre
/// projection: read the stylesheet, run the cascade, project, write. Stateless, render-once —
/// the same pipeline the <c>Strata.Demo.Spectre</c> sample proves. The stylesheet is read and
/// parsed on every call, with the styling and <c>command:</c> properties registered; problems in
/// it are recovered from silently (see <see cref="CheckStylesheet"/>).
/// </summary>
public static class StrataConsole
{
    /// <summary>Render to the shared <see cref="AnsiConsole.Console"/>.</summary>
    /// <param name="root">The element tree to render.</param>
    /// <param name="cssPath">Path of the stylesheet file.</param>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> or <paramref name="cssPath"/>
    /// is <see langword="null"/>.</exception>
    /// <exception cref="IOException">The file cannot be read (<see cref="FileNotFoundException"/>
    /// when it does not exist).</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the file is denied.</exception>
    public static void Render(StrataElement root, string cssPath)
        => Render(root, cssPath, AnsiConsole.Console);

    /// <summary>Render to a caller-supplied console (used by tests to capture output).</summary>
    /// <param name="root">The element tree to render.</param>
    /// <param name="cssPath">Path of the stylesheet file.</param>
    /// <param name="console">The console to write to.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="IOException">The file cannot be read (<see cref="FileNotFoundException"/>
    /// when it does not exist).</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the file is denied.</exception>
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
    /// <param name="cssPath">Path of the stylesheet file.</param>
    /// <returns>Every error and warning, in source order; empty for a clean sheet.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="cssPath"/> is <see langword="null"/>.</exception>
    /// <exception cref="IOException">The file cannot be read (<see cref="FileNotFoundException"/>
    /// when it does not exist).</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the file is denied.</exception>
    public static IReadOnlyList<CssDiagnostic> CheckStylesheet(string cssPath)
    {
        return DslStylesheet.Load(cssPath, DslStylesheet.CreateRegistry()).Diagnostics;
    }
}
