namespace Strata.Core.Properties;

/// <summary>A plain string property value.</summary>
/// <param name="Text">The text, with one pair of surrounding quotes removed when parsed.</param>
public readonly record struct StringValue(string Text) : IPropertyValue
{
    /// <inheritdoc/>
    public Type Type => typeof(string);
}

/// <summary>Descriptor for string-valued properties.</summary>
public sealed class StringPropertyDescriptor : IPropertyDescriptor
{
    /// <summary>Create a string property descriptor. Parsing never fails: the value is trimmed and one
    /// pair of matching surrounding quotes (<c>"</c> or <c>'</c>) is removed.</summary>
    /// <param name="name">The property name.</param>
    /// <param name="initial">The initial text.</param>
    /// <param name="inherits">Whether the property inherits.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="initial"/> is
    /// <see langword="null"/>.</exception>
    public StringPropertyDescriptor(string name, string initial, bool inherits)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(initial);
        Name = name;
        Initial = new StringValue(initial);
        Inherits = inherits;
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <inheritdoc/>
    public Type ValueType => typeof(string);

    /// <inheritdoc/>
    public bool Inherits { get; }

    /// <inheritdoc/>
    public IPropertyValue Initial { get; }

    /// <inheritdoc/>
    public IPropertyValue Parse(ReadOnlySpan<char> source)
    {
        var trimmed = source.Trim();

        // Strip surrounding quotes if present.
        if (trimmed.Length >= 2)
        {
            var q = trimmed[0];
            if ((q == '"' || q == '\'') && trimmed[^1] == q)
            {
                return new StringValue(trimmed[1..^1].ToString());
            }
        }

        return new StringValue(trimmed.ToString());
    }
}
