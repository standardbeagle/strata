namespace Strata.JsonPath;

/// <summary>
/// The JSONPath (RFC 9535) <see cref="ISelectorLanguage"/>, backed by JsonPath.Net.
/// </summary>
/// <remarks>
/// Registered alongside <c>CssSelectorLanguage</c> to demonstrate that the cascade engine is
/// selector-language agnostic: the same rules/cascade pipeline consumes selectors from either
/// language. See docs/04-plan.md §Phase 9.
/// <para>Stateless: one instance may parse on several threads at once.</para>
/// </remarks>
public sealed class JsonPathSelectorLanguage : ISelectorLanguage
{
    /// <inheritdoc/>
    public string Name => "jsonpath";

    /// <inheritdoc/>
    /// <returns>A <see cref="JsonPathSelector"/>.</returns>
    /// <remarks>
    /// Safe for untrusted input: any text either parses or throws a
    /// <see cref="FormatException"/>. A path is rejected when it nests <c>(</c>/<c>[</c> more than
    /// 12 deep, has more than 2 descendant segments (<c>..</c>), more than 64 logical operators,
    /// more than 128 segments, or bracketed selector lists whose sizes multiply past 16, so its
    /// parse and evaluation stay bounded. The first call replaces JsonPath.Net's <c>match()</c>
    /// and <c>search()</c>, process-wide, with the same functions on the linear-time
    /// <see cref="System.Text.RegularExpressions.RegexOptions.NonBacktracking"/> engine; an
    /// invalid pattern makes them false (RFC 9535) instead of throwing during evaluation.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException">
    /// <paramref name="source"/> is not a syntactically valid JSONPath, or exceeds a limit above.
    /// Per the <see cref="ISelectorLanguage.Parse(string)"/> contract, invalid input throws rather
    /// than producing a never-matching selector.
    /// </exception>
    public ISelector Parse(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var path = JsonPathGuard.Parse(source);
        return new JsonPathSelector(source, path, JsonPathSpecificity.Compute(path));
    }
}
