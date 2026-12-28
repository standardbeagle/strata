namespace Strata;

/// <summary>
/// Parses textual selector source for a specific language (CSS subset, JSONPath, etc.)
/// into <see cref="ISelector"/> instances. New languages are added by implementing this
/// interface in a separate package; core never references concrete languages.
/// </summary>
public interface ISelectorLanguage
{
    /// <summary>Unique, stable name of this selector language (e.g. <c>"css"</c>, <c>"jsonpath"</c>).</summary>
    string Name { get; }

    /// <summary>
    /// Parse selector source for this language. Implementations MUST throw on syntactically
    /// invalid input rather than producing a never-matching selector.
    /// </summary>
    /// <param name="source">The selector text.</param>
    /// <returns>The compiled selector.</returns>
    /// <exception cref="FormatException"><paramref name="source"/> is not a valid selector in this
    /// language (implementations may throw a subclass that carries the position).</exception>
    ISelector Parse(string source);
}

/// <summary>
/// A compiled selector. Selectors are evaluated against tree nodes to determine which
/// rules apply during cascade. Selectors are immutable, thread-safe, and cacheable.
/// </summary>
public interface ISelector
{
    /// <summary>Selector specificity, ordered lexicographically by <c>(A, B, C)</c>.</summary>
    Specificity Specificity { get; }

    /// <summary>
    /// Does this selector match the given node? On a positive match, populates
    /// <paramref name="context"/> with any captures the selector produced.
    /// </summary>
    /// <param name="node">The candidate node.</param>
    /// <param name="context">The captures on a match; <see cref="MatchContext.Empty"/> or default otherwise.</param>
    /// <returns><see langword="true"/> when the selector matches <paramref name="node"/>.</returns>
    bool Matches(ITreeNode node, out MatchContext context);

    /// <summary>
    /// Enumerate all nodes in the tree rooted at <paramref name="root"/> that this selector
    /// matches. Order is selector-defined but MUST be deterministic for a given input tree.
    /// </summary>
    /// <param name="root">The root of the tree to search (itself a candidate).</param>
    /// <returns>Each matching node with its captures.</returns>
    IEnumerable<Match> Find(ITreeNode root);
}

/// <summary>
/// CSS-style selector specificity, ordered lexicographically as
/// <c>(A: ids, B: classes + attributes + pseudo-classes, C: types)</c>.
/// </summary>
/// <param name="A">The count of id selectors.</param>
/// <param name="B">The count of class, attribute and pseudo-class selectors.</param>
/// <param name="C">The count of type selectors.</param>
public readonly record struct Specificity(int A, int B, int C) : IComparable<Specificity>
{
    /// <summary>Zero specificity (used for universal selector and <c>:where(...)</c>).</summary>
    public static Specificity Zero => default;

    /// <summary>Compares two specificities lexicographically on <c>(A, B, C)</c>.</summary>
    /// <param name="other">The specificity to compare with.</param>
    /// <returns>Negative when this is lower than <paramref name="other"/>, zero when equal,
    /// positive when higher.</returns>
    public int CompareTo(Specificity other)
    {
        // Component-wise, not by subtraction: A - other.A overflows for counts of opposite sign
        // near int.MinValue/MaxValue and would order them backwards.
        var a = A.CompareTo(other.A);
        if (a != 0)
        {
            return a;
        }

        var b = B.CompareTo(other.B);
        return b != 0 ? b : C.CompareTo(other.C);
    }

    /// <summary>Component-wise specificity addition.</summary>
    /// <param name="x">The first specificity.</param>
    /// <param name="y">The second specificity.</param>
    /// <returns><c>(x.A + y.A, x.B + y.B, x.C + y.C)</c>.</returns>
    public static Specificity operator +(Specificity x, Specificity y)
        => new(x.A + y.A, x.B + y.B, x.C + y.C);

    /// <summary>Whether <paramref name="x"/> is lower than <paramref name="y"/>, compared
    /// lexicographically on <c>(A, B, C)</c>.</summary>
    /// <param name="x">The left operand.</param>
    /// <param name="y">The right operand.</param>
    /// <returns>The comparison's result.</returns>
    public static bool operator <(Specificity x, Specificity y) => x.CompareTo(y) < 0;

    /// <summary>Whether <paramref name="x"/> is higher than <paramref name="y"/>, compared
    /// lexicographically on <c>(A, B, C)</c>.</summary>
    /// <param name="x">The left operand.</param>
    /// <param name="y">The right operand.</param>
    /// <returns>The comparison's result.</returns>
    public static bool operator >(Specificity x, Specificity y) => x.CompareTo(y) > 0;

    /// <summary>Whether <paramref name="x"/> is lower than or equal to <paramref name="y"/>, compared
    /// lexicographically on <c>(A, B, C)</c>.</summary>
    /// <param name="x">The left operand.</param>
    /// <param name="y">The right operand.</param>
    /// <returns>The comparison's result.</returns>
    public static bool operator <=(Specificity x, Specificity y) => x.CompareTo(y) <= 0;

    /// <summary>Whether <paramref name="x"/> is higher than or equal to <paramref name="y"/>, compared
    /// lexicographically on <c>(A, B, C)</c>.</summary>
    /// <param name="x">The left operand.</param>
    /// <param name="y">The right operand.</param>
    /// <returns>The comparison's result.</returns>
    public static bool operator >=(Specificity x, Specificity y) => x.CompareTo(y) >= 0;
}

