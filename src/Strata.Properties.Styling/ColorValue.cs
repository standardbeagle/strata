using System.Globalization;

namespace Strata.Properties.Styling;

/// <summary>
/// An RGBA color, 8 bits per channel. Strata-native — projections (e.g. Spectre.Console)
/// map this onto their own color type and apply terminal downgrade logic.
/// </summary>
public readonly record struct ColorValue(byte R, byte G, byte B, byte A = 255) : IPropertyValue
{
    /// <inheritdoc/>
    public Type Type => typeof(ColorValue);

    /// <summary>True when this color is fully opaque.</summary>
    public bool IsOpaque => A == 255;

    /// <summary>Fully transparent (used as the <c>background</c> initial value).</summary>
    public static ColorValue Transparent { get; } = new(0, 0, 0, 0);

    /// <summary>
    /// Parse a color from <c>name</c>, <c>#rgb</c>, <c>#rgba</c>, <c>#rrggbb</c>, <c>#rrggbbaa</c>,
    /// <c>rgb(r,g,b)</c>, or <c>rgba(r,g,b,a)</c>. Names are case-insensitive: the 16 ANSI names
    /// (<c>red</c>, <c>brightred</c> or <c>bright-red</c>, …) plus every CSS Color 4 keyword.
    /// </summary>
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
            return ParseRgbFunction(s[5..^1], hasAlpha: true);
        }

        if (s.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && s[^1] == ')')
        {
            return ParseRgbFunction(s[4..^1], hasAlpha: false);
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

    private static ColorValue ParseRgbFunction(ReadOnlySpan<char> args, bool hasAlpha)
    {
        Span<Range> ranges = stackalloc Range[hasAlpha ? 4 : 3];
        var count = args.Split(ranges, ',');
        var expected = hasAlpha ? 4 : 3;
        if (count != expected)
        {
            throw new FormatException(
                $"Expected {expected} components in {(hasAlpha ? "rgba" : "rgb")}() but found {count}.");
        }

        var r = ParseChannel(args[ranges[0]]);
        var g = ParseChannel(args[ranges[1]]);
        var b = ParseChannel(args[ranges[2]]);
        var a = hasAlpha ? ParseAlpha(args[ranges[3]]) : (byte)255;
        return new ColorValue(r, g, b, a);
    }

    private static byte ParseChannel(ReadOnlySpan<char> s)
    {
        var v = int.Parse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture);
        if (v is < 0 or > 255)
        {
            throw new FormatException($"Color channel '{s}' is out of range 0..255.");
        }

        return (byte)v;
    }

    private static byte ParseAlpha(ReadOnlySpan<char> s)
    {
        var v = double.Parse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
        if (v is < 0 or > 1)
        {
            throw new FormatException($"Alpha '{s}' is out of range 0..1.");
        }

        return (byte)Math.Round(v * 255);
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
    /// Named colors. The 16 ANSI names (plus gray/grey) are Strata's terminal palette — the VGA
    /// values a terminal's default scheme approximates, so <c>red</c> is ANSI red (170,0,0), not
    /// CSS red. Every other CSS Color 4 keyword carries its CSS value.
    /// </summary>
    private static readonly Dictionary<string, ColorValue> Named = new(StringComparer.Ordinal)
    {
        ["black"] = new(0, 0, 0),
        ["red"] = new(170, 0, 0),
        ["green"] = new(0, 170, 0),
        ["yellow"] = new(170, 85, 0),
        ["blue"] = new(0, 0, 170),
        ["magenta"] = new(170, 0, 170),
        ["cyan"] = new(0, 170, 170),
        ["white"] = new(170, 170, 170),
        ["gray"] = new(85, 85, 85),
        ["grey"] = new(85, 85, 85),
        ["brightblack"] = new(85, 85, 85),
        ["brightred"] = new(255, 85, 85),
        ["brightgreen"] = new(85, 255, 85),
        ["brightyellow"] = new(255, 255, 85),
        ["brightblue"] = new(85, 85, 255),
        ["brightmagenta"] = new(255, 85, 255),
        ["brightcyan"] = new(85, 255, 255),
        ["brightwhite"] = new(255, 255, 255),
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
