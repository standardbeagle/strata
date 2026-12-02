using Spectre.Console;
using Strata.Properties.Styling;

namespace Strata.Render.Spectre;

/// <summary>
/// Maps Strata <see cref="ColorValue"/> onto Spectre.Console <see cref="Color"/>.
/// </summary>
/// <remarks>
/// <para>Alpha is not represented in the terminal; a non-opaque color is treated as "no color",
/// so the cell keeps the terminal's default (this is also how the initial <c>color</c> leaves
/// unstyled text alone).</para>
///
/// <para>With no target color system, a 24-bit color is handed to Spectre, which downgrades it
/// by plain RGB distance. On a 16- or 8-color terminal that turns most pastel and mid-tone colors
/// grey (<c>#88ccff</c> becomes silver, SGR 37) because the 16-color palette has few chromatic
/// entries near them. With <see cref="ColorSystem.Standard"/> or <see cref="ColorSystem.Legacy"/>
/// as the target, the map picks the palette entry itself and keeps hue: a color with visible
/// chroma maps to the nearest <em>chromatic</em> entry, a near-grey one to the nearest grey.</para>
/// </remarks>
internal static class SpectreColorMap
{
    // Chroma (max channel - min channel) below this reads as grey on a terminal.
    private const int GreyChroma = 48;

    public static Color? ToSpectre(ColorValue value) => ToSpectre(value, target: null);

    public static Color? ToSpectre(ColorValue value, ColorSystem? target)
    {
        if (value.A == 0)
        {
            return null;
        }

        return target switch
        {
            ColorSystem.Standard => Quantize(value, paletteSize: 16),
            ColorSystem.Legacy => Quantize(value, paletteSize: 8),
            _ => new Color(value.R, value.G, value.B),
        };
    }

    private static Color Quantize(ColorValue value, int paletteSize)
    {
        var chroma = Math.Max(value.R, Math.Max(value.G, value.B)) - Math.Min(value.R, Math.Min(value.G, value.B));
        var wantGrey = chroma < GreyChroma;

        var best = -1;
        var bestDistance = long.MaxValue;
        var fallback = -1;
        var fallbackDistance = long.MaxValue;
        for (var i = 0; i < paletteSize; i++)
        {
            var entry = Color.FromInt32(i);
            var distance = Distance(value, entry);
            if (distance < fallbackDistance)
            {
                fallback = i;
                fallbackDistance = distance;
            }

            if (IsGrey(i) != wantGrey)
            {
                continue;
            }

            if (distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return Color.FromInt32(best >= 0 ? best : fallback);
    }

    // Palette entries 0 (black), 7 (silver), 8 (grey) and 15 (white) are the greys.
    private static bool IsGrey(int index) => index is 0 or 7 or 8 or 15;

    private static long Distance(ColorValue a, Color b)
    {
        long dr = a.R - b.R;
        long dg = a.G - b.G;
        long db = a.B - b.B;
        return (dr * dr) + (dg * dg) + (db * db);
    }
}
