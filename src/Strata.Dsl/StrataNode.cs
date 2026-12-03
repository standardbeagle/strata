namespace Strata.Dsl;

/// <summary>
/// Factory the PowerShell DSL calls to build <see cref="StrataElement"/> nodes. Keeping a
/// static entry point gives the `.psm1` functions a single, stable call shape and normalizes a
/// blank id to <see langword="null"/>.
/// </summary>
public static class StrataNode
{
    /// <summary>Build a detached <see cref="StrataElement"/>; the caller wires children via
    /// <see cref="StrataElement.Add"/>.</summary>
    /// <param name="kind">The element kind (e.g. <c>Text</c>, <c>Button</c>, <c>Graph</c>).</param>
    /// <param name="id">The element id; <see langword="null"/>, empty or whitespace means none.</param>
    /// <param name="classes">Class names (blank ones are dropped), or <see langword="null"/> for none.</param>
    /// <param name="attributes">Initial attributes (copied), or <see langword="null"/> for none.</param>
    /// <returns>A new element with no parent and no children.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="kind"/> is <see langword="null"/>.</exception>
    public static StrataElement Create(
        string kind,
        string? id = null,
        string[]? classes = null,
        IDictionary<string, object?>? attributes = null)
        => new(kind, string.IsNullOrWhiteSpace(id) ? null : id, classes, attributes);
}
