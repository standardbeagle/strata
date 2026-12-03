using System.Diagnostics.CodeAnalysis;

namespace Strata;

/// <summary>
/// Describes a single property name in the cascade: its value type, parser, initial value,
/// and whether it inherits to descendants when no local declaration matches.
/// </summary>
public interface IPropertyDescriptor
{
    /// <summary>Property name. Case-sensitive. Lowercase by convention.</summary>
    string Name { get; }

    /// <summary>The CLR type of values produced by <see cref="Parse"/>.</summary>
    Type ValueType { get; }

    /// <summary>
    /// Whether this property cascades to descendants when no local declaration is present.
    /// </summary>
    bool Inherits { get; }

    /// <summary>The initial (default) value when no rule declares this property.</summary>
    IPropertyValue Initial { get; }

    /// <summary>Parse a textual value into the typed representation.</summary>
    /// <param name="source">The declared value, without the property name or <c>!important</c>.</param>
    /// <returns>The parsed value, whose type is described by <see cref="IPropertyDescriptor.ValueType"/>.</returns>
    /// <exception cref="FormatException"><paramref name="source"/> is not a valid value for this
    /// property. A stylesheet parser reports it and drops the declaration.</exception>
    IPropertyValue Parse(ReadOnlySpan<char> source);
}

/// <summary>
/// A typed property value. Implementations MUST be value types or interned reference types;
/// allocating per-cascade is forbidden for built-in property types (NFR-3).
/// </summary>
public interface IPropertyValue
{
    /// <summary>The CLR type of the underlying value.</summary>
    Type Type { get; }
}

/// <summary>
/// Registry of property descriptors keyed by property name. Selector languages and projections
/// consult the registry to parse and validate declarations.
/// </summary>
/// <remarks>Implementations need not be thread-safe for writes; register every descriptor before
/// the registry is shared with parsers and cascades.</remarks>
public interface IPropertyRegistry
{
    /// <summary>Register a property descriptor. Duplicate names overwrite; callers warn first.</summary>
    /// <param name="descriptor">The descriptor, registered under its <see cref="IPropertyDescriptor.Name"/>.</param>
    void Register(IPropertyDescriptor descriptor);

    /// <summary>Look up a descriptor by property name.</summary>
    /// <param name="name">The property name.</param>
    /// <param name="descriptor">The descriptor when found; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when a descriptor is registered under <paramref name="name"/>.</returns>
    bool TryGet(string name, [NotNullWhen(true)] out IPropertyDescriptor? descriptor);

    /// <summary>All registered descriptors.</summary>
    IEnumerable<IPropertyDescriptor> All { get; }
}

/// <summary>The CSS-wide keywords (CSS Cascade 4 §7.3), valid as the value of every property.</summary>
public enum CascadeKeyword
{
    /// <summary><c>initial</c>: the property's initial value.</summary>
    Initial,

    /// <summary><c>inherit</c>: the parent's computed value (the initial value at the root), for any property.</summary>
    Inherit,

    /// <summary><c>unset</c>: <c>inherit</c> for an inherited property, <c>initial</c> for any other.</summary>
    Unset,

    /// <summary>
    /// <c>revert</c>: roll back to the previous cascade origin. Strata has a single origin, so
    /// there is nothing to roll back to and it acts as <c>unset</c>, as a browser's author-origin
    /// <c>revert</c> does when no user-agent or user style sets the property.
    /// </summary>
    Revert,
}

/// <summary>
/// A declared value that is a CSS-wide keyword. The cascade resolves it when a computed value is
/// read (<see cref="ICascadeResult.GetComputed{TValue}"/>), so a reader never sees this type.
/// </summary>
/// <remarks>The four instances are shared and immutable; compare them by reference or by
/// <see cref="Keyword"/>.</remarks>
public sealed class CascadeKeywordValue : IPropertyValue
{
    private CascadeKeywordValue(CascadeKeyword keyword, string text)
    {
        Keyword = keyword;
        Text = text;
    }

    /// <summary><c>initial</c>.</summary>
    public static CascadeKeywordValue Initial { get; } = new(CascadeKeyword.Initial, "initial");

    /// <summary><c>inherit</c>.</summary>
    public static CascadeKeywordValue Inherit { get; } = new(CascadeKeyword.Inherit, "inherit");

    /// <summary><c>unset</c>.</summary>
    public static CascadeKeywordValue Unset { get; } = new(CascadeKeyword.Unset, "unset");

    /// <summary><c>revert</c>.</summary>
    public static CascadeKeywordValue Revert { get; } = new(CascadeKeyword.Revert, "revert");

    private static readonly CascadeKeywordValue[] All = [Initial, Inherit, Unset, Revert];

    /// <summary>Which keyword this is.</summary>
    public CascadeKeyword Keyword { get; }

    /// <summary>The keyword as CSS spells it.</summary>
    public string Text { get; }

    /// <inheritdoc/>
    public Type Type => typeof(CascadeKeywordValue);

    /// <summary>
    /// Read <paramref name="source"/> as a CSS-wide keyword (ASCII case-insensitive, surrounding
    /// whitespace ignored).
    /// </summary>
    /// <param name="source">The declared value.</param>
    /// <param name="value">The keyword's shared instance when the value is one; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when <paramref name="source"/> is a CSS-wide keyword.</returns>
    public static bool TryParse(ReadOnlySpan<char> source, [NotNullWhen(true)] out CascadeKeywordValue? value)
    {
        var t = source.Trim();
        foreach (var candidate in All)
        {
            if (t.Equals(candidate.Text, StringComparison.OrdinalIgnoreCase))
            {
                value = candidate;
                return true;
            }
        }

        value = null;
        return false;
    }

    /// <summary>
    /// Whether the computed value is the parent's (<see langword="true"/>) or the initial value
    /// (<see langword="false"/>), for a property that does or does not <paramref name="inherit"/>.
    /// </summary>
    /// <param name="inherit">Whether the property the keyword is declared for inherits.</param>
    /// <returns><see langword="true"/> for <c>inherit</c>, and for <c>unset</c> or <c>revert</c> on an
    /// inherited property; otherwise <see langword="false"/>.</returns>
    public bool TakesParentValue(bool inherit)
        => Keyword == CascadeKeyword.Inherit || (inherit && Keyword is CascadeKeyword.Unset or CascadeKeyword.Revert);

    /// <inheritdoc/>
    public override string ToString() => Text;
}

/// <summary>
/// A shorthand property (CSS Cascade 4 §1.2): a declaration of it sets each of its
/// <see cref="Longhands"/> instead, and a longhand it omits is reset to its initial value. A
/// stylesheet parser expands the shorthand into one declaration per longhand, in place, so the
/// longhands cascade on their own and a later <c>padding-left</c> overrides one side of an
/// earlier <c>padding</c>. A CSS-wide keyword given to a shorthand applies to every longhand.
/// </summary>
/// <remarks>The cascade stores only longhands: reading a shorthand's computed value gives its
/// <see cref="IPropertyDescriptor.Initial"/>. Read the longhands.</remarks>
public interface IShorthandPropertyDescriptor : IPropertyDescriptor
{
    /// <summary>The longhand property names this shorthand sets, in the order it sets them.</summary>
    IReadOnlyList<string> Longhands { get; }

    /// <summary>
    /// Parse <paramref name="source"/> into a value for every longhand (each property in
    /// <see cref="Longhands"/> exactly once).
    /// </summary>
    /// <exception cref="FormatException">The value is not valid for this shorthand.</exception>
    IReadOnlyList<KeyValuePair<string, IPropertyValue>> Expand(ReadOnlySpan<char> source);
}
