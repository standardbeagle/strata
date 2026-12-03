namespace Strata.Properties.Styling;

/// <summary>
/// Descriptor for a color-valued property. Values parse with <see cref="ColorValue.Parse"/>.
/// Immutable; safe to share across threads.
/// </summary>
public sealed class ColorPropertyDescriptor : IPropertyDescriptor
{
    /// <summary>Create a color descriptor.</summary>
    /// <param name="name">The property name.</param>
    /// <param name="initial">The value when no rule declares the property.</param>
    /// <param name="inherits">Whether the property inherits.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    public ColorPropertyDescriptor(string name, ColorValue initial, bool inherits)
    {
        ArgumentNullException.ThrowIfNull(name);
        Name = name;
        Initial = initial;
        Inherits = inherits;
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <inheritdoc/>
    public Type ValueType => typeof(ColorValue);

    /// <inheritdoc/>
    public bool Inherits { get; }

    /// <inheritdoc/>
    public IPropertyValue Initial { get; }

    /// <inheritdoc/>
    public IPropertyValue Parse(ReadOnlySpan<char> source) => ColorValue.Parse(source);
}
