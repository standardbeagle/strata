using Strata.Core;
using Strata.Css;
using Strata.Interaction;
using Strata.Properties.Styling;

namespace Strata.Dsl;

/// <summary>
/// The one way the DSL reads a stylesheet: the same property registry for the console, live and
/// interactive hosts (styling plus the interaction <c>command:</c> property), parsed with CSS error
/// recovery and its diagnostics kept, so a typo in the author's CSS file is reported with its
/// line and column instead of silently dropped.
/// </summary>
internal static class DslStylesheet
{
    public static IPropertyRegistry CreateRegistry()
    {
        var registry = StylingProperties.CreateRegistry();
        InteractionProperties.RegisterAll(registry);
        return registry;
    }

    public static IStylesheet Load(string cssPath, IPropertyRegistry registry, out IReadOnlyList<CssDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(cssPath);
        var css = File.ReadAllText(cssPath);
        return new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css, out diagnostics);
    }

    /// <summary><c>path:line:column: message</c>, the shape editors and terminals link to.</summary>
    public static string Format(string cssPath, CssDiagnostic diagnostic)
        => $"{cssPath}:{diagnostic.Line}:{diagnostic.Column}: {diagnostic.Message}";
}
