using Spectre.Console;
using Strata.Core;
using Strata.Css;
using Strata.Render.Spectre;

namespace Strata.Dsl;

/// <summary>
/// Renders a DSL-built <see cref="StrataElement"/> tree to the console via the Spectre
/// projection: read the stylesheet, run the cascade, project, write. Stateless, render-once —
/// the same pipeline the <c>Strata.Demo.Spectre</c> sample proves. The stylesheet is read and
/// parsed on every call, with the styling, layout and <c>command:</c> properties registered; problems
/// in it are recovered from silently (see <see cref="CheckStylesheet"/>). The tree is laid out across
/// the console's width, so layout properties (<c>display</c>, <c>width</c>, padding, …) are drawn.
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

    /// <summary>
    /// Render to standard output with the given color choice: <see langword="null"/> detects what the
    /// terminal supports (Spectre's detection, which honours <c>NO_COLOR</c>), <see langword="true"/>
    /// writes color and style escape sequences whatever the output is, <see langword="false"/> writes
    /// plain text.
    /// </summary>
    /// <param name="root">The element tree to render.</param>
    /// <param name="cssPath">Path of the stylesheet file.</param>
    /// <param name="color">Detect (<see langword="null"/>), force on, or turn off color.</param>
    public static void RenderToConsole(StrataElement root, string cssPath, bool? color)
        => Render(root, cssPath, CreateConsole(Console.Out, color));

    /// <summary>
    /// Render to text lines <paramref name="width"/> cells wide (each line's trailing blanks
    /// trimmed), with color and style escape sequences only when <paramref name="color"/> is set:
    /// what <c>Show-StrataView</c> sends down a pipeline.
    /// </summary>
    /// <param name="root">The element tree to render.</param>
    /// <param name="cssPath">Path of the stylesheet file.</param>
    /// <param name="width">The width to lay the tree out in, in cells.</param>
    /// <param name="color">Whether to write color and style escape sequences.</param>
    /// <returns>The rendered lines.</returns>
    public static string[] RenderLines(StrataElement root, string cssPath, int width, bool color)
    {
        var writer = new StringWriter();
        var console = CreateConsole(writer, color);
        console.Profile.Width = Math.Max(1, width);
        Render(root, cssPath, console);
        var lines = writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines.Select(l => l.TrimEnd(' ')).ToArray();
    }

    /// <summary>A console on <paramref name="writer"/>: color detected (<see langword="null"/>), forced on, or off.</summary>
    internal static IAnsiConsole CreateConsole(TextWriter writer, bool? color)
    {
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = color switch { true => AnsiSupport.Yes, false => AnsiSupport.No, null => AnsiSupport.Detect },
            ColorSystem = color switch
            {
                true => ColorSystemSupport.TrueColor,
                false => ColorSystemSupport.NoColors,
                null => ColorSystemSupport.Detect,
            },
            Out = new AnsiConsoleOutput(writer),

            // Spectre's CI enrichers (GitHub Actions, …) turn ANSI back on; an explicit choice stands.
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = color is null },
        });
        if (color is { } explicitColor)
        {
            console.Profile.Capabilities.Ansi = explicitColor;
            console.Profile.Capabilities.Unicode = true;
        }

        return console;
    }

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

        // Laid out across the console's width: a stylesheet without layout properties still
        // renders in document order (the layout is trivial).
        console.Write(projection.Project(root, cascade, new Strata.Layout.Yoga.Size(console.Profile.Width, -1)));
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
