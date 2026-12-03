namespace Strata.Dsl;

/// <summary>
/// The shared text selector for Strata projections: a <c>Graph</c> element renders its bound
/// <c>data</c> as a sparkline; every other element renders its <c>text</c> attribute. Both the
/// render-once <see cref="StrataConsole"/> and the live <c>StrataLiveHost</c> use this so
/// widget text is produced one way.
/// </summary>
public static class StrataText
{
    /// <summary>Produce the display string for <paramref name="node"/>.</summary>
    /// <param name="node">Any tree node; only its <c>Kind</c> and its <c>data</c>/<c>text</c>
    /// attributes are read.</param>
    /// <returns>A <c>Graph</c>'s sparkline, otherwise the <c>text</c> attribute's string form;
    /// empty when the attribute is missing.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    public static string ForNode(ITreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (node.Kind == "Graph")
        {
            return node.TryGetAttribute("data", out var data)
                ? Sparkline.Render(Sparkline.Coerce(data))
                : string.Empty;
        }

        return node.TryGetAttribute("text", out var text) ? text?.ToString() ?? string.Empty : string.Empty;
    }
}
