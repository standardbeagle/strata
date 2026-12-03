using Spectre.Console;
using Strata.Properties.Styling;

namespace Strata.Render.Spectre;

/// <summary>
/// Maps Strata <see cref="ColorValue"/> onto Spectre.Console <see cref="Color"/>.
/// </summary>
/// <remarks>
/// <para>Alpha is not represented in the terminal: a fully transparent color (alpha 0) is treated as
/// "no color", so the cell keeps the terminal's default (this is also how the initial <c>color</c>
/// leaves unstyled text alone). Any other alpha renders as the opaque color.</para>
///
/// <para>A color that names an ANSI palette entry (<see cref="ColorValue.AnsiIndex"/>: <c>red</c>,
/// <c>brightblue</c>, …) is handed to Spectre as that entry, never as RGB, so the terminal's theme
/// picks the shade: SGR 30–37/90–97 (40–47/100–107 for a background) on a 16- or 8-color console, and
/// <c>38;5;n</c>/<c>48;5;n</c> with n below 16 on a 256-color or 24-bit console, where Spectre writes
/// every palette color in its 8-bit form; terminals draw entries 0–15 of that form from their theme
/// too.</para>
///
/// <para>With no target color system, any other 24-bit color is handed to Spectre, which downgrades it
/// by plain RGB distance. On a 16- or 8-color terminal that turns most pastel and mid-tone colors
/// grey (<c>#88ccff</c> becomes silver, SGR 37) because the 16-color palette has few chromatic
/// entries near them. With <see cref="ColorSystem.Standard"/> or <see cref="ColorSystem.Legacy"/>
/// as the target, the map picks the palette entry itself:</para>
/// <list type="bullet">
///   <item>the 16 ANSI color names (Strata's VGA values) map to their own palette entry;</item>
///   <item>a near-grey color (little chroma) maps to the nearest grey;</item>
///   <item>any other color keeps its hue: it maps to the palette hue (red, yellow, green, cyan,
///         blue, magenta) nearest its own, so the hue is never more than 30 degrees off, and then
///         to the dark or bright entry of that hue, whichever is nearer.</item>
/// </list>
/// <para>Nearest-RGB among the chromatic entries alone is not enough: it sends pastels a whole hue
/// sector away (<c>#ffc0c0</c> pink to yellow, <c>#c0c0ff</c> lavender to magenta).</para>
/// </remarks>
internal static class SpectreColorMap
{
    // Chroma (max channel - min channel) below this reads as grey on a terminal.
    private const int GreyChroma = 48;

    // Dark palette entry for each 60-degree hue sector: red, yellow (olive), green, cyan (teal),
    // blue (navy), magenta (purple). The bright entry is the dark one + 8.
    private static readonly int[] DarkEntryByHueSector = [1, 3, 2, 6, 4, 5];

    // The VGA values of Strata's 16 ANSI color names (see ColorValue): an RGB color equal to one maps
    // to that palette entry when downgrading, as the name itself does.
    private static readonly Dictionary<(byte R, byte G, byte B), int> AnsiNames = new()
    {
        [(0, 0, 0)] = 0,
        [(170, 0, 0)] = 1,
        [(0, 170, 0)] = 2,
        [(170, 85, 0)] = 3,
        [(0, 0, 170)] = 4,
        [(170, 0, 170)] = 5,
        [(0, 170, 170)] = 6,
        [(170, 170, 170)] = 7,
        [(85, 85, 85)] = 8,
        [(255, 85, 85)] = 9,
        [(85, 255, 85)] = 10,
        [(255, 255, 85)] = 11,
        [(85, 85, 255)] = 12,
        [(255, 85, 255)] = 13,
        [(85, 255, 255)] = 14,
        [(255, 255, 255)] = 15,
    };

    public static Color? ToSpectre(ColorValue value) => ToSpectre(value, target: null);

    public static Color? ToSpectre(ColorValue value, ColorSystem? target)
    {
        if (value.A == 0)
        {
            return null;
        }

        return target switch
        {
            ColorSystem.Standard => Color.FromInt32(Quantize(value, paletteSize: 16)),
            ColorSystem.Legacy => Color.FromInt32(Quantize(value, paletteSize: 8)),
            _ => value.AnsiIndex is int entry ? Color.FromInt32(entry) : new Color(value.R, value.G, value.B),
        };
    }

    /// <summary>The palette entry (0–15, or 0–7 for an 8-color palette) for <paramref name="value"/>.</summary>
    internal static int Quantize(ColorValue value, int paletteSize)
    {
        if (value.AnsiIndex is int named || AnsiNames.TryGetValue((value.R, value.G, value.B), out named))
        {
            // An 8-color terminal has no bright half: brightred falls back to red.
            return paletteSize == 8 && named >= 8 ? (named == 8 ? 0 : named - 8) : named;
        }

        var max = Math.Max(value.R, Math.Max(value.G, value.B));
        var min = Math.Min(value.R, Math.Min(value.G, value.B));
        if (max - min < GreyChroma)
        {
            return NearestOf(value, paletteSize == 8 ? [0, 7] : [0, 7, 8, 15]);
        }

        var dark = DarkEntryByHueSector[HueSector(value, max, min)];
        return paletteSize == 8 ? dark : NearestOf(value, [dark, dark + 8]);
    }

    /// <summary>The 60-degree hue sector (0 red … 5 magenta) whose center is nearest the color's hue.</summary>
    private static int HueSector(ColorValue value, int max, int min)
    {
        double chroma = max - min;
        double hue; // in sixths of a turn, [0, 6)
        if (max == value.R)
        {
            hue = (value.G - value.B) / chroma;
            if (hue < 0)
            {
                hue += 6;
            }
        }
        else if (max == value.G)
        {
            hue = ((value.B - value.R) / chroma) + 2;
        }
        else
        {
            hue = ((value.R - value.G) / chroma) + 4;
        }

        return (int)Math.Floor(hue + 0.5) % 6;
    }

    private static int NearestOf(ColorValue value, int[] entries)
    {
        var best = entries[0];
        var bestDistance = long.MaxValue;
        foreach (var entry in entries)
        {
            var distance = Distance(value, Color.FromInt32(entry));
            if (distance < bestDistance)
            {
                best = entry;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static long Distance(ColorValue a, Color b)
    {
        long dr = a.R - b.R;
        long dg = a.G - b.G;
        long db = a.B - b.B;
        return (dr * dr) + (dg * dg) + (db * db);
    }
}
