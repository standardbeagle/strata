namespace Strata.Core.Properties;

/// <summary>
/// What a shorthand's <see cref="IPropertyDescriptor.Parse"/> returns: the value it gives each
/// longhand. A stylesheet parser stores the longhands, never this.
/// </summary>
public sealed class ShorthandValue : IPropertyValue
{
    /// <summary>Create a shorthand value from one value per longhand.</summary>
    /// <param name="longhands">Each longhand's name and value, in the shorthand's order. Kept, not copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="longhands"/> is <see langword="null"/>.</exception>
    public ShorthandValue(IReadOnlyList<KeyValuePair<string, IPropertyValue>> longhands)
    {
        ArgumentNullException.ThrowIfNull(longhands);
        Longhands = longhands;
    }

    /// <summary>The value for each longhand, in the shorthand's order.</summary>
    public IReadOnlyList<KeyValuePair<string, IPropertyValue>> Longhands { get; }

    /// <inheritdoc/>
    public Type Type => typeof(ShorthandValue);
}

/// <summary>
/// A box-edge shorthand such as <c>padding</c> or <c>margin</c> (CSS Box 4 §4.2): one to four
/// space-separated values for the top, right, bottom and left longhands. One value sets all four
/// sides; two set top/bottom then right/left; three set top, right/left, bottom; four set top,
/// right, bottom, left (clockwise). Each value is parsed by its side's descriptor.
/// </summary>
public sealed class BoxShorthandPropertyDescriptor : IShorthandPropertyDescriptor
{
    private readonly IPropertyDescriptor[] _sides;

    /// <summary>Create a box shorthand over its four side longhands.</summary>
    /// <param name="name">The shorthand's property name (e.g. <c>padding</c>).</param>
    /// <param name="top">The top side's descriptor.</param>
    /// <param name="right">The right side's descriptor.</param>
    /// <param name="bottom">The bottom side's descriptor.</param>
    /// <param name="left">The left side's descriptor.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public BoxShorthandPropertyDescriptor(
        string name,
        IPropertyDescriptor top,
        IPropertyDescriptor right,
        IPropertyDescriptor bottom,
        IPropertyDescriptor left)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(top);
        ArgumentNullException.ThrowIfNull(right);
        ArgumentNullException.ThrowIfNull(bottom);
        ArgumentNullException.ThrowIfNull(left);
        Name = name;
        _sides = [top, right, bottom, left];
        Longhands = [top.Name, right.Name, bottom.Name, left.Name];
        Initial = new ShorthandValue(_sides.Select(s => new KeyValuePair<string, IPropertyValue>(s.Name, s.Initial)).ToArray());
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <inheritdoc/>
    public IReadOnlyList<string> Longhands { get; }

    /// <inheritdoc/>
    public Type ValueType => typeof(ShorthandValue);

    /// <inheritdoc/>
    public bool Inherits => false;

    /// <inheritdoc/>
    public IPropertyValue Initial { get; }

    /// <inheritdoc/>
    public IPropertyValue Parse(ReadOnlySpan<char> source) => new ShorthandValue(Expand(source));

    /// <inheritdoc/>
    /// <exception cref="FormatException">There are not 1 to 4 values, or a side's descriptor rejects its value.</exception>
    public IReadOnlyList<KeyValuePair<string, IPropertyValue>> Expand(ReadOnlySpan<char> source)
    {
        var tokens = ShorthandTokens.Split(source);
        if (tokens.Count is < 1 or > 4)
        {
            throw new FormatException($"'{Name}' takes 1 to 4 values, not {tokens.Count}.");
        }

        // Which token each side (top, right, bottom, left) takes.
        int[] pick = tokens.Count switch
        {
            1 => [0, 0, 0, 0],
            2 => [0, 1, 0, 1],
            3 => [0, 1, 2, 1],
            _ => [0, 1, 2, 3],
        };

        var result = new KeyValuePair<string, IPropertyValue>[4];
        for (var side = 0; side < 4; side++)
        {
            result[side] = new(_sides[side].Name, _sides[side].Parse(tokens[pick[side]].AsSpan()));
        }

        return result;
    }
}

/// <summary>Splitting a shorthand's value into its component values.</summary>
public static class ShorthandTokens
{
    /// <summary>
    /// Split <paramref name="source"/> at whitespace outside parentheses and quotes, so
    /// <c>rgb(1, 2, 3) solid</c> is two values.
    /// </summary>
    /// <param name="source">The shorthand's value.</param>
    /// <returns>The values in order; empty for blank text. An unbalanced quote or parenthesis runs to
    /// the end of the text.</returns>
    public static IReadOnlyList<string> Split(ReadOnlySpan<char> source)
    {
        var tokens = new List<string>();
        var depth = 0;
        var start = -1;
        char quote = '\0';
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            if (quote != '\0')
            {
                if (c == '\\')
                {
                    i++;
                }
                else if (c == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (char.IsWhiteSpace(c) && depth == 0)
            {
                if (start >= 0)
                {
                    tokens.Add(source[start..i].ToString());
                    start = -1;
                }

                continue;
            }

            if (start < 0)
            {
                start = i;
            }

            switch (c)
            {
                case '(':
                    depth++;
                    break;
                case ')' when depth > 0:
                    depth--;
                    break;
                case '"' or '\'':
                    quote = c;
                    break;
            }
        }

        if (start >= 0)
        {
            tokens.Add(source[start..].ToString());
        }

        return tokens;
    }
}
