using Strata.Core;
using Strata.Css;
using Strata.Interaction;
using Strata.Properties.Styling;

namespace Strata.Dsl;

/// <summary>
/// The one way the DSL reads a stylesheet: the same property registry for the console, live and
/// interactive hosts (styling, layout and the interaction <c>command:</c> property), parsed with CSS error
/// recovery and its diagnostics kept, so a typo in the author's CSS file is reported with its
/// line and column instead of silently dropped.
/// </summary>
internal static class DslStylesheet
{
    public static IPropertyRegistry CreateRegistry()
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        InteractionProperties.RegisterAll(registry);
        return registry;
    }

    /// <summary>
    /// Parse the file at <paramref name="cssPath"/>. Each diagnostic names the file as
    /// <paramref name="sourceName"/> (default: <paramref name="cssPath"/>), so its
    /// <c>ToString()</c> is <c>path:line:column: message</c>, the shape editors and terminals link to.
    /// </summary>
    public static CssParseResult Load(string cssPath, IPropertyRegistry registry, string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(cssPath);
        var css = File.ReadAllText(cssPath);
        return new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css, sourceName ?? cssPath);
    }
}
