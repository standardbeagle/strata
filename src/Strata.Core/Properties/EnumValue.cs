namespace Strata.Core.Properties;

/// <summary>An enum-string property value (e.g. <c>display: flex</c>, <c>display: grid</c>).</summary>
/// <param name="Value">The keyword, in the allowed value's own spelling (compare ordinally).</param>
public readonly record struct EnumValue(string Value) : IPropertyValue
{
    /// <inheritdoc/>
    public Type Type => typeof(string);
}

/// <summary>
/// Descriptor for a property whose values are drawn from a fixed, case-insensitive set
/// of identifiers (e.g. <c>display: block | flex | grid | none</c>).
/// </summary>
/// <remarks>
/// A parsed value is always the allowed value's own spelling (<c>BOLD</c> parses to
/// <c>bold</c>), so projections can compare ordinally. Optional aliases map other spellings —
/// e.g. CSS's <c>line-through</c> or <c>700</c> — onto an allowed value.
/// </remarks>
public sealed class EnumPropertyDescriptor : IPropertyDescriptor
{
    private readonly Dictionary<string, string> _canonical;
    private readonly string[] _allowedInOrder;

    /// <summary>Create an enum descriptor.</summary>
    /// <param name="name">The property name.</param>
    /// <param name="initial">The initial value: an allowed value or an alias of one, in any case.</param>
    /// <param name="inherits">Whether the property inherits.</param>
    /// <param name="allowedValues">The allowed values, compared ASCII case-insensitively. The first
    /// spelling of each is the one a parsed value carries.</param>
    /// <param name="aliases">Other spellings the parser accepts, each mapped to an allowed value
    /// (e.g. <c>700</c> → <c>bold</c>), or <see langword="null"/> for none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/>, <paramref name="initial"/> or
    /// <paramref name="allowedValues"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An alias targets a value that is not allowed, or
    /// <paramref name="initial"/> is neither an allowed value nor an alias of one.</exception>
    public EnumPropertyDescriptor(
        string name,
        string initial,
        bool inherits,
        IEnumerable<string> allowedValues,
        IReadOnlyDictionary<string, string>? aliases = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentNullException.ThrowIfNull(allowedValues);
        Name = name;
        _allowedInOrder = allowedValues.ToArray();
        _canonical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in _allowedInOrder)
        {
            _canonical.TryAdd(value, value);
        }

        if (aliases is not null)
        {
            foreach (var (alias, target) in aliases)
            {
                if (!_canonical.TryGetValue(target, out var canonicalTarget))
                {
                    throw new ArgumentException(
                        $"Alias '{alias}' targets '{target}', which is not an allowed value for '{name}'.", nameof(aliases));
                }

                _canonical.TryAdd(alias, canonicalTarget);
            }
        }

        if (!_canonical.TryGetValue(initial, out var canonicalInitial) || !_allowedInOrder.Contains(canonicalInitial))
        {
            throw new ArgumentException(
                $"Initial value '{initial}' is not in the allowed set for '{name}'.", nameof(initial));
        }

        Initial = new EnumValue(canonicalInitial);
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
    /// <exception cref="FormatException"><paramref name="source"/> is neither an allowed value nor an alias.</exception>
    public IPropertyValue Parse(ReadOnlySpan<char> source)
    {
        var t = source.Trim().ToString();
        if (!_canonical.TryGetValue(t, out var canonical))
        {
            throw new FormatException(
                $"'{t}' is not a valid value for '{Name}'. Allowed: {string.Join(", ", _allowedInOrder)}.");
        }

        return new EnumValue(canonical);
    }
}