/// <summary>A node that matched a selector together with any captures the selector produced.</summary>
/// <param name="Node">The matching node.</param>
/// <param name="Context">The captures the selector produced for it.</param>
public readonly record struct Match(ITreeNode Node, MatchContext Context);

/// <summary>
/// Per-match captures. Selector languages with wildcards or predicates surface captured
/// values here so projections can read them (e.g. routing parameters from JSONPath).
/// </summary>
/// <remarks>Equality is reference equality of <see cref="Captures"/>: two contexts with equal but
/// separate dictionaries are not equal. A <c>default</c> instance has empty captures and equals
/// <see cref="Empty"/>.</remarks>
public readonly struct MatchContext : IEquatable<MatchContext>
{
    /// <summary>An empty <see cref="MatchContext"/> with no captures.</summary>
    public static MatchContext Empty { get; } = new() { Captures = EmptyCaptures.Instance };

    private readonly IReadOnlyDictionary<string, object?>? _captures;

    /// <summary>Captured key/value pairs produced by selector matching. Never
    /// <see langword="null"/>: empty for <c>default</c>, <see cref="Empty"/>, and a context
    /// initialised with <see langword="null"/>.</summary>
    public required IReadOnlyDictionary<string, object?> Captures
    {
        get => _captures ?? EmptyCaptures.Instance;
        init => _captures = value;
    }

    /// <inheritdoc/>
    public bool Equals(MatchContext other) => ReferenceEquals(Captures, other.Captures);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is MatchContext other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Captures);

    /// <summary>Reference equality on the captures dictionary.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when both share the same captures instance.</returns>
    public static bool operator ==(MatchContext left, MatchContext right) => left.Equals(right);

    /// <summary>Reference inequality on the captures dictionary.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the captures instances differ.</returns>
    public static bool operator !=(MatchContext left, MatchContext right) => !left.Equals(right);
}

internal sealed class EmptyCaptures : IReadOnlyDictionary<string, object?>
{
    public static readonly EmptyCaptures Instance = new();

    private EmptyCaptures() { }

    public object? this[string key] => throw new KeyNotFoundException(key);

    public IEnumerable<string> Keys => Array.Empty<string>();

    public IEnumerable<object?> Values => Array.Empty<object?>();

    public int Count => 0;

    public bool ContainsKey(string key) => false;

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator()
        => System.Linq.Enumerable.Empty<KeyValuePair<string, object?>>().GetEnumerator();

    public bool TryGetValue(string key, out object? value)
    {
        value = null;
        return false;
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
