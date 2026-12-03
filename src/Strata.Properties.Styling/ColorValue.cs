using System.Globalization;

namespace Strata.Properties.Styling;

/// <summary>
/// An RGBA color, 8 bits per channel. Strata-native — projections (e.g. Spectre.Console)
/// map this onto their own color type and apply terminal downgrade logic.
/// </summary>
/// <remarks>
/// A color written as one of the 16 ANSI names (<c>red</c>, <c>brightblue</c>, <c>gray</c>, …) also
/// carries its palette entry, <see cref="AnsiIndex"/>, so a projection can ask the terminal for that
/// entry and the terminal's own theme decides the shade. Its <see cref="R"/>/<see cref="G"/>/<see cref="B"/>
/// are the VGA values, for a renderer that can only draw RGB. Any other color (a hex value, <c>rgb()</c>,
/// a CSS keyword) has no palette entry, so <c>red</c> and <c>#aa0000</c> are different values.
/// </remarks>
/// <param name="R">Red channel, 0–255.</param>
/// <param name="G">Green channel, 0–255.</param>
/// <param name="B">Blue channel, 0–255.</param>
/// <param name="A">Alpha channel, 0 (transparent) to 255 (opaque, the default).</param>
public readonly record struct ColorValue(byte R, byte G, byte B, byte A = 255) : IPropertyValue
{
    // The ANSI palette entry + 1; 0 (the default) means none, so default(ColorValue) names no entry.
    private readonly byte _ansiSlot;

    private ColorValue(int ansiIndex, (byte R, byte G, byte B) rgb)
        : this(rgb.R, rgb.G, rgb.B)
    {
        _ansiSlot = (byte)(ansiIndex + 1);
    }

    /// <summary>
    /// The ANSI palette entry (0–15: black, red, green, yellow, blue, magenta, cyan, white, then the
    /// bright eight) this color names, or <see langword="null"/> for a color given as RGB.
    /// </summary>
    public int? AnsiIndex => _ansiSlot == 0 ? null : _ansiSlot - 1;

    /// <summary>
    /// The ANSI palette entry <paramref name="index"/> (0–15), with its VGA values as RGB.
    /// </summary>
    /// <param name="index">The palette entry, 0–15.</param>
    /// <returns>An opaque color whose <see cref="AnsiIndex"/> is <paramref name="index"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is below 0 or above 15.</exception>
    public static ColorValue Ansi(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, 15);
        return new ColorValue(index, AnsiVga[index]);
    }

    // The VGA values a terminal's default scheme approximates, by palette entry.
    private static readonly (byte R, byte G, byte B)[] AnsiVga =
    [
        (0, 0, 0), (170, 0, 0), (0, 170, 0), (170, 85, 0),
        (0, 0, 170), (170, 0, 170), (0, 170, 170), (170, 170, 170),
        (85, 85, 85), (255, 85, 85), (85, 255, 85), (255, 255, 85),
        (85, 85, 255), (255, 85, 255), (85, 255, 255), (255, 255, 255),
    ];

    /// <inheritdoc/>
    public Type Type => typeof(ColorValue);

    /// <summary>True when this color is fully opaque.</summary>
    public bool IsOpaque => A == 255;

    /// <summary>Fully transparent (used as the <c>background</c> initial value).</summary>
    public static ColorValue Transparent { get; } = new(0, 0, 0, 0);

    /// <summary>
    /// Parse a color from <c>name</c>, <c>#rgb</c>, <c>#rgba</c>, <c>#rrggbb</c>, <c>#rrggbbaa</c>, or
    /// <c>rgb()</c>/<c>rgba()</c> in either CSS Color 4 syntax: <c>rgb(255, 0, 0, 0.5)</c> or
    /// <c>rgb(100% 0% 0% / 50%)</c>. Out-of-range channels and alpha clamp, as in CSS. Names are
    /// case-insensitive: the 16 ANSI names (<c>red</c>, <c>brightred</c> or <c>bright-red</c>, …)
    /// plus every CSS Color 4 keyword. Other color functions (<c>hsl()</c>, <c>hwb()</c>, …) and
    /// <c>currentColor</c> are not supported and throw.
    /// </summary>
    /// <param name="source">The color text; surrounding whitespace is ignored.</param>
    /// <returns>The parsed color. Only an ANSI name gives a color with an <see cref="AnsiIndex"/>.</returns>
    /// <exception cref="FormatException"><paramref name="source"/> is empty or is not a color this
    /// parser understands.</exception>
    public static ColorValue Parse(ReadOnlySpan<char> source)
    {
        var s = source.Trim();
        if (s.IsEmpty)
        {
            throw new FormatException("Empty color value.");
        }

        if (s[0] == '#')
        {
            return ParseHex(s[1..]);
        }

        if (s.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase) && s[^1] == ')')
        {
            return ParseRgbFunction(s[5..^1]);
        }

        if (s.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && s[^1] == ')')
        {
            return ParseRgbFunction(s[4..^1]);
        }

        if (TryGetNamed(s, out var named))
        {
            return named;
        }

        throw new FormatException($"'{s}' is not a recognized color.");
    }

    private static ColorValue ParseHex(ReadOnlySpan<char> hex)
    {
        switch (hex.Length)
        {
            case 3:
                return new ColorValue(
                    (byte)(Nibble(hex[0]) * 17),
                    (byte)(Nibble(hex[1]) * 17),
                    (byte)(Nibble(hex[2]) * 17));
            case 4:
                return new ColorValue(
                    (byte)(Nibble(hex[0]) * 17),
                    (byte)(Nibble(hex[1]) * 17),
                    (byte)(Nibble(hex[2]) * 17),
                    (byte)(Nibble(hex[3]) * 17));
            case 6:
                return new ColorValue(
                    HexByte(hex[0], hex[1]),
                    HexByte(hex[2], hex[3]),
                    HexByte(hex[4], hex[5]));
            case 8:
                return new ColorValue(
                    HexByte(hex[0], hex[1]),
                    HexByte(hex[2], hex[3]),
                    HexByte(hex[4], hex[5]),
                    HexByte(hex[6], hex[7]));
            default:
                throw new FormatException($"Hex color '#{hex}' must have 3, 4, 6, or 8 digits.");
        }
    }

    // CSS Color 4 rgb()/rgba() (aliases of each other). Two grammars:
    //   legacy: rgb(<number>#{3} [, <alpha>]?) or rgb(<percentage>#{3} [, <alpha>]?), comma-separated;
    //   modern: rgb([<number> | <percentage> | none]{3} [/ [<alpha> | none]]?), space-separated.
    // Channels and alpha out of range clamp (CSS computes rgb(300,0,0) as rgb(255,0,0)); fractional
    // channels round to the nearest integer. Anything else (calc(), NaN, a missing channel) is rejected.
    private static ColorValue ParseRgbFunction(ReadOnlySpan<char> args)
    {
        Span<Range> parts = stackalloc Range[6];
        var legacy = args.Contains(',');
        int count;
        var alphaIndex = -1;
        if (legacy)
        {
            count = args.Split(parts, ',');
            if (count is not (3 or 4))
            {
                throw new FormatException($"rgb() takes 3 channels and an optional alpha, found {count} comma-separated values.");
            }

            if (count == 4)
            {
                alphaIndex = 3;
            }
        }
        else
        {
            var slash = args.IndexOf('/');
            var channels = slash < 0 ? args : args[..slash];
            count = SplitWhitespace(channels, parts);
            if (count != 3)
            {
                throw new FormatException($"rgb() takes 3 channels, found {count}.");
            }

            if (slash >= 0)
            {
                parts[3] = (slash + 1)..args.Length;
                alphaIndex = 3;
            }
        }

        Span<double> rgb = stackalloc double[3];
        var percentages = 0;
        for (var i = 0; i < 3; i++)
        {
            var token = Trim(args[parts[i]]);
            if (!legacy && token.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                rgb[i] = 0;
                continue;
            }

            var isPercent = token.Length > 0 && token[^1] == '%';
            if (isPercent)
            {
                percentages++;
            }

            var number = ParseCssNumber(isPercent ? token[..^1] : token, "rgb() channel");
            rgb[i] = isPercent ? number * 255 / 100 : number;
        }

        if (legacy && percentages is not (0 or 3))
        {
            throw new FormatException("rgb() with commas takes all numbers or all percentages, not a mix.");
        }

        var alpha = alphaIndex < 0 ? 1d : ParseAlpha(Trim(args[parts[alphaIndex]]), allowNone: !legacy);
        return new ColorValue(Channel(rgb[0]), Channel(rgb[1]), Channel(rgb[2]), Channel(alpha * 255));
    }

    private static double ParseAlpha(ReadOnlySpan<char> token, bool allowNone)
    {
        if (allowNone && token.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var isPercent = token.Length > 0 && token[^1] == '%';
        var value = ParseCssNumber(isPercent ? token[..^1] : token, "alpha");
        return isPercent ? value / 100 : value;
    }

    /// <summary>Clamp to 0..255 and round half up (CSS Color 4 §5.1).</summary>
    private static byte Channel(double value) => (byte)Math.Floor(Math.Clamp(value, 0, 255) + 0.5);

    private static int SplitWhitespace(ReadOnlySpan<char> s, Span<Range> parts)
    {
        var count = 0;
        var i = 0;
        while (i < s.Length)
        {
            while (i < s.Length && IsCssWhitespace(s[i]))
            {
                i++;
            }

            if (i == s.Length)
            {
                break;
            }

            var start = i;
            while (i < s.Length && !IsCssWhitespace(s[i]))
            {
                i++;
            }

            if (count == parts.Length)
            {
                return count + 1;
            }

            parts[count++] = start..i;
        }

        return count;
    }

    private static ReadOnlySpan<char> Trim(ReadOnlySpan<char> s)
    {
        var start = 0;
        var end = s.Length;
        while (start < end && IsCssWhitespace(s[start]))
        {
            start++;
        }

        while (end > start && IsCssWhitespace(s[end - 1]))
        {
            end--;
        }

        return s[start..end];
    }

    private static bool IsCssWhitespace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

    /// <summary>
    /// A CSS &lt;number&gt; token (CSS Syntax 3 §4.3.12): optional sign, digits with an optional
    /// fraction (or a fraction alone), optional exponent. No NaN, infinity, hex or trailing dot.
    /// </summary>
    private static double ParseCssNumber(ReadOnlySpan<char> s, string what)
    {
        var i = 0;
        if (i < s.Length && s[i] is '+' or '-')
        {
            i++;
        }

        var intDigits = CountDigits(s, i);
        i += intDigits;
        var fracDigits = 0;
        if (i < s.Length && s[i] == '.')
        {
            fracDigits = CountDigits(s, i + 1);
            if (fracDigits == 0)
            {
                throw new FormatException($"'{s}' is not a valid {what} number.");
            }

            i += 1 + fracDigits;
        }

        if (intDigits + fracDigits == 0)
        {
            throw new FormatException($"'{s}' is not a valid {what} number.");
        }

        if (i < s.Length && s[i] is 'e' or 'E')
        {
            var j = i + 1;
            if (j < s.Length && s[j] is '+' or '-')
            {
                j++;
            }

            var expDigits = CountDigits(s, j);
            if (expDigits > 0)
            {
                i = j + expDigits;
            }
        }

        if (i != s.Length)
        {
            throw new FormatException($"'{s}' is not a valid {what} number.");
        }

        var value = double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!double.IsFinite(value))
        {
            throw new FormatException($"'{s}' is out of range for a {what}.");
        }

        return value;
    }

    private static int CountDigits(ReadOnlySpan<char> s, int start)
    {
        var i = start;
        while (i < s.Length && s[i] is >= '0' and <= '9')
        {
            i++;
        }

        return i - start;
    }

    private static int Nibble(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => throw new FormatException($"'{c}' is not a hex digit."),
    };

    private static byte HexByte(char hi, char lo) => (byte)((Nibble(hi) << 4) | Nibble(lo));

    private static bool TryGetNamed(ReadOnlySpan<char> s, out ColorValue value)
    {
        // CSS keywords are ASCII case-insensitive. "bright-red" is accepted for "brightred".
        Span<char> key = stackalloc char[Math.Min(s.Length, 32)];
        if (s.Length > key.Length)
        {
            value = default;
            return false;
        }

        var length = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = char.ToLowerInvariant(s[i]);
            if (c == '-' && length == "bright".Length && key[..length].SequenceEqual("bright"))
            {
                continue;
            }

            key[length++] = c;
        }

        return Named.TryGetValue(key[..length].ToString(), out value);
    }

    /// <summary>
    /// Named colors. The 16 ANSI names (plus gray/grey) are Strata's terminal palette: each names its
    /// palette entry (<see cref="AnsiIndex"/>) and carries the VGA values a terminal's default scheme
    /// approximates, so <c>red</c> is ANSI red (170,0,0), not CSS red. Every other CSS Color 4 keyword
    /// carries its CSS value and no palette entry.
    /// </summary>
    private static readonly Dictionary<string, ColorValue> Named = new(StringComparer.Ordinal)
    {
        ["black"] = Ansi(0),
        ["red"] = Ansi(1),
        ["green"] = Ansi(2),
        ["yellow"] = Ansi(3),
        ["blue"] = Ansi(4),
        ["magenta"] = Ansi(5),
        ["cyan"] = Ansi(6),
        ["white"] = Ansi(7),
        ["gray"] = Ansi(8),
        ["grey"] = Ansi(8),
        ["brightblack"] = Ansi(8),
        ["brightred"] = Ansi(9),
        ["brightgreen"] = Ansi(10),
        ["brightyellow"] = Ansi(11),
        ["brightblue"] = Ansi(12),
        ["brightmagenta"] = Ansi(13),
        ["brightcyan"] = Ansi(14),
        ["brightwhite"] = Ansi(15),
        ["transparent"] = Transparent,
        ["aliceblue"] = new(240, 248, 255),
        ["antiquewhite"] = new(250, 235, 215),
        ["aqua"] = new(0, 255, 255),
        ["aquamarine"] = new(127, 255, 212),
        ["azure"] = new(240, 255, 255),
        ["beige"] = new(245, 245, 220),
        ["bisque"] = new(255, 228, 196),
        ["blanchedalmond"] = new(255, 235, 205),
        ["blueviolet"] = new(138, 43, 226),
        ["brown"] = new(165, 42, 42),
        ["burlywood"] = new(222, 184, 135),
        ["cadetblue"] = new(95, 158, 160),
        ["chartreuse"] = new(127, 255, 0),
        ["chocolate"] = new(210, 105, 30),
        ["coral"] = new(255, 127, 80),
        ["cornflowerblue"] = new(100, 149, 237),
        ["cornsilk"] = new(255, 248, 220),
        ["crimson"] = new(220, 20, 60),
        ["darkblue"] = new(0, 0, 139),
        ["darkcyan"] = new(0, 139, 139),
        ["darkgoldenrod"] = new(184, 134, 11),
        ["darkgray"] = new(169, 169, 169),
        ["darkgreen"] = new(0, 100, 0),
        ["darkgrey"] = new(169, 169, 169),
        ["darkkhaki"] = new(189, 183, 107),
        ["darkmagenta"] = new(139, 0, 139),
        ["darkolivegreen"] = new(85, 107, 47),
        ["darkorange"] = new(255, 140, 0),
        ["darkorchid"] = new(153, 50, 204),
        ["darkred"] = new(139, 0, 0),
        ["darksalmon"] = new(233, 150, 122),
        ["darkseagreen"] = new(143, 188, 143),
        ["darkslateblue"] = new(72, 61, 139),
        ["darkslategray"] = new(47, 79, 79),
        ["darkslategrey"] = new(47, 79, 79),
        ["darkturquoise"] = new(0, 206, 209),
        ["darkviolet"] = new(148, 0, 211),
        ["deeppink"] = new(255, 20, 147),
        ["deepskyblue"] = new(0, 191, 255),
        ["dimgray"] = new(105, 105, 105),
        ["dimgrey"] = new(105, 105, 105),
        ["dodgerblue"] = new(30, 144, 255),
        ["firebrick"] = new(178, 34, 34),
        ["floralwhite"] = new(255, 250, 240),
        ["forestgreen"] = new(34, 139, 34),
        ["fuchsia"] = new(255, 0, 255),
        ["gainsboro"] = new(220, 220, 220),
        ["ghostwhite"] = new(248, 248, 255),
        ["gold"] = new(255, 215, 0),
        ["goldenrod"] = new(218, 165, 32),
        ["greenyellow"] = new(173, 255, 47),
        ["honeydew"] = new(240, 255, 240),
        ["hotpink"] = new(255, 105, 180),
        ["indianred"] = new(205, 92, 92),
        ["indigo"] = new(75, 0, 130),
        ["ivory"] = new(255, 255, 240),
        ["khaki"] = new(240, 230, 140),
        ["lavender"] = new(230, 230, 250),
        ["lavenderblush"] = new(255, 240, 245),
        ["lawngreen"] = new(124, 252, 0),
        ["lemonchiffon"] = new(255, 250, 205),
        ["lightblue"] = new(173, 216, 230),
        ["lightcoral"] = new(240, 128, 128),
        ["lightcyan"] = new(224, 255, 255),
        ["lightgoldenrodyellow"] = new(250, 250, 210),
        ["lightgray"] = new(211, 211, 211),
        ["lightgreen"] = new(144, 238, 144),
        ["lightgrey"] = new(211, 211, 211),
        ["lightpink"] = new(255, 182, 193),
        ["lightsalmon"] = new(255, 160, 122),
        ["lightseagreen"] = new(32, 178, 170),
        ["lightskyblue"] = new(135, 206, 250),
        ["lightslategray"] = new(119, 136, 153),
        ["lightslategrey"] = new(119, 136, 153),
        ["lightsteelblue"] = new(176, 196, 222),
        ["lightyellow"] = new(255, 255, 224),
        ["lime"] = new(0, 255, 0),
        ["limegreen"] = new(50, 205, 50),
        ["linen"] = new(250, 240, 230),
        ["maroon"] = new(128, 0, 0),
        ["mediumaquamarine"] = new(102, 205, 170),
        ["mediumblue"] = new(0, 0, 205),
        ["mediumorchid"] = new(186, 85, 211),
        ["mediumpurple"] = new(147, 112, 219),
        ["mediumseagreen"] = new(60, 179, 113),
        ["mediumslateblue"] = new(123, 104, 238),
        ["mediumspringgreen"] = new(0, 250, 154),
        ["mediumturquoise"] = new(72, 209, 204),
        ["mediumvioletred"] = new(199, 21, 133),
        ["midnightblue"] = new(25, 25, 112),
        ["mintcream"] = new(245, 255, 250),
        ["mistyrose"] = new(255, 228, 225),
        ["moccasin"] = new(255, 228, 181),
        ["navajowhite"] = new(255, 222, 173),
        ["navy"] = new(0, 0, 128),
        ["oldlace"] = new(253, 245, 230),
        ["olive"] = new(128, 128, 0),
        ["olivedrab"] = new(107, 142, 35),
        ["orange"] = new(255, 165, 0),
        ["orangered"] = new(255, 69, 0),
        ["orchid"] = new(218, 112, 214),
        ["palegoldenrod"] = new(238, 232, 170),
        ["palegreen"] = new(152, 251, 152),
        ["paleturquoise"] = new(175, 238, 238),
        ["palevioletred"] = new(219, 112, 147),
        ["papayawhip"] = new(255, 239, 213),
        ["peachpuff"] = new(255, 218, 185),
        ["peru"] = new(205, 133, 63),
        ["pink"] = new(255, 192, 203),
        ["plum"] = new(221, 160, 221),
        ["powderblue"] = new(176, 224, 230),
        ["purple"] = new(128, 0, 128),
        ["rebeccapurple"] = new(102, 51, 153),
        ["rosybrown"] = new(188, 143, 143),
        ["royalblue"] = new(65, 105, 225),
        ["saddlebrown"] = new(139, 69, 19),
        ["salmon"] = new(250, 128, 114),
        ["sandybrown"] = new(244, 164, 96),
        ["seagreen"] = new(46, 139, 87),
        ["seashell"] = new(255, 245, 238),
        ["sienna"] = new(160, 82, 45),
        ["silver"] = new(192, 192, 192),
        ["skyblue"] = new(135, 206, 235),
        ["slateblue"] = new(106, 90, 205),
        ["slategray"] = new(112, 128, 144),
        ["slategrey"] = new(112, 128, 144),
        ["snow"] = new(255, 250, 250),
        ["springgreen"] = new(0, 255, 127),
        ["steelblue"] = new(70, 130, 180),
        ["tan"] = new(210, 180, 140),
        ["teal"] = new(0, 128, 128),
        ["thistle"] = new(216, 191, 216),
        ["tomato"] = new(255, 99, 71),
        ["turquoise"] = new(64, 224, 208),
        ["violet"] = new(238, 130, 238),
        ["wheat"] = new(245, 222, 179),
        ["whitesmoke"] = new(245, 245, 245),
        ["yellowgreen"] = new(154, 205, 50),
    };
}
