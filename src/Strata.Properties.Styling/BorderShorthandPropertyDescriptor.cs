using System.Globalization;
using Strata.Core.Properties;

namespace Strata.Properties.Styling;

/// <summary>
/// The <c>border</c> shorthand (CSS Backgrounds 3 §4.4): <c>&lt;line-width&gt; || &lt;line-style&gt;
/// || &lt;color&gt;</c>, each at most once, in any order. It sets <c>border-style</c> and
/// <c>border-color</c>; one it omits is reset to its initial value (<c>none</c>,
/// <c>transparent</c>). A terminal border is one cell wide, so a width (<c>thin</c>,
/// <c>medium</c>, <c>thick</c>, or a non-negative number of cells) is accepted and changes
/// nothing, except that a width of 0 draws no border, as in CSS: the style becomes <c>none</c>.
/// </summary>
public sealed class BorderShorthandPropertyDescriptor : IShorthandPropertyDescriptor
{
    private static readonly string[] WidthKeywords = ["thin", "medium", "thick"];

    private readonly IPropertyDescriptor _style;
    private readonly IPropertyDescriptor _color;

    /// <summary>Create the shorthand over its style and color longhands.</summary>
    /// <param name="name">The shorthand's property name (<c>border</c>).</param>
    /// <param name="style">The style longhand; each token is tried against its parser first, and
    /// <c>none</c> must parse with it (a zero width sets it).</param>
    /// <param name="color">The color longhand.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public BorderShorthandPropertyDescriptor(string name, IPropertyDescriptor style, IPropertyDescriptor color)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(color);
        Name = name;
        _style = style;
        _color = color;
        Longhands = [style.Name, color.Name];
        Initial = new ShorthandValue(
        [
            new(style.Name, style.Initial),
            new(color.Name, color.Initial),
        ]);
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
    public IReadOnlyList<KeyValuePair<string, IPropertyValue>> Expand(ReadOnlySpan<char> source)
    {
        var tokens = ShorthandTokens.Split(source);
        if (tokens.Count is < 1 or > 3)
        {
            throw new FormatException($"'{Name}' takes a style, a color and a width, each at most once.");
        }

        IPropertyValue? style = null;
        IPropertyValue? color = null;
        double? width = null;
        foreach (var token in tokens)
        {
            if (style is null && TryParse(_style, token, out var s))
            {
                style = s;
            }
            else if (width is null && TryParseWidth(token, out var w))
            {
                width = w;
            }
            else if (color is null && TryParse(_color, token, out var c))
            {
                color = c;
            }
            else
            {
                throw new FormatException($"'{token}' is not a border style, color or width, or repeats one.");
            }
        }

        if (width == 0)
        {
            style = _style.Parse("none");
        }

        return
        [
            new(_style.Name, style ?? _style.Initial),
            new(_color.Name, color ?? _color.Initial),
        ];
    }

    private static bool TryParse(IPropertyDescriptor descriptor, string token, out IPropertyValue value)
    {
        try
        {
            value = descriptor.Parse(token);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException)
        {
            value = null!;
            return false;
        }
    }

    private static bool TryParseWidth(string token, out double width)
    {
        foreach (var keyword in WidthKeywords)
        {
            if (string.Equals(token, keyword, StringComparison.OrdinalIgnoreCase))
            {
                width = 1;
                return true;
            }
        }

        return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out width)
            && double.IsFinite(width) && width >= 0;
    }
}
