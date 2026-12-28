using System.Collections.Immutable;

namespace Strata.Core.Properties;

/// <summary>
/// A grid track list: the space-separated sizes for <c>grid-template-columns</c> or
/// <c>grid-template-rows</c> (e.g. <c>10 1fr 20%</c>). Each entry is a <see cref="LengthValue"/>,
/// so cells, <c>fr</c>, <c>%</c>, and <c>auto</c> are all expressible per track.
/// </summary>
/// <param name="Tracks">The track sizes, in order.</param>
public readonly record struct TrackListValue(ImmutableArray<LengthValue> Tracks) : IPropertyValue
{
    /// <summary>An empty track list (no explicit grid template).</summary>
    public static TrackListValue Empty { get; } = new(ImmutableArray<LengthValue>.Empty);

    /// <inheritdoc/>
    public Type Type => typeof(ImmutableArray<LengthValue>);
}

/// <summary>
/// Descriptor for a grid track-list property. Parses space-separated length tokens, reusing
/// the <see cref="LengthValue"/> grammar (cells, <c>%</c>, <c>fr</c>, <c>auto</c>) for each.
/// </summary>
public sealed class TrackListPropertyDescriptor : IPropertyDescriptor
{
    // A throwaway length descriptor purely to reuse its single-token parse grammar.
    private readonly LengthPropertyDescriptor _trackParser;

    /// <summary>Create a track-list descriptor with an empty initial value. It does not inherit.</summary>
    /// <param name="name">The property name.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    public TrackListPropertyDescriptor(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        Name = name;
        _trackParser = new LengthPropertyDescriptor(name, LengthValue.Auto, inherits: false, LengthSyntax.Fr);
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <inheritdoc/>
    public Type ValueType => typeof(ImmutableArray<LengthValue>);

    /// <inheritdoc/>
    public bool Inherits => false;

    /// <inheritdoc/>
    public IPropertyValue Initial => TrackListValue.Empty;

    /// <inheritdoc/>
    /// <remarks>Empty text and <c>none</c> (ASCII case-insensitive, as every CSS keyword) parse to
    /// <see cref="TrackListValue.Empty"/>.</remarks>
    /// <exception cref="FormatException">A track is not a non-negative length (cells, <c>%</c>,
    /// <c>fr</c> or <c>auto</c>).</exception>
    public IPropertyValue Parse(ReadOnlySpan<char> source)
    {
        var text = source.Trim();
        if (text.IsEmpty || text.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return TrackListValue.Empty;
        }

        var builder = ImmutableArray.CreateBuilder<LengthValue>();
        var i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            if (i >= text.Length)
            {
                break;
            }

            var start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            var token = text[start..i];
            builder.Add((LengthValue)_trackParser.Parse(token));
        }

        return new TrackListValue(builder.ToImmutable());
    }
}
