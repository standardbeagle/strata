using System.Globalization;

namespace Strata.Core.Properties;

/// <summary>Discriminator for the unit of a <see cref="LengthValue"/>.</summary>
public enum LengthUnit
{
    /// <summary>Auto-sized.</summary>
    Auto,

    /// <summary>Integer terminal cells.</summary>
    Cells,

    /// <summary>Percentage of available space (0..100).</summary>
    Percent,

    /// <summary>Flex/grid fraction unit.</summary>
    Fr,
}

/// <summary>
/// A length value in terminal cells, percentage, fr-units, or <c>auto</c>.
/// </summary>
/// <param name="Value">The amount; 0 for <see cref="LengthUnit.Auto"/>, 0–100 (not 0–1) for a percentage.</param>
/// <param name="Unit">The unit <paramref name="Value"/> is in.</param>
public readonly record struct LengthValue(double Value, LengthUnit Unit) : IPropertyValue
{
    /// <summary>Auto-sized length.</summary>
    public static LengthValue Auto { get; } = new(0, LengthUnit.Auto);

    /// <inheritdoc/>
    public Type Type => typeof(LengthValue);
}

/// <summary>Which optional forms a <see cref="LengthPropertyDescriptor"/> accepts.</summary>
[Flags]
public enum LengthSyntax
{
    /// <summary>Only non-negative cells, percentages and <c>auto</c>.</summary>
    None = 0,

    /// <summary>Negative values (<c>margin: -1</c>, <c>left: -2</c>).</summary>
    Negative = 1,

    /// <summary>The <c>fr</c> unit (grid track lists).</summary>
    Fr = 2,

    /// <summary>The <c>none</c> keyword, read as <see cref="LengthValue.Auto"/> (<c>max-width: none</c>).</summary>
    NoneKeyword = 4,

    /// <summary>Reject <c>auto</c>, which every other length accepts: CSS gives <c>padding</c> no
    /// <c>auto</c> value.</summary>
    NoAuto = 8,
}

/// <summary>Descriptor for length-valued properties.</summary>
public sealed class LengthPropertyDescriptor : IPropertyDescriptor
{
    private readonly LengthSyntax _syntax;

    /// <summary>
    /// Create a length descriptor that accepts the forms in <paramref name="syntax"/> plus
    /// non-negative cells, percentages and <c>auto</c> (unless <see cref="LengthSyntax.NoAuto"/>),
    /// which every length takes. A value outside
    /// them (<c>width: -5</c>, <c>width: 1fr</c>) makes <see cref="Parse"/> throw, so a stylesheet
    /// parser drops the declaration with a diagnostic rather than applying it as something else.
    /// </summary>
    /// <param name="name">The property name.</param>
    /// <param name="initial">The initial value.</param>
    /// <param name="inherits">Whether the property inherits.</param>
    /// <param name="syntax">The optional forms accepted. The default,
    /// <see cref="LengthSyntax.Negative"/> | <see cref="LengthSyntax.Fr"/>, accepts every form but
    /// the <c>none</c> keyword.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    public LengthPropertyDescriptor(
        string name,
        LengthValue initial,
        bool inherits,
        LengthSyntax syntax = LengthSyntax.Negative | LengthSyntax.Fr)
    {
        ArgumentNullException.ThrowIfNull(name);
        Name = name;
        Initial = initial;
        Inherits = inherits;
        _syntax = syntax;
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <inheritdoc/>
    public Type ValueType => typeof(LengthValue);

    /// <inheritdoc/>
    public bool Inherits { get; }

    /// <inheritdoc/>
    public IPropertyValue Initial { get; }

    /// <inheritdoc/>
    /// <exception cref="FormatException"><paramref name="source"/> is not a finite number with an
    /// optional <c>%</c> or <c>fr</c> suffix, <c>auto</c>, or a form the descriptor's syntax excludes
    /// (a negative value, <c>fr</c>, <c>none</c>, <c>auto</c>).</exception>
    public IPropertyValue Parse(ReadOnlySpan<char> source)
    {
        var t = source.Trim();
        if (t.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            return (_syntax & LengthSyntax.NoAuto) == 0
                ? LengthValue.Auto
                : throw new FormatException($"'{t}': '{Name}' does not take 'auto'.");
        }

        if ((_syntax & LengthSyntax.NoneKeyword) != 0 && t.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return LengthValue.Auto;
        }

        LengthValue value;

        // Recognized suffixes: %, fr. Otherwise plain cells.
        if (t.Length > 0 && t[^1] == '%')
        {
            value = new LengthValue(ParseNumber(t[..^1].Trim(), Name), LengthUnit.Percent);
        }
        else if (t.Length > 2 && t.EndsWith("fr", StringComparison.OrdinalIgnoreCase))
        {
            if ((_syntax & LengthSyntax.Fr) == 0)
            {
                throw new FormatException($"'{t}': 'fr' is only valid in a grid track list, not in '{Name}'.");
            }

            value = new LengthValue(ParseNumber(t[..^2].Trim(), Name), LengthUnit.Fr);
        }
        else
        {
            value = new LengthValue(ParseNumber(t, Name), LengthUnit.Cells);
        }

        if (value.Value < 0 && (_syntax & LengthSyntax.Negative) == 0)
        {
            throw new FormatException($"'{t}': '{Name}' cannot be negative.");
        }

        return value;
    }

    private static double ParseNumber(ReadOnlySpan<char> s, string property)
    {
        // double.TryParse also takes "NaN" and "Infinity", which are not CSS numbers.
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v))
        {
            throw new FormatException($"'{s}' is not a valid length for property '{property}'.");
        }

        return v;
    }
}
